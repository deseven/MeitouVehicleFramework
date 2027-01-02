using System.Numerics;
using Meitou.Data.World;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a pilot knows of what lies ahead, and what height and speed that asks for: the near look each tick (<see cref="Level"/>: the ground, the trees, what
/// the survey has, what its looks down and straight ahead meet, and what of that it keeps in mind), the long look along its leg (<see cref="Ahead"/>), and the
/// speed it stops from within the scene that is built (<see cref="Sight"/>). Bending round what it can't get over in time is <see cref="FlightBends"/>.
/// </summary>
internal static class FlightSight
{
    /// <summary>
    /// How far ahead it looks at the ground (seconds of its speed, past two rotor radii) and how far apart (units).
    /// </summary>
    internal const float LookSeconds = 3, LookStep = 50;
    /// <summary>
    /// The looks down along its way: how many lines across its rotor's sweep (they move across it from tick to tick), how far over
    /// the ground something must stand to be kept in mind (units), how far to each side of its sweep and how far behind it one kept
    /// in mind still counts (units), for how many ticks, and how many at most.
    /// </summary>
    const int LookLines = 6, SeenTicks = 600, SeenMost = 96;
    internal const float SeenOver = 40, SeenSide = 20, SeenBehind = 100;
    /// <summary>
    /// The most steps along its way a tick's looks down take (a long look at speed takes wider steps).
    /// </summary>
    const float LookMost = 28;
    /// <summary>
    /// How near each other two tops met are the same thing's (units).
    /// </summary>
    const float SeenSame = 12;
    /// <summary>
    /// The ceiling: how far under its own height a thing's top may be and still raise it (units), and how
    /// far over such a thing's top it then flies (units).
    /// </summary>
    internal const float TallNear = 150, TallOver = 300;
    /// <summary>
    /// Over trees (the foliage's posts, <see cref="FoliagePosts"/>; a trunk is too thin for a look down to find in time): how far
    /// over their tops' mean height it flies (units; over the tallest by its clearance at least), how far apart along its way it
    /// asks about them, and how far ahead on its leg (units) it asks, to be up there before it reaches them.
    /// </summary>
    const float TreesOver = 300, TreesStep = 256, TreesLook = 9000;
    /// <summary>
    /// How far ahead on its leg it asks the survey what stands there (units): two zones.
    /// </summary>
    const float SurveyLook = 9000;
    /// <summary>
    /// Going round: how far past its sweep's edge a thing it cannot climb over in time still turns it aside (units), the share of
    /// its speed and the speed more (units per second) it goes aside with at most.
    /// </summary>
    const float AroundSide = 70, AroundShare = 0.6f, AroundSpeed = 40;
    /// <summary>
    /// The slowest the ground ahead holds it to (units per second).
    /// </summary>
    internal const float LeastSpeed = 20;
    /// <summary>
    /// How far over its lowest point its skid-height look straight ahead is taken (units).
    /// </summary>
    const float SkidHeight = 2;
    /// <summary>
    /// Sight: it flies no faster than it stops within the scene built ahead of it. How far apart along its way the scene is asked about
    /// (units), the slowest that holds it to (units per second), and how fast it lets up (units per second squared).
    /// </summary>
    const float SightStep = 150, SightLeast = 60, SightEase = 30;
    /// <summary>
    /// The room it keeps before the end of the scene built ahead of it (units).
    /// </summary>
    internal const float SightRoom = 150;
    /// <summary>
    /// The least the tallest thing met lately stands over the ground (units) for flying well over it to lift the sight rule. At
    /// 300 (only over real forest) a leg into the jungle took 184 s against about 160: the scene is not built fast enough for it.
    /// </summary>
    const float SightTall = SeenOver;
    /// <summary>
    /// The long look: how far along its leg (units), how far apart the points and how far to each side
    /// (units), every how many ticks, the share of its climb it counts on, and the least speed it counts with as a share of its top
    /// speed.
    /// </summary>
    internal const float FarLook = 40000, FarStep = 150, FarSide = 120, FarClimb = 0.6f, FarSpeed = 0.7f;
    const int FarEvery = 10;

    /// <summary>
    /// The height its origin needs over the ground it is over and has ahead along <paramref name="way"/> (<see cref="LookSeconds"/> of
    /// its speed, under the middle and both edges of its rotor's sweep): its cruise height over the ground or the water, its clearance
    /// over what stands there; and the fastest it may go to be clear of each point (its clearance over the ground, half of it over what
    /// stands there) by the time its rotor is over it, climbing at <paramref name="climb"/>. <paramref name="tacticHeight"/> stands for its cruise
    /// height when given (the combat AI's, <see cref="FlightTactic"/>), <paramref name="means"/> for the speed it means to go at (null: all it
    /// may).
    /// </summary>
    public static (float Floor, float Limit, Vector2 Around) Level(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, Vector2 way,
        float climb, float? tacticHeight = null, float? means = null)
    {
        var flight = v.Definition.Flight!;
        var f = v.Flight!;
        float cruise = tacticHeight ?? v.CruiseHeight, clearance = flight.Clearance;
        float bottom = FlightSpots.Bottom(v.Definition), radius = flight.Sweep;
        // As far as it flies in a few seconds, and as far as it takes it to stop.
        // For the speed it means to fly, not the one it has: looking only as far as its speed took it, a thing ahead held it
        // back, fell out of its look as it slowed, let it speed up, came into its look again, and so on (its nose up and down,
        // up and down) until it had climbed enough.
        float speed = MathF.Max(v.GroundSpeed, means ?? MathF.Min(v.Makes, MathF.Min(v.SpeedCap, f.WedgeCap)));
        float far = MathF.Max(2 * radius + speed * LookSeconds, SightFor(v, speed) + radius);
        float lookStep = MathF.Max(LookStep, far / LookMost);
        var at = Flat(v.Position);
        var across = new Vector2(way.Y, -way.X);
        float floor = float.MinValue, limit = float.MaxValue;
        f.TallFloor = float.MinValue;

        // Over a thing's top by its clearance; one that stands as high as it flies asks for more, kept apart (TallFloor): it is
        // gone round, or gone up for well over its top, as the pilot decides.
        float OverTop(float top, float ground)
        {
            f.Tall = MathF.Max(f.Tall, top - ground);
            if (top < v.Position.Y + bottom - TallNear) return top + clearance;

            f.TallFloor = MathF.Max(f.TallFloor, top + TallOver - bottom);
            return float.MinValue;
        }

        // Whether it gets over a point s ahead in time at the speed it has (false: it must slow down, or go round).
        bool Count(float s, float need, float least)
        {
            floor = MathF.Max(floor, need - bottom);
            float lacking = least - bottom - v.Position.Y;
            if (s <= radius || lacking <= 0) return true;

            float fastest = MathF.Max(LeastSpeed, (s - radius) * climb / lacking);
            limit = MathF.Min(limit, fastest);
            return fastest >= v.GroundSpeed;
        }

        // Over the trees along its way (the long look has brought it up there already on a leg).
        for (float s = 0; s <= far + TreesStep; s += TreesStep)
        {
            var p = at + way * s;
            if (FoliagePosts.Scout(v.Definition, p.X, p.Y, world.Tick) && FoliagePosts.Over(v.Definition, p.X, p.Y) is { } trees)
            {
                f.Tall = MathF.Max(f.Tall, trees.Tallest - MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height));
                Count(s - TreesStep, OverTrees(trees, clearance), trees.Tallest + clearance / 2);
            }
        }

        // What the survey has standing on its way, as wide as the ones it leads fly: known long before the scene is built there.
        if (system.SurveyFor(v) is { } survey)
        {
            float wide = radius + f.FlockHalf;
            for (float s = 0; s <= far + FlightSurvey.Cell; s += FlightSurvey.Cell)
            {
                for (int k = -1; k <= 1; k++)
                {
                    var p = at + way * s + across * (wide * k);
                    if (survey.Top(p.X, p.Y, world.Tick) is not { } top) continue;

                    float ground = MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height);
                    if (top > ground + SeenOver) Count(s - FlightSurvey.Cell, OverTop(top, ground), top + clearance / 2);
                }
            }
        }

        // The lines move across the sweep from tick to tick: something thin is met sooner or later, and then kept in mind.
        float shift = (world.Tick * 0.618f + v.Id.Value * 0.37f) % 1;
        for (float s = -radius; s <= far; s += lookStep)
        {
            for (int k = 0; k < LookLines; k++)
            {
                var p = at + way * s + across * (radius * (2 * (k + shift) / LookLines - 1));
                float ground = MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height);
                float need = ground + cruise, least = ground + MathF.Min(cruise, clearance);

                // Another one in the air is no ground to climb over: they keep apart (FlightWedges).
                if (physics.Top(p.X, p.Y, v.Position.Y, v.Id.Value) is { } top
                    && !(top.Vehicle != 0 && system.Find(new VehicleId(top.Vehicle)) is { Flight.Flown: true }))
                {
                    bool tall = top.Vehicle == 0 && top.Y > ground + SeenOver;
                    (need, least) = (MathF.Max(need, tall ? OverTop(top.Y, ground) : top.Y + clearance), MathF.Max(least, top.Y + clearance / 2));
                    if (tall) See(f, new Vector3(p.X, top.Y, p.Y), world.Tick);
                }

                Count(s, need, least);
            }
        }

        // Straight ahead at its rotor's and its skids' heights: what stands tall and thin (a spire, a mast, a trunk) is met by a
        // look along its way long before one straight down happens on it.
        for (int k = 0; k < LookLines; k++)
        {
            float beside = radius * (2 * (k + shift) / LookLines - 1), height = (k & 1) == 0 ? flight.Hub.Y : bottom + SkidHeight;
            var from = v.Position + new Vector3(across.X, 0, across.Y) * beside + Vector3.UnitY * height;
            if (physics.Raycast(from, new Vector3(way.X, 0, way.Y), far, v.Id.Value) is not { } met) continue;
            if (system.Find(met.Vehicle) is { Flight.Flown: true }) continue;

            var p = Flat(from) + way * (met.Distance + 2);
            float ground = MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height);
            float top = MathF.Max(from.Y, physics.Top(p.X, p.Y, v.Position.Y, v.Id.Value)?.Y ?? from.Y);
            if (top - ground <= SeenOver) continue;   // the ground itself rising: the looks down have it

            if (met.Vehicle.IsNone) f.Tall = MathF.Max(f.Tall, top - ground);
            See(f, new Vector3(p.X, top, p.Y), world.Tick);
        }

        f.Seen.RemoveAll(seen => world.Tick - seen.Tick > SeenTicks || Vector2.Dot(Flat(seen.Top) - at, Flat(v.Velocity)) < 0
            && Vector2.Distance(Flat(seen.Top), at) > radius + SeenBehind);
        // What it has in mind: over each, and round one it does not get over in time (to the side it is nearer to pass on).
        float aside = 0;
        foreach (var (seen, _) in f.Seen)
        {
            var off = Flat(seen) - at;
            float s = Vector2.Dot(off, way), beside = Vector2.Dot(off, across);
            if (s < -radius || s > far) continue;

            if (MathF.Abs(beside) <= radius + SeenSide)
            {
                bool high = seen.Y >= v.Position.Y + bottom - TallNear;
                if (high) f.TallFloor = MathF.Max(f.TallFloor, seen.Y + TallOver - bottom);
                if (Count(s, high ? float.MinValue : seen.Y + clearance, seen.Y + clearance / 2)) continue;
            }
            else if (MathF.Abs(beside) > radius + AroundSide || seen.Y + clearance / 2 - bottom <= v.Position.Y) continue;

            float side = MathF.Abs(beside) > 1 ? -MathF.Sign(beside) : (v.Id.Value & 1) == 0 ? 1 : -1;
            aside += side * (1 - MathF.Max(0, s) / far);
        }

        var around = across * (Math.Clamp(aside, -1, 1) * (AroundShare * v.GroundSpeed + AroundSpeed));
        return (floor, limit, around);
    }

    /// <summary>
    /// Keeps in mind that something's top stands at <paramref name="top"/> (one met again there only gets the new tick).
    /// </summary>
    public static void See(FlightState f, Vector3 top, long tick)
    {
        for (int i = 0; i < f.Seen.Count; i++)
        {
            if (Vector2.Distance(Flat(f.Seen[i].Top), Flat(top)) > SeenSame) continue;

            f.Seen[i] = (top with { Y = MathF.Max(top.Y, f.Seen[i].Top.Y) }, tick);
            return;
        }

        if (f.Seen.Count >= SeenMost) f.Seen.RemoveAt(0);
        f.Seen.Add((top, tick));
        if (RouteTrace.On)
            RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"flight-seen tick {tick} at=({top.X:0},{top.Y:0},{top.Z:0})"));
    }

    /// <summary>
    /// The fastest it may fly along <paramref name="way"/> for what it sees: what stands tall on its way (a wall, a tower, trees
    /// with bodies of their own) is in the scene only where the scene is built, so it keeps to the speed it stops from within the
    /// built scene (<see cref="SightLeast"/> at least: it creeps on, and the scene is built round it).
    /// </summary>
    static float Sight(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, Vector2 way)
    {
        var flight = v.Definition.Flight!;
        float most = SightFor(v, MathF.Max(v.Definition.TopSpeed, v.Makes)), sure = 0;
        var step = new Vector3(way.X, 0, way.Y);
        float wide = flight.Sweep + v.Flight!.FlockHalf;
        var across = new Vector3(way.Y, 0, -way.X) * wide;

        // Seen: the scene built there, or the survey knowing what stands there (its middle and both edges).
        bool Seen(Vector3 p) => physics.Tiles.Covered(p, wide) || system.SurveyFor(v) is { } survey && survey.Top(p.X, p.Z, world.Tick) is not null
            && survey.Top(p.X + across.X, p.Z + across.Z, world.Tick) is not null && survey.Top(p.X - across.X, p.Z - across.Z, world.Tick) is not null;

        while (sure < most && Seen(v.Position + step * (sure + SightStep))) sure += SightStep;
        if (sure >= most) return float.MaxValue;

        return MathF.Max(SightLeast, MathF.Sqrt(2 * FlightBrakes.FullBrake(v) * MathF.Max(0, sure - flight.Sweep - SightRoom)));
    }

    /// <summary>
    /// <paramref name="speed"/>, no faster than it sees (<see cref="Sight"/>), until it is well over the tallest thing it has met lately: what
    /// stands that high it has passed over without looking, and what stands higher is the risk it takes. Nor one that doesn't look by itself
    /// (<paramref name="looks"/>).
    /// </summary>
    public static float Within(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, Vector2 way, float speed, bool looks, float dt)
    {
        var f = v.Flight!;
        float terrain = MathF.Max(world.Walkability.TerrainHeight(v.Position.X, v.Position.Z), WorldWater.Height);
        bool over = f.Tall >= SightTall && v.Position.Y + FlightSpots.Bottom(v.Definition) - terrain >= f.Tall + TallOver - TallNear;
        if (over || !looks)
        {
            f.SightCap = float.MaxValue;
            return speed;
        }

        // Down at once, up only gently: the scene's edge comes and goes tile by tile, and its speed went with it.
        f.SightCap = Eased(v, f.SightCap, Sight(world, system, physics, v, way), SightEase, dt);
        return MathF.Min(speed, f.SightCap);
    }

    /// <summary>
    /// What a <paramref name="limit"/> of its speed holds it to now after <paramref name="held"/>: down at once, up by <paramref name="ease"/> a
    /// second from the speed it has.
    /// </summary>
    public static float Eased(Vehicle v, float held, float limit, float ease, float dt) =>
        limit < held ? limit : MathF.Min(limit, MathF.Max(held, v.GroundSpeed) + ease * dt);

    /// <summary>
    /// The height its origin needs now for the ground on its leg as far as <paramref name="reach"/> along <paramref name="way"/>
    /// (<see cref="FarLook"/> at most): for each point ahead, its cruise height over the terrain or the water there, less what it
    /// climbs on the way at <see cref="FarClimb"/> of <paramref name="climb"/>; the most of them. So it starts up early for a
    /// mountain, at an easy climb that costs it little speed, and does not sink into a valley with higher ground behind it. From
    /// the terrain alone (what stands on it is the near look's), taken every <see cref="FarEvery"/> ticks.
    /// </summary>
    public static float Ahead(World world, VehicleSystem system, Vehicle v, FlightState f, Vector2 way, float reach, float climb)
    {
        if (f.Far != float.MinValue && (world.Tick + v.Id.Value) % FarEvery != 0) return f.Far;

        var flight = v.Definition.Flight!;
        float speed = MathF.Max(v.GroundSpeed, FarSpeed * MathF.Min(v.Makes, v.SpeedCap));
        float slope = FarClimb * climb / MathF.Max(speed, 1), bottom = FlightSpots.Bottom(v.Definition);
        var at = Flat(v.Position);
        var side = new Vector2(way.Y, -way.X) * FarSide;
        float need = float.MinValue;
        for (float s = FarStep; s <= MathF.Min(reach, FarLook); s += FarStep)
        {
            for (int k = -1; k <= 1; k++)
            {
                var p = at + way * s + side * k;
                float ground = MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height);
                need = MathF.Max(need, ground + v.CruiseHeight - bottom - s * slope);
            }
        }

        // What the survey has standing on its leg, as wide as the ones it leads fly: a thing as high as it flies (or higher) it is
        // well over before it is there, at an easy climb, as for a mountain.
        if (system.SurveyFor(v) is { } survey)
        {
            float wide = flight.Sweep + f.FlockHalf;
            for (float s = 0; s <= MathF.Min(reach, SurveyLook); s += FlightSurvey.Cell)
            {
                for (int k = -1; k <= 1; k++)
                {
                    var p = at + way * s + new Vector2(way.Y, -way.X) * (wide * k);
                    if (survey.Top(p.X, p.Y, world.Tick) is not { } top) continue;

                    float ground = MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height);
                    if (top <= ground + SeenOver) continue;

                    f.Tall = MathF.Max(f.Tall, top - ground);
                    float over = top >= v.Position.Y + bottom - TallNear ? TallOver : flight.Clearance;
                    need = MathF.Max(need, top + over - bottom - s * slope);
                }
            }
        }

        // The trees on its leg: up over them before it is there.
        for (float s = 0; s <= MathF.Min(reach, TreesLook); s += TreesStep)
        {
            var p = at + way * s;
            if (FoliagePosts.Scout(v.Definition, p.X, p.Y, world.Tick) && FoliagePosts.Over(v.Definition, p.X, p.Y) is { } trees)
            {
                f.Tall = MathF.Max(f.Tall, trees.Tallest - MathF.Max(world.Walkability.TerrainHeight(p.X, p.Y), WorldWater.Height));
                need = MathF.Max(need, OverTrees(trees, flight.Clearance) - bottom - s * slope);
            }
        }

        return f.Far = need;
    }

    /// <summary>
    /// How far ahead the scene must be built for it to fly at <paramref name="speed"/>: the way it takes to stop, its rotor and
    /// <see cref="SightRoom"/>.
    /// </summary>
    internal static float SightFor(Vehicle v, float speed) =>
        speed * speed / (2 * FlightBrakes.FullBrake(v)) + v.Definition.Flight!.Sweep + SightRoom;

    /// <summary>
    /// The height it keeps over <paramref name="trees"/>: <see cref="TreesOver"/> over their mean, its clearance over the tallest.
    /// </summary>
    static float OverTrees((float Mean, float Tallest) trees, float clearance) => MathF.Max(trees.Mean + TreesOver, trees.Tallest + clearance);
}
