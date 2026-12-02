using System.Collections.Concurrent;
using Meitou.Simulation.Movement;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles' path searches (README.md "Planning", "Water"): a ground vehicle's guide over the world's navmesh through a path service of their
/// own (so the characters' service does not take their answers), asked with the body's half width as the agent's radius and deep water all but
/// closed, and its near searches over the ground's costs (<see cref="GroundPaths"/>), on a worker; a water vehicle's over the water grid (<see cref="WaterPaths"/>), on a worker (answered at once when the searches are synchronous). Each answer
/// is taken in at the first tick after it is ready. Made at the first search.
/// </summary>
internal sealed class VehiclePaths(IWalkability walkability, Ragdolls.IRagdollEnvironment? buildings, bool synchronous) : IDisposable
{
    /// <summary>
    /// What water costs a ground vehicle's path: shallow water a little, waist-deep much, deep water all but never.
    /// </summary>
    static readonly WaterCost Water = new(2, 50, 10000);

    /// <summary>
    /// The water clearance round a hull: its half width and a unit more.
    /// </summary>
    const float HullMargin = 1;

    /// <summary>
    /// The navmesh service (null until the first ground search).
    /// </summary>
    PathService? _service;
    /// <summary>
    /// The water searches' answers by request id, from the workers.
    /// </summary>
    readonly ConcurrentQueue<(long Id, IReadOnlyList<System.Numerics.Vector3> Points)> _water = new();
    /// <summary>
    /// The last water request id handed out (negative, so they never meet the navmesh service's).
    /// </summary>
    long _waterIds;

    /// <summary>
    /// The least time between two searches for a vehicle driving on a stale path (s): a goal following the pointer asked 30 a second.
    /// </summary>
    const float AskGap = 0.25f;

    /// <summary>
    /// The least time between two near searches of a vehicle on its way (s), the near searches in a row without a way worth driving that end
    /// the order, and how long a spot it got stuck at stays closed (ticks).
    /// </summary>
    const float Replan = 0.5f;
    const int MaxFails = 8;
    /// <summary>
    /// How far off the way it drives a new near way may head before it is held back (radians, about 60 degrees), how many such in a row are
    /// taken, and how far along both ways the headings are compared (body lengths).
    /// </summary>
    const float TurnOff = 1.05f, HeadingLengths = 2;
    const int Agree = 3;
    /// <summary>
    /// How many points a near search could not reach a vehicle's far searches keep closed, and the radius closed round each (units).
    /// </summary>
    const int MaxCoarseBlocks = 8;
    const float CoarseBlockRadius = 250;
    const long BlockTicks = 900;
    /// <summary>
    /// The speed (units per second) under which another vehicle stands still, closed ground for the searches wherever it is; a moving one is
    /// closed ground within <see cref="MovingReach"/> (units) of the vehicle searching.
    /// </summary>
    const float ParkedSpeed = 2, MovingReach = 500;

    /// <summary>
    /// The ground's costs (null until the first ground search).
    /// </summary>
    GroundMap? _map;
    /// <summary>
    /// How often a vehicle on its way asks for its way far ahead again (s), and how soon after the last one it asks while its near searches find
    /// no way on.
    /// </summary>
    const float CoarseGap = 3, CoarseRetry = 0.5f;

    /// <summary>
    /// The terrain's coarse costs (null until the first far search) and the far searches' answers by request id, from the workers.
    /// </summary>
    CoarsePaths.Map? _coarseMap;
    readonly ConcurrentQueue<(long Id, System.Numerics.Vector3 Goal, CoarsePaths.Found Found)> _coarse = new();

    /// <summary>
    /// The ground's costs, made when first asked for.
    /// </summary>
    public GroundMap Map => _map ??= GroundMap.Latest = new GroundMap(Terrain, buildings);

    /// <summary>
    /// The terrain at full resolution for the searches (made when first asked for).
    /// </summary>
    FullTerrain Terrain => _terrain ??= new FullTerrain(walkability);
    FullTerrain? _terrain;

    /// <summary>
    /// The near searches' answers by request id, from the workers.
    /// </summary>
    readonly ConcurrentQueue<(long Id, GroundPaths.Found Found)> _near = new();

    /// <summary>
    /// Asks for what <paramref name="v"/> needs to go on to its goal, with a driver and no search of that kind in flight. A water vehicle: its
    /// path, when it has none or a stale one (<see cref="VehicleRoute.Stale"/>) and <see cref="AskGap"/> passed. A ground vehicle (not on a
    /// deck lane's straight leg): its guide over the navmesh for this goal (keyed by its driver: a newer search of the same driver replaces
    /// an older one), and every <see cref="Replan"/> a near search (<see cref="AskNear"/>).
    /// </summary>
    public void Ask(Vehicle v, IReadOnlyList<Vehicle> vehicles, long tick)
    {
        var route = v.Route;
        if (route.Goal is not { } goal || v.Driver.IsNone) return;

        if (v.Definition.Medium == VehicleMedium.Water)
        {
            if (route.Trailing || route.Request != 0 || route.Path.Count > 0 && !(route.Stale && route.SinceAsk >= AskGap)) return;

            (route.Asked, route.SinceAsk) = (goal, 0);
            route.Request = AskWater(v, goal);
            return;
        }

        if (route.Blocked is { } spot)
        {
            route.Blocks.Add((spot.At, spot.Radius, tick + BlockTicks));
            route.Blocked = null;
        }

        if (route.Forced != 0 || route.Trailing) return;

        if (route.Chase is null && route.GuideFor != goal && route.GuideRequest == 0 && route.SinceGuide >= AskGap)
        {
            _service ??= new PathService(walkability, synchronous);
            (route.GuideAsked, route.SinceGuide) = (goal, 0);
            route.GuideRequest = _service.Submit(v.Driver, v.Position, goal, v.Definition.Size.X / 2, Water);
        }

        if (route.Chase is null) AskCoarse(v, goal);
        if (route.Request == 0 && route.SinceAsk >= (route.Path.Count == 0 || route.Stale ? AskGap : Replan)) AskNear(v, goal, vehicles, tick);
    }

    /// <summary>
    /// A near search for <paramref name="v"/> (README.md "Planning"), on a worker unless synchronous: to the goal itself within
    /// <see cref="GroundPaths.Reach"/> (failing that, along the guide), else to the point that far along its guide; nothing while a far goal's
    /// guide is not in, and the order ends when the navmesh has no way to a far goal.
    /// </summary>
    void AskNear(Vehicle v, System.Numerics.Vector3 goal, IReadOnlyList<Vehicle> vehicles, long tick)
    {
        var route = v.Route;
        var at = Flat(v.Position);
        if (route.Chase is { } chase) goal = chase;

        // The point a near search's reach along the way far ahead, or, until that is in, along the navmesh's.
        System.Numerics.Vector3? carrot = null;
        if (route.Chase is null && route.CoarseFor == goal && route.Coarse.Count > 1)
        {
            VehicleDriver.Advance(route.Coarse, ref route.CoarseNext, at, v.Definition.Radius);
            var aim = VehicleDriver.Aim(route.Coarse, route.CoarseNext, at, GroundPaths.Reach);
            carrot = new System.Numerics.Vector3(aim.X, goal.Y, aim.Y);
        }
        else if (route.Chase is null && route.GuideFor == goal && route.Guide.Count > 1)
        {
            VehicleDriver.Advance(route.Guide, ref route.GuideNext, at, v.Definition.Radius);
            var aim = VehicleDriver.Aim(route.Guide, route.GuideNext, at, GroundPaths.Reach);
            carrot = new System.Numerics.Vector3(aim.X, goal.Y, aim.Y);
        }

        bool near = route.Chase is not null || System.Numerics.Vector2.Distance(at, Flat(goal)) <= GroundPaths.Reach;
        if (!near && carrot is null)
        {
            if (route.GuideFor == goal && route.CoarseRequest == 0 && route.CoarseFor == goal) Fail(v, RouteFailure.NoWay);

            return;
        }

        var target = near ? goal : carrot!.Value;
        var other = near && carrot is { } c && System.Numerics.Vector2.Distance(Flat(c), Flat(goal)) > 2 * GroundMap.Cell ? carrot : null;
        var forward = Flat(v.Forward);
        forward = forward.LengthSquared() > 1e-6f ? System.Numerics.Vector2.Normalize(forward) : System.Numerics.Vector2.UnitY;
        var ask = new GroundPaths.Ask(v.Position, forward, target, near && route.Chase is null, other, v.Definition.Size.X / 2, VehicleDriver.TurnRadius(v, goal),
            Blocks(v, vehicles, tick));

        var map = Map;
        long id = -Interlocked.Increment(ref _waterIds);
        (route.Asked, route.SinceAsk, route.Request, route.NearTarget) = (route.Goal, 0, id, target);
        void Search()
        {
            var found = GroundPaths.Found.None;
            try
            {
                found = GroundPaths.Find(map, ask);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"vehicles  near search failed: {e}");
            }

            _near.Enqueue((id, found));
        }

        if (synchronous) Search();
        else Task.Run(Search);
    }

    /// <summary>
    /// A far search for <paramref name="v"/> (README.md "Planning"), on a worker unless synchronous: for a goal farther than a near search
    /// reaches, every <see cref="CoarseGap"/> (<see cref="CoarseRetry"/> while its near searches find no way on, at once for a new goal), to
    /// the goal within <see cref="CoarsePaths.Reach"/>, else to the point that far along its guide (nothing while a far goal's guide is not in;
    /// toward the goal itself when the navmesh has no way there).
    /// </summary>
    void AskCoarse(Vehicle v, System.Numerics.Vector3 goal)
    {
        var route = v.Route;
        var at = Flat(v.Position);
        float distance = System.Numerics.Vector2.Distance(at, Flat(goal));
        if (route.CoarseRequest != 0 || distance <= GroundPaths.Reach) return;

        bool fresh = route.CoarseFor == goal && route.Coarse.Count > 0;
        if (fresh && route.SinceCoarse < (route.Fails > 0 ? CoarseRetry : CoarseGap)) return;

        var target = goal;
        if (distance > CoarsePaths.Reach)
        {
            if (route.GuideFor != goal) return;

            if (route.Guide.Count > 1)
            {
                VehicleDriver.Advance(route.Guide, ref route.GuideNext, at, v.Definition.Radius);
                var aim = VehicleDriver.Aim(route.Guide, route.GuideNext, at, CoarsePaths.Reach);
                target = new System.Numerics.Vector3(aim.X, goal.Y, aim.Y);
            }
        }

        var map = _coarseMap ??= CoarsePaths.Latest = new CoarsePaths.Map(Terrain);
        var fine = Map;
        var from = v.Position;
        var blocks = route.CoarseBlocks.Select(b => (b, CoarseBlockRadius)).ToList();
        var kept = route.CoarseFor == goal ? route.Coarse.Skip(route.CoarseNext).Select(Flat).ToList() : [];
        long id = -Interlocked.Increment(ref _waterIds);
        (route.CoarseRequest, route.SinceCoarse) = (id, 0);
        void Search()
        {
            var found = new CoarsePaths.Found([], false);
            try
            {
                found = CoarsePaths.Find(map, fine, from, target, blocks, kept);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"vehicles  far search failed: {e}");
            }

            _coarse.Enqueue((id, goal, found));
        }

        if (synchronous) Search();
        else Task.Run(Search);
    }

    /// <summary>
    /// The ground closed for <paramref name="v"/>'s search: the spots it got stuck at (those past their tick dropped), and the bodies of the
    /// vehicles standing still (waiting ones too) and those moving near it, but one it stands on or that carries it.
    /// </summary>
    static List<GroundPaths.Block> Blocks(Vehicle v, IReadOnlyList<Vehicle> vehicles, long tick)
    {
        v.Route.Blocks.RemoveAll(b => b.Until <= tick);
        var blocks = new List<GroundPaths.Block>();
        foreach (var (spot, radius, _) in v.Route.Blocks) blocks.Add(new GroundPaths.Block(spot, radius));

        foreach (var other in vehicles)
        {
            if (other == v || other.Carrier is not null || other.Id.Value == v.Under) continue;
            if (other.GroundSpeed >= ParkedSpeed && System.Numerics.Vector2.Distance(Flat(other.Position), Flat(v.Position)) > MovingReach) continue;

            // The body as a row of discs along its length.
            var size = other.Definition.Size;
            int count = Math.Max(1, (int)MathF.Ceiling(size.Z / size.X));
            var along = Flat(other.Forward);
            for (int k = 0; k < count; k++)
            {
                float offset = count == 1 ? 0 : (k / (float)(count - 1) - 0.5f) * (size.Z - size.X);
                blocks.Add(new GroundPaths.Block(Flat(other.Position) + along * offset, size.X / 2 + GroundMap.Cell / 2));
            }
        }

        return blocks;
    }

    /// <summary>
    /// Ends <paramref name="v"/>'s order for <paramref name="why"/>.
    /// </summary>
    static void Fail(Vehicle v, RouteFailure why)
    {
        v.Route.Set(null);
        v.Route.Failure = why;
    }

    /// <summary>
    /// A water search for <paramref name="v"/>, on a worker unless synchronous; its request id.
    /// </summary>
    long AskWater(Vehicle v, System.Numerics.Vector3 goal)
    {
        long id = -Interlocked.Increment(ref _waterIds);
        var from = v.Position;
        var hold = HoldOf(v.Definition, v.Definition.Size.X / 2 + HullMargin);
        bool beaches = v.Definition.Hull is { Beaches: true };
        void Search() => _water.Enqueue((id, Beached(WaterPaths.Find(walkability, buildings, from, goal, hold, beaches), goal, beaches)));

        if (synchronous) Search();
        else Task.Run(Search);
        return id;
    }

    /// <summary>
    /// A water path that, for a hull that <paramref name="beaches"/>, goes on from its last open water to the goal itself (on land: the hull runs
    /// aground on the way, which ends the move, README.md "Water"); as found otherwise, or when none was.
    /// </summary>
    static IReadOnlyList<System.Numerics.Vector3> Beached(IReadOnlyList<System.Numerics.Vector3> path, System.Numerics.Vector3 goal, bool beaches) =>
        beaches && path.Count > 0 ? [.. path, goal with { Y = path[^1].Y }] : path;

    /// <summary>
    /// What a hull of <paramref name="d"/> needs of the water: its draft and a unit more under it, <paramref name="clearance"/> round it, its body's
    /// height above the water.
    /// </summary>
    public static WaterPaths.Hold HoldOf(VehicleDefinition d, float clearance)
    {
        float draft = (d.Hull ?? new WaterHull()).Draft;
        return new WaterPaths.Hold(draft + HullMargin, clearance, d.Size.Y - draft);
    }

    /// <summary>
    /// Hands each answer to the vehicle that asked for it: a water path (stale when the goal moved on since), or no goal when none was found for
    /// it; a ground vehicle's guide; a near search's way (<see cref="TakeNear"/>).
    /// </summary>
    public void Answer(IReadOnlyList<Vehicle> vehicles)
    {
        _map?.Refresh();
        if (_service is not null)
            foreach (var answer in _service.Drain()) TakeGuide(vehicles, answer.Id, answer.Path.Points);

        while (_water.TryDequeue(out var water)) Take(vehicles, water.Id, water.Points);
        while (_near.TryDequeue(out var near)) TakeNear(vehicles, near.Id, near.Found);
        while (_coarse.TryDequeue(out var far)) TakeCoarse(vehicles, far.Id, far.Goal, far.Found);
    }

    /// <summary>
    /// A navmesh answer for the vehicle whose guide it is: kept for the goal it was asked for when that is still the goal (none found: an empty
    /// one), else dropped, and the goal's own is asked next.
    /// </summary>
    static void TakeGuide(IReadOnlyList<Vehicle> vehicles, long id, IReadOnlyList<System.Numerics.Vector3> points)
    {
        foreach (var v in vehicles)
        {
            var route = v.Route;
            if (route.GuideRequest != id) continue;

            route.GuideRequest = 0;
            if (route.GuideAsked == route.Goal) (route.Guide, route.GuideNext, route.GuideFor) = (points, 0, route.Goal);
        }
    }

    /// <summary>
    /// A far search's answer for the vehicle that asked: its way far ahead for its goal now (an empty one: none, the navmesh's guide is used);
    /// a longer one resets its measure of progress.
    /// </summary>
    static void TakeCoarse(IReadOnlyList<Vehicle> vehicles, long id, System.Numerics.Vector3 goal, CoarsePaths.Found found)
    {
        foreach (var v in vehicles)
        {
            var route = v.Route;
            if (route.CoarseRequest != id) continue;

            (route.CoarseRequest, route.Coarse, route.CoarseNext, route.CoarseFor) = (0, found.Points, 0, goal);

            // A longer plan (a detour round what closed the last one) is its new measure of progress, not wandering.
            float left = VehicleDriver.PlanLeft(v, goal);
            if (route.Best != float.MaxValue && left > route.Best + VehicleDriver.ProgressStep) (route.Best, route.SinceBest) = (left, 0);
        }
    }

    /// <summary>
    /// Whether a new near way heads more than <see cref="TurnOff"/> off the one <paramref name="v"/> drives (compared
    /// <see cref="HeadingLengths"/> body lengths along each) while that one still leads on: a car in a hollow of rough ground took each new way,
    /// each heading elsewhere, and drove in circles. One that turns off is taken once <see cref="Agree"/> in a row did.
    /// </summary>
    static bool TurnsOff(Vehicle v, IReadOnlyList<System.Numerics.Vector3> points)
    {
        var route = v.Route;
        if (route.Path.Count < 2 || route.Stale || route.Next >= route.Path.Count - 1 || route.Reversing > 0) return false;

        var at = Flat(v.Position);
        float reach = v.Definition.Size.Z * HeadingLengths;
        var now = VehicleDriver.Aim(route.Path, route.Next, at, reach) - at;
        var next = VehicleDriver.Aim(points, 1, at, reach) - at;
        if (now.LengthSquared() < 1 || next.LengthSquared() < 1) return false;

        float cos = System.Numerics.Vector2.Dot(System.Numerics.Vector2.Normalize(now), System.Numerics.Vector2.Normalize(next));
        return cos < MathF.Cos(TurnOff);
    }

    /// <summary>
    /// A near search's answer for the vehicle that asked: its path from here on (stale when the goal moved on since); one not worth driving
    /// leaves the path it has, and <see cref="MaxFails"/> of them in a row for the goal end the order.
    /// </summary>
    static void TakeNear(IReadOnlyList<Vehicle> vehicles, long id, GroundPaths.Found found)
    {
        foreach (var v in vehicles)
        {
            var route = v.Route;
            if (route.Request != id) continue;

            route.Request = 0;
            bool current = route.Asked == route.Goal;
            if (found.Points.Count > 1 && current && TurnsOff(v, found.Points) && ++route.Disagree < Agree) continue;

            if (found.Points.Count > 1)
            {
                route.Disagree = 0;
                (route.Path, route.Costs, route.Next, route.Stale, route.Partial, route.Fails) = (found.Points, found.Costs, 0, !current, !found.Final, 0);
                route.Beyond = found.Final || route.Goal is not { } goal ? 0 : System.Numerics.Vector2.Distance(Flat(found.Points[^1]), Flat(goal));
            }
            else if (current && ++route.Fails < MaxFails)
            {
                // The point it could not reach is closed for its next far search, which goes round it.
                if (route.CoarseBlocks.Count >= MaxCoarseBlocks) route.CoarseBlocks.RemoveAt(0);
                route.CoarseBlocks.Add(Flat(route.NearTarget));
                route.SinceCoarse = float.MaxValue;
            }
            else if (current)
            {
                Console.Error.WriteLine($"vehicles  {v.Definition.Id} {v.Id.Value}: no way on from {v.Position} to {route.Goal}; it stops");
                Fail(v, RouteFailure.NoWay);
            }
        }
    }

    /// <summary>
    /// A point's X and Z.
    /// </summary>
    static System.Numerics.Vector2 Flat(System.Numerics.Vector3 p) => new(p.X, p.Z);

    /// <summary>
    /// One water answer for the vehicle whose request it is.
    /// </summary>
    static void Take(IReadOnlyList<Vehicle> vehicles, long id, IReadOnlyList<System.Numerics.Vector3> points)
    {
        foreach (var v in vehicles)
        {
            if (v.Route.Request != id) continue;

            var route = v.Route;
            bool current = route.Asked == route.Goal;
            if (points.Count > 0) (route.Path, route.Next, route.Request, route.Stale) = (points, 0, 0, !current);
            else if (!current) route.Request = 0;   // an earlier goal's search found none: this goal is asked next
            else
            {
                Console.Error.WriteLine($"vehicles  {v.Definition.Id} {v.Id.Value}: no path from {v.Position} to {route.Goal}; it stops");
                Fail(v, RouteFailure.NoWay);
            }
        }
    }

    /// <summary>
    /// Stops the service's threads.
    /// </summary>
    public void Dispose()
    {
        _service?.Dispose();
        _terrain?.Dispose();
    }
}
