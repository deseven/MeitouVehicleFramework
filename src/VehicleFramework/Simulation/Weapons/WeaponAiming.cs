using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The geometry of a carriage (<see cref="CarriageDefinition"/>): its joints' frames for a turn and a tilt, and the step that brings them
/// toward a point within its limits. All in the station's space; nothing of the world.
/// </summary>
public static class WeaponAiming
{
    /// <summary>
    /// How far a lofted aim point lies from the pivot (units): parallax of under a hundredth of a degree for a carriage of metres.
    /// </summary>
    const float LoftedFar = 100_000;

    /// <summary>
    /// The station's frame in its definer's space: turned to its yaw at its place.
    /// </summary>
    public static Matrix4x4 Station(WeaponStationDefinition station) =>
        Matrix4x4.CreateRotationY(station.Yaw) * Matrix4x4.CreateTranslation(station.Position);

    /// <summary>
    /// The frame of what moves with the carriage's first joint only, in the station's space at <paramref name="yaw"/> and
    /// <paramref name="pitch"/>: its origin at the pivot, turned.
    /// </summary>
    public static Matrix4x4 First(CarriageDefinition carriage, float yaw, float pitch) =>
        Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(carriage.Pivot);

    /// <summary>
    /// The frame what rides the carriage lies in (its weapons, its second joint's parts), in the station's space at <paramref name="yaw"/>
    /// and <paramref name="pitch"/> (up positive): its origin at the elbow and +z the way it points.
    /// </summary>
    public static Matrix4x4 Riding(CarriageDefinition carriage, float yaw, float pitch) =>
        Matrix4x4.CreateRotationX(-pitch) * Matrix4x4.CreateTranslation(carriage.Elbow) * First(carriage, yaw, pitch);

    /// <summary>
    /// The frame of the carriage's turning parts (<see cref="CarriageDefinition.Turning"/>) at <paramref name="yaw"/> and
    /// <paramref name="pitch"/>: its first joint.
    /// </summary>
    public static Matrix4x4 Turned(CarriageDefinition carriage, float yaw, float pitch) => First(carriage, yaw, pitch);

    /// <summary>
    /// A turret's turning frame at <paramref name="yaw"/> (<see cref="Turned(CarriageDefinition, float, float)"/> with the tilt at level).
    /// </summary>
    public static Matrix4x4 Turned(CarriageDefinition carriage, float yaw) => Turned(carriage, yaw, 0);

    /// <summary>
    /// The frame of the carriage's tilting parts (<see cref="CarriageDefinition.Tilting"/>) at <paramref name="yaw"/> and
    /// <paramref name="pitch"/>: its second joint (what rides it).
    /// </summary>
    public static Matrix4x4 Tilted(CarriageDefinition carriage, float yaw, float pitch) => Riding(carriage, yaw, pitch);

    /// <summary>
    /// A weapon's frame on its place, given the frame the place lies in.
    /// </summary>
    public static Matrix4x4 Placed(WeaponPlace place, in Matrix4x4 frame) =>
        Matrix4x4.CreateFromQuaternion(place.Rotation) * Matrix4x4.CreateTranslation(place.Position) * frame;

    /// <summary>
    /// The frame weapon <paramref name="index"/> of <paramref name="station"/> lies in, with the station's <paramref name="angles"/> (turn
    /// and tilt, radians) and its <paramref name="frame"/>: on the station's carriage, on its own, or fixed.
    /// </summary>
    public static Matrix4x4 Weapon(WeaponStation station, int index, float[] angles, in Matrix4x4 frame)
    {
        var weapon = station.Weapons[index];
        if (station.Carriage is not { } carriage || angles.Length < 2) return Placed(weapon.Place, frame);

        var riding = Riding(carriage, angles[0], angles[1]) * frame;
        return station.Definition.Carriage is null ? riding : Placed(weapon.Place, riding);
    }

    /// <summary>
    /// Turns and tilts the carriage toward <paramref name="aim"/> (a point of the station's space) by at most <paramref name="step"/>
    /// radians each, never past its limits and never through its dead zone (one that turns all round goes the short way). Returns how
    /// far it still points off the aim (degrees): large for an aim its limits keep it from.
    /// </summary>
    public static float Turn(CarriageDefinition carriage, Vector3 aim, ref float yaw, ref float pitch, float step)
    {
        yaw = Toward(yaw, TurretYaw(carriage, aim), step, round: AllRound(carriage));
        pitch = Toward(pitch, TurretPitch(carriage, aim, yaw), step, round: false);
        return Off(carriage, aim, yaw, pitch);
    }

    /// <summary>
    /// Where the carriage comes to rest aiming at <paramref name="aim"/>: the turn and the tilt <see cref="Turn"/> settles on, within its limits.
    /// </summary>
    public static (float Yaw, float Pitch) Want(CarriageDefinition carriage, Vector3 aim)
    {
        float yaw = TurretYaw(carriage, aim);
        return (yaw, TurretPitch(carriage, aim, yaw));
    }

    /// <summary>
    /// Whether the carriage can bear on <paramref name="aim"/>: settled on it within its limits (<see cref="Want"/>), it points no more than
    /// <paramref name="tolerance"/> degrees off it.
    /// </summary>
    public static bool Bears(CarriageDefinition carriage, Vector3 aim, float tolerance)
    {
        var (yaw, pitch) = Want(carriage, aim);
        return Off(carriage, aim, yaw, pitch) <= tolerance;
    }

    /// <summary>
    /// The point a lofted carriage aims for to shoot at <paramref name="aim"/> (both in the station's space; <see cref="WeaponFacts.Elevation"/>):
    /// on the aim's bearing from its pivot (the station's point without a carriage), <paramref name="elevation"/> radians up from the station's level, so far that where its joints
    /// stand does not change the angle. The turn, the tilt and whether it bears then go by that point as by any other.
    /// </summary>
    public static Vector3 Lofted(CarriageDefinition? carriage, Vector3 aim, float elevation)
    {
        var pivot = carriage?.Pivot ?? Vector3.Zero;
        var flat = (aim - pivot) with { Y = 0 };
        var way = flat.LengthSquared() > 1e-6f ? Vector3.Normalize(flat) : Vector3.UnitZ;
        return pivot + (way * MathF.Cos(elevation) + Vector3.UnitY * MathF.Sin(elevation)) * LoftedFar;
    }

    /// <summary>
    /// Brings the carriage back toward its rest (straight ahead, level) by at most <paramref name="step"/> radians each.
    /// </summary>
    public static void Rest(CarriageDefinition carriage, ref float yaw, ref float pitch, float step)
    {
        yaw = Toward(yaw, 0, step, round: AllRound(carriage));
        pitch = Toward(pitch, 0, step, round: false);
    }

    /// <summary>
    /// How far the carriage at <paramref name="yaw"/> and <paramref name="pitch"/> points off <paramref name="aim"/> (degrees).
    /// </summary>
    public static float Off(CarriageDefinition carriage, Vector3 aim, float yaw, float pitch)
    {
        var frame = Riding(carriage, yaw, pitch);
        var to = aim - frame.Translation;
        if (to.LengthSquared() < 1e-6f) return 0;

        float cos = Vector3.Dot(Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, frame)), Vector3.Normalize(to));
        return MathF.Acos(Math.Clamp(cos, -1, 1)) * (180 / MathF.PI);
    }

    static bool AllRound(CarriageDefinition carriage) => carriage.Left >= MathF.PI && carriage.Right >= MathF.PI;

    /// <summary>
    /// A turret's turn toward <paramref name="aim"/> from its pivot, within its limits.
    /// </summary>
    static float TurretYaw(CarriageDefinition carriage, Vector3 aim)
    {
        var fromPivot = aim - carriage.Pivot;
        return Math.Clamp(MathF.Atan2(fromPivot.X, fromPivot.Z), -carriage.Left, carriage.Right);
    }

    /// <summary>
    /// A turret's tilt toward <paramref name="aim"/> from its elbow, turned to <paramref name="yaw"/>, within its limits.
    /// </summary>
    static float TurretPitch(CarriageDefinition carriage, Vector3 aim, float yaw)
    {
        Matrix4x4.Invert(First(carriage, yaw, 0), out var back);
        var to = Vector3.Transform(aim, back) - carriage.Elbow;
        return Math.Clamp(MathF.Atan2(to.Y, MathF.Sqrt(to.X * to.X + to.Z * to.Z)), -carriage.Down, carriage.Up);
    }

    static float Toward(float angle, float want, float step, bool round)
    {
        float delta = want - angle;
        if (round) delta = MathF.IEEERemainder(delta, MathF.Tau);
        float next = angle + Math.Clamp(delta, -step, step);

        return round ? MathF.IEEERemainder(next, MathF.Tau) : next;
    }
}
