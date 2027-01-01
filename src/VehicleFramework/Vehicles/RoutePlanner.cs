using System.Numerics;
using Meitou.Simulation.Towns;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A ground vehicle's whole way to its goal, worked out before it sets off: stage after stage of a far search
/// (<see cref="CoarsePaths"/>) toward the point its reach along the navmesh's guide, each driven ahead with the near search
/// (<see cref="FarCheck"/>) from where the last one ended, then one near search to the goal itself. The answer is the points the driver
/// follows as they are; no way to the goal is an answer too, and the vehicle does not set off. It waits for ground whose collision is
/// still being read. Pure reads; safe on any thread, and long (seconds for a trip of kilometres).
/// </summary>
internal static class RoutePlanner
{
    /// <summary>
    /// The stages a plan has at most.
    /// </summary>
    const int MaxStages = 400;
    /// <summary>
    /// How near the goal a plan that cannot reach it may end and still count (units: a goal in a rock, on a roof).
    /// </summary>
    const float NearGoal = 500;
    /// <summary>
    /// How near the goal as given one that draws goes to the water from where it stands (units; <see cref="Ask.Water"/>): a click far out on a lake lies
    /// farther off than the bank by it.
    /// </summary>
    const float NearWater = 1000;
    /// <summary>
    /// How long a stage waits for ground to be read between tries (ms), how many tries, and the patches of closed ground kept.
    /// </summary>
    const int WaitMillis = 250, MaxWaits = 480, MaxBarriers = 64;

    /// <summary>
    /// What a plan is asked with: from where, heading where, to which goal, the navmesh's guide there (empty: none), the body's half width
    /// and turning circle, the steepest ground it drives up by ground type, the level's roads and the patches closed for it.
    /// </summary>
    public sealed record Ask(Vector3 From, Vector2 Forward, Vector3 Goal, float HalfWidth, float Turn, float[] Climb,
        RoadNetwork? Roads, IReadOnlyList<GroundPaths.Block> Blocks)
    {
        /// <summary>
        /// The vehicle's top speed (units per second) and its body's length (units): what a plan's driving time is worked out with.
        /// </summary>
        public float TopSpeed { get; init; } = 160;
        public float Length { get; init; } = 40;
        /// <summary>
        /// The even ground the vehicle (its whole convoy) needs round where it ends (units; <see cref="GoalFit"/>).
        /// </summary>
        public float Room { get; init; } = 30;
        /// <summary>
        /// The radius of the vehicle's tightest turn (units): the way's turns are ones it drives.
        /// </summary>
        public float Circle { get; init; }
        /// <summary>
        /// The spots the others sent with it go to (each its own): no place for its end (<see cref="GoalFit"/>).
        /// </summary>
        public IReadOnlyList<GroundPaths.Block> Taken { get; init; } = [];
        /// <summary>
        /// Whether the goal is kept as given (<see cref="VehicleRoute.Placed"/>).
        /// </summary>
        public bool Placed { get; init; }
        /// <summary>
        /// The goal as given to one that draws water (<see cref="VehicleWater.Draws"/>, all of its convoy; null: another): from where its way ends it goes on
        /// to the water there (<see cref="ToWater"/>).
        /// </summary>
        public Vector3? Water { get; init; }
        /// <summary>
        /// The steepest the ground may lean across the way (<see cref="GroundPaths.Ask.Tilt"/>).
        /// </summary>
        public float? Tilt { get; init; }
        /// <summary>
        /// The real seconds the plan may take: then the best way there is by then is taken, or it is given up (<see cref="Plan.OutOfTime"/>).
        /// Not held to where nothing is waited for (a synchronous world, whose outcome may not hang on the clock).
        /// </summary>
        public float Limit { get; init; } = float.PositiveInfinity;
    }

    /// <summary>
    /// How far along the way across the world past where a stage stopped the ground is closed for the next one and how far round
    /// (units; twice as far round each time it stops near there again), how near its target a stage must get, and how far back along what is driven a candidate takes up a new way across the world from
    /// (units, from where the two ways part: room to turn onto the new one), and how far beside the old way the new one still counts
    /// as the same.
    /// </summary>
    const float TripBarrierAhead = 250, TripBarrierRadius = 450, StageShort = 400, BranchBack = 600, BesideWay = 2.5f * TripPaths.Cell;
    /// <summary>
    /// How far short of the start and the goal a closed patch of the way across the world ends (units).
    /// </summary>
    const float BarrierMargin = 2 * TripPaths.Cell;

    /// <summary>
    /// What a plan's candidates share: when one last got farther.
    /// </summary>
    sealed class Watch
    {
        long _advanced = System.Diagnostics.Stopwatch.GetTimestamp();

        public void Advance() => Volatile.Write(ref _advanced, System.Diagnostics.Stopwatch.GetTimestamp());

        public double Still => System.Diagnostics.Stopwatch.GetElapsedTime(Volatile.Read(ref _advanced)).TotalSeconds;
    }

    /// <summary>
    /// A plan: the way's points from the vehicle on with each one's ground cost, whether it ends at the goal (or as near as the ground
    /// lets it), why not (empty: it does), and for diagnostics its stages and its time.
    /// </summary>
    public sealed record Plan(IReadOnlyList<Vector3> Points, IReadOnlyList<float> Costs, bool Reached, string Why, int Stages, double Millis)
    {
        /// <summary>
        /// Diagnostics (<see cref="RouteTrace"/>): a line per stage, and where the plan ended when it did not reach the goal.
        /// </summary>
        public IReadOnlyList<string> Log { get; init; } = [];
        public Vector3? FailedAt { get; init; }
        /// <summary>
        /// The driving time it is taken for (s), the share of it over hard ground (steep, wet, bumpy), and the two as the one number
        /// the candidates are compared by (the least is taken).
        /// </summary>
        public float Seconds { get; init; }
        public float Risk { get; init; }
        public float Score { get; init; } = float.MaxValue;
        /// <summary>
        /// Whether it does not reach the goal because its time was up (<see cref="Ask.Limit"/>).
        /// </summary>
        public bool OutOfTime { get; init; }
    }

    /// <summary>
    /// The plan <paramref name="ask"/> asks for; given up once <paramref name="cancelled"/> (the goal changed) or out of time. <paramref name="wait"/>:
    /// whether ground not read yet is waited for (false: none ever is, the synchronous world).
    /// </summary>
    public static Plan Find(TripPaths.Map world, CoarsePaths.Map coarse, GroundMap fine, Ask ask, Func<bool> cancelled, bool wait, int workers = 1,
        PlanProgress? progress = null)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();

        // Where it really heads: the goal, or the nearest spot round it the vehicle fits on.
        var given = ask.Goal;
        bool patient = GroundMap.Patient;
        GroundMap.Patient = wait;
        try
        {
            if (!ask.Placed) ask = ask with { Goal = GoalFit.Find(fine, given, ask.Room, ask.Climb, [.. ask.Blocks, .. ask.Taken], ask.From) };
            // The water near by is gone to from where it stands: the dry ground nearest the goal may be across it.
            List<Vector3> way = [ask.From];
            if (ask.Water is { } water && Vector2.Distance(Flat(ask.From), Flat(water)) <= NearWater && ToWater(fine, ask, water, way, [1], wait)) ask = ask with { Goal = way[^1] };
        }
        finally
        {
            GroundMap.Patient = patient;
        }

        progress?.MoveGoal(ask.Goal);
        string moved = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"goal {At(given)} fitted to {At(ask.Goal)} ({Vector2.Distance(Flat(given), Flat(ask.Goal)):0} units off, room {ask.Room:0}) in {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");
        int count = Math.Clamp(workers, 1, MostCandidates);
        progress?.Start(count);
        var plans = new Plan?[count];
        var watch = new Watch();
        bool stop = false;
        var outer = cancelled;
        float limit = wait ? ask.Limit : float.PositiveInfinity;
        bool Late() => System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds >= limit;
        cancelled = () => Volatile.Read(ref stop) || Late() || outer();
        // No way across the world leads to a goal shut in: its searches only look for the nearest place to it.
        bool shut = fine.Feet is { } feet && TripPaths.Shut(world, ask.From, ask.Goal, ask.Climb, feet);
        void Run(int k, TripPaths.Found way, HashSet<(int X, int Z)> before)
        {
            // The host keeps the collision of 24 zones at a time besides the loaded ones, and one candidate driving ahead asks for up to
            // a dozen (its window's, and its far search's along a stage): more than two at once, each somewhere else, make the host
            // read the same zones over and over and all of them wait (three took four times as long each).
            while (!s_driving.Wait(PollMillis))
                if (cancelled()) return;

            try
            {
                plans[k] = One(world, coarse, fine, ask, way, shut, before, k, progress, watch, cancelled, wait);
            }
            catch (ObjectDisposedException) when (outer())
            {
                // A load in the middle of the plan: its world is gone, and the heightmap closed with it.
            }
            catch (Exception e)
            {
                // On a thread of its own a fault would end the game: the candidate is lost, the others go on.
                Console.Error.WriteLine($"vehicles  route plan candidate {k} failed: {e}");
            }
            finally
            {
                s_driving.Release();
            }
        }

        // Each candidate's way across the world is looked for in turn, over ground the earlier ones did not take where the ground offers
        // any (their cells and the cells beside them cost more), and driven ahead from the moment it is found, on a thread of its own
        // below the game's in priority (one after the other when there is one worker).
        var threads = new List<Thread>();
        var ways = new List<string>();
        var taken = new HashSet<(int X, int Z)>();
        int budget = shut ? MinBudget : FirstBudget;
        for (int k = 0; k < count && !cancelled(); k++)
        {
            int candidate = k;
            var before = new HashSet<(int X, int Z)>(taken);
            var way = TripPaths.Find(world, ask.From, ask.Goal, ask.Climb, [], cancelled, before, budget,
                progress is null ? null : reach => progress.Probe(candidate, reach), fine.Feet);
            progress?.Probe(k, null);
            ways.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"way {k}: found at {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds:0.0}s reached={way.Reached} cells-worked-out={way.Expanded}"));
            if (way.Points.Count < 2 || k > 0 && !way.Reached) break;

            var cells = way.Points.Select(TripPaths.CellOf).ToList();
            if (k > 0 && cells.Count(taken.Contains) > SameWay * cells.Count) break;
            if (k == 0) budget = Budget(way, shut);

            foreach (var (x, z) in cells)
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++) taken.Add((x + dx, z + dz));

            progress?.Way(k, way.Points);
            if (workers <= 1)
            {
                Run(k, way, before);
                continue;
            }

            var thread = new Thread(() => Run(candidate, way, before)) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = $"vehicle plan {k}" };
            threads.Add(thread);
            thread.Start();
        }

        // The candidates run until they end by themselves, or there are enough of them at the goal (fewer do once the plan took
        // long), or the plan is given up: nothing got any farther for too long, or its time is up.
        string gaveUp = "";
        while (threads.Any(t => t.IsAlive))
        {
            Thread.Sleep(PollMillis);
            if (Volatile.Read(ref stop)) continue;

            int there = plans.Count(p => p is { Reached: true });
            if (there >= Enough || there > 0 && System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds >= LongPlan) Volatile.Write(ref stop, true);
            else if (watch.Still > StandStill) gaveUp = $"no way got any farther for {StandStill:0} s";

            if (gaveUp.Length > 0) Volatile.Write(ref stop, true);
        }

        double millis = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        var log = new List<string>();
        int best = -1;
        for (int k = 0; k < plans.Length; k++)
        {
            if (plans[k] is not { } plan) continue;

            log.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"candidate {k}: reached={plan.Reached} why=\"{plan.Why}\" points={plan.Points.Count} length={FarCheck.Length(plan.Points):0} seconds={plan.Seconds:0} risk={plan.Risk:0.00} score={plan.Score:0} stages={plan.Stages} ms={plan.Millis:0}"));
            log.AddRange(plan.Log.Select(line => "  " + line));
            if (plan.Reached && (best < 0 || plan.Score < plans[best]!.Score)) best = k;
        }

        log.Add(moved);
        log.AddRange(ways);
        log.Add($"taken: candidate {best} of {plans.Length}, {workers} workers, {Driving} driving ahead at once");
        progress?.Finish(best, best >= 0 ? plans[best]!.Points : []);
        if (best >= 0 && ask.Water is not null) progress?.MoveGoal(plans[best]!.Points[^1]);
        if (best >= 0) return plans[best]! with { Log = log, Millis = millis };

        // None reached: the one that got farthest tells why.
        bool late = Late();
        if (late) gaveUp = $"no way found within {limit:0} s";
        var nearest = plans.Where(p => p is not null).OrderBy(p => Vector2.Distance(Flat(p!.Points[^1]), Flat(ask.Goal))).FirstOrDefault();
        return nearest is null
            ? new Plan([ask.From], [1], false, gaveUp.Length > 0 ? gaveUp : "no way across the world", 0, millis) { Log = log, FailedAt = ask.From, OutOfTime = late }
            : nearest with { Log = log, Millis = millis, Why = gaveUp.Length > 0 ? gaveUp : nearest.Why, OutOfTime = late };
    }

    /// <summary>
    /// The cells the first search across the world may work out, the floor of the others' budget and how many times what the first took it is.
    /// </summary>
    const int FirstBudget = 1_500_000, MinBudget = 200_000, BudgetFactor = 8;
    /// <summary>
    /// The milliseconds between two looks at the candidates' threads.
    /// </summary>
    const int PollMillis = 50;

    /// <summary>
    /// The cells another search for the same trip may work out: several times what the first took, and no fewer than a floor. A goal
    /// the closed patches cut off made a search work out the whole world, on every worker at once, for minutes and gigabytes. One
    /// <paramref name="shut"/> in has the floor.
    /// </summary>
    static int Budget(TripPaths.Found first, bool shut) => shut ? MinBudget : Math.Max(MinBudget, first.Expanded * BudgetFactor);

    /// <summary>
    /// How many candidates at the goal make the rest not worth waiting for, and from when on (s) one is enough.
    /// </summary>
    const int Enough = 3;
    const float LongPlan = 30;
    /// <summary>
    /// How many ways of a candidate may end nowhere before it is given up, and how long no candidate may get any farther before the
    /// plan is (s).
    /// </summary>
    const int MostDeadEnds = 10;
    const float StandStill = 60;

    /// <summary>
    /// How many candidates drive ahead at a time, over all plans.
    /// </summary>
    static readonly int Driving = int.TryParse(Environment.GetEnvironmentVariable("VEHICLE_PLAN_DRIVING"), out int driving) && driving > 0 ? driving : 6;
    /// <summary>
    /// The candidates of a plan at most: more are cut off by the time the first ones are there anyway.
    /// </summary>
    static readonly int MostCandidates = int.TryParse(Environment.GetEnvironmentVariable("VEHICLE_PLAN_CANDIDATES"), out int most) && most > 0 ? most : 6;
    static readonly SemaphoreSlim s_driving = new(Driving, Driving);

    /// <summary>
    /// How much of a way's cells others took already makes it no new candidate.
    /// </summary>
    const float SameWay = 0.85f;

    /// <summary>
    /// One candidate's plan: <paramref name="first"/> driven stage by stage, and where a stage stops, another way across the world
    /// round that (keeping off what the candidates before it took, <paramref name="taken"/>), driven on from where it leaves the last
    /// one: what is driven up to there stays.
    /// </summary>
    static Plan One(TripPaths.Map world, CoarsePaths.Map coarse, GroundMap fine, Ask ask, TripPaths.Found first, bool shut, HashSet<(int X, int Z)> taken, int index,
        PlanProgress? progress, Watch watch, Func<bool> cancelled, bool wait)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        PlanClock.Reset();
        GroundMap.Patient = wait;
        var log = new List<string>();
        var barriers = new List<(Vector2 At, float Radius)>();
        var tripBarriers = new List<(Vector2 At, float Radius)>();
        var deadEnds = new List<(Vector2 At, float Radius)>();
        var points = new List<Vector3> { ask.From };
        var costs = new List<float> { 1 };
        int stages = 0;

        Plan Done(bool reached, string why)
        {
            bool draws = reached && ask.Water is { } water && (GoalFit.Drinks(fine, points[^1].X, points[^1].Z, ask.HalfWidth) || ToWater(fine, ask, water, points, costs, wait));
            int before = points.Count;
            if (reached)
            {
                Straighten(points, costs);
                int straightened = points.Count;
                Pull(fine, ask, points, costs);
                log.Add($"straightened {before} points to {straightened}, pulled straight to {points.Count}");
                if (draws) Land(fine, ask, points, costs);
            }
            else if (!why.StartsWith("cancelled", StringComparison.Ordinal)) progress?.Fail(index);

            if (reached) progress?.Reach(index, points);

            log.Add(PlanClock.Report());
            var (seconds, risk) = reached ? Drive(ask, fine.Feet, points, costs) : (0, 0);
            return new(points, costs, reached, why, stages, System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds)
            {
                Log = log,
                FailedAt = reached ? null : points[^1],
                Seconds = seconds,
                Risk = risk,
                Score = reached ? seconds * (1 + RiskWeight * risk) : float.MaxValue,
            };
        }

        // A walker's: whether it goes along its ways in short stages, and the nearest place to the goal it got to by any of them.
        bool closely = false;
        (List<Vector3> Points, List<float> Costs)? nearest = null;
        Plan Fail(string why)
        {
            if (nearest is not { } end) return Done(false, why);

            (points, costs) = end;
            return Done(true, "");
        }

        var way = first;
        float along = 0;
        for (int trip = 0; ; trip++)
        {
            if (cancelled()) return Done(false, "cancelled");

            log.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"trip {trip} reached={way.Reached} points={way.Points.Count} length={FarCheck.Length(way.Points):0} cells-worked-out={way.Expanded} closed-patches={tripBarriers.Count} kept-points={points.Count}"));
            if (way.Points.Count < 2) return Done(false, "no way across the world");

            var stopped = Stages(coarse, fine, ask, way.Points, points, costs, barriers, log, ref stages, along, ref closely, ref nearest, watch, cancelled, wait, out string why,
                progress is null ? null : driven => progress.Driven(index, driven));
            if (stopped is not { } at) return Done(why.Length == 0, why);

            // What stopped it lies ahead of where it got to: the way across the world is closed there, so the next one goes another
            // way; wider each time it stops near there again (it backs out of a pocket the cells do not show). Never over the start
            // or the goal.
            var end = Flat(at.End);
            float radius = TripBarrierRadius;
            foreach (var (was, round) in deadEnds)
                if (Vector2.Distance(was, end) <= round) radius = MathF.Max(radius, round * 2);

            deadEnds.Add((end, radius));
            if (deadEnds.Count >= MostDeadEnds) return Fail(why + "; too many ways ended nowhere");

            var closed = Ahead(way.Points, end);
            float room = MathF.Min(Vector2.Distance(closed, Flat(ask.From)), Vector2.Distance(closed, Flat(ask.Goal))) - BarrierMargin;
            tripBarriers.Add((closed, MathF.Min(radius, MathF.Max(0, room))));

            long worldClock = PlanClock.Start();
            var next = TripPaths.Find(world, ask.From, ask.Goal, ask.Climb, tripBarriers, cancelled, taken, Budget(first, shut), feet: fine.Feet);
            PlanClock.Stop(PlanClock.Work.World, worldClock);
            if (cancelled()) return Done(false, "cancelled");
            if (!next.Reached) return Fail(why + "; no other way across the world");

            (int keep, along) = Shared(way.Points, next.Points, points);
            var left = points.GetRange(keep - 1, points.Count - keep + 1);
            points.RemoveRange(keep, points.Count - keep);
            costs.RemoveRange(keep, costs.Count - keep);
            progress?.Branch(index, next.Points, points, left);
            watch.Advance();
            way = next;
        }
    }

    /// <summary>
    /// The point of the way across the world <see cref="TripBarrierAhead"/> past its point nearest <paramref name="end"/>.
    /// </summary>
    static Vector2 Ahead(List<Vector3> way, Vector2 end)
    {
        int nearest = 0;
        float best = float.MaxValue;
        for (int k = 0; k < way.Count; k++)
        {
            float distance = Vector2.DistanceSquared(Flat(way[k]), end);
            if (distance < best) (best, nearest) = (distance, k);
        }

        float along = 0;
        for (; nearest + 1 < way.Count && along < TripBarrierAhead; nearest++) along += Vector2.Distance(Flat(way[nearest]), Flat(way[nearest + 1]));

        return Flat(way[nearest]);
    }

    /// <summary>
    /// What a candidate keeps when its way across the world changes from <paramref name="old"/> to <paramref name="next"/>: how many of
    /// the points it has <paramref name="driven"/> (those up to <see cref="BranchBack"/> before the place the two ways part; at least
    /// the first), and how far along the new way it looks for its next target from.
    /// </summary>
    static (int Keep, float Along) Shared(List<Vector3> old, List<Vector3> next, List<Vector3> driven)
    {
        // The ways part where the new one first leaves the old one's side (the same ground by other cells is the same way).
        int same = 0;
        for (int from = 0; same < next.Count; same++)
        {
            int near = -1;
            for (int k = from; k < old.Count && near < 0; k++)
                if (Vector2.DistanceSquared(Flat(old[k]), Flat(next[same])) <= BesideWay * BesideWay) near = k;

            if (near < 0) break;

            from = near;
        }

        if (same < 2) return (1, 0);

        float length = 0;
        for (int k = 1; k < same; k++) length += Vector2.Distance(Flat(next[k - 1]), Flat(next[k]));

        var parting = Flat(next[same - 1]);
        int nearest = 0;
        float best = float.MaxValue;
        for (int k = 0; k < driven.Count; k++)
        {
            float distance = Vector2.DistanceSquared(Flat(driven[k]), parting);
            if (distance < best) (best, nearest) = (distance, k);
        }

        float back = 0;
        for (; nearest > 0 && back < BranchBack; nearest--) back += Vector2.Distance(Flat(driven[nearest]), Flat(driven[nearest - 1]));

        return (nearest + 1, MathF.Max(0, length - CoarsePaths.Reach));
    }

    /// <summary>
    /// How much a plan's share of hard ground counts against it: one all over hard ground is taken for that many times longer.
    /// </summary>
    const float RiskWeight = 2;
    /// <summary>
    /// The least speed a stretch is taken for (units per second), and the ground cost past flat that counts a stretch as wholly hard.
    /// </summary>
    const float LeastSpeed = 15, HardCost = 6;

    /// <summary>
    /// The time the driver takes for a path as it counts its speed (the top speed over the root of each stretch's ground cost, a walker's as its
    /// <paramref name="feet"/> take it, each bend at the speed its radius allows; s), and the share of its length over hard ground, each stretch
    /// by how hard.
    /// </summary>
    static (float Seconds, float Risk) Drive(Ask ask, WalkerFooting? feet, List<Vector3> points, List<float> costs)
    {
        float seconds = 0, hard = 0, total = 0, grip = VehicleDriver.CornerGrip * VehiclePhysics.Gravity;
        for (int k = 1; k < points.Count; k++)
        {
            float length = Vector2.Distance(Flat(points[k - 1]), Flat(points[k]));
            float speed = feet?.Pace(ask.TopSpeed, feet.Share(costs[k])) ?? ask.TopSpeed / MathF.Sqrt(MathF.Max(1, costs[k]));
            if (k + 1 < points.Count && VehicleDriver.BendRadius(Flat(points[k - 1]), Flat(points[k]), Flat(points[k + 1]), ask.Length) is { } radius)
                speed = MathF.Min(speed, MathF.Sqrt(grip * radius));

            seconds += length / MathF.Max(LeastSpeed, speed);
            hard += length * Math.Clamp((costs[k] - 1) / HardCost, 0, 1);
            total += length;
        }

        return (seconds, total > 0 ? hard / total : 0);
    }

    /// <summary>
    /// Drives the way across the world (<paramref name="guide"/>) stage by stage into <paramref name="points"/>. Null: done, with
    /// <paramref name="why"/> empty when it ends at the goal, else why it cannot; else where a stage stopped short and where it headed
    /// (another way across the world is worth trying). <paramref name="along"/>: how far along the guide its targets are looked for
    /// from (a candidate that goes on from what it has driven of another way). A walker, whose way round a ridge may be a long one, goes
    /// <paramref name="closely"/> along the guide once a stage stopped short: a far search sees no farther than its window, and what stops a short
    /// stage lies on the guide, where the next way is to go round it. <paramref name="nearest"/>: what it had driven where it first got near
    /// the goal without reaching it.
    /// </summary>
    static (Vector3 End, Vector3 Toward)? Stages(CoarsePaths.Map coarse, GroundMap fine, Ask ask, IReadOnlyList<Vector3> guide, List<Vector3> points,
        List<float> costs, List<(Vector2 At, float Radius)> barriers, List<string> log, ref int stages, float along, ref bool closely,
        ref (List<Vector3> Points, List<float> Costs)? nearest, Watch watch, Func<bool> cancelled, bool wait, out string why, Action<List<Vector3>>? driven = null)
    {
        var check = new FarCheck.Ask(ask.HalfWidth, ask.Blocks, ask.Climb)
        {
            Roads = ask.Roads,
            Tilt = ask.Tilt,
            Driven = partial =>
            {
                watch.Advance();
                driven?.Invoke([.. points, .. partial.Skip(1)]);
            },
            Cancelled = cancelled,
            Turn = ask.Circle,
        };
        int waits = 0, sure = points.Count;
        bool lastTried = false, walker = fine.Feet is not null;
        why = "";
        void Closely(ref bool closely)
        {
            (closely, lastTried) = (true, false);
            points.RemoveRange(sure, points.Count - sure);
            costs.RemoveRange(sure, costs.Count - sure);
        }

        for (int stage = 0; stage < MaxStages;)
        {
            if (cancelled())
            {
                why = "cancelled";
                return null;
            }

            var from = points[^1];
            float left = Vector2.Distance(Flat(from), Flat(ask.Goal));
            var target = Target(ask, closely, guide, from, ref along, out float place);

            // Within a near search's reach: the last leg, to the goal itself. When it finds no way there, one more far stage goes round.
            if (left <= GroundPaths.Reach && !lastTried && target == ask.Goal)
            {
                var last = GroundPaths.Find(fine, new GroundPaths.Ask(from, Heading(points, ask.Forward), ask.Goal, true, null, ask.HalfWidth,
                    ask.Circle, ask.Blocks) { Climb = ask.Climb, Roads = ask.Roads, Tilt = ask.Tilt });
                if (!last.Whole && wait && waits++ < MaxWaits)
                {
                    Sleep();
                    continue;
                }

                bool near = left <= NearGoal && points.Count > 1;
                if (last.Final) Add(points, costs, last.Points, last.Costs);
                if (last.Final || near && (!walker || closely)) return null;

                if (near) nearest ??= ([.. points], [.. costs]);
                if (walker && !closely && points.Count > 1) Closely(ref closely);
                else lastTried = true;

                stage++;
                continue;
            }

            var found = CoarsePaths.Find(coarse, fine, from, target, barriers, null, check with { Forward = Heading(points, ask.Forward) });
            if (found.Unread)
            {
                if (!wait || waits++ >= MaxWaits)
                {
                    why = $"the ground round {At(from)} could not be read";
                    return null;
                }

                Sleep();
                continue;
            }

            stages++;
            stage++;
            barriers.AddRange(found.Barriers);
            if (barriers.Count > MaxBarriers) barriers.RemoveRange(0, barriers.Count - MaxBarriers);

            var end = found.DrivenPoints.Count > 1 ? found.DrivenPoints[^1] : from;
            bool there = found.Reached && found.DrivenPoints.Count > 1 && Vector2.Distance(Flat(end), Flat(found.Points[^1])) <= StageShort;
            // A walker's fine cells may lead on where the far ones of a slope are closed: to a goal on it, or past a point of the guide.
            there |= walker && !lastTried && found.DrivenPoints.Count > 1 && Vector2.Distance(Flat(end), Flat(target)) <= (target == ask.Goal ? GroundPaths.Reach : StageShort);
            if (RouteTrace.On)
            {
                log.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"  stage {stage - 1} from={At(from)} target={At(target)} far-reached={found.Reached} far-length={FarCheck.Length(found.Points):0} driven={found.Driven:0} driven-end={At(end)} there={there} searches={found.Legs} new-barriers={string.Join(" ", found.Barriers.Select(b => $"({b.At.X:0},{b.At.Y:0})r{b.Radius:0}"))} ms={found.Millis:0}"));
            }

            Add(points, costs, found.DrivenPoints, found.DrivenCosts);
            driven?.Invoke(points);
            if (found.DrivenPoints.Count > 1) watch.Advance();
            if (!there && walker && !closely)
            {
                Closely(ref closely);
                continue;
            }

            if (!there)
            {
                why = $"no way on from {At(end)}";
                return (end, target);
            }

            lastTried = false;
            if (target == ask.Goal) continue;

            sure = points.Count;
            if (closely) along = MathF.Max(along, place - StageShort);
        }

        why = "too long a way";
        return null;
    }

    /// <summary>
    /// How far a point may lie off the line between the points kept either side of it and be dropped (units: well within the room the
    /// searches keep round the body), and how many points one line may replace.
    /// </summary>
    const float StraightWithin = 5;
    const int StraightMost = 40;

    /// <summary>
    /// Drops the points that lie within <see cref="StraightWithin"/> of the line between their neighbours kept: the way is stitched
    /// from many short searches, and where two meet it kinks a little; the driver brakes for each kink as for a bend, the harder the
    /// shorter the legs (a car crawled through flat swamp at 10 km/h). A point kept takes the worst ground cost of those dropped
    /// before it.
    /// </summary>
    static void Straighten(List<Vector3> points, List<float> costs)
    {
        var kept = new List<Vector3> { points[0] };
        var keptCosts = new List<float> { costs[0] };
        int from = 0;
        while (from < points.Count - 1)
        {
            int to = from + 1;
            for (int far = from + 2; far < points.Count && far <= from + StraightMost; far++)
            {
                if (!Straight(points, from, far)) break;

                to = far;
            }

            float worst = 1;
            for (int k = from + 1; k <= to; k++) worst = MathF.Max(worst, costs[k]);

            kept.Add(points[to]);
            keptCosts.Add(worst);
            from = to;
        }

        points.Clear();
        points.AddRange(kept);
        costs.Clear();
        costs.AddRange(keptCosts);
    }

    /// <summary>
    /// Whether every point between two lies within <see cref="StraightWithin"/> of the line between them.
    /// </summary>
    static bool Straight(List<Vector3> points, int from, int to)
    {
        Vector2 a = Flat(points[from]), b = Flat(points[to]);
        float length = Vector2.DistanceSquared(a, b);
        for (int k = from + 1; k < to; k++)
        {
            var p = Flat(points[k]);
            float t = length > 0 ? Math.Clamp(Vector2.Dot(p - a, b - a) / length, 0, 1) : 0;
            if (Vector2.Distance(p, Vector2.Lerp(a, b, t)) > StraightWithin) return false;
        }

        return true;
    }

    /// <summary>
    /// How long a straight line may replace a stretch of the way (units), how many points it may skip, how far apart it is looked at
    /// (units: a cell), the room kept round the body past its half width as the near search keeps it, and over how many samples a
    /// climb is measured (three cells, as the near search's).
    /// </summary>
    const float PullMost = 2000, PullStep = GroundMap.Cell, PullMargin = 12;
    /// <summary>
    /// How much dearer than the stretch it replaces a cell of a straight line may be (a share).
    /// </summary>
    const float CostSlack = 1.05f;
    const int PullPoints = 60, PullBase = 3;

    /// <summary>
    /// Pulls the way straight where the ground allows: each point is joined to the farthest later one a straight line reaches with the
    /// body's width and its room clear of closed ground, over ground costing no more than the stretch it replaces, none of it steeper
    /// than the vehicle drives up, no climb along it past its limit, none leaning across it more than the searches allow (<see cref="Ask.Tilt"/>)
    /// and no patch closed for the plan in its way (a parked vehicle). A way found on a grid weaves in steps of 45 degrees over open
    /// ground, and the driver brakes for each step (bends held a car to a third of its speed across a flat swamp).
    /// </summary>
    internal static void Pull(GroundMap fine, Ask ask, List<Vector3> points, List<float> costs)
    {
        var kept = new List<Vector3> { points[0] };
        var keptCosts = new List<float> { costs[0] };
        int from = 0;
        while (from < points.Count - 1)
        {
            int to = from + 1;
            float worst = MathF.Max(1, costs[to]), cost = worst;
            for (int far = from + 2; far < points.Count && far <= from + PullPoints; far++)
            {
                worst = MathF.Max(worst, costs[far]);
                if (Vector2.Distance(Flat(points[from]), Flat(points[far])) > PullMost) break;
                if (Clear(fine, ask, points[from], points[far], worst)) (to, cost) = (far, worst);
            }

            if (to == from + 1) cost = costs[to];

            kept.Add(points[to]);
            keptCosts.Add(cost);
            from = to;
        }

        points.Clear();
        points.AddRange(kept);
        costs.Clear();
        costs.AddRange(keptCosts);
    }

    /// <summary>
    /// Whether the body drives the straight line from <paramref name="a"/> to <paramref name="b"/> (<see cref="Pull"/>'s rules), over
    /// ground costing no more than <paramref name="worst"/>. A walker's map holds its rule for slopes in its closed cells, and those closed for its
    /// feet alone (<see cref="GroundMap.CellAt"/>) may lie beside the line.
    /// </summary>
    static bool Clear(GroundMap fine, Ask ask, Vector3 a, Vector3 b, float worst)
    {
        Vector2 start = Flat(a), way = Flat(b) - start;
        float length = way.Length();
        if (length < PullStep) return true;

        var along = way / length;
        foreach (var block in ask.Blocks)
        {
            // The room the searches keep from a closed patch; one only dearer (a way another is about to drive) is kept off by its own radius.
            float keep = block.Cost > 1 ? block.Radius : block.Radius + ask.HalfWidth + PullMargin;
            var nearest = start + along * Math.Clamp(Vector2.Dot(block.At - start, along), 0, length);
            if (Vector2.DistanceSquared(nearest, block.At) < keep * keep) return false;
        }

        var across = new Vector2(-along.Y, along.X);
        int steps = (int)MathF.Ceiling(length / PullStep), room = (int)MathF.Ceiling((ask.HalfWidth + PullMargin) / GroundMap.Cell);
        Span<float> heights = stackalloc float[PullBase + 1];
        for (int i = 0; i <= steps; i++)
        {
            var p = start + along * MathF.Min(length, i * PullStep);

            // The body's width and its room: every cell across the line here is open.
            for (int k = -room; k <= room; k++)
            {
                var side = p + across * (k * GroundMap.Cell);
                var beside = fine.CellAt(GroundMap.CellOf(side.X), GroundMap.CellOf(side.Y));
                if (beside.Cost == GroundMap.Closed && (k == 0 || !beside.Sheer)) return false;
            }

            int x = GroundMap.CellOf(p.X), z = GroundMap.CellOf(p.Y);
            var cell = fine.CellAt(x, z);
            if (cell.Cost / GroundMap.Unit > worst * CostSlack) return false;
            if (fine.Feet is not null) continue;

            // Ground steeper than it drives up, whichever way it falls; and the climb along the line over the last cells.
            float limit = ask.Climb[cell.Type];
            float fallX = (fine.CellAt(x + 1, z).Height - fine.CellAt(x - 1, z).Height) / (2 * GroundMap.Cell);
            float fallZ = (fine.CellAt(x, z + 1).Height - fine.CellAt(x, z - 1).Height) / (2 * GroundMap.Cell);
            if (fallX * fallX + fallZ * fallZ > limit * limit) return false;
            if (ask.Tilt is { } tilt && MathF.Abs(fallX * along.Y - fallZ * along.X) > tilt) return false;

            int back = Math.Min(i, PullBase);
            if (back > 0 && (cell.Height - heights[(i - back) % (PullBase + 1)]) / (back * PullStep) > limit) return false;

            heights[i % (PullBase + 1)] = cell.Height;
        }

        return true;
    }

    /// <summary>
    /// Leads the way of one that draws water on from its end to where it can at the goal as given (<see cref="GoalFit.Shore"/>), turned off to there as
    /// soon as a near search gets that far. False: it ends where any other's does.
    /// </summary>
    static bool ToWater(GroundMap fine, Ask ask, Vector3 goal, List<Vector3> points, List<float> costs, bool wait)
    {
        if (GoalFit.Shore(fine, goal, points[^1], ask.Room, ask.Climb, [.. ask.Blocks, .. ask.Taken], ask.HalfWidth) is not { } spot) return false;

        int near = points.FindIndex(p => Vector2.Distance(Flat(p), Flat(spot)) <= GroundPaths.Reach);
        foreach (int at in near < 0 || near == points.Count - 1 ? (int[])[points.Count - 1] : [near, points.Count - 1])
        {
            var search = new GroundPaths.Ask(points[at], Heading(points[..(at + 1)], ask.Forward), spot, true, null, ask.HalfWidth, ask.Circle, ask.Blocks) { Climb = ask.Climb, Roads = ask.Roads, Tilt = ask.Tilt };
            var way = GroundPaths.Find(fine, search);
            for (int waits = 0; !way.Whole && wait && waits < MaxWaits; waits++)
            {
                Sleep();
                way = GroundPaths.Find(fine, search);
            }

            if (!way.Final || Vector2.Distance(Flat(way.Points[^1]), Flat(spot)) > 1) continue;

            points.RemoveRange(at + 1, points.Count - at - 1);
            costs.RemoveRange(at + 1, costs.Count - at - 1);
            Add(points, costs, way.Points, way.Costs);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Ends the way of one that goes to the water to draw it at the first spot for that (<see cref="GoalFit.Drinks"/>) after its last dry ground:
    /// the less of it stands in the water, the surer it comes out again.
    /// </summary>
    static void Land(GroundMap fine, Ask ask, List<Vector3> points, List<float> costs)
    {
        const float Step = GroundMap.Cell / 4;
        (int At, Vector3 Spot)? first = null;
        for (int k = points.Count - 1; k > 0; k--)
        {
            Vector2 a = Flat(points[k]), b = Flat(points[k - 1]);
            float length = Vector2.Distance(a, b);
            for (float far = 0; far < length; far += Step)
            {
                var p = Vector2.Lerp(a, b, far / length);
                float height = fine.Height(p.X, p.Y);
                if (height >= Meitou.Data.World.WorldWater.Height)
                {
                    k = 0;
                    break;
                }

                if (GoalFit.Drinks(fine, p.X, p.Y, ask.HalfWidth)) first = (k, new Vector3(p.X, height, p.Y));
            }
        }

        if (first is not var (at, spot)) return;

        points.RemoveRange(at, points.Count - at);
        costs.RemoveRange(at + 1, costs.Count - at - 1);
        points.Add(spot);
    }

    static void Sleep()
    {
        long clock = PlanClock.Start();
        Thread.Sleep(WaitMillis);
        PlanClock.Stop(PlanClock.Work.Waiting, clock);
        PlanClock.Count(PlanClock.Waits);
    }

    /// <summary>
    /// Adds a stage's points (but its first, where the last one ended) and their costs.
    /// </summary>
    static void Add(List<Vector3> points, List<float> costs, IReadOnlyList<Vector3> more, IReadOnlyList<float> moreCosts)
    {
        for (int k = 1; k < more.Count; k++)
        {
            points.Add(more[k]);
            costs.Add(k < moreCosts.Count ? moreCosts[k] : 1);
        }
    }

    /// <summary>
    /// The squared length (units) of a way's last stretch under which it has no heading.
    /// </summary>
    const float NoHeading = 1e-6f;

    /// <summary>
    /// Where the way heads at its end: along its last stretch, or <paramref name="start"/> while it has none.
    /// </summary>
    static Vector2 Heading(List<Vector3> points, Vector2 start)
    {
        if (points.Count < 2) return start;

        var way = Flat(points[^1]) - Flat(points[^2]);
        return way.LengthSquared() > NoHeading ? Vector2.Normalize(way) : start;
    }

    /// <summary>
    /// How many far searches' reaches past its place the scan along the guide goes on for a nearer one.
    /// </summary>
    const float ScanReaches = 3;

    /// <summary>
    /// A stage's target from <paramref name="from"/>: the goal within a far search's reach or without a guide, else the point that reach
    /// along the guide past the place on it nearest <paramref name="from"/> (looked for from <paramref name="along"/> on: the way never
    /// turns back along the guide). <paramref name="closely"/>: the guide's point as far along as the search's window holds the way there however it
    /// winds (<see cref="CoarsePaths.Margin"/>). <paramref name="place"/>: how far along the guide it lies.
    /// </summary>
    static Vector3 Target(Ask ask, bool closely, IReadOnlyList<Vector3> guide, Vector3 from, ref float along, out float place)
    {
        place = 0;
        if (guide.Count < 2 || !closely && Vector2.Distance(Flat(from), Flat(ask.Goal)) <= CoarsePaths.Reach) return ask.Goal;

        float start = 0, best = float.MaxValue, at = along;
        for (int k = 0; k + 1 < guide.Count; k++)
        {
            Vector2 a = Flat(guide[k]), b = Flat(guide[k + 1]);
            float length = Vector2.Distance(a, b);
            if (start + length >= along && length > 0)
            {
                float t = Math.Clamp(Vector2.Dot(Flat(from) - a, b - a) / (length * length), 0, 1);
                float beside = MathF.Max(along, start + t * length);
                float distance = Vector2.Distance(Flat(from), Vector2.Lerp(a, b, (beside - start) / length));
                if (distance < best) (best, at) = (distance, beside);
            }

            start += length;
            if (start > along + ScanReaches * CoarsePaths.Reach) break;
        }

        along = at;
        float to = place = along + (closely ? CoarsePaths.Margin : CoarsePaths.Reach);
        for (int k = 0; k + 1 < guide.Count; k++)
        {
            float length = Vector2.Distance(Flat(guide[k]), Flat(guide[k + 1]));
            if (to <= length && length > 0) return Vector3.Lerp(guide[k], guide[k + 1], to / length);

            to -= length;
        }

        return ask.Goal;
    }

    static string At(Vector3 p) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"({p.X:0},{p.Z:0})");

    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
