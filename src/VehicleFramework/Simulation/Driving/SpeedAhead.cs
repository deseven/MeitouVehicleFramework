using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The speed what lies ahead along the path lets a vehicle have now: each bend, slope, crest and stretch of rough or tilted ground asks for
/// a speed there, and the driver slows for it in time.
/// </summary>
internal static class SpeedAhead
{
    /// <summary>
    /// The ground's tilt across the way ahead, as shares of the tip (<see cref="Vehicle.Tip"/>), from which the driver slows and at which
    /// it crawls (<see cref="TiltCrawl"/>, units per second); measured over the body's width at least <see cref="TiltSpan"/> (units).
    /// </summary>
    const float TiltFrom = 0.35f, TiltFull = Stability.CloseShare, TiltCrawl = 20, TiltSpan = 10;

    /// <summary>
    /// The share of gravity a crest's curve may ask over the wheelbase before the wheels leave the ground (and steer and hold nothing),
    /// no more than the vehicle's tip (<see cref="Vehicle.Tip"/>): a sidecar rig at 13 m/s over a washboard of 0.3 m ridges flew from crest
    /// to crest, landed askew and went over, and at 10 m/s, its wheels light over a crest, rolled 30 degrees on the far side.
    /// </summary>
    const float CrestShare = 1;

    /// <summary>
    /// The same for a balanced vehicle (<see cref="VehicleDefinition.Balance"/>): off the ground it turns a little under its rider, lands
    /// across its way and is thrown over. At 0.7 a motorcycle on rough ground fell three times as often as at this.
    /// </summary>
    const float BalancedCrestShare = 0.5f;

    /// <summary>
    /// The fastest the vehicle may go now for what its path has ahead: each stretch's ground (the top speed over the
    /// root of its cost, on the combat AI's leg as its fight takes it, <see cref="VehicleRoute.Roughness"/>: steep or wet ground is taken
    /// slower, by a walker as its feet ask, <see cref="FootSpeed"/>, ground tilted across the way as its tip asks, <see cref="TiltSpeed"/>,
    /// and crests without leaving the ground, <see cref="CrestSpeed"/>) and each bend (the speed of its grip sideways on its radius,
    /// <see cref="Cornering.Grip"/>, <see cref="BendRadius"/>), reached by braking from here on half its brakes less what the slope pulls
    /// it on downhill (at least a fifth of its brakes: on a long descent the brakes it counted on were not there and it ran wide at the
    /// bend below). No cap without a path of known costs.
    /// </summary>
    internal static float Anticipated(Vehicle v, VehicleRoute route, GroundMap? map, out float byGround, out float byBend)
    {
        (byGround, byBend) = (float.MaxValue, float.MaxValue);
        var path = route.Path;
        if (route.Costs.Count != path.Count || route.Next >= path.Count) return float.MaxValue;

        var d = v.Definition;
        float braking = MathF.Max(d.Braking * Pedals.BrakeShare - Pedals.Downhill(v, 1), d.Braking * Pedals.MinBrakeShare), grip = Cornering.Grip(v) * VehiclePhysics.Gravity;
        bool tippy = map is not null && TipGuard.Tippy(v);
        if (tippy) braking = TipGuard.TipBraking(v, TipGuard.BodyPull(v), braking);
        float far = 0;
        var from = Flat(v.Position);
        for (int k = route.Next; k < path.Count && far <= v.Speed * v.Speed / (2 * braking) + d.Size.Z; k++)
        {
            var to = Flat(path[k]);
            // A slope ahead that leaves it less braking: what lies past it is braked for before it.
            if (tippy) byGround = MathF.Min(byGround, SlopeSpeed(v, map!, from, to, far, ref braking));
            if (d.Walker is null && route.Costs[k] > route.Roughness)
                byGround = MathF.Min(byGround, Reached(MathF.Max(MathF.Min(route.RoughFloor, d.TopSpeed), d.TopSpeed / MathF.Sqrt(route.Costs[k] / route.Roughness)), braking, far));
            // A convoy with wheels in it has their map, whose ways are gentle enough for any walker.
            if (d.Walker is not null && map?.Feet is { } feet) byGround = MathF.Min(byGround, FootSpeed(v, map, feet, from, to, far, braking));
            if (map is not null && MindsGround(v)) byGround = MathF.Min(byGround, MathF.Min(TiltSpeed(v, map, from, to, far, braking), CrestSpeed(v, map, from, to, far, braking)));
            far += Vector2.Distance(from, to);
            if (k + 1 < path.Count && BendRadius(from, to, Flat(path[k + 1]), d.Size.Z) is { } radius)
                byBend = MathF.Min(byBend, Reached(MathF.Sqrt(grip * radius), braking, far));

            from = to;
        }

        return MathF.Min(byGround, byBend);
    }

    /// <summary>
    /// The radius the vehicle turns on through point <paramref name="b"/> between <paramref name="a"/> and <paramref name="c"/>: the arc that
    /// meets both legs at half the shorter one (no more than two body lengths, a long leg's turn is driven close to the corner), so a curve of
    /// close points gives its own radius and a sharp corner a tight one; null for a bend under 0.05 rad.
    /// </summary>
    internal static float? BendRadius(Vector2 a, Vector2 b, Vector2 c, float length)
    {
        var first = b - a;
        var second = c - b;
        float bend = Bend(first, second);
        if (bend < Cornering.MinBend) return null;

        float leg = MathF.Min(MathF.Min(first.Length(), second.Length()), 2 * length) / 2;
        return leg / MathF.Tan(MathF.Min(bend, Cornering.MaxBend) / 2);
    }

    /// <summary>
    /// The fastest a vehicle that tips (<see cref="Vehicle.Tip"/>) drives straight on along <paramref name="ahead"/> from <paramref name="at"/>,
    /// as far as it takes to stop: the ground tilted across its way and the crests there (<see cref="TiltSpeed"/>, <see cref="CrestSpeed"/>).
    /// For the combat AI's driving, which has no path to look along.
    /// </summary>
    internal static float GroundAhead(Vehicle v, GroundMap map, Vector2 at, Vector2 ahead)
    {
        var d = v.Definition;
        float braking = MathF.Max(d.Braking * Pedals.BrakeShare - Pedals.Downhill(v, 1), d.Braking * Pedals.MinBrakeShare);
        var to = at + ahead * (v.Speed * v.Speed / (2 * braking) + d.Size.Z);
        return MathF.Min(TiltSpeed(v, map, at, to, 0, braking), CrestSpeed(v, map, at, to, 0, braking));
    }

    /// <summary>
    /// Whether its driver slows <paramref name="v"/> for the tilt and the crests ahead (<see cref="TiltSpeed"/>, <see cref="CrestSpeed"/>):
    /// one that goes over by its tip, or that its rider balances.
    /// </summary>
    internal static bool MindsGround(Vehicle v) => v.Tip < Stability.None || v.Definition.Balance is not null;

    /// <summary>
    /// The same for ground at <paramref name="at"/> driven along <paramref name="ahead"/> (a unit vector): over the body's width and
    /// length, <see cref="TiltSpan"/> each way at least.
    /// </summary>
    static Vector2 GroundPull(Vehicle v, GroundMap map, Vector2 at, Vector2 ahead)
    {
        var d = v.Definition;
        float half = MathF.Max(TiltSpan, d.HalfWidth), reach = MathF.Max(TiltSpan, d.Size.Z / 2);
        Vector2 side = new Vector2(ahead.Y, -ahead.X) * half, along = ahead * reach;
        return new((map.Height(at.X - side.X, at.Y - side.Y) - map.Height(at.X + side.X, at.Y + side.Y)) / (2 * half),
            (map.Height(at.X - along.X, at.Y - along.Y) - map.Height(at.X + along.X, at.Y + along.Y)) / (2 * reach));
    }

    /// <summary>
    /// The fastest a tippy vehicle drives from <paramref name="from"/> to <paramref name="to"/> for the ground's fall and lean together against
    /// its edges (every <see cref="TiltSpan"/>): its top speed under <see cref="TiltFrom"/> of what it takes, down to <see cref="TiltCrawl"/>
    /// at <see cref="TiltFull"/>, as for the tilt across alone (<see cref="TiltSpeed"/>); <paramref name="braking"/> brought down to what that
    /// ground leaves it (<see cref="TipGuard.TipBraking"/>) on the way, so what lies past a slope it can hardly brake on is slowed for before it.
    /// </summary>
    internal static float SlopeSpeed(Vehicle v, GroundMap map, Vector2 from, Vector2 to, float far, ref float braking)
    {
        var along = to - from;
        float length = along.Length(), slowest = float.MaxValue, scale = TipGuard.TipScale(v);
        if (length < 1) return slowest;

        var d = v.Definition;
        for (float s = 0; s <= length; s += TiltSpan)
        {
            var pull = GroundPull(v, map, from + along * (s / length), along / length);
            braking = TipGuard.TipBraking(v, pull, braking);
            float share = Math.Clamp((Stability.Use(d, pull, scale) - TiltFrom) / (TiltFull - TiltFrom), 0, 1);
            if (share > 0) slowest = MathF.Min(slowest, Reached(d.TopSpeed + (TiltCrawl - d.TopSpeed) * share, braking, far + s));
        }

        return slowest;
    }

    /// <summary>
    /// The speed now that brakes down to <paramref name="speed"/> over <paramref name="far"/> units.
    /// </summary>
    static float Reached(float speed, float braking, float far) => MathF.Sqrt(speed * speed + 2 * braking * far);

    /// <summary>
    /// The angle between two legs of a path (radians; 0 for one without length).
    /// </summary>
    internal static float Bend(Vector2 a, Vector2 b)
    {
        float lengths = a.Length() * b.Length();
        return lengths < 1e-3f ? 0 : MathF.Acos(Math.Clamp(Vector2.Dot(a, b) / lengths, -1, 1));
    }

    /// <summary>
    /// The fastest <paramref name="v"/> drives from <paramref name="from"/> to <paramref name="to"/> for the ground's tilt across that way
    /// (its terrain every <see cref="TiltSpan"/> along it, over the body's width): its top speed under <see cref="TiltFrom"/> of its tip,
    /// down to <see cref="TiltCrawl"/> at <see cref="TiltFull"/> of it and past; reached by braking on <paramref name="braking"/> from
    /// <paramref name="far"/> short of <paramref name="from"/>.
    /// </summary>
    static float TiltSpeed(Vehicle v, GroundMap map, Vector2 from, Vector2 to, float far, float braking)
    {
        var along = to - from;
        float length = along.Length();
        if (length < 1) return float.MaxValue;

        float half = MathF.Max(TiltSpan, v.Definition.HalfWidth), slowest = float.MaxValue;
        var side = new Vector2(along.Y, -along.X) / length * half;
        for (float d = 0; d <= length; d += TiltSpan)
        {
            var p = from + along * (d / length);
            float tilt = MathF.Abs(map.Height(p.X + side.X, p.Y + side.Y) - map.Height(p.X - side.X, p.Y - side.Y)) / (2 * half);
            float share = Math.Clamp((tilt / v.Tip - TiltFrom) / (TiltFull - TiltFrom), 0, 1);
            if (share > 0) slowest = MathF.Min(slowest, Reached(v.Definition.TopSpeed + (TiltCrawl - v.Definition.TopSpeed) * share, braking, far + d));
        }

        return slowest;
    }

    /// <summary>
    /// The fastest a walker goes from <paramref name="from"/> to <paramref name="to"/> for the ground under its feet: each cell on its way at the
    /// pace it takes such ground at (<see cref="WalkerFooting.Pace"/>); reached by braking as <see cref="TiltSpeed"/>. By the cost of the whole
    /// leg, its worst cell's, one steep spot held it to a walk for hundreds of metres.
    /// </summary>
    static float FootSpeed(Vehicle v, GroundMap map, WalkerFooting feet, Vector2 from, Vector2 to, float far, float braking)
    {
        var along = to - from;
        float length = along.Length(), slowest = float.MaxValue, stops = v.Speed * v.Speed / (2 * braking) + v.Definition.Size.Z - far;
        for (float d = 0; d <= MathF.Min(length, stops); d += GroundMap.Cell)
        {
            var p = from + along * (d / MathF.Max(length, 1));
            if (!map.TryAt(p.X, p.Y, out byte cost) || cost <= GroundMap.Unit) continue;

            float share = cost == GroundMap.Closed ? float.PositiveInfinity : feet.Share(map.Roughness(p.X, p.Y, cost / GroundMap.Unit));
            slowest = MathF.Min(slowest, Reached(feet.Pace(v.Definition.TopSpeed, share), braking, far + d));
        }

        return slowest;
    }

    /// <summary>
    /// The share of gravity a crest's curve may ask of <paramref name="v"/>: <see cref="CrestShare"/> or its tip, a balanced vehicle's
    /// <see cref="BalancedCrestShare"/>.
    /// </summary>
    static float CrestPull(Vehicle v) => MathF.Min(v.Definition.Balance is null ? CrestShare : BalancedCrestShare, v.Tip);

    /// <summary>
    /// The fastest <paramref name="v"/> drives over the crests between <paramref name="from"/> and <paramref name="to"/> (its terrain every
    /// wheelbase along that way): the speed whose pull over each crest's curve, measured over the wheelbase, is <see cref="CrestPull"/>;
    /// reached by braking as <see cref="TiltSpeed"/>.
    /// </summary>
    static float CrestSpeed(Vehicle v, GroundMap map, Vector2 from, Vector2 to, float far, float braking)
    {
        var along = to - from;
        float length = along.Length();
        if (length < 1) return float.MaxValue;

        float span = MathF.Max(Cornering.Wheelbase(v.Definition), TiltSpan), slowest = float.MaxValue, pull = CrestPull(v) * VehiclePhysics.Gravity;
        var step = along / length * span;
        for (float d = 0; d <= length; d += span / 2)
        {
            var p = from + along * (d / length);
            float bend = (2 * map.Height(p.X, p.Y) - map.Height(p.X - step.X, p.Y - step.Y) - map.Height(p.X + step.X, p.Y + step.Y)) / (span * span);
            if (bend > 0) slowest = MathF.Min(slowest, Reached(MathF.Sqrt(pull / bend), braking, far + d));
        }

        return slowest;
    }
}
