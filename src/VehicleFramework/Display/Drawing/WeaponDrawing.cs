using System.Globalization;
using System.Numerics;
using Meitou.Data.Gameplay.Combat;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A vehicle's weapon stations, drawn with the vehicle: one of the game's turrets as its building is built, its parts turned as its
/// station has them (<see cref="ModMeshes.DrawTurret(string, string, Matrix4x4, IReadOnlyList{float})"/>); any other weapon as its parts
/// say, on its carriage turned and tilted as the station's angles have it (in its joints' order, <see cref="WeaponAiming"/>), between the
/// last tick's and this one's; its spinning parts turned about its barrel's axis by the angle its spin has run up
/// (<see cref="WeaponDefinition.Spinning"/>, <see cref="WeaponLook.Spin"/>); one with a pose of its own as that says (<see cref="IWeaponPose"/>).
/// A game's turret on a tilted vehicle (a slope, a rolling hull; the simulation turns it about the world's up only) is drawn aimed along the
/// simulated line of fire (<see cref="WeaponStabiliser"/>). Each weapon's drawn muzzle goes to <see cref="DrawnMuzzles"/>.
/// </summary>
sealed class WeaponDrawing(ModContext mod)
{
    readonly List<ModMesh> _meshes = [];
    readonly float[] _two = new float[2];
    /// <summary>
    /// The game's turrets by building, read once.
    /// </summary>
    TurretCatalog Guns => field ??= new TurretCatalog(mod.Data);
    DrawnMuzzles? _muzzles;
    /// <summary>
    /// The angle each weapon's spinning parts have turned to (radians), by vehicle, station and weapon.
    /// </summary>
    readonly Dictionary<(VehicleId, int, int), float> _spun = [];
    /// <summary>
    /// The vehicle being drawn, its last snapshot, the frame's alpha and its game seconds.
    /// </summary>
    VehicleSnapshot _now = null!;
    VehicleSnapshot? _then;
    float _alpha, _seconds;
    WeaponRecoil? _recoil;

    /// <summary>
    /// Draws <paramref name="v"/>'s stations at its pose, <paramref name="seconds"/> of game time after the last frame.
    /// </summary>
    internal void Draw(VehicleSnapshot v, VehicleSnapshot? before, float alpha, Vector3 position, Quaternion rotation,
        (Vector3 Position, Quaternion Rotation) simulated, float seconds, WeaponRecoil? recoil = null, DrawnMuzzles? muzzles = null)
    {
        var stations = v.Definition.Stations;
        if (stations.Count == 0 || v.Stations.Length != stations.Count) return;

        var vehicle = Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);
        var simulatedVehicle = Matrix4x4.CreateFromQuaternion(simulated.Rotation) * Matrix4x4.CreateTranslation(simulated.Position);
        (_now, _then, _alpha, _seconds, _recoil, _muzzles) = (v, before, alpha, seconds, recoil, muzzles);
        _meshes.Clear();
        for (int i = 0; i < stations.Count; i++)
        {
            var station = stations[i];
            var angles = Between(v.Stations[i].Angles, before is not null && i < before.Stations.Length ? before.Stations[i].Angles : null, alpha);
            var frame = WeaponAiming.Station(station.Definition) * vehicle;
            if (station.Building is { } building)
            {
                string key = "weapon " + v.Id.Value.ToString(CultureInfo.InvariantCulture) + " " + i.ToString(CultureInfo.InvariantCulture);
                mod.Meshes.DrawTurret(key, building, frame, Upright(building, station, angles, simulated.Rotation, WeaponAiming.Station(station.Definition) * simulatedVehicle, frame));
            }
            else Parts(i, station, angles, frame);
        }

        if (_meshes.Count > 0) mod.Meshes.Draw("weapons " + v.Id.Value.ToString(CultureInfo.InvariantCulture), _meshes);
    }

    /// <summary>
    /// The meshes of a station that is not one of the game's turrets: its carriage's fixed, turning and tilting parts, and each weapon's
    /// own in its place.
    /// </summary>
    void Parts(int index, WeaponStation station, float[] angles, in Matrix4x4 frame)
    {
        var (kickYaw, kickPitch) = _recoil?.Aim(_now.Id, index) ?? (0, 0);
        if (station.Carriage is not { } carriage)
        {
            var kicked = Matrix4x4.CreateRotationX(-kickPitch) * Matrix4x4.CreateRotationY(kickYaw);
            for (int k = 0; k < station.Weapons.Count; k++)
                Weapon(index, k, station.Weapons[k].Weapon, kicked * WeaponAiming.Placed(station.Weapons[k].Place, frame), Spun(index, k));
            return;
        }

        float yaw = angles.Length > 1 ? angles[0] : 0, pitch = angles.Length > 1 ? angles[1] : 0;
        (yaw, pitch) = (yaw + kickYaw, pitch + kickPitch);
        Add(carriage.Fixed, frame);
        var moving = Posed(index, station, ref yaw, ref pitch, frame);
        var riding = WeaponAiming.Riding(carriage, yaw, pitch) * moving;
        Add(carriage.Turning, WeaponAiming.Turned(carriage, yaw, pitch) * moving);
        Add(carriage.Tilting, WeaponAiming.Tilted(carriage, yaw, pitch) * moving);
        for (int k = 0; k < station.Weapons.Count; k++)
        {
            var weapon = station.Weapons[k];
            Weapon(index, k, weapon.Weapon, station.Definition.Carriage is null ? riding : WeaponAiming.Placed(weapon.Place, riding), Spun(index, k));
        }
    }

    /// <summary>
    /// What a weapon of the station with a pose of its own makes of the carriage (<see cref="IWeaponPose"/>): the angles as it wants them
    /// drawn, its own parts added, and the frame the carriage's moving parts are drawn in.
    /// </summary>
    Matrix4x4 Posed(int index, WeaponStation station, ref float yaw, ref float pitch, in Matrix4x4 frame)
    {
        for (int k = 0; k < station.Weapons.Count; k++)
        {
            if (station.Weapons[k].Weapon.Pose is not { } pose) continue;

            var looks = _now.Stations[index].Looks;
            float value = k < looks.Length ? looks[k].Pose : 0;
            if (_then is { } then && index < then.Stations.Length && k < then.Stations[index].Looks.Length)
                value = float.Lerp(then.Stations[index].Looks[k].Pose, value, _alpha);
            var posing = new WeaponPosing(_meshes, frame, value, yaw, pitch);
            pose.Apply(ref posing);
            (yaw, pitch) = (posing.Yaw, posing.Pitch);
            return posing.Moving * frame;
        }

        return frame;
    }

    /// <summary>
    /// A weapon's parts in its <paramref name="frame"/>, its spinning ones turned by <paramref name="angle"/> about its barrel's axis.
    /// </summary>
    void Weapon(int index, int k, WeaponDefinition weapon, in Matrix4x4 frame, float angle)
    {
        _muzzles?.Set(_now.Id, index, k, Vector3.Transform(weapon.Muzzle, frame));
        Add(weapon.Parts, frame);
        if (weapon.Spinning.Count == 0) return;

        var turn = Matrix4x4.CreateTranslation(-weapon.SpinAxis) * Matrix4x4.CreateRotationZ(angle) * Matrix4x4.CreateTranslation(weapon.SpinAxis);
        Add(weapon.Spinning, turn * frame);
    }

    /// <summary>
    /// The angle weapon <paramref name="k"/> of station <paramref name="index"/> has spun to, moved on by its spin (between the two
    /// snapshots') over the frame's game seconds.
    /// </summary>
    float Spun(int index, int k)
    {
        var weapon = _now.Definition.Stations[index].Weapons[k].Weapon;
        var looks = _now.Stations[index].Looks;
        if (weapon.Spinning.Count == 0 || k >= looks.Length) return 0;

        var earlier = _then is { } then && index < then.Stations.Length && k < then.Stations[index].Looks.Length ? then.Stations[index].Looks[k] : looks[k];
        float spin = float.Lerp(earlier.Spin, looks[k].Spin, _alpha);
        float angle = MathF.IEEERemainder(_spun.GetValueOrDefault((_now.Id, index, k)) + spin * weapon.SpinRate * _seconds, MathF.Tau);
        _spun[(_now.Id, index, k)] = angle;
        return angle;
    }

    void Add(IReadOnlyList<VehiclePart> parts, in Matrix4x4 frame)
    {
        foreach (var part in parts)
        {
            var own = Matrix4x4.CreateScale(part.Scale) * Matrix4x4.CreateFromQuaternion(part.Rotation) * Matrix4x4.CreateTranslation(part.Offset);
            _meshes.Add(new ModMesh(part.Mesh, own * frame));
        }
    }

    internal void Forget(IReadOnlySet<int> present) => _spun.KeepOnly(present, static k => k.Item1.Value);

    /// <summary>
    /// A game's turret's angles as drawn in <paramref name="drawn"/>: the simulated ones, or, drawn tilted (the simulation turns it about the
    /// world's up only, at the vehicle's heading), those that lay its barrel along the simulated one.
    /// </summary>
    IReadOnlyList<float> Upright(string building, WeaponStation station, float[] angles, Quaternion simulated, in Matrix4x4 simulatedFrame,
        in Matrix4x4 drawn)
    {
        if (!WeaponStabiliser.Tilted(drawn) || Guns.Get(building) is not { Parts.Count: > 0 } gun || angles.Length < gun.Parts.Count)
            return angles;

        var forward = Vector3.Transform(Vector3.UnitZ, simulated);
        float yaw = MathF.Atan2(forward.X, forward.Z) + station.Definition.Yaw;
        var (muzzle, way) = TurretRig.Barrel(gun, angles, simulatedFrame.Translation, yaw);
        var drawnAngles = new float[angles.Length];
        WeaponStabiliser.Turret(gun.Parts, gun.Scale, angles, muzzle, way, drawn, drawnAngles);
        return drawnAngles;
    }

    /// <summary>
    /// The angles between <paramref name="before"/> and <paramref name="now"/> at <paramref name="alpha"/> (the short way round for a turn).
    /// </summary>
    float[] Between(float[] now, float[]? before, float alpha)
    {
        if (before is null || before.Length != now.Length || alpha >= 1) return now;

        float[] shown = now.Length == 2 ? _two : new float[now.Length];
        for (int k = 0; k < now.Length; k++) shown[k] = before[k] + MathF.IEEERemainder(now[k] - before[k], MathF.Tau) * alpha;
        return shown;
    }
}
