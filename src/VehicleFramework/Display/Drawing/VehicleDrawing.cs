using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicles drawn each frame: every part, wheel and ramp plate of each vehicle (<see cref="VehiclePieces"/>) as moving meshes
/// (<see cref="ModContext.Meshes"/>), its pose between the last two snapshots by the frame's alpha; its stowed cargo
/// (<see cref="CargoDrawing"/>) and its weapons (<see cref="WeaponDrawing"/>) with it; a broken one's engine burning
/// (<see cref="WreckEffects"/>); the dust they raise (<see cref="DustEffects"/>); their lamps (<see cref="VehicleLamps"/>) and navigation
/// lights (<see cref="NavigationLights"/>); a hull's
/// anchors and their chains (<see cref="AnchorDrawing"/>). Display only.
/// </summary>
sealed class VehicleDrawing(ModContext mod, PlayerSettings settings, EngineRevs revs, DrawnMuzzles muzzles)
{
    /// <summary>
    /// What a wreck and its debris are darkened by.
    /// </summary>
    internal static readonly Vector3 BurntTint = new(0.22f, 0.2f, 0.19f);

    readonly Dictionary<VehicleId, VehicleSnapshot> _before = [];
    /// <summary>
    /// This vehicle's meshes as drawn, reused.
    /// </summary>
    readonly List<ModMesh> _meshes = [];
    /// <summary>
    /// The vehicles there are now (<see cref="PerVehicle"/>), reused.
    /// </summary>
    readonly HashSet<int> _present = [];
    /// <summary>
    /// The world drawn (<see cref="ModFrame.WorldNumber"/>).
    /// </summary>
    int _world = -1;
    readonly VehiclePieces _pieces = new(revs);
    readonly CargoDrawing _cargo = new(mod);
    readonly WeaponDrawing _weapons = new(mod);
    readonly WeaponRecoil _recoil = new();
    readonly VehicleLamps _lamps = new(mod);
    readonly DustEffects _dust = new(mod);
    readonly WreckEffects _wrecks = new(mod);
    readonly ExhaustEffects _exhaust = new(mod, revs);
    readonly WakeEffects _wakes = new(mod);
    readonly HullSurf _surf = new(mod);
    readonly BowSpray _bow = new(mod);
    readonly ThrusterChurn _thrusters = new(mod);
    readonly NavigationLights _navigation = new(mod);
    readonly AnchorDrawing _anchors = new(mod);

    /// <summary>
    /// Once a frame: every vehicle drawn where it is between the last two snapshots.
    /// </summary>
    internal void Draw(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            // Ids start over in another world: what is kept is of other vehicles.
            _world = frame.WorldNumber;
            _present.Clear();
            Forget();
        }

        var now = frame.Snapshot.Vehicles;
        _before.Clear();
        foreach (var v in frame.PreviousSnapshot.Vehicles) _before[v.Id] = v;

        _dust.NewFrame();
        _lamps.NewFrame();
        // A menu's pause stops the world without touching the speed.
        float seconds = frame.Paused ? 0 : (float)(frame.Seconds * frame.Speed);
        _recoil.Step(now, seconds);
        muzzles.NewFrame();
        foreach (var v in now)
        {
            var before = _before.GetValueOrDefault(v.Id);
            var simulated = VehiclePieces.Pose(v, before, frame.Alpha);
            var (position, rotation) = _recoil.Moved(v.Id, simulated);
            _pieces.Take(v, before, frame.Alpha, seconds, position, rotation);
            if (settings.Dust) _dust.Offer(frame, v, position);

            Meshes(v);
            _cargo.Draw(frame.Snapshot, v, position, rotation);
            _weapons.Draw(v, before, frame.Alpha, position, rotation, simulated, seconds, _recoil, muzzles);
            _wrecks.Burn(v, position, rotation);
            // Before a wreck's skip, so that a glow lit as it was destroyed goes out.
            _navigation.Offer(v, position, rotation, frame.CameraEye);
            // A wreck only burns: no exhaust, wake, foam or lamps (a sinking hull's foam rows showed through the water).
            if (v.Destroyed) continue;

            _anchors.Offer(frame, v, before, position, rotation, seconds);

            // Its bottom in the drawn water; its wake and spray as far as its screw is in it (a hull thrown off a crest leaves none).
            bool afloat = WakeEffects.Afloat(v, simulated.Position, mod.WaterSurface(simulated.Position));
            if (settings.ExhaustSmoke) _exhaust.Offer(v, position, rotation, frame.CameraEye);
            if (afloat && settings.Wakes) _wakes.Offer(v, position, rotation, frame.CameraEye, v.Immersion);
            if (afloat && settings.WaterSpray) _surf.Offer(v, position, rotation, frame.CameraEye);
            // Offered afloat or not: the spray it threw is carried on with its bow.
            _bow.Offer(v, position, rotation, frame.CameraEye, afloat && settings.WaterSpray ? v.Immersion : 0);
            if (settings.WaterSpray) _thrusters.Offer(v, position, rotation, frame.CameraEye);
            _lamps.Offer(v, position, rotation);
        }

        _lamps.Show();
        _exhaust.Show(seconds);
        _wakes.Show();
        _surf.Show(seconds);
        _bow.Show(seconds);
        _thrusters.Show(seconds);
        _anchors.Show(frame, seconds);

        _present.Clear();
        foreach (var v in now) _present.Add(v.Id.Value);
        Forget();
    }

    void Meshes(VehicleSnapshot v)
    {
        _meshes.Clear();
        foreach (var p in _pieces.Taken)
        {
            var scale = Matrix4x4.CreateScale(p.Scale * p.Stretch);
            _meshes.Add(new ModMesh(p.Mesh, scale * Matrix4x4.CreateFromQuaternion(p.Turn) * Matrix4x4.CreateTranslation(p.Origin)));
        }

        // A destroyed one is burnt: drawn dark.
        mod.Meshes.Draw(Key(v.Id), _meshes, v.Destroyed ? BurntTint : null);
    }

    /// <summary>
    /// Lets go of what is kept of the vehicles that are not <see cref="_present"/>.
    /// </summary>
    void Forget()
    {
        _pieces.Forget(_present);
        _weapons.Forget(_present);
        _recoil.Forget(_present);
        _lamps.Forget(_present);
        _dust.Forget(_present);
        _wrecks.Forget(_present);
        _wakes.Forget(_present);
        _navigation.Forget(_present);
        _anchors.Forget(_present);
    }

    internal static string Key(VehicleId id) => "vehicle " + id.Value.ToString(CultureInfo.InvariantCulture);
}
