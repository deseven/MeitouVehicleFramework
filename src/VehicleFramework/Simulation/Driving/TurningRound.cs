using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Turning round toward a way that lies behind: in one loop where there is the room, else in several points (a backing leg, a swing, between them).
/// One that tows only ever does in a loop.
/// </summary>
internal static class TurningRound
{
    /// <summary>
    /// The ground cost past which a cell gives a loop no room (<see cref="GroundMap.Unit"/> a flat cell).
    /// </summary>
    const float LoopRough = 4 * GroundMap.Unit;

    /// <summary>
    /// The backing leg of a turn in several points: how far it goes, a share of the body's length and at least the least (units), the
    /// seconds it may take, those plus the way at half its speed, and its speed (units per second). A fixed 2 s backed a 30 m truck a metre or two.
    /// </summary>
    const float SwingShare = 0.5f, LeastSwing = 30, SwingSeconds = 2, SwingSpeed = 20;

    /// <summary>
    /// How many points of a loop at full lock are looked at for room.
    /// </summary>
    const int LoopSamples = 12;

    /// <summary>
    /// Whether the driver turns round in several points: a way that goes on behind it (the aim more than
    /// <see cref="VehicleDriver.BackAngle"/> off the nose, the goal farther than it backs up to) where the loop at full lock round to it
    /// has no room (<see cref="LoopRoom"/>) starts a backing leg (<see cref="SwingShare"/>) (a car in a hollow drove that loop in circles),
    /// and so does a path's next point more than a right angle off inside that loop (a long truck circled round it for good); the leg ends
    /// early once the aim is within a right angle of the nose and that point outside the loop, and the driver goes on ahead.
    /// </summary>
    internal static bool Swings(Vehicle v, VehicleRoute route, float angle, float left, GroundMap? map)
    {
        if (route.Swing > 0) return true;
        if (route.Forced != 0 || route.Backing || map is null || v.Definition.Hull is { Beaches: true } || v.Definition.Turning is not null || v.Towing is not null) return false;
        if (MathF.Abs(angle) <= MathF.PI / 2 || left < VehicleDriver.BackLengths * v.Definition.Size.Z) return false;
        bool within = WithinLoop(v, Flat(route.Path[route.Next]), MathF.Sign(angle));
        if (!within && (MathF.Abs(angle) <= VehicleDriver.BackAngle || LoopRoom(v, map, MathF.Sign(angle)))) return false;

        route.SwingLeft = MathF.Max(LeastSwing, SwingShare * v.Definition.Size.Z);
        route.Swing = SwingSeconds + route.SwingLeft / (SwingSpeed / 2);
        return true;
    }

    /// <summary>
    /// Whether <paramref name="v"/>, which tows, drives straight on before it turns toward its aim, <paramref name="angle"/> off its nose: its path's next
    /// point lies behind it inside the loop at full lock, which would go round that for good; from farther on the loop leads to it.
    /// </summary>
    internal static bool RunsOn(Vehicle v, VehicleRoute route, float angle, GroundMap? map)
    {
        if (MathF.Abs(angle) <= MathF.PI / 2 || !WithinLoop(v, Flat(route.Path[route.Next]), MathF.Sign(angle))) return false;

        var at = Flat(v.Position);
        return map is null || PathPursuit.Clear(map, at, at + Nose(v) * (v.Definition.Size.Z / 2 + TrainShape.Circle(v)), TrainShape.HalfWidth(v));
    }

    /// <summary>
    /// The backing leg of a turn in several points: full lock away from the aim while backing (the nose swings toward it), no faster than
    /// <see cref="SwingSpeed"/>, braking first while it still rolls ahead; over once the aim is within a right angle of the nose and the path's
    /// next point outside the loop toward it (<see cref="WithinLoop"/>), or its way or its time is up.
    /// </summary>
    internal static DriveInput Swing(Vehicle v, VehicleRoute route, float angle, float dt)
    {
        route.Swing -= dt;
        if (v.Speed < 0) route.SwingLeft += v.Speed * dt;
        if (MathF.Abs(angle) < MathF.PI / 2 && !WithinLoop(v, Flat(route.Path[route.Next]), MathF.Sign(angle)) || route.SwingLeft <= 0) route.Swing = 0;

        float steer = -MathF.Sign(angle);
        // Its backing leg keeps to its caps (GroundAvoidance stops it short of a body behind).
        float most = MathF.Min(SwingSpeed, VehicleDriver.Cap(v));
        if (v.Speed > StuckWatch.StuckSpeed || -v.Speed > most + StuckWatch.StuckSpeed) return new DriveInput(0, 1, steer);

        float throttle = -Math.Clamp((most + v.Speed) * Pedals.SpeedGain * 2, 0, 1);
        return new DriveInput(throttle, 0, steer);
    }

    /// <summary>
    /// Whether <paramref name="point"/> lies inside the loop at full lock toward <paramref name="side"/>.
    /// </summary>
    static bool WithinLoop(Vehicle v, Vector2 point, float side)
    {
        float radius = TrainShape.Circle(v);
        var forward = Nose(v);
        return Vector2.Distance(point, Flat(v.Position) + new Vector2(forward.Y, -forward.X) * (side * radius)) < radius;
    }

    /// <summary>
    /// Whether the ground holds the loop at full lock toward <paramref name="side"/> (1: the vehicle's right): the circle its middle drives and
    /// those of its sides (the turning radius and half the body's width each way), sampled every twelfth of a turn, cross no closed or rough
    /// cell; ground not worked out yet counts as room.
    /// </summary>
    static bool LoopRoom(Vehicle v, GroundMap map, float side)
    {
        var d = v.Definition;
        float radius = VehicleDriver.TurningCircle(d);
        var forward = Nose(v);
        var right = new Vector2(forward.Y, -forward.X);
        var centre = Flat(v.Position) + right * (side * radius);
        for (int k = 0; k < LoopSamples; k++)
        {
            float a = MathF.Tau * k / LoopSamples;
            var spoke = new Vector2(MathF.Cos(a), MathF.Sin(a));
            foreach (float r in (ReadOnlySpan<float>)[radius - d.HalfWidth, radius, radius + d.HalfWidth])
            {
                var p = centre + spoke * r;
                if (map.TryAt(p.X, p.Y, out byte cost) && cost > LoopRough) return false;
            }
        }

        return true;
    }
}
