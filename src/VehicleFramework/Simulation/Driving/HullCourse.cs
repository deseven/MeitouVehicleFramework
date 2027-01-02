using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a hull on its way takes its turns and the way's end: the side it comes round on, the speed it turns at, and how it stops.
/// </summary>
internal static class HullCourse
{
    /// <summary>
    /// A hull's turns: the angle off its bow from which it slows for the turn and the one from which it is down to its turning share of
    /// its top speed (radians: about 30 and 85 degrees).
    /// </summary>
    internal const float TurnFrom = 0.5f, TurnFull = 1.5f, TurnShare = 0.4f;

    /// <summary>
    /// The side a hull comes round on toward an aim <paramref name="angle"/> behind it: the aim's own, unless its circle on the other side (its
    /// steady turn at the speed it turns at, swept out to its bow) has fewer points too shallow for it (<paramref name="bed"/>). A big hull's
    /// circle is hundreds of metres across: turned toward the aim's side, a barge sent astern off a coast came round onto the shore.
    /// </summary>
    internal static float TurnSide(Vehicle v, float angle, Func<float, float, float>? bed)
    {
        float side = angle < 0 ? -1 : 1;
        if (bed is null) return side;
        var d = v.Definition;
        float speed = MathF.Max(MathF.Abs(v.Speed), (v.Attainable > 0 ? v.Attainable : d.TopSpeed) * TurnShare);
        float radius = speed / MathF.Max(HullDynamics.SteadyTurn(d, v.Mass, speed), 0.01f), sweep = radius + d.Size.Z / 2;
        float floor = Meitou.Data.World.WorldWater.Height - HullPassage.Draught(v);
        var at = Flat(v.Position);
        var forward = Nose(v);
        var across = new Vector2(forward.Y, -forward.X);
        int Shoal(float s)
        {
            var centre = at + across * s * radius;
            int shoal = 0;
            for (int i = 0; i < SideSamples; i++)
            {
                float a = MathF.Tau * i / SideSamples;
                var p = centre + new Vector2(MathF.Cos(a), MathF.Sin(a)) * sweep;
                if (bed(p.X, p.Y) > floor) shoal++;
            }

            return shoal;
        }

        return Shoal(-side) < Shoal(side) ? -side : side;
    }

    /// <summary>
    /// How many points round a hull's turning circle <see cref="TurnSide"/> looks at.
    /// </summary>
    const int SideSamples = 24;

    /// <summary>
    /// The fastest a hull takes a turn toward an aim <paramref name="angle"/> off its bow: its top speed up to
    /// <see cref="TurnFrom"/>, down to its turning speed (<see cref="TurningAt"/>) from <see cref="TurnFull"/> on.
    /// </summary>
    internal static float TurnSpeed(Vehicle v, float angle)
    {
        float sharp = Math.Clamp((MathF.Abs(angle) - TurnFrom) / (TurnFull - TurnFrom), 0, 1);
        if (sharp <= 0) return v.Definition.TopSpeed;
        return v.Definition.TopSpeed - (v.Definition.TopSpeed - TurningAt(v)) * sharp;
    }

    /// <summary>
    /// The speed a hull turns round at: the fastest of its top speed's shares (<see cref="TurnShares"/>) at which its circle
    /// (<see cref="HullDynamics.SteadyTurn"/>) is still within <see cref="TurnWider"/> of the one at <see cref="TurnShare"/> of it. A fast
    /// boat's turn is held to its described rate, so slower it turns shorter; a displacement hull's rudder turns it on the same circle at any
    /// speed, and slowed to the share for it, a barge took two and a half times as long to come round.
    /// </summary>
    static float TurningAt(Vehicle v)
    {
        var d = v.Definition;
        float slow = d.TopSpeed * TurnShare, least = slow / MathF.Max(HullDynamics.SteadyTurn(d, v.Mass, slow), 1e-4f);
        foreach (float share in TurnShares)
        {
            float speed = d.TopSpeed * share;
            if (speed / MathF.Max(HullDynamics.SteadyTurn(d, v.Mass, speed), 1e-4f) <= least * TurnWider) return speed;
        }

        return slow;
    }

    /// <summary>
    /// The shares of its top speed a hull may turn round at, fastest first, and how much wider than its tightest its circle may be then.
    /// </summary>
    static readonly float[] TurnShares = [1, 0.8f, 0.6f];
    const float TurnWider = 1.1f;

    /// <summary>
    /// How far a hull has to go, with <paramref name="left"/> units along its path, until its route ends: there its bow touches the
    /// path's end (<see cref="VehicleDriver.Drive"/>) and it holds, the screw astern. Stopped with its middle at the end instead, a hull
    /// that keeps its way came to the end at speed and drifted on past it.
    /// </summary>
    internal static float Ending(Vehicle v, VehicleRoute route, float left) =>
        route.Forced != 0 || route.Chase is not null ? left : MathF.Max(0, left - route.Beyond - v.Definition.Size.Z / 2 - VehicleDriver.Touch);

    /// <summary>
    /// The share of its screws astern a hull going ahead stops with in <paramref name="left"/> units, after they have come round
    /// (<see cref="HullDynamics.StopLag"/>).
    /// </summary>
    internal static float StopBrake(Vehicle v, float left)
    {
        var d = v.Definition;
        return Math.Clamp((v.Speed * v.Speed - Pedals.StopLead * Pedals.StopLead)
            / (2 * MathF.Max(left - v.Speed * HullDynamics.StopLag(d), 1)) / HullDynamics.Stopping(d, v.Mass, v.Watts, 1), 0, 1);
    }
}
