using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a hull's helmsman takes a point (<see cref="HelmZones"/>): navigated to (turned to and gone to bow first), slid to sideways on its
/// thrusters with its heading kept, backed to, or a point on the hull itself (it stops).
/// </summary>
internal enum Helm : byte
{
    Navigate,
    Strafe,
    Astern,
    Aboard,
}

/// <summary>
/// The zones round a hull that decide how its helmsman takes a point (decided with the user), for a move order and for direct control alike,
/// in the hull's own measures (its body box: beam and length), so they are the same shape for a kayak and a 90 m barge. Beside each side a strafe
/// zone reaches <see cref="StrafeBeams"/> beams out (no less than <see cref="LeastStrafe"/>), bounded fore and aft by lines at 45 degrees running
/// outward from the bow and stern corners (a trapezoid longer than the hull); behind the stern the astern zone is the wedge between the two aft
/// lines, <see cref="AsternLengths"/> lengths deep (no less than <see cref="LeastAstern"/>) and no wider than the hull and both side zones; over
/// the hull's own footprint the point is aboard; everything else (ahead, beyond the zones on every side, far astern) is navigated to. Without
/// thrusters (<see cref="HullDynamics.Strafes"/>) a strafe zone is navigated to too (it comes round to the point, or is done within its arrival
/// slack beside it); the astern zone is every hull's. A zone once taken is kept while the point stays within <see cref="HoldBeams"/> of it
/// (astern at least <see cref="LeastHold"/>), so a point on a border does not flip the helm from tick to tick.
/// </summary>
internal static class HelmZones
{
    /// <summary>
    /// How far out from the hull's side a strafe zone reaches (beams), and how deep the astern zone is (lengths): decided by the user.
    /// </summary>
    internal const float StrafeBeams = 1.5f, AsternLengths = 1.5f;
    /// <summary>
    /// The least of either (units, 5 and 10 m): decided by the user.
    /// </summary>
    internal const float LeastStrafe = 50, LeastAstern = 100;
    /// <summary>
    /// How far past its border a zone already taken still holds the point (beams), and the least of it at the astern zone's end (units, 2 m): a
    /// short vehicle asked to back at full power has the point just there (<see cref="VehicleDriver"/>), and turned round instead (user).
    /// </summary>
    internal const float HoldBeams = 0.25f, LeastHold = 20;

    /// <summary>
    /// The zone of <paramref name="local"/> (the point in the hull's own frame: x across, y along with + the bow) for a hull whose body is
    /// <paramref name="size"/> (x the beam, z the length), with thrusters or not, the zone it took before being <paramref name="was"/>.
    /// </summary>
    public static Helm Of(Vector2 local, Vector3 size, bool strafes, Helm was = Helm.Navigate)
    {
        if (was is Helm.Strafe && strafes && Within(local, size, Helm.Strafe, held: true)) return Helm.Strafe;
        if (was is Helm.Astern && Within(local, size, Helm.Astern, held: true)) return Helm.Astern;
        if (Within(local, size, Helm.Aboard)) return Helm.Aboard;
        if (Within(local, size, Helm.Astern)) return Helm.Astern;
        return strafes && Within(local, size, Helm.Strafe) ? Helm.Strafe : Helm.Navigate;
    }

    /// <summary>
    /// The zone of <paramref name="point"/> (world) for a hull at <paramref name="position"/> turned by <paramref name="rotation"/>.
    /// </summary>
    public static Helm Of(Vector3 point, Vector3 position, Quaternion rotation, Vector3 size, bool strafes, Helm was = Helm.Navigate)
    {
        var local = Vector3.Transform(point - position, Quaternion.Conjugate(rotation));
        return Of(new Vector2(local.X, local.Z), size, strafes, was);
    }

    /// <summary>
    /// Whether <paramref name="local"/> lies in <paramref name="zone"/>, for one already taken (<paramref name="held"/>) grown past its borders.
    /// </summary>
    static bool Within(Vector2 local, Vector3 size, Helm zone, bool held = false)
    {
        float half = size.X / 2, length = size.Z / 2, grow = held ? HoldBeams * size.X : 0, reach = Reach(size) + grow;
        // How far out past the hull's side, and how far astern of its stern.
        float beside = MathF.Abs(local.X) - half, astern = -length - local.Y;
        // A 45-degree border moved out by grow moves by grow √2 along either axis.
        float slant = grow * MathF.Sqrt(2);
        return zone switch
        {
            Helm.Aboard => beside <= 0 && MathF.Abs(local.Y) <= length,
            Helm.Strafe => beside > -grow && beside <= reach && MathF.Abs(local.Y) <= length + MathF.Max(beside, 0) + slant,
            Helm.Astern => astern > MathF.Max(beside, 0) - slant && astern <= Depth(size, held) && beside <= reach,
            _ => false,
        };
    }

    /// <summary>
    /// How far a strafe zone of a hull of <paramref name="size"/> reaches out from its side (units).
    /// </summary>
    internal static float Reach(Vector3 size) => MathF.Max(StrafeBeams * size.X, LeastStrafe);

    /// <summary>
    /// How far behind a body of <paramref name="size"/> a point is backed to (units), further for one <paramref name="held"/> (backed to already):
    /// how deep a hull's astern zone is, and what direct control goes by for every other vehicle.
    /// </summary>
    internal static float Depth(Vector3 size, bool held = false) =>
        MathF.Max(AsternLengths * size.Z, LeastAstern) + (held ? MathF.Max(HoldBeams * size.X, LeastHold) : 0);
}
