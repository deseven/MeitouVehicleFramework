using Meitou.Modding;
using VehicleFramework.Audio;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicles' display and interface (README.md "Drawing", "Interface"): drawn, heard and put in the navmesh each frame, picked, selected and
/// given their menus, their info window and their build floors, through the engine's mod hooks. Host thread.
/// </summary>
sealed class VehicleDisplay(ModContext mod)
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
    /// The info window.
    /// </summary>
    internal VehicleInfoWindow Info => field ??= new VehicleInfoWindow(mod, this, _revs);

    /// <summary>
    /// The running engines' speed and load, which the drawing's exhaust and the engine sounds follow.
    /// </summary>
    readonly EngineRevs _revs = new();
    /// <summary>
    /// The drawing.
    /// </summary>
    VehicleDrawing Drawing => field ??= new VehicleDrawing(mod, _revs);
    /// <summary>
    /// The engine sounds.
    /// </summary>
    VehicleEngineAudio Engines => field ??= new VehicleEngineAudio(mod, _revs);
    /// <summary>
    /// The rotors' sounds.
    /// </summary>
    VehicleRotorAudio Rotors => field ??= new VehicleRotorAudio(mod);
    /// <summary>
    /// The horns.
    /// </summary>
    VehicleHornAudio Horns => field ??= new VehicleHornAudio(mod);
    /// <summary>
    /// The tyre tracks.
    /// </summary>
    TyreTracks Tracks { get; } = new();
    /// <summary>
    /// The open decks in the navmesh.
    /// </summary>
    readonly VehicleNav _nav = new(mod);
    /// <summary>
    /// The frames counted, and the vehicle whose panel the host last asked for and in which frame: the host asks for the selected object's panel
    /// every frame, so a vehicle asked for in this frame or the last is the selected one.
    /// </summary>
    long _frames, _panelFrame = -2;
    /// <summary>
    /// The vehicle whose panel the host last asked for.
    /// </summary>
    VehicleId _panelVehicle;

    /// <summary>
    /// Registers the frame, the picks, the deck walks, the panels, the info window, the decks' placement rule, the menus, the
    /// console commands, the lamps patch and the tyre tracks patch.
    /// </summary>
    internal void Register()
    {
        mod.AddFrame(Frame);
        mod.AddWorldObjects(VehiclePicks.Pick);
        mod.AddWorldPress(context => VehiclePicks.DeckPress(context, mod.Interface));
        var menus = new VehicleMenus(mod, this, _revs);
        mod.AddObjectPanels(menus.Panel);
        mod.AddUi(menus);
        UiPatches.Install(mod);
        mod.AddUi(new RouteMap(mod));
        Info.Register();
        mod.AddPlacementRule(new PlacementRule { Refuse = Refuse });
        VehicleConsole.Register(mod);
        VehicleLamps.Install(mod);
        TyreTracks.Install(mod);
        HullWakes.Install(mod);
    }

    /// <summary>
    /// Once a frame: the vehicles drawn, heard and their open decks put in the navmesh; the info window closed once its vehicle is gone.
    /// </summary>
    void Frame(ModFrame frame)
    {
        Shown = frame.Snapshot;
        _frames++;
        _revs.Update(frame);
        Drawing.Draw(frame);
        Engines.Update(frame);
        Rotors.Update(frame);
        Horns.Update(frame);
        Tracks.Update(frame);
        _nav.Update(frame.Snapshot);
        Info.Sync();
    }

    /// <summary>
    /// Notes that the host asked for vehicle <paramref name="id"/>'s panel (it is selected).
    /// </summary>
    internal void PanelAsked(VehicleId id) => (_panelVehicle, _panelFrame) = (id, _frames);

    /// <summary>
    /// The text refusing a building on a vehicle's deck that the deck does not carry (README.md "Deck furniture": furniture and turrets only,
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
