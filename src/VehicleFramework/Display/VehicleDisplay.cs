using Meitou.Modding;
using VehicleFramework.Audio;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicles' display and interface: drawn, heard and put in the navmesh each frame, picked, selected and
/// given their menus, their window and their build floors, through the engine's mod hooks. Host thread.
/// </summary>
sealed class VehicleDisplay(ModContext mod, PlayerSettings settings, IReadOnlyList<Func<BlastEffect, bool>> blastEffects, DrawnWaves waves)
{
    /// <summary>
    /// The snapshot of the last frame (immutable), what the menus, panels and window read between frames.
    /// </summary>
    internal WorldSnapshot? Shown { get; private set; }

    /// <summary>
    /// The vehicle selected by a left click (its panel shown), null for none or a vehicle that is gone.
    /// </summary>
    internal VehicleId? Selected => _panelFrame >= _frames - 1 ? _panelVehicle : null;

    /// <summary>
    /// Whether Shift was held in the last frame, which the HUD's own context doesn't tell.
    /// </summary>
    internal bool Shift { get; private set; }

    internal VehicleWindow Info => field ??= new VehicleWindow(mod, this, _revs);

    /// <summary>
    /// The window a menu row opens to pick a seat or an inventory in.
    /// </summary>
    internal VehiclePicker Picker => field ??= new VehiclePicker(mod);

    readonly DrivenVehicles _driven = new();
    readonly GameClock _clock = new();
    VehicleHud Hud => field ??= new VehicleHud(mod, this, settings);
    internal VehicleToolbar Toolbar => field ??= new VehicleToolbar(mod, _driven, settings);

    /// <summary>
    /// The running engines' speed and load, which the drawing's exhaust and the engine sounds follow.
    /// </summary>
    readonly EngineRevs _revs = new();
    /// <summary>
    /// The weapons' muzzles as last drawn, where their flashes are shown.
    /// </summary>
    readonly DrawnMuzzles _muzzles = new();
    VehicleDrawing Drawing => field ??= new VehicleDrawing(mod, settings, _revs, _muzzles);
    /// <summary>
    /// The sounds, by the volumes the player sets.
    /// </summary>
    readonly SoundGroup _engineSounds = new(mod, () => settings.EngineVolume), _weaponSounds = new(mod, () => settings.WeaponVolume),
        _explosionSounds = new(mod, () => settings.ExplosionVolume), _otherSounds = new(mod, () => settings.OtherVolume);
    VehicleEngineAudio Engines => field ??= new VehicleEngineAudio(mod, _engineSounds, _revs);
    VehicleRotorAudio Rotors => field ??= new VehicleRotorAudio(mod, _engineSounds);
    VehicleHornAudio Horns => field ??= new VehicleHornAudio(mod, _otherSounds);
    BlastEffects Blasts => field ??= new BlastEffects(mod, _explosionSounds, _otherSounds, blastEffects);
    WeaponEffects Shots => field ??= new WeaponEffects(mod, _weaponSounds, _muzzles);
    VehicleSpinAudio Spins => field ??= new VehicleSpinAudio(mod, _weaponSounds);
    VehicleMechanismAudio Mechanisms => field ??= new VehicleMechanismAudio(_otherSounds);
    ShellDrawing Shells => field ??= new ShellDrawing(mod);
    StepSounds Steps => field ??= new StepSounds(mod, _otherSounds);
    TyreTracks Tracks { get; } = new(mod);
    /// <summary>
    /// The drawn water handed to the simulation each frame, for the hulls to float on.
    /// </summary>
    internal WaveSampler Waves { get; } = new(mod, waves);
    readonly VehicleNav _nav = new(mod);
    readonly RouteMap _routeMap = new(mod);
    /// <summary>
    /// The frames counted, and the vehicle whose panel the host last asked for and in which frame: the host asks for the selected object's panel
    /// every frame, so a vehicle asked for in this frame or the last is the selected one.
    /// </summary>
    long _frames, _panelFrame = -2;
    VehicleId _panelVehicle;
    VehicleId? _ends;

    /// <summary>
    /// Registers all of it; <paramref name="registered"/> is the player's settings as the engine has them.
    /// </summary>
    internal void Register(ModSettingsGroup registered)
    {
        mod.AddFrame(Frame);
        mod.AddWorldObjects(VehiclePicks.Pick);
        mod.AddWorldPress(context => VehiclePicks.DeckPress(context, mod.Interface));
        var menus = new VehicleMenus(mod, this, _revs);
        mod.AddObjectPanels(menus.Panel);
        mod.AddUi(menus);
        mod.AddUi(_routeMap);
        mod.AddUi(new MapRoutes(settings));
        Info.Register();
        Picker.Register();
        Hud.Register(registered);
        Toolbar.Register(registered);
        mod.AddPlacementRule(new PlacementRule { Refuse = Refuse });
        VehicleConsole.Register(mod, Info);
        VehicleMarker.Install(mod);
        mod.AddKeyAction("test-break", "Break vehicle (test, Shift; +Ctrl: in 5 s)", context => Test(context, destroy: false), Meitou.Game.Host.Input.Key.Z);
        mod.AddKeyAction("test-destroy", "Destroy vehicle (test, Shift; +Ctrl: in 5 s)", context => Test(context, destroy: true), Meitou.Game.Host.Input.Key.X);
    }

    /// <summary>
    /// The test keys (Z and X by default), which act only with Shift held so that nobody presses them by accident: the selected
    /// vehicle, else each vehicle a selected character rides or stands on the deck of, is broken (damaged down to
    /// <see cref="VehicleDefinition.BrokenAt"/>; nothing for one broken already) or destroyed; with Ctrl held too, 5 s of game time
    /// later. Nothing while <see cref="VehicleDebug"/> is off.
    /// </summary>
    void Test(Meitou.Game.Host.Input.ModKeyContext context, bool destroy)
    {
        if (!VehicleDebug.On || !context.Shift) return;

        foreach (var v in context.Snapshot.Vehicles)
        {
            bool picked = Selected is { } id ? v.Id == id : context.Selected.Any(c => v.Riders.Contains(c) || v.Aboard.Contains(c));
            if (!picked || v.Destroyed) continue;

            if (context.Ctrl) _fuses[v.Id] = (FuseSeconds, destroy);
            else if (Hit(v, destroy, context.Tick) is { } hit) context.Enqueue(hit);
        }
    }

    /// <summary>
    /// The damage that breaks or destroys <paramref name="v"/>; null for none to deal; for <paramref name="tick"/>.
    /// </summary>
    internal static DamageVehicle? Hit(VehicleSnapshot v, bool destroy, long tick)
    {
        float health = v.Definition.Health, damage = destroy ? health : (v.Health - (1 - v.Definition.BrokenAt)) * health + BreakMargin * health;
        return v.Destroyed || !destroy && v.Broken || damage <= 0 ? null : new DamageVehicle(v.Id, damage) { Tick = tick };
    }

    /// <summary>
    /// The vehicles a test key lit with Ctrl and Shift: the game seconds each has left and what happens then.
    /// </summary>
    const float FuseSeconds = 5;

    /// <summary>
    /// The health, as a share of the vehicle's full health, a test break leaves above the breaking line.
    /// </summary>
    const float BreakMargin = 0.01f;

    readonly Dictionary<VehicleId, (float Left, bool Destroy)> _fuses = [];
    int _fusesWorld;

    void Fuses(ModFrame frame)
    {
        // Ids start over in another world: a fuse lit in the last one goes out.
        if (_fusesWorld != frame.WorldNumber)
        {
            _fuses.Clear();
            _fusesWorld = frame.WorldNumber;
        }

        if (frame.Paused) return;

        foreach (var (id, (left, destroy)) in _fuses.ToArray())
        {
            float now = left - (float)(frame.Seconds * frame.Speed);
            if (now > 0)
            {
                _fuses[id] = (now, destroy);
                continue;
            }

            _fuses.Remove(id);
            if (frame.Snapshot.Vehicles.FirstOrDefault(v => v.Id == id) is { } v && Hit(v, destroy, mod.Tick) is { } hit) mod.Enqueue(hit);
        }
    }

    void Frame(ModFrame frame)
    {
        Shown = frame.Snapshot;
        Shift = frame.Shift;
        Texts.Speed = frame.SpeedText;
        _frames++;
        Waves.Update(frame);
        HeldRiders.Update(mod, frame);
        _revs.Update(frame);
        Drawing.Draw(frame);
        Engines.Update(frame);
        Rotors.Update(frame);
        Horns.Update(frame);
        if (_fuses.Count > 0) Fuses(frame);
        Blasts.Update(frame);
        Shots.Update(frame);
        Spins.Update(frame);
        Mechanisms.Update(frame);
        Shells.Draw(frame);
        Steps.Update(frame);
        if (settings.Tracks) Tracks.Update(frame);
        _nav.Update(frame.Snapshot);
        _routeMap.Update();
        Info.Sync();
        Picker.Sync(frame);
        Toolbar.Update(frame);
        if (_clock.Ask(frame.WorldNumber, frame.Snapshot, frame.Speed) is { } speed) mod.Enqueue(new SetClockSpeed(speed) { Tick = mod.Tick });
        VehicleMarker.Update(_driven.Of(frame.Snapshot), frame.CameraTarget - frame.CameraEye);
    }

    /// <summary>
    /// The host asks for the panel of the selected vehicle <paramref name="id"/>; false: it is selected no more (<see cref="Deselect"/>).
    /// </summary>
    internal bool PanelAsked(VehicleId id)
    {
        // One not asked for until now was selected again since.
        bool ends = _ends == id && Selected == id;
        _ends = null;
        if (!ends) (_panelVehicle, _panelFrame) = (id, _frames);
        return !ends;
    }

    /// <summary>
    /// Ends the selection of the vehicle selected (none: nothing). The engine offers no way to say so but to have no panel for it when it next asks.
    /// </summary>
    internal void Deselect() => _ends = Selected;

    /// <summary>
    /// The text refusing a building on a vehicle's deck that the deck does not carry (furniture and turrets only,
    /// what the framework moves with a deck); null for anything else.
    /// </summary>
    static string? Refuse(PlacementAsk ask)
    {
        if (ask.Carrier is not { } carrier || VehicleState.Vehicle(carrier) is null) return null;

        var b = ask.Building;
        if (b.IsInteriorFurniture || b.IsExteriorFurniture || b.HasGunTurret) return null;

        return Texts.Tr("Only furniture and turrets can be built on a vehicle.");
    }
}
