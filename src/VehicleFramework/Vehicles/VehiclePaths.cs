using System.Collections.Concurrent;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The vehicles' path searches: a ground vehicle's whole way to its goal, planned before it sets off
/// (<see cref="RoutePlanner"/>) and then only got back onto when it is pushed off it (<see cref="Rejoin"/>); a column's follower's near
/// searches to the one ahead (<see cref="GroundPaths"/>); a water vehicle's way over the water grid (<see cref="WaterPaths"/>). All on
/// workers (at once when the searches are synchronous); each answer is taken in at the first tick after it is ready.
/// </summary>
internal sealed class VehiclePaths(IWalkability walkability, Ragdolls.IRagdollEnvironment? buildings, IGroundTypes? ground,
    Meitou.Simulation.Towns.RoadNetwork? roads, bool synchronous, bool heightmap = true) : IDisposable
{
    /// <summary>
    /// The water a hull keeps under it past its draft (units, and a share of the draft), and the room round its middle line past its half
    /// width (a share of the width, and units).
    /// </summary>
    const float HullMargin = 1, DraftShare = 0.15f, BeamShare = 0.25f, BeamMargin = 2;

    /// <summary>
    /// The real seconds a plan may take (<see cref="RoutePlanner.Ask.Limit"/>).
    /// </summary>
    public Func<float> SearchLimit { get; init; } = () => float.PositiveInfinity;

    /// <summary>
    /// The water searches' answers by request id, from the workers.
    /// </summary>
    readonly ConcurrentQueue<(long Id, IReadOnlyList<System.Numerics.Vector3> Points)> _water = new();
    /// <summary>
    /// The last request id handed out, for every kind of search (negative).
    /// </summary>
    long _waterIds;

    /// <summary>
    /// The least time between two searches for a vehicle driving on a stale path (s): a goal following the pointer asked 30 a second.
    /// </summary>
    const float AskGap = 0.25f;

    /// <summary>
    /// The least time between two near searches of a column's follower (s), the near searches in a row without a way worth driving that
    /// end its order, and how long a spot a vehicle got stuck at stays closed (ticks).
    /// </summary>
    const float Replan = 0.5f;
    const int MaxFails = 8;
    /// <summary>
    /// How far off the way it drives a new near way may head before it is held back (radians, about 60 degrees), how many such in a row are
    /// taken, and how far along both ways the headings are compared (body lengths).
    /// </summary>
    const float TurnOff = 1.05f, HeadingLengths = 2;
    const int Agree = 3;
    const long BlockTicks = 900;
    /// <summary>
    /// The speed (units per second) under which another vehicle stands still, closed ground for the searches wherever it is; a moving one is
    /// closed ground within <see cref="MovingReach"/> (units) of the vehicle searching.
    /// </summary>
    const float ParkedSpeed = 2, MovingReach = 500;
    /// <summary>
    /// The room (units) added to each member's footprint side, and to the lead's half diagonal, when a convoy's end spot is sized.
    /// </summary>
    const float FootprintPad = 20, RoomPad = 10;
    /// <summary>
    /// How many of the processor's cores a plan leaves to the game's own threads.
    /// </summary>
    const int SparedCores = 2;
    /// <summary>
    /// The depth the bed is taken at past the world's edge (units): deep open sea.
    /// </summary>
    const float OpenSeaBed = -1e4f;
    /// <summary>
    /// The ticks between two traces of an idle driven vehicle, and the ground speed under which it counts as idle (units per second).
    /// </summary>
    const int IdleTraceTicks = 300;
    const float IdleSpeed = 3;

    /// <summary>
    /// The ground's costs by what the vehicles get over (made at the first ground search of each).
    /// </summary>
    readonly Dictionary<GroundMap.Reach, GroundMap> _maps = [];
    /// <summary>
    /// The terrain's coarse costs for the plans' far searches (null until the first plan).
    /// </summary>
    CoarsePaths.Map? _coarseMap;
    readonly Dictionary<(float Deep, WalkerFooting? Feet), CoarsePaths.Map> _coarseMaps = [];
    readonly Dictionary<float, TripPaths.Map> _worlds = [];

    /// <summary>
    /// The ground's costs, made when first asked for.
    /// </summary>
    public GroundMap Map => MapFor(GroundMap.Reach.Least);

    /// <summary>
    /// The ground's costs for what <paramref name="v"/> gets over; in a convoy, what all its members do.
    /// </summary>
    public GroundMap MapFor(Vehicle v, IReadOnlyList<Vehicle> vehicles)
    {
        var reach = GroundMap.Reach.Of(v.Definition);
        if (v.Convoy != 0)
            foreach (var other in vehicles)
                if (other != v && other.Convoy == v.Convoy && other.Definition.Medium == VehicleMedium.Ground) reach = reach.With(GroundMap.Reach.Of(other.Definition));

        return MapFor(reach);
    }

    GroundMap MapFor(GroundMap.Reach reach)
    {
        if (!_maps.TryGetValue(reach, out var map)) _maps[reach] = map = new GroundMap(Terrain, buildings, Kinds, reach);
        return GroundMap.Latest = map;
    }

    /// <summary>
    /// The terrain at full resolution for the searches (made when first asked for): the game's heightmap, or without it (a world
    /// that is not the game's) the walkability's terrain.
    /// </summary>
    FullTerrain Terrain => _terrain ??= new FullTerrain(walkability, heightmap);

    /// <summary>
    /// The level's roads (null: none, or a world without a navmesh).
    /// </summary>
    Meitou.Simulation.Towns.RoadNetwork? Roads => roads;

    /// <summary>
    /// The plans' answers by request id, from the workers, and what each rejoin search in flight was asked with: the path it joins and the
    /// index of that path's first point past where it joins.
    /// </summary>
    readonly ConcurrentQueue<(long Id, System.Numerics.Vector3 Goal, RoutePlanner.Plan Plan)> _plans = new();
    /// <summary>
    /// The world's cells for the plans' ways across it (null until the first plan).
    /// </summary>
    TripPaths.Map? _world;
    readonly Dictionary<long, (IReadOnlyList<System.Numerics.Vector3> Path, int From)> _rejoins = [];

    /// <summary>
    /// How far off its path a vehicle may be before it searches its way back onto it (units, at least half its length, and seconds of its
    /// speed more), how far along the path it joins it again (units, at least two turning radii, no farther than a near search reaches), the
    /// least time between two such searches (s), and how many may fail in a row before the order ends. A 30 m truck turning 65 m wide was
    /// off a fixed 8 m all the time and joined 50 m on, inside its own turn: it looped round its start for 14 minutes.
    /// </summary>
    const float OffPath = 80, OffPathSeconds = 0.3f, RejoinAhead = 500, RejoinTurns = 2, RejoinGap = 0.5f;
    const int MaxRejoinFails = 4;
    FullTerrain? _terrain;

    /// <summary>
    /// The terrain's ground types for the searches (made when first asked for).
    /// </summary>
    GroundKinds Kinds => _kinds ??= new GroundKinds(ground);
    GroundKinds? _kinds;

    /// <summary>
    /// The near searches' answers by request id, from the workers.
    /// </summary>
    readonly ConcurrentQueue<(long Id, GroundPaths.Found Found)> _near = new();

    /// <summary>
    /// Asks for what <paramref name="v"/> needs to go on to its goal, with a driver and no search of that kind in flight. A water vehicle: its
    /// path, when it has none or a stale one (<see cref="VehicleRoute.Stale"/>) and <see cref="AskGap"/> passed. A ground vehicle (not on a
    /// deck lane's straight leg): its plan for a new goal (<see cref="AskPlan"/>), then only its way back onto the planned path when it
    /// is off it (<see cref="Rejoin"/>); a column's follower, every <see cref="Replan"/> a near search to the one ahead.
    /// </summary>
    public void Ask(Vehicle v, IReadOnlyList<Vehicle> vehicles, long tick)
    {
        var route = v.Route;

        // A driven ground vehicle's plans are near: what they need of the world is read ahead of the first order.
        if (!v.Driver.IsNone && v.Definition.Medium == VehicleMedium.Ground)
        {
            Kinds.Warm(v.Position.X, v.Position.Z);
            Terrain.WarmRough();
        }
        else if (!v.Driver.IsNone && v.Definition.Medium == VehicleMedium.Water) Terrain.WarmChart();

        // An air vehicle flies straight there (FlightPilot): no search.
        if (route.Goal is not { } goal || v.Driver.IsNone || v.Definition.Medium == VehicleMedium.Air) return;

        // Under direct control it goes straight at the goal: no search for a goal that moves every tick.
        if (route.Steering && route.Chase is null && !route.Trailing && route.Forced == 0 || route.Tactic is not null) return;

        if (v.Definition.Medium == VehicleMedium.Water)
        {
            // Sliding or backing to a point close by: straight there (VehicleDriver.Manoeuvre).
            if (VehicleDriver.Helmed(v, goal, TerrainAt) is Helm.Strafe or Helm.Astern) return;
            if (route.Trailing || route.Request != 0 || route.Path.Count > 0 && !(route.Stale && route.SinceAsk >= AskGap)) return;

            (route.Asked, route.SinceAsk) = (goal, 0);
            AskWater(v, route.Chase ?? goal, vehicles);
            return;
        }

        if (route.Blocked is { } spot)
        {
            route.Blocks.Add((spot.At, spot.Radius, tick + BlockTicks));
            route.Blocked = null;
        }

        // It waits to drive its way out of where it is parked: its way from there on is planned first.
        if (route is { Ahead: not null, Planned: null })
        {
            AskPlan(v, goal, vehicles, tick);
            return;
        }

        if (route.Forced != 0 || route.Trailing) return;

        if (RouteTrace.On && tick % IdleTraceTicks == 0 && v.GroundSpeed < IdleSpeed) RouteTrace.Idle(v);

        // A column's follower closes up on the one ahead with near searches of its own.
        if (route.Chase is not null)
        {
            if (route.Request == 0 && route.SinceAsk >= (route.Path.Count == 0 || route.Stale ? AskGap : Replan)) AskNear(v, vehicles, tick);

            return;
        }

        if (route.PlanFor != goal) AskPlan(v, goal, vehicles, tick);
        else Rejoin(v, goal, vehicles, tick);
    }

    /// <summary>
    /// The whole way of <paramref name="v"/> to a new goal (<see cref="RoutePlanner"/>), on a worker unless synchronous. The vehicle
    /// stops and waits for it: the way is from where it stands, or from the end of the way out it has yet to drive
    /// (<see cref="VehicleRoute.Ahead"/>).
    /// </summary>
    void AskPlan(Vehicle v, System.Numerics.Vector3 goal, IReadOnlyList<Vehicle> vehicles, long tick)
    {
        var route = v.Route;
        if (route.PlanRequest != 0) return;

        // The old path is not driven on while the new one is worked out.
        (route.Path, route.Costs, route.Next, route.Stale, route.Request) = ([], [], 0, false, 0);
        if (_coarseMap is null) RouteTrace.Write($"roads {(Roads is { } known ? known.Count : -1)} (-1: none known)");

        var fine = MapFor(v, vehicles);
        // The far maps by the depth of water it (its convoy) goes through and what its feet take: one for all but walkers.
        float deep = fine.Depth;
        if (!_coarseMaps.TryGetValue((deep, fine.Feet), out var coarse)) _coarseMaps[(deep, fine.Feet)] = coarse = new CoarsePaths.Map(Terrain, Kinds, deep, fine.Feet);
        (_coarseMap, CoarsePaths.Latest, CoarsePaths.LatestFine) = (coarse, coarse, fine);
        // A convoy's way is its widest member's, and where it ends there is room for all of them; one of several sent each to a spot of
        // its own needs room for itself only, off the others' spots (each of them sized for all, several ended on one spot).
        float halfWidth = v.Definition.HalfWidth, area = 0;
        // It goes into the shallows to draw water only when all of its convoy do: they stand beside it.
        bool draws = true;
        var taken = new List<GroundPaths.Block>();
        foreach (var other in vehicles)
        {
            if (other != v && (v.Convoy == 0 || other.Convoy != v.Convoy)) continue;

            draws &= VehicleWater.Draws(other.Definition);
            halfWidth = MathF.Max(halfWidth, other.Definition.HalfWidth);
            area += (other.Definition.Size.X + FootprintPad) * (other.Definition.Size.Z + FootprintPad);
            if (other != v && other.Definition.Medium == VehicleMedium.Ground && other.Route.Goal is { } spot && spot != goal)
                taken.Add(new GroundPaths.Block(Flat(spot), other.Definition.Radius));
        }

        float own = new System.Numerics.Vector2(v.Definition.Size.X, v.Definition.Size.Z).Length() / 2 + RoomPad;
        float room = taken.Count > 0 ? own : MathF.Max(own, MathF.Sqrt(area / MathF.PI));

        var (from, forward) = route.Ahead ?? (v.Position, Flat(v.Forward));
        forward = forward.LengthSquared() > 1e-6f ? System.Numerics.Vector2.Normalize(forward) : System.Numerics.Vector2.UnitY;
        if (!_worlds.TryGetValue(deep, out var world)) _worlds[deep] = world = new TripPaths.Map(Terrain, Kinds, Roads, deep);
        _world = world;
        var ask = new RoutePlanner.Ask(from, forward, goal, halfWidth, VehicleDriver.TurnRadius(v, goal), ClimbLimits.Of(v, vehicles),
            Roads, Blocks(v, vehicles, tick)) { TopSpeed = v.Definition.TopSpeed, Length = v.Definition.Size.Z, Room = room, Circle = VehicleDriver.TurningCircle(v.Definition), Taken = taken, Placed = v.Route.Placed, Water = draws && v.Route is { Placed: false, Final: null } ? goal : null, Tilt = Stability.Across(MathF.Min(v.Tip, Stability.Tip(v.Definition))), Limit = SearchLimit() };

        // Every core but two works on a plan: the game's own threads keep theirs.
        int workers = synchronous ? 1 : Math.Max(1, Environment.ProcessorCount - SparedCores);
        var progress = new PlanProgress(v.Id, v.Position, goal);
        PlanProgress.Latest = progress;
        long id = -Interlocked.Increment(ref _waterIds);
        route.PlanRequest = id;
        RouteTrace.Write($"plan-ask {v.Definition.Id}#{v.Id.Value} from {from} to {goal}");
        void Search()
        {
            var plan = new RoutePlanner.Plan([], [], false, "the search failed", 0, 0);
            bool patient = GroundMap.Patient;
            try
            {
                plan = RoutePlanner.Find(world, coarse, fine, ask, () => _disposed || progress.Cancelled || Volatile.Read(ref route.PlanRequest) != id, !synchronous, workers, progress);
            }
            catch (Exception e)
            {
                if (!_disposed) Console.Error.WriteLine($"vehicles  route plan failed: {e}");
                // The plan's map shows (and holds the game paused) until its progress is done.
                progress.Finish(-1, []);
            }
            finally
            {
                // A candidate run on this thread left it waiting for collision (RoutePlanner.One): a pool thread goes back as it came.
                GroundMap.Patient = patient;
            }

            _plans.Enqueue((id, goal, plan));
        }

        if (synchronous) Search();
        else Task.Run(Search);
    }

    /// <summary>
    /// A plan's answer for the vehicle that asked: its path from here on, followed as it is; no way to the goal ends the order before the
    /// vehicle sets off.
    /// </summary>
    static void TakePlan(IReadOnlyList<Vehicle> vehicles, long id, System.Numerics.Vector3 goal, RoutePlanner.Plan plan)
    {
        foreach (var v in vehicles)
        {
            var route = v.Route;
            if (route.PlanRequest != id) continue;

            route.PlanRequest = 0;
            RouteTrace.Plan(v, goal, plan);
            if (route.Goal != goal) continue;

            if (!plan.Reached || plan.Points.Count < 2)
            {
                Console.Error.WriteLine($"vehicles  {v.Definition.Id} {v.Id.Value}: no way from {v.Position} to {goal} ({plan.Why}); it stays");
                RouteTrace.GiveUp(v, "no way planned: " + plan.Why);
                Fail(v, plan.OutOfTime ? RouteFailure.NoTime : RouteFailure.NoWay);
                continue;
            }

            // One still on its way out drives it once it is out.
            if (route.Ahead is not null) route.Planned = (plan.Points, plan.Costs);
            else route.Drive(goal, plan.Points, plan.Costs);
        }
    }

    /// <summary>
    /// Keeps <paramref name="v"/> on its planned path: when it is off it by more than <see cref="OffPath"/> (a bump, a spin) or backed
    /// off something (<see cref="VehicleRoute.Rejoin"/>), a near search to the path's point <see cref="RejoinAhead"/> on, whose way then
    /// leads into the rest of the path. The path past that point never changes. Not while it backs a leg of a turn in several points: it is
    /// off the path on purpose then, and a search from a vehicle backing turns freely (a truck got paths it could not drive, one after another).
    /// </summary>
    void Rejoin(Vehicle v, System.Numerics.Vector3 goal, IReadOnlyList<Vehicle> vehicles, long tick)
    {
        var route = v.Route;
        if (route.Path.Count < 2 || route.Request != 0 || route.Reversing > 0 || route.Swing > 0 || route.SinceAsk < RejoinGap) return;

        var at = Flat(v.Position);
        int next = Math.Min(route.Next, route.Path.Count - 1);
        var d = v.Definition;
        float off = MathF.Max(OffPath, d.Size.Z / 2) + MathF.Abs(v.Speed) * OffPathSeconds;
        if (!route.Rejoin && Off(route.Path, next, at) <= off) return;

        // The point to join at, and the first of the path's points past it.
        float reach = Math.Clamp(RejoinTurns * VehicleDriver.TurningCircle(d), RejoinAhead, GroundPaths.Reach);
        var from = at;
        int join = next;
        var target = route.Path[^1];
        for (; join < route.Path.Count; join++)
        {
            float length = System.Numerics.Vector2.Distance(from, Flat(route.Path[join]));
            if (length >= reach)
            {
                var p = from + (Flat(route.Path[join]) - from) * (reach / length);
                target = new System.Numerics.Vector3(p.X, route.Path[join].Y, p.Y);
                break;
            }

            reach -= length;
            from = Flat(route.Path[join]);
        }

        var forward = Flat(v.Forward);
        forward = forward.LengthSquared() > 1e-6f ? System.Numerics.Vector2.Normalize(forward) : System.Numerics.Vector2.UnitY;
        bool last = join >= route.Path.Count;
        var ask = new GroundPaths.Ask(v.Position, forward, target, last, null, v.Definition.HalfWidth, VehicleDriver.TurnRadius(v, goal),
            Blocks(v, vehicles, tick)) { Climb = ClimbLimits.Of(v, vehicles), Roads = Roads, Tilt = Stability.Across(Stability.Tip(v.Definition)) };
        var map = MapFor(v, vehicles);
        long id = -Interlocked.Increment(ref _waterIds);
        (route.Asked, route.SinceAsk, route.Request, route.NearTarget) = (goal, 0, id, target);
        _rejoins[id] = (route.Path, join);
        void Search()
        {
            var found = GroundPaths.Found.None;
            try
            {
                found = GroundPaths.Find(map, ask);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"vehicles  rejoin search failed: {e}");
            }

            _near.Enqueue((id, found));
        }

        if (synchronous) Search();
        else Task.Run(Search);
    }

    /// <summary>
    /// How far <paramref name="at"/> is from the path's stretch into its point <paramref name="next"/> (units; from that point at the
    /// path's start).
    /// </summary>
    static float Off(IReadOnlyList<System.Numerics.Vector3> path, int next, System.Numerics.Vector2 at)
    {
        var b = Flat(path[next]);
        if (next == 0) return System.Numerics.Vector2.Distance(at, b);

        var a = Flat(path[next - 1]);
        float length = System.Numerics.Vector2.DistanceSquared(a, b);
        float t = length > 0 ? Math.Clamp(System.Numerics.Vector2.Dot(at - a, b - a) / length, 0, 1) : 0;
        return System.Numerics.Vector2.Distance(at, System.Numerics.Vector2.Lerp(a, b, t));
    }

    /// <summary>
    /// A rejoin search's answer: its way, then the path from where it joins; one that did not get there is tried again, and
    /// <see cref="MaxRejoinFails"/> in a row end the order. False when <paramref name="id"/> is no rejoin search.
    /// </summary>
    bool TakeRejoin(IReadOnlyList<Vehicle> vehicles, long id, GroundPaths.Found found)
    {
        if (!_rejoins.Remove(id, out var asked)) return false;

        foreach (var v in vehicles)
        {
            var route = v.Route;
            if (route.Request != id) continue;

            route.Request = 0;
            if (!ReferenceEquals(route.Path, asked.Path) || route.PlanFor != route.Goal) continue;

            if (found.Reached && found.Points.Count > 1)
            {
                route.Path = [.. found.Points, .. asked.Path.Skip(asked.From)];
                route.Costs = [.. found.Costs, .. route.Costs.Skip(asked.From)];
                (route.Next, route.Rejoin, route.RejoinFails, route.Best) = (0, false, 0, float.MaxValue);
                RouteTrace.Write($"rejoin {v.Definition.Id}#{v.Id.Value} at {v.Position}: {found.Points.Count} points, then the path from its point {asked.From}");
            }
            else if (++route.RejoinFails >= MaxRejoinFails)
            {
                Console.Error.WriteLine($"vehicles  {v.Definition.Id} {v.Id.Value}: no way back onto its path from {v.Position}; it stops");
                RouteTrace.GiveUp(v, "no way back onto its path");
                Fail(v, RouteFailure.NoWay);
            }
            else
            {
                route.Rejoin = true;
                RouteTrace.Write($"rejoin-fail {v.Definition.Id}#{v.Id.Value} at {v.Position} to {route.NearTarget} fails={route.RejoinFails}");
            }
        }

        return true;
    }

    /// <summary>
    /// A near search for a column's follower, on a worker unless synchronous: to the point of the trail it closes
    /// up on (<see cref="VehicleRoute.Chase"/>).
    /// </summary>
    void AskNear(Vehicle v, IReadOnlyList<Vehicle> vehicles, long tick)
    {
        var route = v.Route;
        if (route.Chase is not { } target) return;

        var forward = Flat(v.Forward);
        forward = forward.LengthSquared() > 1e-6f ? System.Numerics.Vector2.Normalize(forward) : System.Numerics.Vector2.UnitY;
        var ask = new GroundPaths.Ask(v.Position, forward, target, false, null, v.Definition.HalfWidth, VehicleDriver.TurnRadius(v, target),
            Blocks(v, vehicles, tick)) { Climb = ClimbLimits.Of(v, vehicles), Roads = Roads, Tilt = Stability.Across(Stability.Tip(v.Definition)) };

        var map = MapFor(v, vehicles);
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

        VehicleCombat.Announced(v, vehicles, blocks);
        return blocks;
    }

    static void Fail(Vehicle v, RouteFailure why)
    {
        if (why == RouteFailure.NoWay && VehicleDeckRoutes.Closer(v)) return;

        v.Route.Set(null);
        v.Route.Failure = why;
    }

    /// <summary>
    /// A water search for <paramref name="v"/>, on a worker unless synchronous, until its answer is no longer waited for
    /// (<see cref="VehicleRoute.Request"/>). A convoy's way is its deepest and widest member's.
    /// </summary>
    void AskWater(Vehicle v, System.Numerics.Vector3 goal, IReadOnlyList<Vehicle> vehicles)
    {
        var route = v.Route;
        long id = -Interlocked.Increment(ref _waterIds);
        var from = v.Position;
        var hold = HoldOf(v);
        bool own = v.Route.Chase is not null;   // its way to its place in a column: its own water, to a point in the water
        foreach (var other in vehicles)
        {
            if (own || other == v || v.Convoy == 0 || other.Convoy != v.Convoy || other.Definition.Medium != VehicleMedium.Water) continue;

            var theirs = HoldOf(other);
            hold = new WaterPaths.Hold(MathF.Max(hold.Depth, theirs.Depth), MathF.Max(hold.Clearance, theirs.Clearance), MathF.Max(hold.Top, theirs.Top), MathF.Max(hold.Turn, theirs.Turn));
        }

        // The hulls that lie still with nowhere to go, or until their turn in a column comes or their steam is up, are closed water (those under way are kept clear of as they come, HullEvasion).
        // So are its own convoy's that have not set off yet: they leave one at a time, and the convoy's route is laid before any of them waits.
        var blocks = new List<WaterPaths.Block>();
        foreach (var other in vehicles)
        {
            if (other == v || other.Definition.Medium != VehicleMedium.Water || other.Carrier is not null) continue;
            bool fellow = v.Convoy != 0 && other.Convoy == v.Convoy;
            if (other.Route.Goal is not null && !other.Route.Lying && !other.Awaits && !fellow || other.GroundSpeed >= ParkedSpeed) continue;

            var size = other.Definition.Size;
            int count = Math.Max(1, (int)MathF.Ceiling(size.Z / size.X));
            for (int k = 0; k < count; k++)
                blocks.Add(new WaterPaths.Block(Flat(other.Position) + Flat(other.Forward) * (count == 1 ? 0 : (k / (float)(count - 1) - 0.5f) * (size.Z - size.X)), size.X / 2));
        }

        bool beaches = !own && v.Definition.Hull is { Beaches: true };
        var terrain = Terrain;
        route.Request = id;
        bool Cancelled() => _disposed || Volatile.Read(ref route.Request) != id;
        void Search()
        {
            IReadOnlyList<System.Numerics.Vector3> path = [];
            try
            {
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
                path = Beached(WaterPaths.Find(terrain.Chart(), (x, z) => SeaBed(terrain, x, z), buildings, from, goal, hold, beaches, blocks, Cancelled), goal, beaches);
                RouteTrace.Write($"water-path from {from} to {goal} depth {hold.Depth:0.#} clearance {hold.Clearance:0.#}: {path.Count} points in {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms{(Cancelled() ? ", dropped" : "")}");
            }
            catch (Exception e)
            {
                if (!_disposed) Console.Error.WriteLine($"vehicles  water search failed: {e}");
            }

            _water.Enqueue((id, path));
        }

        if (synchronous) Search();
        else Task.Run(Search);
    }

    /// <summary>
    /// A water path that, for a hull that <paramref name="beaches"/>, goes on from its last open water to the goal itself (on land: the hull runs
    /// aground on the way, which ends the move); as found otherwise, or when none was.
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
    /// How deep <paramref name="v"/> floats as it is loaded (units): its draft by its mass over its design mass, no
    /// deeper than its body is high.
    /// </summary>
    public static float Draught(Vehicle v)
    {
        var d = v.Definition;
        return MathF.Min((d.Hull ?? new WaterHull()).Draft * v.Mass / MathF.Max(d.DesignMass, 1), d.Size.Y);
    }

    /// <summary>
    /// How much wider than its tightest turn a hull's bends are laid: its helm is not hard over all the way through one.
    /// </summary>
    const float EasyTurn = 1.8f;

    /// <summary>
    /// What <paramref name="v"/> needs of the water on its way, as it is loaded: its depth under the water and
    /// <see cref="HullMargin"/> + <see cref="DraftShare"/> of it more, its half width and <see cref="BeamShare"/> of its width +
    /// <see cref="BeamMargin"/> round its middle line, its body's height above the water, the radius it turns on.
    /// </summary>
    public static WaterPaths.Hold HoldOf(Vehicle v)
    {
        var d = v.Definition;
        float draught = Draught(v);
        // The radius it turns on at its own speed: its way through the water over the turn it holds there (HullDynamics.SteadyTurn).
        float speed = v.Attainable > 0 ? v.Attainable : d.TopSpeed;
        float rate = HullDynamics.SteadyTurn(d, v.Mass, speed);
        return new WaterPaths.Hold(draught * (1 + DraftShare) + HullMargin, d.Size.X * (0.5f + BeamShare) + BeamMargin, d.Size.Y - draught, EasyTurn * speed / MathF.Max(rate, 0.01f));
    }

    /// <summary>
    /// The terrain's height at a point at full resolution, for the columns' look at the water round them.
    /// </summary>
    public float TerrainAt(float x, float z) => SeaBed(Terrain, x, z);

    /// <summary>
    /// The bed under the water for the hulls' ways: the terrain, and past the world's edge deep open sea.
    /// </summary>
    static float SeaBed(FullTerrain terrain, float x, float z)
    {
        const float half = Meitou.Data.World.WorldLayout.HalfWorldSize;
        return MathF.Abs(x) > half || MathF.Abs(z) > half ? OpenSeaBed : terrain.HeightAt(x, z);
    }

    /// <summary>
    /// Hands each answer to the vehicle that asked for it: a water path (stale when the goal moved on since), or no goal when none was found for
    /// it; a ground vehicle's guide; a near search's way (<see cref="TakeNear"/>).
    /// </summary>
    public void Answer(IReadOnlyList<Vehicle> vehicles)
    {
        foreach (var map in _maps.Values) map.Refresh();

        while (_water.TryDequeue(out var water)) Take(vehicles, water.Id, water.Points);
        while (_near.TryDequeue(out var near))
            if (!TakeRejoin(vehicles, near.Id, near.Found)) TakeNear(vehicles, near.Id, near.Found);

        bool planned = false;
        while (_plans.TryDequeue(out var plan))
        {
            TakePlan(vehicles, plan.Id, plan.Goal, plan.Plan);
            planned = true;
        }

        // The collision kept for the plans goes once none is in the works.
        if (planned && !vehicles.Any(v => v.Route.PlanRequest != 0))
            foreach (var map in _maps.Values) map.PlansDone();

        // A plan the player called off: its vehicle's order ends, without a word.
        if (PlanProgress.Latest is { Cancelled: true } off)
        {
            PlanProgress.Latest = null;
            if (vehicles.FirstOrDefault(v => v.Id == off.Vehicle) is { } v && v.Route.PlanRequest != 0) Fail(v, RouteFailure.Cancelled);
        }

        // The map shows a finished plan while its vehicle drives it.
        if (PlanProgress.Latest is { Done: true } shown && !vehicles.Any(v => v.Id == shown.Vehicle && (v.Route.PlanFor is not null || v.Route.Planned is not null))) PlanProgress.Latest = null;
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
            else if (current && ++route.Fails < MaxFails) RouteTrace.NearFail(v, route.NearTarget, route.Fails);
            else if (current)
            {
                Console.Error.WriteLine($"vehicles  {v.Definition.Id} {v.Id.Value}: no way on from {v.Position} to {route.Goal}; it stops");
                RouteTrace.GiveUp(v, "near searches found no way");
                Fail(v, RouteFailure.NoWay);
            }
        }
    }

    static System.Numerics.Vector2 Flat(System.Numerics.Vector3 p) => new(p.X, p.Z);

    static void Take(IReadOnlyList<Vehicle> vehicles, long id, IReadOnlyList<System.Numerics.Vector3> points)
    {
        foreach (var v in vehicles)
        {
            if (v.Route.Request != id) continue;

            var route = v.Route;
            bool current = route.Asked == route.Goal;
            if (points.Count > 0)
            {
                (route.Path, route.Next, route.Request, route.Stale, route.Partial, route.Beyond, route.Costs) = (points, 0, 0, !current, false, 0, []);

                // Its headway is measured along this path from here on (until now: straight to the goal, which is shorter).
                (route.Best, route.SinceBest) = (float.MaxValue, 0);
            }
            else if (!current) route.Request = 0;   // an earlier goal's search found none: this goal is asked next
            else if (route.Lenient) route.Arrive(v);   // a column's station: it stays where it is and goes on with the column
            else
            {
                Console.Error.WriteLine($"vehicles  {v.Definition.Id} {v.Id.Value}: no path from {v.Position} to {route.Goal}; it stops");
                Fail(v, RouteFailure.NoWay);
            }
        }
    }

    /// <summary>
    /// Set once the world is gone: a plan still running stops (its reads would go to a closed heightmap).
    /// </summary>
    volatile bool _disposed;

    public void Dispose()
    {
        _disposed = true;
        _terrain?.Dispose();
    }
}
