using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Ground vehicles keep clear of every other vehicle under way, whatever their orders: each tick a driven ground vehicle on a path sweeps its
/// footprint (<see cref="FootprintSweep"/>) along that path over the next seconds and every other vehicle's along its own path (one without
/// a driver or a path along its velocity; one standing, waiting or parked where it is), and finds the first moment two would come near each
/// other (<see cref="FootprintSweep.Margin"/>), closer than they are now. Then, by what the other does:
/// <list type="bullet">
/// <item>It stands (parked, broken, a wreck, one waiting): it slows to stop <see cref="StopGap"/> short of it, steers round it by a lateral
/// shift of its aim where its ground map is open and no other body is there (<see cref="MostShift"/> at most), and asks its way round it
/// again (a rejoin with the bodies as blocks) after waiting <see cref="ReplanSeconds"/>, a few times about one spot (<see cref="StuckWatch.Round"/>).</item>
/// <item>It goes the same way ahead: it keeps behind at that one's speed, closing up <see cref="FollowGap"/>; a slow one
/// (<see cref="OvertakeShare"/> of its own speed) it overtakes as it steers round a standing one. Side by side, the higher id drops back; one
/// coming in from the side ahead of it is let in.</item>
/// <item>It comes head on: both shift to the side they already pass on (their right when they are in line); one that can't shift,
/// the higher id of the two, stops for the other.</item>
/// <item>It crosses: the one that would reach the crossing later gives way (within <see cref="FootprintSweep.TieSeconds"/>, the higher id) and stops
/// short of the other's way; the other goes on. The rule is kept for the pair while they stay in each other's way.</item>
/// </list>
/// A yielder that waits <see cref="YieldSeconds"/> asks its way round. One that waits is seen by the others as standing, so two never wait
/// for each other: the one standing in the other's way is gone round. Not while steered by hand or on a deck's lane (in the combat AI's
/// hands it only slows and shifts: no way of its own asked), nor on its way out of a ground column's cluster
/// (<see cref="VehicleColumns.Exiting"/>: that way is swept clear of every body already). Two members of one ground column on its trail
/// don't mind each other: the column's gaps and order keep them apart (<see cref="VehicleColumns.Together"/>). A trailing follower only
/// slows and shifts, it never asks a way of its own off the trail. A walker steps over what its body clears. One backing or turning in
/// points only stops short of a body it would back into (<see cref="Guard"/>). A towed vehicle is a body of its own, which the others always let
/// by, since it goes where it is pulled; the one that tows it doesn't mind it, and passes others with all of its train. Serial phase, after the
/// convoys' caps.
/// </summary>
internal static class GroundAvoidance
{
    /// <summary>
    /// The speed (units per second) a vehicle that wants to go is swept with at least: one setting off from rest sees what stands before it.
    /// </summary>
    const float Least = 30;
    /// <summary>
    /// How far short of a body in its way a vehicle stops (units) on the share of its brakes it counts on.
    /// </summary>
    const float StopGap = 15, BrakeShare = 0.5f;
    /// <summary>
    /// The gap kept behind one going the same way (units) and how much faster it closes per unit past it (per second).
    /// </summary>
    const float FollowGap = 25, CloseRate = 0.5f;
    /// <summary>
    /// The dot of two ways past which they go the same way, and under whose negative they meet head on (about 45 degrees).
    /// </summary>
    const float SameWay = 0.7f;
    /// <summary>
    /// How much farther along its way the one ahead must be for the other to keep behind it (units; nearer they are side by side).
    /// </summary>
    const float AheadBy = 10;
    /// <summary>
    /// The room left beside a body steered round (units), the farthest the aim is shifted for it (units), how fast the shift grows or
    /// goes (units per second) and the share of its own speed under which one ahead is overtaken.
    /// </summary>
    const float Clearance = 15, MostShift = 50, ShiftRate = 40, OvertakeShare = 0.6f;
    /// <summary>
    /// Seconds standing behind a body before its way round is asked for, seconds given way before the same, and the seconds between two
    /// such asks.
    /// </summary>
    const float ReplanSeconds = 2, YieldSeconds = 8, ReplanGap = 4;
    /// <summary>
    /// The samples within which a body it waits behind is close: it backs off from it rather than search from where it stands.
    /// </summary>
    const int CloseSamples = 3;
    /// <summary>
    /// The speed (units per second) and seconds one nose to a body with no room to back off creeps on: it pushes, and its driver gets
    /// away as from being stuck.
    /// </summary>
    const float Creep = 10, CreepSeconds = 3;
    /// <summary>
    /// How long a pair's rule (who gives way, which side) is kept after they last met (s).
    /// </summary>
    const float Keep = 1;

    /// <summary>
    /// What a vehicle's avoidance keeps from tick to tick. Not saved: a route is not either.
    /// </summary>
    internal sealed class State
    {
        /// <summary>
        /// Its aim's shift to its right (units; negative: left), the shift it wants and the seconds it keeps wanting it.
        /// </summary>
        public float Shift, Wanted, Hold;
        /// <summary>
        /// The cap it gave itself last tick (units per second; max: none), seconds it has stood behind a body, seconds given way, and the
        /// seconds until it may ask its way round again, and the seconds it still creeps (<see cref="Creep"/>).
        /// </summary>
        public float Cap = float.MaxValue, Waited, Yielded, Cooldown, Creeps;
        /// <summary>
        /// The pairs it met lately: the other's id, the id of the one that gives way (0: none decided), the side it passes on and the
        /// seconds the rule is still kept.
        /// </summary>
        public readonly List<(int Other, int Yields, float Side, float Left)> Pairs = [];

        public void Clear()
        {
            (Shift, Wanted, Hold, Cap, Waited, Yielded, Creeps) = (0, 0, 0, float.MaxValue, 0, 0, 0);
            Pairs.Clear();
        }
    }

    /// <summary>
    /// Before the drivers drive: each driven ground vehicle's cap and aim's shift for what it keeps clear of, and its way round asked for
    /// when it has waited long enough.
    /// </summary>
    public static void Run(IReadOnlyList<Vehicle> vehicles, Func<Vehicle, GroundMap?> maps, VehicleColumns columns, float dt)
    {
        long started = RouteTrace.On ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        Avoid(vehicles, maps, columns, dt);
        if (!RouteTrace.On) return;

        // The trace's cost line: the mean time a tick over the last CostTicks, and how many vehicles there were.
        s_cost += System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (++s_ticks < CostTicks) return;

        RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"avoid-cost ms-per-tick={s_cost / s_ticks:0.000} vehicles={vehicles.Count} driven={vehicles.Count(Driven)}"));
        (s_cost, s_ticks) = (0, 0);
    }

    /// <summary>
    /// The trace's count of the time spent (diagnostics only, never read by the simulation).
    /// </summary>
    const int CostTicks = 300;
    static double s_cost;
    static int s_ticks;

    static void Avoid(IReadOnlyList<Vehicle> vehicles, Func<Vehicle, GroundMap?> maps, VehicleColumns columns, float dt)
    {
        List<FootprintSweep>? sweeps = null;
        foreach (var v in vehicles)
        {
            if (v.Carrier is not null || v.Aloft) continue;
            (sweeps ??= []).Add(Seen(v, columns));
        }

        if (sweeps is null) return;
        foreach (var own in sweeps)
        {
            var v = own.V;
            var state = v.Avoid;
            if (!Driven(v) || columns.Exiting(v))
            {
                state.Clear();
                continue;
            }

            if (Manoeuvres(v))
            {
                Guard(v, sweeps, columns);
                continue;
            }

            var intent = Intent(v, state.Shift);
            float cap = float.MaxValue, wanted = 0, soonest = float.MaxValue;
            bool blocked = false, parked = true, yielding = false, met = false;
            int close = int.MaxValue;
            foreach (var other in sweeps)
            {
                if (!Minds(v, other.V, columns) || intent.Meets(other) is not { } k) continue;

                var (c, shift, stands, gives) = React(v, intent, other, k, sweeps, maps(v), dt);
                cap = MathF.Min(cap, c);
                if (shift != 0 && k < soonest) (wanted, soonest) = (state.Shift + shift, k);
                if (stands && c < Least) (blocked, parked, close) = (true, parked && other.V.Head.Route is { Goal: null, Final: null }, Math.Min(close, k));
                yielding |= gives;
                met = true;
            }

            // Shifted clear of a body: the shift is kept while its own way would still meet one.
            if (!met && state.Shift != 0)
            {
                var plain = Intent(v, 0);
                foreach (var other in sweeps)
                    if (Minds(v, other.V, columns) && plain.Meets(other) is not null)
                    {
                        wanted = state.Wanted;
                        break;
                    }
            }

            Age(state, dt);
            Steer(v, state, wanted, dt);
            if (state.Creeps > 0) (cap, state.Creeps) = (MathF.Max(cap, Creep), state.Creeps - dt);
            if (cap < v.SpeedCap) (v.SpeedCap, v.SoftCap) = (cap, false);
            state.Cap = cap;
            Wait(v, own, sweeps, state, blocked, parked, yielding, close <= CloseSamples, dt);
        }
    }

    /// <summary>
    /// Whether <paramref name="v"/> is driven along a planned or searched path by its driver or toward the combat AI's point: on the
    /// ground, not steered by hand or along a deck's lane, not waiting for steam, and not getting unstuck or backing a turn.
    /// </summary>
    static bool Driven(Vehicle v)
    {
        var r = v.Route;
        return v.Definition.Medium == VehicleMedium.Ground && r.Goal is not null && !v.Driver.IsNone && v.Carrier is null && !r.Steering
            && r.Forced == 0 && !v.Awaits && (r.Tactic is not null || r.Path.Count > 0 && r.Next < r.Path.Count);
    }

    /// <summary>
    /// Whether <paramref name="v"/> keeps clear of <paramref name="other"/>: not of what it tows or walks over, nor of its column on the trail. A towed one
    /// on the move it lets by even where it walks over the others: that one can't keep off its feet.
    /// </summary>
    static bool Minds(Vehicle v, Vehicle other, VehicleColumns columns) =>
        other.Head != v && (!Over(v, other) || other.Towed && other.GroundSpeed >= FootprintSweep.Still) && !columns.Together(v, other.Head);

    /// <summary>
    /// How the others see <paramref name="v"/>: along its path at the speed it goes (one waiting for a body or a column: where it stands), else
    /// along its velocity.
    /// </summary>
    static FootprintSweep Seen(Vehicle v, VehicleColumns columns)
    {
        var s = FootprintSweep.Of(v);
        bool waiting = v.Avoid.Cap < Least || v.SpeedCap < Least && MathF.Abs(v.Speed) < Least;
        bool along = Driven(v) && !Manoeuvres(v);
        float speed = along ? (waiting ? MathF.Abs(v.Speed) : MathF.Max(MathF.Abs(v.Speed), MathF.Min(Least, v.SpeedCap))) : 0;
        // One on its way out of a cluster acts on nothing: the others give way to it.
        s.Priority = (along || v.Towed) && columns.Exiting(v.Head);
        if (along) s.Along(speed, v.Avoid.Shift);
        else s.Straight();
        return s;
    }

    /// <summary>
    /// <paramref name="v"/>'s own sweep, what it acts on: along its path shifted by <paramref name="shift"/>, at least at <see cref="Least"/>
    /// while its caps let it go.
    /// </summary>
    static FootprintSweep Intent(Vehicle v, float shift)
    {
        var s = FootprintSweep.Of(v);
        s.Along(MathF.Max(MathF.Abs(v.Speed), MathF.Min(Least, v.SpeedCap)), shift);
        return s;
    }

    /// <summary>
    /// A vehicle backing or turning in points keeps no way of its own and is gone round by the others, but it still stops short of a body its
    /// footprint would meet the way it moves (backwards unless it goes ahead), swept at <see cref="Least"/> at least: backing out blind, it
    /// backed into its mates. Backing to its goal with one standing behind it, it comes round ahead instead.
    /// </summary>
    static void Guard(Vehicle v, List<FootprintSweep> sweeps, VehicleColumns columns)
    {
        var s = FootprintSweep.Of(v);
        var ahead = FootprintSweep.Heading(v);
        float going = v.Speed > FootprintSweep.Still || v.Speed > -FootprintSweep.Still && v.Route.Swing <= 0 && v.Route.Reversing > 0 && v.Route.Escape > 0 ? 1 : -1;
        s.Speed = MathF.Max(MathF.Abs(v.Speed), Least);
        var at = Flat(v.Position);
        for (int k = 0; k <= FootprintSweep.Samples; k++) s.Place(k, at + ahead * (going * s.Speed * k * FootprintSweep.Step), ahead);

        float cap = float.MaxValue;
        bool held = false;
        foreach (var other in sweeps)
        {
            if (!Minds(v, other.V, columns) || s.Meets(other) is not { } k) continue;

            float stop = StopCap(v, s, k);
            cap = MathF.Min(cap, stop);
            held |= other.Stands && stop < FootprintSweep.Still;
        }

        // As far as it gets that way: the leg is spent (VehicleDriver.Backing). It waited there for good.
        if (held && v.Route.Backing && v.GroundSpeed < FootprintSweep.Still) v.Route.Backed = float.MaxValue;
        v.Avoid.Cap = cap;
        if (cap < v.SpeedCap) (v.SpeedCap, v.SoftCap) = (cap, false);
    }

    /// <summary>
    /// Whether <paramref name="v"/> backs or turns in points now (it goes where its path does not say).
    /// </summary>
    static bool Manoeuvres(Vehicle v) => v.Route.Reversing > 0 || v.Route.Swing > 0 || v.Route.Backing;

    /// <summary>
    /// What <paramref name="v"/> does about <paramref name="other"/>, met at sample <paramref name="k"/>: its cap (max: none), the shift it
    /// wants (0: none), whether the other stands in its way and whether it gives way to a moving one.
    /// </summary>
    static (float Cap, float Shift, bool Stands, bool Gives) React(Vehicle v, FootprintSweep own, FootprintSweep other, int k, List<FootprintSweep> all, GroundMap? map, float dt)
    {
        var o = other.V.Head;
        bool pulled = other.V.Towed;
        // Braking helps for what it would meet ahead of its nose and for a moving one that then goes by; a body standing beside it, it steers
        // clear of.
        float stop = own.Faces(other, k) || !other.Stands && own.LetsBy(other) ? StopCap(v, own, k) : float.MaxValue;
        if (other.Stands || !Driven(o))
        {
            // The combat AI's steer brakes for a body ahead whether it can steer round it or not: at a charge's speed the shift came too late
            // and it drove into a mate standing out of the fight.
            float side = Shift(own, other, k, 0, all, map);
            return (side != 0 && v.Route.Tactic is null ? MathF.Max(stop, Least) : stop, side, true, false);
        }

        var wa = own.Way();
        var wb = other.Way();
        float dot = Vector2.Dot(wa, wb), gap = own.Gap(other);
        if (dot > SameWay)
        {
            float mine = Vector2.Dot(other.At[0] - own.At[0], wa), theirs = Vector2.Dot(own.At[0] - other.At[0], wb);
            bool behind = pulled || mine - theirs > AheadBy || MathF.Abs(mine - theirs) <= AheadBy && v.Id.Value > o.Id.Value;
            if (!behind) return (float.MaxValue, 0, false, false);

            float along = MathF.Max(0, Vector2.Dot(new Vector2(other.V.Velocity.X, other.V.Velocity.Z), wa));
            float follow = along + MathF.Max(0, gap - FollowGap) * CloseRate;
            // Beside it and coming in slantwise, it is let in: the gap shrinks to the side, where keeping its speed does nothing.
            if (own.Beside(other)) follow = MathF.Min(follow, stop);
            float want = MathF.Min(v.Makes, v.SpeedCap);
            float side = along < OvertakeShare * want ? Shift(own, other, k, 0, all, map) : 0;
            return (side != 0 ? float.MaxValue : follow, side, false, false);
        }

        if (other.Priority) return (stop, 0, false, true);

        int pair = Pair(v, o, out float kept);
        if (dot < -SameWay)
        {
            // Head on: each keeps to the side the other already lies on of it, its right when they are in line; the pair's side is kept.
            if (kept == 0)
            {
                float lateral = Vector2.Dot(other.At[k] - own.At[k], own.Right(k));
                kept = lateral < -1 ? 1 : lateral > 1 ? -1 : 1;
                Remember(v, o, 0, kept);
            }

            float side = Shift(own, other, k, kept, all, map);
            if (side != 0) return (float.MaxValue, side, false, false);

            // No room to its side: the one that goes second stops for the other.
            return pulled || !First(v, o) ? (stop, 0, false, true) : (float.MaxValue, 0, false, false);
        }

        if (pair == 0)
        {
            pair = pulled ? v.Id.Value : Fighting(v, o) ? (First(v, o) ? o.Id.Value : v.Id.Value) : own.CrossesFirst(other) ? o.Id.Value : v.Id.Value;
            Remember(v, o, pair, 0);
        }

        return pair == v.Id.Value ? (stop, 0, false, true) : (float.MaxValue, 0, false, false);
    }

    /// <summary>
    /// Whether two vehicles are mates in a fight, both driven by the combat AI: then who gives way is the AI's fixed order
    /// (<see cref="VehicleCombat.Outranks"/>), the same one their searches keep off each other's ways by, not who gets there first (legs
    /// searched again twice a second change which that is).
    /// </summary>
    static bool Fighting(Vehicle a, Vehicle b) => a.Combat is { Engaged: true } && b.Combat is { Engaged: true } && VehicleCombat.Together(a, b);

    /// <summary>
    /// Whether <paramref name="v"/> goes before <paramref name="o"/> where one must stop: the AI's order between fighting mates, else the
    /// lower id.
    /// </summary>
    static bool First(Vehicle v, Vehicle o) => Fighting(v, o) ? VehicleCombat.Outranks(v, o) : v.Id.Value < o.Id.Value;

    /// <summary>
    /// The speed from which <paramref name="v"/> stops <see cref="StopGap"/> short of where its sweep meets at sample <paramref name="k"/>; one that
    /// tows, which can't back off, where it can still turn away.
    /// </summary>
    static float StopCap(Vehicle v, FootprintSweep own, int k)
    {
        float braking = v.Definition.Braking * BrakeShare, gap = v.Towing is null ? StopGap : MathF.Max(StopGap, TrainShape.Circle(v));
        float room = own.Speed * (k - 1) * FootprintSweep.Step - gap;
        return MathF.Sqrt(2 * braking * MathF.Max(0, room));
    }

    /// <summary>
    /// The shift of <paramref name="own"/>'s way to its right (negative: left) that takes it <see cref="Clearance"/> past
    /// <paramref name="other"/> at sample <paramref name="k"/>: toward <paramref name="side"/> (0: the nearer), no more than
    /// <see cref="MostShift"/>, over open ground of its map and clear of every other body as they will be; 0 when there is none.
    /// </summary>
    static float Shift(FootprintSweep own, FootprintSweep other, int k, float side, List<FootprintSweep> all, GroundMap? map)
    {
        var right = own.Right(k);
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var corner in other.Corners(k))
        {
            float x = Vector2.Dot(corner - own.At[k], right);
            (lo, hi) = (MathF.Min(lo, x), MathF.Max(hi, x));
        }

        float toRight = hi + Clearance + own.HalfX, toLeft = lo - Clearance - own.HalfX;
        if (toRight <= 0 || toLeft >= 0) return 0;

        Span<float> tries = side > 0 ? [toRight] : side < 0 ? [toLeft] : MathF.Abs(toRight) <= MathF.Abs(toLeft) ? [toRight, toLeft] : [toLeft, toRight];
        foreach (float shift in tries)
            if (MathF.Abs(shift) <= MostShift && Open(own, shift, k, all, map)) return shift;

        return 0;
    }

    /// <summary>
    /// Whether <paramref name="own"/>'s sweep shifted by <paramref name="shift"/> passes over open ground of <paramref name="map"/>, leaning across
    /// no more than its tip takes (<see cref="Stability.Ways"/>), and meets no other body, from now to a little past sample
    /// <paramref name="k"/>.
    /// </summary>
    static bool Open(FootprintSweep own, float shift, int k, List<FootprintSweep> all, GroundMap? map)
    {
        int last = Math.Min(FootprintSweep.Samples, k + 4);
        float? tilt = Stability.Across(Stability.Ways(own.V));
        for (int j = 1; j <= last; j++)
        {
            var right = own.Right(j);
            var at = own.At[j] + right * shift;
            if (map is not null && tilt is { } most && Leans(map, at, right, own.HalfX) > most) return false;
            if (map is not null)
                for (float x = -own.HalfX; x <= own.HalfX + 0.01f; x += MathF.Max(own.HalfX, 1))
                    for (float z = -own.HalfZ; z <= own.HalfZ + 0.01f; z += MathF.Max(own.HalfZ, 1))
                    {
                        var p = at + right * x + own.Ahead[j] * z;
                        if (map.TryAt(p.X, p.Y, out byte cost) && cost == GroundMap.Closed) return false;
                    }

            foreach (var other in all)
                if (other.V.Head != own.V && FootprintSweep.Gap(at, own.Ahead[j], own.HalfX, own.HalfZ, other.At[j], other.Ahead[j], other.HalfX, other.HalfZ) < Clearance / 2)
                    return false;
        }

        return true;
    }

    /// <summary>
    /// How steep the ground at <paramref name="at"/> leans toward <paramref name="right"/>, over the body's width (at least a cell either side).
    /// </summary>
    static float Leans(GroundMap map, Vector2 at, Vector2 right, float half)
    {
        half = MathF.Max(half, GroundMap.Cell);
        var side = right * half;
        return MathF.Abs(map.Height(at.X + side.X, at.Y + side.Y) - map.Height(at.X - side.X, at.Y - side.Y)) / (2 * half);
    }

    /// <summary>
    /// The shift eased toward the one wanted (kept a moment after the last want, so passing a body it does not swing back into it, and until all it
    /// tows is past it too).
    /// </summary>
    static void Steer(Vehicle v, State state, float wanted, float dt)
    {
        wanted = Math.Clamp(wanted, -MostShift, MostShift);
        if (wanted != 0) (state.Wanted, state.Hold) = (wanted, Keep + TrainShape.Behind(v) / MathF.Max(MathF.Abs(v.Speed), Least));
        else if ((state.Hold -= dt) <= 0) state.Wanted = 0;

        state.Shift += Math.Clamp(state.Wanted - state.Shift, -ShiftRate * dt, ShiftRate * dt);
        if (RouteTrace.On && wanted != 0 && MathF.Abs(state.Shift - wanted) < ShiftRate * dt)
            RouteTrace.Write($"avoid-shift {v.Definition.Id}#{v.Id.Value} at={Flat(v.Position)} shift={state.Shift:0}");
    }

    /// <summary>
    /// The time it waits counted; past its limit (behind a body, or giving way) its way round is asked for (a rejoin: the bodies standing,
    /// and those moving near it, are closed ground for the search), behind a body only so often (<see cref="StuckWatch.Round"/>).
    /// </summary>
    static void Wait(Vehicle v, FootprintSweep own, List<FootprintSweep> all, State state, bool blocked, bool parked, bool yielding, bool close, float dt)
    {
        state.Cooldown = MathF.Max(0, state.Cooldown - dt);
        bool standing = MathF.Abs(v.Speed) < Least / 2;
        state.Waited = blocked && standing ? state.Waited + dt : 0;
        state.Yielded = yielding && standing ? state.Yielded + dt : 0;
        if (state.Waited < ReplanSeconds && state.Yielded < YieldSeconds || state.Cooldown > 0) return;

        var route = v.Route;
        // The combat AI picks its way again at its next look: no rejoin, no backing off of the avoidance's own.
        if (route.Tactic is not null || route.PlanFor != route.Goal || route.Trailing || route.Chase is not null || route.Request != 0) return;
        if (blocked && !StuckWatch.Round(v, route, parked)) return;

        // Nose to a body with room behind: it backs off first (and asks its way round at the end of that), as from being stuck. One that tows can't, nor
        // would it get away from a push.
        close &= v.Towing is null;
        bool back = close && Behind(own, all, StuckWatch.Escaped(v.Definition));
        if (RouteTrace.On) RouteTrace.Write($"avoid-replan {v.Definition.Id}#{v.Id.Value} at={Flat(v.Position)} waited={state.Waited:0.0} yielded={state.Yielded:0.0} back={back}");
        if (back) StuckWatch.Escape(v, route, 1);
        else route.Rejoin = true;
        if (close && !back) state.Creeps = CreepSeconds;
        (state.Cooldown, state.Waited, state.Yielded) = (ReplanGap, 0, 0);
    }

    /// <summary>
    /// Whether <paramref name="own"/>'s footprint backs <paramref name="far"/> straight back clear of every other body.
    /// </summary>
    static bool Behind(FootprintSweep own, List<FootprintSweep> all, float far)
    {
        for (float d = own.HalfZ; d < far + own.HalfZ; d += own.HalfZ)
        {
            var at = own.At[0] - own.Ahead[0] * MathF.Min(d, far);
            foreach (var other in all)
                if (other != own && FootprintSweep.Gap(at, own.Ahead[0], own.HalfX, own.HalfZ, other.At[0], other.Ahead[0], other.HalfX, other.HalfZ) < FootprintSweep.Touch)
                    return false;
        }

        return true;
    }

    /// <summary>
    /// Whether walker <paramref name="v"/>'s body goes over <paramref name="other"/>: it steps over it (or onto it, its feet's business).
    /// </summary>
    static bool Over(Vehicle v, Vehicle other) =>
        v.Definition.Walker is not null && v.Position.Y - v.Definition.Size.Y / 2 > other.Position.Y + other.Definition.Size.Y / 2;

    /// <summary>
    /// The rule a pair keeps: the id of the one that gives way (0: none yet) and the side (0: none yet).
    /// </summary>
    static int Pair(Vehicle v, Vehicle other, out float side)
    {
        foreach (var p in v.Avoid.Pairs)
            if (p.Other == other.Id.Value)
            {
                side = p.Side;
                return p.Yields;
            }

        side = 0;
        return 0;
    }

    /// <summary>
    /// Keeps a pair's rule on both, for <see cref="Keep"/> seconds from now.
    /// </summary>
    static void Remember(Vehicle v, Vehicle other, int yields, float side)
    {
        Put(v.Avoid, other.Id.Value, yields, side);
        Put(other.Avoid, v.Id.Value, yields, side);
    }

    static void Put(State state, int other, int yields, float side)
    {
        for (int i = 0; i < state.Pairs.Count; i++)
        {
            var p = state.Pairs[i];
            if (p.Other != other) continue;

            state.Pairs[i] = (other, yields != 0 ? yields : p.Yields, side != 0 ? side : p.Side, Keep);
            return;
        }

        state.Pairs.Add((other, yields, side, Keep));
    }

    static void Age(State state, float dt)
    {
        for (int i = state.Pairs.Count - 1; i >= 0; i--)
        {
            var p = state.Pairs[i];
            if (p.Left - dt <= 0) state.Pairs.RemoveAt(i);
            else state.Pairs[i] = p with { Left = p.Left - dt };
        }
    }
}
