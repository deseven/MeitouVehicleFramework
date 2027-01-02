using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Meitou.Simulation.Towns;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A ground vehicle's whole way to its goal, worked out before it sets off. Several ways across the world (<see cref="TripPaths"/>) are
/// tried side by side (<see cref="PlanCandidate"/>), each driven ahead: stage after stage of a far search (<see cref="CoarsePaths"/>)
/// toward the point its reach along that way, each driven ahead with the near search (<see cref="FarCheck"/>) from where the last one
/// ended, then one near search to the goal itself; the best of those that get there is pulled straight (<see cref="PathPull"/>). The answer
/// is the points the driver follows as they are; no way to the goal is an answer too, and the vehicle does not set off. It waits for ground
/// whose collision is still being read. Pure reads; safe on any thread, and long (seconds for a trip of kilometres).
/// </summary>
internal static class RoutePlanner
{
    /// <summary>
    /// How near the goal as given one that draws goes to the water from where it stands (units; <see cref="Ask.Water"/>): a click far out
    /// on a lake lies farther off than the bank by it.
    /// </summary>
    const float NearWater = 1000;
    /// <summary>
    /// What a plan is asked with: from where, heading where, to which goal, the body's half width, the steepest ground it drives up by ground type,
    /// the level's roads and the patches closed for it. What of that is a rule for every search of the plan is handed on in <see cref="Near"/> and
    /// <see cref="Far"/> alone.
    /// </summary>
    public sealed record Ask(Vector3 From, Vector2 Forward, Vector3 Goal, float HalfWidth, float[] Climb,
        RoadNetwork? Roads, IReadOnlyList<GroundPaths.Block> Blocks)
    {
        /// <summary>
        /// A near search of the plan, from <paramref name="from"/> heading <paramref name="forward"/> to where the plan or its way to the
        /// water ends.
        /// </summary>
        public GroundPaths.Ask Near(Vector3 from, Vector2 forward, Vector3 target) =>
            new(from, forward, target, true, null, HalfWidth, Circle, Blocks) { Climb = Climb, Roads = Roads, Tilt = Tilt, InOneGo = InOneGo, OrAny = OrAny };

        /// <summary>
        /// The near searches that drive a far search's way ahead.
        /// </summary>
        public FarCheck.Ask Far() => new(HalfWidth, Blocks, Climb) { Roads = Roads, Tilt = Tilt, Turn = Circle, InOneGo = InOneGo, OrAny = OrAny };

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
        /// Whether the way has no bend tighter than that (<see cref="GroundPaths.Ask.InOneGo"/>), or no more of them than it takes (<see cref="GroundPaths.Ask.OrAny"/>).
        /// </summary>
        public bool InOneGo { get; init; }
        public bool OrAny { get; init; }
        /// <summary>
        /// The spots the others sent with it go to (each its own): no place for its end (<see cref="GoalFit"/>).
        /// </summary>
        public IReadOnlyList<GroundPaths.Block> Taken { get; init; } = [];
        /// <summary>
        /// Whether the goal is kept as given (<see cref="VehicleRoute.Placed"/>).
        /// </summary>
        public bool Placed { get; init; }
        /// <summary>
        /// The goal as given to one that draws water (<see cref="VehicleWater.Draws"/>, all of its convoy; null: another): from where its
        /// way ends it goes on to the water there (<see cref="PlanCandidate.ToWater"/>).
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
    /// The plan <paramref name="ask"/> asks for; given up once <paramref name="cancelled"/> (the goal changed) or out of time.
    /// <paramref name="wait"/>: whether ground not read yet is waited for (false: none ever is, the synchronous world).
    /// </summary>
    public static Plan Find(TripPaths.Map world, CoarsePaths.Map coarse, GroundMap fine, Ask ask, Func<bool> cancelled, bool wait, int workers = 1,
        PlanProgress? progress = null)
    {
        long began = Stopwatch.GetTimestamp();

        // Where it really heads: the goal, or the nearest spot round it the vehicle fits on.
        var given = ask.Goal;
        bool patient = GroundMap.Patient;
        GroundMap.Patient = wait;
        try
        {
            if (!ask.Placed) ask = ask with { Goal = GoalFit.Find(fine, given, ask.Room, ask.Climb, [.. ask.Blocks, .. ask.Taken], ask.From) };
            // The water near by is gone to from where it stands: the dry ground nearest the goal may be across it.
            List<Vector3> way = [ask.From];
            if (ask.Water is { } water && Vector2.Distance(Flat(ask.From), Flat(water)) <= NearWater && PlanCandidate.ToWater(fine, ask, water, way, [1], wait)) ask = ask with { Goal = way[^1] };
        }
        finally
        {
            GroundMap.Patient = patient;
        }

        progress?.MoveGoal(ask.Goal);
        string moved = string.Create(CultureInfo.InvariantCulture,
            $"goal {At(given)} fitted to {At(ask.Goal)} ({Vector2.Distance(Flat(given), Flat(ask.Goal)):0} units off, room {ask.Room:0}) in {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");
        int count = Math.Clamp(workers, 1, MostCandidates);
        progress?.Start(count);
        var plans = new Plan?[count];
        var watch = new PlanCandidate.Watch();
        bool stop = false;
        var outer = cancelled;
        float limit = wait ? ask.Limit : float.PositiveInfinity;
        bool Late() => Stopwatch.GetElapsedTime(began).TotalSeconds >= limit;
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
                plans[k] = new PlanCandidate(world, coarse, fine, ask, way, Budget(way, shut), before, k, progress, watch, cancelled, wait).Run();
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
            ways.Add(string.Create(CultureInfo.InvariantCulture,
                $"way {k}: found at {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0}s reached={way.Reached} cells-worked-out={way.Expanded}"));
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
            if (there >= Enough || there > 0 && Stopwatch.GetElapsedTime(began).TotalSeconds >= LongPlan) Volatile.Write(ref stop, true);
            else if (watch.Still > StandStill) gaveUp = $"no way got any farther for {StandStill:0} s";

            if (gaveUp.Length > 0) Volatile.Write(ref stop, true);
        }

        double millis = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        var log = new List<string>();
        int best = -1;
        for (int k = 0; k < plans.Length; k++)
        {
            if (plans[k] is not { } plan) continue;

            log.Add(string.Create(CultureInfo.InvariantCulture,
                $"candidate {k}: reached={plan.Reached} why=\"{plan.Why}\" points={plan.Points.Count} length={FarCheck.Length(plan.Points):0} seconds={plan.Seconds:0} risk={plan.Risk:0.00} score={plan.Score:0} stages={plan.Stages} ms={plan.Millis:0}"));
            log.AddRange(plan.Log.Select(line => "  " + line));
            if (plan.Reached && (best < 0 || plan.Score < plans[best]!.Score)) best = k;
        }

        log.Add(moved);
        log.AddRange(ways);
        log.Add($"taken: candidate {best} of {plans.Length}, {workers} workers, {Driving} driving ahead at once");
        // Better a way with a bend that may stop it than none at all.
        if (best < 0 && ask is { InOneGo: true, OrAny: false } && !Late() && !outer())
        {
            var any = Find(world, coarse, fine, ask with { Goal = given, OrAny = true, Limit = limit - (float)Stopwatch.GetElapsedTime(began).TotalSeconds }, outer, wait, workers, progress);
            return any with { Log = [.. log, "no way with every bend in one go", .. any.Log], Millis = Stopwatch.GetElapsedTime(began).TotalMilliseconds };
        }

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
    /// How long no candidate may get any farther before the plan is given up (s).
    /// </summary>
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

    internal static string At(Vector3 p) => string.Create(CultureInfo.InvariantCulture, $"({p.X:0},{p.Z:0})");
}
