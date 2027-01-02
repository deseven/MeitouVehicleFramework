using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One of the ways a plan tries (<see cref="RoutePlanner"/>): a way across the world driven ahead stage by stage, and where a stage stops,
/// another way across the world round that (keeping off what the candidates before it took), driven on from where it leaves the last one:
/// what is driven up to there stays. On one thread; what it shares with the others is read only, but for <see cref="Watch"/> and the
/// <see cref="PlanProgress"/>.
/// </summary>
internal sealed class PlanCandidate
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
    /// How long a stage waits for ground to be read between tries (ms), how many tries, and the patches of closed ground kept.
    /// </summary>
    const int WaitMillis = 250, MaxWaits = 480, MaxBarriers = 64;
    /// <summary>
    /// How many of its ways may end nowhere before it is given up.
    /// </summary>
    const int MostDeadEnds = 10;

    /// <summary>
    /// How far along the way across the world past where a stage stopped the ground is closed for the next one and how far round
    /// (units; twice as far round each time it stops near there again), how near its target a stage must get, and how far back along what
    /// is driven a candidate takes up a new way across the world from (units, from where the two ways part: room to turn onto the new one),
    /// and how far beside the old way the new one still counts as the same.
    /// </summary>
    const float TripBarrierAhead = 250, TripBarrierRadius = 450, StageShort = 400, BranchBack = 600, BesideWay = 2.5f * TripPaths.Cell;
    /// <summary>
    /// How far short of the start and the goal a closed patch of the way across the world ends (units).
    /// </summary>
    const float BarrierMargin = 2 * TripPaths.Cell;

    /// <summary>
    /// What a plan's candidates share: when one last got farther.
    /// </summary>
    public sealed class Watch
    {
        long _advanced = Stopwatch.GetTimestamp();

        public void Advance() => Volatile.Write(ref _advanced, Stopwatch.GetTimestamp());

        public double Still => Stopwatch.GetElapsedTime(Volatile.Read(ref _advanced)).TotalSeconds;
    }

    readonly TripPaths.Map _world;
    readonly CoarsePaths.Map _coarse;
    readonly GroundMap _fine;
    readonly RoutePlanner.Ask _ask;
    /// <summary>
    /// Its first way across the world, the cells another may work out, and those the candidates before it took.
    /// </summary>
    readonly TripPaths.Found _first;
    readonly int _budget;
    readonly HashSet<(int X, int Z)> _taken;
    readonly int _index;
    readonly PlanProgress? _progress;
    readonly Watch _watch;
    readonly Func<bool> _cancelled;
    readonly bool _wait;

    readonly long _began = Stopwatch.GetTimestamp();
    readonly List<string> _log = [];
    /// <summary>
    /// The ground closed for the far searches and for the ways across the world, and where stages stopped for good.
    /// </summary>
    readonly List<(Vector2 At, float Radius)> _barriers = [], _tripBarriers = [], _deadEnds = [];
    /// <summary>
    /// What it has driven, with each point's ground cost.
    /// </summary>
    List<Vector3> _points;
    List<float> _costs = [1];
    int _stages;
    /// <summary>
    /// A walker's: whether it goes along its ways in short stages, and the nearest place to the goal it got to by any of them.
    /// </summary>
    bool _closely;
    (List<Vector3> Points, List<float> Costs)? _nearest;

    public PlanCandidate(TripPaths.Map world, CoarsePaths.Map coarse, GroundMap fine, RoutePlanner.Ask ask, TripPaths.Found first, int budget,
        HashSet<(int X, int Z)> taken, int index, PlanProgress? progress, Watch watch, Func<bool> cancelled, bool wait)
    {
        (_world, _coarse, _fine, _ask, _first, _budget, _taken) = (world, coarse, fine, ask, first, budget, taken);
        (_index, _progress, _watch, _cancelled, _wait) = (index, progress, watch, cancelled, wait);
        _points = [ask.From];
    }

    /// <summary>
    /// The plan along its ways, worked out on the calling thread: that one waits for ground to be read from here on when this is to
    /// (<see cref="GroundMap.Patient"/>).
    /// </summary>
    public RoutePlanner.Plan Run()
    {
        PlanClock.Reset();
        GroundMap.Patient = _wait;
        var way = _first;
        float along = 0;
        for (int trip = 0; ; trip++)
        {
            if (_cancelled()) return Done(false, "cancelled");

            _log.Add(string.Create(CultureInfo.InvariantCulture,
                $"trip {trip} reached={way.Reached} points={way.Points.Count} length={FarCheck.Length(way.Points):0} cells-worked-out={way.Expanded} closed-patches={_tripBarriers.Count} kept-points={_points.Count}"));
            if (way.Points.Count < 2) return Done(false, "no way across the world");

            if (Stages(way.Points, along, out string why) is not { } stopped) return Done(why.Length == 0, why);

            // What stopped it lies ahead of where it got to: the way across the world is closed there, so the next one goes another
            // way; wider each time it stops near there again (it backs out of a pocket the cells do not show). Never over the start
            // or the goal.
            var end = Flat(stopped);
            float radius = TripBarrierRadius;
            foreach (var (was, round) in _deadEnds)
                if (Vector2.Distance(was, end) <= round) radius = MathF.Max(radius, round * 2);

            _deadEnds.Add((end, radius));
            if (_deadEnds.Count >= MostDeadEnds) return Fail(why + "; too many ways ended nowhere");

            var closed = Ahead(way.Points, end);
            float room = MathF.Min(Vector2.Distance(closed, Flat(_ask.From)), Vector2.Distance(closed, Flat(_ask.Goal))) - BarrierMargin;
            _tripBarriers.Add((closed, MathF.Min(radius, MathF.Max(0, room))));

            long worldClock = PlanClock.Start();
            var next = TripPaths.Find(_world, _ask.From, _ask.Goal, _ask.Climb, _tripBarriers, _cancelled, _taken, _budget, feet: _fine.Feet);
            PlanClock.Stop(PlanClock.Work.World, worldClock);
            if (_cancelled()) return Done(false, "cancelled");
            if (!next.Reached) return Fail(why + "; no other way across the world");

            (int keep, along) = Shared(way.Points, next.Points, _points);
            var left = _points.GetRange(keep - 1, _points.Count - keep + 1);
            _points.RemoveRange(keep, _points.Count - keep);
            _costs.RemoveRange(keep, _costs.Count - keep);
            _progress?.Branch(_index, next.Points, _points, left);
            _watch.Advance();
            way = next;
        }
    }

    RoutePlanner.Plan Done(bool reached, string why)
    {
        bool draws = reached && _ask.Water is { } water && (GoalFit.Drinks(_fine, _points[^1].X, _points[^1].Z, _ask.HalfWidth) || ToWater(_fine, _ask, water, _points, _costs, _wait));
        int before = _points.Count;
        if (reached)
        {
            PathPull.Straighten(_points, _costs);
            int straightened = _points.Count;
            PathPull.Pull(_fine, _ask, _points, _costs);
            _log.Add($"straightened {before} points to {straightened}, pulled straight to {_points.Count}");
            if (draws) Land();
        }
        else if (!why.StartsWith("cancelled", StringComparison.Ordinal)) _progress?.Fail(_index);

        if (reached) _progress?.Reach(_index, _points);

        _log.Add(PlanClock.Report());
        var (seconds, risk) = reached ? Time() : (0, 0);
        return new(_points, _costs, reached, why, _stages, Stopwatch.GetElapsedTime(_began).TotalMilliseconds)
        {
            Log = _log,
            FailedAt = reached ? null : _points[^1],
            Seconds = seconds,
            Risk = risk,
            Score = reached ? seconds * (1 + RiskWeight * risk) : float.MaxValue,
        };
    }

    /// <summary>
    /// The plan when no other way is left: to the nearest place to the goal it got to, if it got near.
    /// </summary>
    RoutePlanner.Plan Fail(string why)
    {
        if (_nearest is not { } end) return Done(false, why);

        (_points, _costs) = end;
        return Done(true, "");
    }

    /// <summary>
    /// Drives the way across the world (<paramref name="guide"/>) stage by stage into <see cref="_points"/>. Null: done, with
    /// <paramref name="why"/> empty when it ends at the goal, else why it cannot; else where a stage stopped short
    /// (another way across the world is worth trying). <paramref name="along"/>: how far along the guide its targets are looked for
    /// from (a candidate that goes on from what it has driven of another way). A walker, whose way round a ridge may be a long one, goes
    /// <see cref="_closely"/> along the guide once a stage stopped short: a far search sees no farther than its window, and what stops a short
    /// stage lies on the guide, where the next way is to go round it. <see cref="_nearest"/>: what it had driven where it first got near
    /// the goal without reaching it.
    /// </summary>
    Vector3? Stages(IReadOnlyList<Vector3> guide, float along, out string why)
    {
        var check = _ask.Far() with
        {
            Driven = partial =>
            {
                _watch.Advance();
                _progress?.Driven(_index, [.. _points, .. partial.Skip(1)]);
            },
            Cancelled = _cancelled,
        };
        int waits = 0, sure = _points.Count;
        bool lastTried = false, walker = _fine.Feet is not null;
        why = "";
        void Closely()
        {
            (_closely, lastTried) = (true, false);
            _points.RemoveRange(sure, _points.Count - sure);
            _costs.RemoveRange(sure, _costs.Count - sure);
        }

        for (int stage = 0; stage < MaxStages;)
        {
            if (_cancelled())
            {
                why = "cancelled";
                return null;
            }

            var from = _points[^1];
            float left = Vector2.Distance(Flat(from), Flat(_ask.Goal));
            var target = Target(guide, from, ref along, out float place);

            // Within a near search's reach: the last leg, to the goal itself. When it finds no way there, one more far stage goes round.
            if (left <= GroundPaths.Reach && !lastTried && target == _ask.Goal)
            {
                int keep = _ask.InOneGo ? Approach() : _points.Count;
                var last = Last(keep);
                if (!last.Final && (last.Whole || !_wait) && keep < _points.Count) (keep, last) = (_points.Count, Last(_points.Count));
                if (!last.Whole && _wait && waits++ < MaxWaits)
                {
                    Sleep();
                    continue;
                }

                bool near = left <= NearGoal && _points.Count > 1;
                if (last.Final)
                {
                    _points.RemoveRange(keep, _points.Count - keep);
                    _costs.RemoveRange(keep, _costs.Count - keep);
                    Add(_points, _costs, last.Points, last.Costs);
                }

                if (last.Final || near && (!walker || _closely)) return null;

                if (near) _nearest ??= ([.. _points], [.. _costs]);
                if (walker && !_closely && _points.Count > 1) Closely();
                else lastTried = true;

                stage++;
                continue;
            }

            var found = CoarsePaths.Find(_coarse, _fine, from, target, _barriers, null, check with { Forward = Heading(_points, _ask.Forward) });
            if (found.Unread)
            {
                if (!_wait || waits++ >= MaxWaits)
                {
                    why = $"the ground round {RoutePlanner.At(from)} could not be read";
                    return null;
                }

                Sleep();
                continue;
            }

            _stages++;
            stage++;
            _barriers.AddRange(found.Barriers);
            if (_barriers.Count > MaxBarriers) _barriers.RemoveRange(0, _barriers.Count - MaxBarriers);

            var end = found.DrivenPoints.Count > 1 ? found.DrivenPoints[^1] : from;
            bool there = found.Reached && found.DrivenPoints.Count > 1 && Vector2.Distance(Flat(end), Flat(found.Points[^1])) <= StageShort;
            // A walker's fine cells may lead on where the far ones of a slope are closed: to a goal on it, or past a point of the guide.
            there |= walker && !lastTried && found.DrivenPoints.Count > 1 && Vector2.Distance(Flat(end), Flat(target)) <= (target == _ask.Goal ? GroundPaths.Reach : StageShort);
            if (RouteTrace.On)
            {
                _log.Add(string.Create(CultureInfo.InvariantCulture,
                    $"  stage {stage - 1} from={RoutePlanner.At(from)} target={RoutePlanner.At(target)} far-reached={found.Reached} far-length={FarCheck.Length(found.Points):0} driven={found.Driven:0} driven-end={RoutePlanner.At(end)} there={there} searches={found.Legs} new-barriers={string.Join(" ", found.Barriers.Select(b => $"({b.At.X:0},{b.At.Y:0})r{b.Radius:0}"))} ms={found.Millis:0}"));
            }

            Add(_points, _costs, found.DrivenPoints, found.DrivenCosts);
            _progress?.Driven(_index, _points);
            if (found.DrivenPoints.Count > 1) _watch.Advance();
            if (!there && walker && !_closely)
            {
                Closely();
                continue;
            }

            if (!there)
            {
                why = $"no way on from {RoutePlanner.At(end)}";
                return end;
            }

            lastTried = false;
            if (target == _ask.Goal) continue;

            sure = _points.Count;
            if (_closely) along = MathF.Max(along, place - StageShort);
        }

        why = "too long a way";
        return null;
    }

    /// <summary>
    /// The near search to the goal itself from the last of the first <paramref name="keep"/> points driven.
    /// </summary>
    GroundPaths.Found Last(int keep) => GroundPaths.Find(_fine, _ask.Near(_points[keep - 1], Heading(_points[..keep], _ask.Forward), _ask.Goal));

    /// <summary>
    /// From how far off the goal one that gets round every bend in one go is led to it (turning circles, and at most the share of a near search's reach):
    /// a stage ends anywhere beside the goal and heading anywhere, and from there it came to it only by a loop past it.
    /// </summary>
    const float ApproachCircles = 5, ApproachMost = 0.7f;

    /// <summary>
    /// How many of the points driven lie before that.
    /// </summary>
    int Approach()
    {
        float from = MathF.Min(ApproachCircles * _ask.Circle, ApproachMost * GroundPaths.Reach);
        int keep = _points.Count;
        while (keep > 1 && Vector2.Distance(Flat(_points[keep - 1]), Flat(_ask.Goal)) < from) keep--;

        return keep;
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
    /// feet take it, each bend at the speed its radius allows; s), and the share of its length over hard ground, each stretch
    /// by how hard.
    /// </summary>
    (float Seconds, float Risk) Time()
    {
        var feet = _fine.Feet;
        float seconds = 0, hard = 0, total = 0, grip = Cornering.CornerGrip * VehiclePhysics.Gravity;
        for (int k = 1; k < _points.Count; k++)
        {
            float length = Vector2.Distance(Flat(_points[k - 1]), Flat(_points[k]));
            float speed = feet?.Pace(_ask.TopSpeed, feet.Share(_costs[k])) ?? _ask.TopSpeed / MathF.Sqrt(MathF.Max(1, _costs[k]));
            if (k + 1 < _points.Count && SpeedAhead.BendRadius(Flat(_points[k - 1]), Flat(_points[k]), Flat(_points[k + 1]), _ask.Length) is { } radius)
                speed = MathF.Min(speed, MathF.Sqrt(grip * radius));

            seconds += length / MathF.Max(LeastSpeed, speed);
            hard += length * Math.Clamp((_costs[k] - 1) / HardCost, 0, 1);
            total += length;
        }

        return (seconds, total > 0 ? hard / total : 0);
    }

    /// <summary>
    /// Leads the way of one that draws water on from its end to where it can at the goal as given (<see cref="GoalFit.Shore"/>), turned off
    /// to there as soon as a near search gets that far. False: it ends where any other's does.
    /// </summary>
    internal static bool ToWater(GroundMap fine, RoutePlanner.Ask ask, Vector3 goal, List<Vector3> points, List<float> costs, bool wait)
    {
        if (GoalFit.Shore(fine, goal, points[^1], ask.Room, ask.Climb, [.. ask.Blocks, .. ask.Taken], ask.HalfWidth) is not { } spot) return false;

        int near = points.FindIndex(p => Vector2.Distance(Flat(p), Flat(spot)) <= GroundPaths.Reach);
        foreach (int at in near < 0 || near == points.Count - 1 ? (int[])[points.Count - 1] : [near, points.Count - 1])
        {
            var search = ask.Near(points[at], Heading(points[..(at + 1)], ask.Forward), spot);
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
    void Land()
    {
        const float Step = GroundMap.Cell / 4;
        (int At, Vector3 Spot)? first = null;
        for (int k = _points.Count - 1; k > 0; k--)
        {
            Vector2 a = Flat(_points[k]), b = Flat(_points[k - 1]);
            float length = Vector2.Distance(a, b);
            for (float far = 0; far < length; far += Step)
            {
                var p = Vector2.Lerp(a, b, far / length);
                float height = _fine.Height(p.X, p.Y);
                if (height >= Meitou.Data.World.WorldWater.Height)
                {
                    k = 0;
                    break;
                }

                if (GoalFit.Drinks(_fine, p.X, p.Y, _ask.HalfWidth)) first = (k, new Vector3(p.X, height, p.Y));
            }
        }

        if (first is not var (at, spot)) return;

        _points.RemoveRange(at, _points.Count - at);
        _costs.RemoveRange(at + 1, _costs.Count - at - 1);
        _points.Add(spot);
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

    static void Sleep()
    {
        long clock = PlanClock.Start();
        Thread.Sleep(WaitMillis);
        PlanClock.Stop(PlanClock.Work.Waiting, clock);
        PlanClock.Count(PlanClock.Waits);
    }

    /// <summary>
    /// Where the way heads at its end: along its last stretch, or <paramref name="start"/> while it has none.
    /// </summary>
    static Vector2 Heading(List<Vector3> points, Vector2 start)
    {
        if (points.Count < 2) return start;

        var way = Flat(points[^1]) - Flat(points[^2]);
        return way.LengthSquared() > NoDirection ? Vector2.Normalize(way) : start;
    }

    /// <summary>
    /// How many far searches' reaches past its place the scan along the guide goes on for a nearer one.
    /// </summary>
    const float ScanReaches = 3;

    /// <summary>
    /// A stage's target from <paramref name="from"/>: the goal within a far search's reach or without a guide, else the point that reach
    /// along the guide past the place on it nearest <paramref name="from"/> (looked for from <paramref name="along"/> on: the way never
    /// turns back along the guide). <see cref="_closely"/>: the guide's point as far along as the search's window holds the way there however it
    /// winds (<see cref="CoarsePaths.Margin"/>). <paramref name="place"/>: how far along the guide it lies.
    /// </summary>
    Vector3 Target(IReadOnlyList<Vector3> guide, Vector3 from, ref float along, out float place)
    {
        place = 0;
        if (guide.Count < 2 || !_closely && Vector2.Distance(Flat(from), Flat(_ask.Goal)) <= CoarsePaths.Reach) return _ask.Goal;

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
        float to = place = along + (_closely ? CoarsePaths.Margin : CoarsePaths.Reach);
        for (int k = 0; k + 1 < guide.Count; k++)
        {
            float length = Vector2.Distance(Flat(guide[k]), Flat(guide[k + 1]));
            if (to <= length && length > 0) return Vector3.Lerp(guide[k], guide[k + 1], to / length);

            to -= length;
        }

        return _ask.Goal;
    }
}
