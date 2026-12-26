using System.Numerics;
using Meitou.Simulation.Session;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A walker's legs as drawn: each from its hip on the body to its foot where the simulation has it, the knee found between the two
/// (two bones of fixed length, bent forward or backward as the leg's knee is), the thigh and the shin turned along their bones and the foot along its sole.
/// </summary>
internal static class LegDrawing
{
    /// <summary>
    /// How much shorter than the leg's full length the hip and the ankle are kept apart, so the knee always has a side to bend to (units).
    /// </summary>
    const float Straight = 0.05f;

    /// <summary>
    /// A leg's three pieces in the world: the thigh (at the hip), the shin (at the knee) and the foot (at the ankle), each with its turn.
    /// </summary>
    public readonly record struct Pose(Vector3 Hip, Quaternion Thigh, Vector3 Knee, Quaternion Shin, Vector3 Ankle, Quaternion Foot);

    /// <summary>
    /// The pose of <paramref name="leg"/> on a body at <paramref name="position"/> turned by <paramref name="rotation"/>, its foot as
    /// <paramref name="view"/> has it.
    /// </summary>
    public static Pose Of(LegDefinition leg, LegView view, Vector3 position, Quaternion rotation)
    {
        var hip = position + Vector3.Transform(leg.Hip, rotation);
        var up = view.Normal.LengthSquared() > 0 ? Vector3.Normalize(view.Normal) : Vector3.UnitY;
        var ahead = Toes(view);
        var toes = Vector3.Normalize(ahead - up * Vector3.Dot(ahead, up));
        var foot = Basis(up, toes);
        var ankle = view.Foot + up * leg.Ankle - toes * leg.SoleAhead;

        var reach = ankle - hip;
        float far = reach.Length(), most = leg.Thigh + leg.Shin - Straight, least = MathF.Abs(leg.Thigh - leg.Shin) + Straight;
        var down = far > 1e-4f ? reach / far : -Vector3.Transform(Vector3.UnitY, rotation);
        far = Math.Clamp(far, least, most);
        ankle = hip + down * far;

        // The knee bends toward the body's front (or its back), in the plane of the leg; the bones keep their fronts to the body's.
        // The knee of a loose leg and of a running one goes the way the simulation has it (LegView.Bend).
        float side = leg.Knee == KneeBend.Backward ? -1 : 1;
        var front = (view.Bend.LengthSquared() > 1e-6f ? view.Bend : WalkerDynamics.KneeWay(leg, rotation)) * side;
        var bend = front - down * Vector3.Dot(front, down);
        bend = bend.LengthSquared() > 1e-6f ? Vector3.Normalize(bend) : Vector3.Normalize(Vector3.Cross(down, Vector3.Transform(Vector3.UnitX, rotation)));
        float cos = Math.Clamp((leg.Thigh * leg.Thigh + far * far - leg.Shin * leg.Shin) / (2 * leg.Thigh * far), -1, 1);
        var knee = hip + down * (leg.Thigh * cos) + bend * (leg.Thigh * MathF.Sqrt(1 - cos * cos) * side);

        return new Pose(hip, Bone(hip, knee, bend), knee, Bone(knee, ankle, bend), ankle, foot);
    }

    /// <summary>
    /// The turn of a bone hanging from <paramref name="from"/> to <paramref name="to"/> along its local -y, its front toward
    /// <paramref name="front"/>.
    /// </summary>
    static Quaternion Bone(Vector3 from, Vector3 to, Vector3 front)
    {
        var y = Vector3.Normalize(from - to);
        var z = front - y * Vector3.Dot(front, y);
        return Basis(y, z.LengthSquared() > 1e-6f ? Vector3.Normalize(z) : Vector3.Normalize(Vector3.Cross(Vector3.UnitX, y)));
    }

    /// <summary>
    /// The turn that takes the local y to <paramref name="y"/> and z to <paramref name="z"/> (both unit, at right angles).
    /// </summary>
    static Quaternion Basis(Vector3 y, Vector3 z)
    {
        var x = Vector3.Cross(y, z);
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    /// <summary>
    /// The way a foot's toes point: as they lie on a walker that is down, else along its heading.
    /// </summary>
    static Vector3 Toes(LegView view) => view.Toes != Vector3.Zero ? view.Toes : new Vector3(MathF.Sin(view.Yaw), 0, MathF.Cos(view.Yaw));

    /// <summary>
    /// A foot between two snapshots.
    /// </summary>
    public static LegView Mix(LegView a, LegView b, float alpha)
    {
        Vector3 normal = Vector3.Lerp(a.Normal, b.Normal, alpha), toes = a.Toes == b.Toes ? a.Toes : Vector3.Lerp(Toes(a), Toes(b), alpha);
        return new LegView(Vector3.Lerp(a.Foot, b.Foot, alpha), Interp.LerpAngle(a.Yaw, b.Yaw, alpha),
            normal.LengthSquared() > 1e-6f ? Vector3.Normalize(normal) : b.Normal, b.Planted, Vector3.Lerp(a.Bend, b.Bend, alpha), b.Ground)
            { Toes = toes.LengthSquared() > 1e-3f ? toes : b.Toes };
    }

    /// <summary>
    /// A foot planted flat under its hip (a snapshot without its legs yet).
    /// </summary>
    public static LegView Standing(WalkerDefinition walker, LegDefinition leg, Vector3 position, Quaternion rotation)
    {
        var local = WalkerDynamics.Stood(walker, leg);
        var forward = Vector3.Transform(Vector3.UnitZ, rotation);
        return new LegView(position + Vector3.Transform(local, rotation), MathF.Atan2(forward.X, forward.Z) + leg.Toes, Vector3.Transform(Vector3.UnitY, rotation), true);
    }
}
