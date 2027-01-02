using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How fast a walking walker goes and turns in a step: its power against the cost of walking, and what its legs keep up with.
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// How much of the way a step's time lets the body down a slope it goes in that time (<see cref="Drive"/>): the rest is for the
    /// foot that stands behind and the one put down ahead.
    /// </summary>
    const float DownPace = 0.6f;
    const int DownPasses = 4;
    /// <summary>
    /// Backing: the grade from which it is held slower, the grade at which it is held slowest and the share of its top speed that is.
    /// </summary>
    const float BackSteepFrom = 0.2f, BackSteepTo = 0.4f, BackSteepShare = 0.35f;
    /// <summary>
    /// How fast its turn comes to the one asked (in turn rates per second).
    /// </summary>
    const float TurnPull = 3;

    /// <summary>
    /// Its own speed for this step. Its power pays first for the cost of walking (on the ground its feet stand on) and the grade it climbs;
    /// its resistance at speed (<see cref="TopSpeeds.Along"/>) takes its share, and what is left drives it, no harder than
    /// <see cref="WalkerDefinition.Acceleration"/> and no faster than its gait's <see cref="WalkerDefinition.Pace"/> (backwards than
    /// <see cref="TopSpeeds.Astern"/>). Power short of
    /// that slows it to the speed it holds. With no throttle it slows by the cost of walking alone (it stands on a slope), and by its brake.
    /// What its engine is asked for (<see cref="Vehicle.DriveWork"/>) is what its way took of that: held to its pace or before a wall it is
    /// less than its power, and none where the slope or its speed carries it.
    /// </summary>
    static void Drive(Vehicle v, WalkerDefinition walker, WalkState walk, DriveInput input, float power, Ground under, float dt)
    {
        var d = v.Definition;
        float cost = Cost(d, walk), speed = walk.Speed, top = Fastest(d, walker);
        float drag = TopSpeeds.Along(d) * speed * speed / v.Mass;
        float throttle = Math.Clamp(input.Throttle, -1, 1), way = MathF.Sign(throttle), along = speed * way, pull = 0, climb = 0;
        if (way != 0)
        {
            pull = power * VehicleDynamics.UnitsPerWatt / (MathF.Max(MathF.Abs(speed), TopSpeeds.PullSpeed(d)) * v.Mass);
            var forward = new Vector2(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw));
            climb = Climb(Vector2.Dot(under.Grade, forward) * way);
            float gain = along < 0 ? MathF.Min(walker.Acceleration, pull) + cost + drag : pull - cost - drag - climb;
            if (gain > 0) gain = along >= (way < 0 ? TopSpeeds.Astern(d) : top) ? 0 : MathF.Abs(throttle) * MathF.Min(walker.Acceleration, gain);
            speed += way * gain * dt;
        }

        float slowing = ((way == 0 ? cost + drag : 0) + Math.Clamp(input.Brake, 0, 1) * d.Braking) * dt;
        speed = MathF.Abs(speed) <= slowing ? 0 : speed - MathF.Sign(speed) * slowing;
        // By hand nothing holds it back (user): whether it goes too fast for its legs is the player's to judge.
        if (!input.ByHand) speed = Minded(v, walker, walk, under, speed, top, dt);
        // Before a wall it stops as hard as it brakes and does not set off toward it.
        if (under.Wall) speed = MathF.Sign(walk.Speed) * MathF.Max(0, MathF.Abs(walk.Speed) - d.Braking * dt);
        speed = Math.Clamp(speed, -top, top);
        if (along > 0)
        {
            float pulled = Math.Clamp((speed - walk.Speed) * way / dt + cost + drag + climb, 0, pull);
            v.DriveWork += pulled * v.Mass * along / VehicleDynamics.UnitsPerWatt * dt;
        }

        walk.Speed = speed;
    }

    /// <summary>
    /// What walking costs on the ground its feet stand on, as the deceleration of it (units per second squared).
    /// </summary>
    static float Cost(VehicleDefinition d, WalkState walk)
    {
        var response = d.Ground ?? Feet;
        float cost = 0;
        int standing = 0;
        foreach (var leg in walk.Legs)
            if (leg.Planted) (cost, standing) = (cost + response[leg.Ground].Rolling, standing + 1);

        return (standing > 0 ? cost / standing : response[GroundType.Dirt].Rolling) * VehiclePhysics.Gravity;
    }

    /// <summary>
    /// The one real limit of its speed, its gait's pace (and a muscle walker's own pace): its power against the cost of walking and its resistance
    /// decides under it, so the figure shown is only where that balance lies with its design load.
    /// </summary>
    static float Fastest(VehicleDefinition d, WalkerDefinition walker) => d.Power.Source == PowerSource.Engine ? walker.Pace : MathF.Min(walker.Pace, d.TopSpeed);

    /// <summary>
    /// How much of its weight a slope of <paramref name="grade"/> up its way holds against it (units per second squared; down it under 0).
    /// </summary>
    static float Climb(float grade) => VehiclePhysics.Gravity * grade / MathF.Sqrt(1 + grade * grade);

    /// <summary>
    /// The fastest its walk's steps follow the ground down at <paramref name="speed"/>, up to <paramref name="top"/>: while a foot steps the
    /// body goes on down past the one that stands, no lower over it than its knee bends, and the ground where the step ends must still be
    /// within the leg's length. Let run, it outran its steps and fell.
    /// </summary>
    static float Steady(Vehicle v, WalkerDefinition walker, WalkState walk, in Ground under, float speed, float top)
    {
        float down = MathF.Max(under.Down, -Vector2.Dot(under.Grade, new Vector2(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw))) * MathF.Sign(speed));
        float room = walker.Reach(walker.Legs[0]) - walker.Rise(walker.Legs[0], walker.Fold);
        // By the time its steps take at the speed held (a run's are quick): by its walk's slow steps a gentle dip a long way
        // ahead held a runner to a third of its speed on any rolling ground.
        float held = top;
        for (int pass = 0; pass < DownPasses && down > 1e-3f; pass++)
            held = MathF.Min(top, DownPace * room / (down * Rhythm.At(walker, held, share: Share(walker, walk)).Held));

        return held;
    }

    /// <summary>
    /// The <paramref name="speed"/> its walk holds to for the ground ahead, up to <paramref name="top"/>, unless the player drives it by hand
    /// (<see cref="DriveInput.ByHand"/>).
    /// </summary>
    static float Minded(Vehicle v, WalkerDefinition walker, WalkState walk, in Ground under, float speed, float top, float dt)
    {
        float held = Steady(v, walker, walk, under, speed, top);
        // Backing it is held slower on steep ground, where it holds its footing less well than going ahead.
        if (speed < 0)
        {
            float steep = MathF.Max(MathF.Abs(Vector2.Dot(under.Grade, new Vector2(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw)))), under.Down);
            held = MathF.Min(held, top * float.Lerp(1, BackSteepShare, Math.Clamp((steep - BackSteepFrom) / (BackSteepTo - BackSteepFrom), 0, 1)));
        }

        return MathF.Abs(speed) > held ? MathF.Sign(speed) * MathF.Max(held, MathF.Min(MathF.Abs(speed), MathF.Abs(walk.Speed) - v.Definition.Braking * dt)) : speed;
    }

    /// <summary>
    /// The turn for this step (radians per second about up): the one asked of <see cref="WalkerDefinition.TurnRate"/>, come to from its own
    /// (<see cref="WalkState.Turn"/>) as fast as <see cref="TurnPull"/> lets it.
    /// </summary>
    static float Turning(WalkerDefinition walker, WalkState walk, DriveInput input, float dt)
    {
        // No faster than its feet keep up with at their quickest steps, each inside its room round the body.
        float rate = MathF.Min(walker.TurnRate, walker.TurnIn(walker.QuickStance));
        float now = walk.Turn, wanted = Math.Clamp(input.Steer, -1, 1) * rate, most = TurnPull * walker.TurnRate * dt;
        // Its steps are timed for the turn asked from the first of them on; while a slower step is still under way (started
        // before the turn was asked) it turns no faster than that step keeps up with: turned at once, the feet that stood
        // through it were left in the places of those that stepped.
        walk.Asked = MathF.Max(MathF.Abs(wanted), MathF.Abs(now));
        // Of the step the time the others stand: running, its flights before and after are no part of that.
        float slowest = 0, flights = walker.Groups * walker.Running(MathF.Abs(walk.Speed)) * walker.Air;
        foreach (var leg in walk.Legs)
            if (leg.Swings) slowest = MathF.Max(slowest, leg.Lasts - flights);
        if (slowest > 0) wanted = Math.Clamp(wanted, -walker.TurnIn(slowest), walker.TurnIn(slowest));

        return walk.Turn = now + Math.Clamp(wanted - now, -most, most);
    }
}
