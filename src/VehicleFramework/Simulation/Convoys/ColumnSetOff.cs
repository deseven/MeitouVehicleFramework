using System.Globalization;
using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Ground vehicles sent by one order setting off from where they stand, parked among each other (engine choice): one at a time manoeuvres.
/// Those whose turn has not come stand still, search nothing and are closed ground for everyone else. The next one is let go once nobody
/// released is still within <see cref="ClusterGap"/> of those waiting (looked at every <see cref="LookSeconds"/>): of those waiting, the
/// one with the shortest way out (<see cref="ColumnExits"/>: ahead, its swept body clear of every body round it and of what those still on
/// their way out will sweep), and so the column's order is the order they set off in. When none has a clear way out and nothing of the
/// column moves for <see cref="IdleSeconds"/>, the foremost along the way is let go to find its own. Seconds of game time: the same in
/// every run.
/// </summary>
internal static class ColumnSetOff
{
    const float LookSeconds = 0.5f, ClusterGap = 40, IdleSeconds = 3;

    /// <summary>
    /// The speed a member drives its way out at (units per second), the most seconds it may take before it finds its own way on, and how
    /// near its way's end (units past half its length) it is out.
    /// </summary>
    internal const float ExitSpeed = 40, ExitSeconds = 40, ExitEnd = 10;

    /// <summary>
    /// How near the backing leg's end (units) it goes ahead, and the seconds after it is let go within which the path it is given is its
    /// own still (later, a path gone means it backed off something).
    /// </summary>
    const float BackEnd = 10, ExitStart = 0.2f;

    /// <summary>
    /// How far round a member another vehicle's body counts for its way out (units).
    /// </summary>
    const float ExitReach = 1500;

    /// <summary>
    /// The ground cost past which a way out does not go (<see cref="GroundMap.Unit"/> a flat cell; about 20 degrees of slope).
    /// </summary>
    internal const float ExitRough = 6 * GroundMap.Unit;

    /// <summary>
    /// The speed under which a member stands (units per second).
    /// </summary>
    const float StandSpeed = 3;

    /// <summary>
    /// A new ground column's members as they stand, nearest the target first, and the one that sets off first in front as the leader: the
    /// one whose way out of their cluster is the shortest (<see cref="Depart"/>); when nobody has a clear way out, the foremost with a
    /// manned turret, or the foremost, and it finds its own. The others wait their turn.
    /// </summary>
    internal static void Gather(World world, VehicleSystem system, VehicleColumns columns, VehicleColumn column, List<Vehicle> byFront, Vector3 target)
    {
        var way = Head(column, byFront, target);
        column.Forming = true;
        column.FormArc = MathF.Min(byFront.Sum(TrainShape.Length) + (byFront.Count - 1) * GroundColumn.RestGap, way.Length() * GroundColumn.FormShare);

        var first = Next(columns, column, system.All, system.GroundMap);
        if (first is null)
        {
            var leader = byFront.FirstOrDefault(Armed) ?? byFront[0];
            LetGo(world, column, leader, null);
            return;
        }

        LetGo(world, column, first.Value.Vehicle, first.Value.Way);
    }

    /// <summary>
    /// Takes <paramref name="members"/> on as <paramref name="column"/>'s, each waiting its turn; the way they go out of their cluster, from their
    /// middle to <paramref name="target"/>.
    /// </summary>
    static Vector2 Head(VehicleColumn column, List<Vehicle> members, Vector3 target)
    {
        var middle = members.Aggregate(Vector2.Zero, (sum, v) => sum + Flat(v.Position)) / members.Count;
        var way = Flat(target) - middle;
        column.Way = way.LengthSquared() > 1 ? Vector2.Normalize(way) : Vector2.UnitY;
        column.Members.AddRange(members);
        foreach (var v in members) column.Departures[v] = new VehicleColumn.Departure();

        return way;
    }

    /// <summary>
    /// Has <paramref name="v"/>'s way to its goal planned from the end of <paramref name="exit"/>, its way out, while it stands
    /// (<see cref="VehicleRoute.Ahead"/>): the player sees the plan, or that there is no way, before anything moves.
    /// </summary>
    internal static void PlanAhead(Vehicle v, IReadOnlyList<Vector3> exit)
    {
        v.Route.Ahead = (exit[^1], Flat(exit[^1]) - Flat(exit[^2]));
        Hold(v);
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s way from its way out on is still being planned.
    /// </summary>
    static bool Planning(Vehicle v) => v.Route is { Ahead: not null, Planned: null };

    /// <summary>
    /// Whether somebody is at one of the vehicle's armed weapon stations.
    /// </summary>
    static bool Armed(Vehicle v)
    {
        for (int i = 0; i < v.Stations.Length; i++)
            if (v.Stations[i].Armed && VehicleWeapons.Seat(v, i) >= 0) return true;

        return false;
    }

    /// <summary>
    /// A group sent by one order that makes no column (a short way, or not going together): those of its ground vehicles parked in a cluster
    /// (<see cref="ClusterGap"/> of each other) set off one at a time as a column's do (<see cref="Depart"/>), each on its way out and then
    /// on its own to its own place; the others wait still. Two or more, or one sent alone from among parked vehicles, else nothing is done.
    /// All their ways are planned before the first moves, each from the way out it would have with those before it gone.
    /// </summary>
    internal static void Scatter(World world, VehicleSystem system, VehicleColumns columns, IReadOnlyList<Vehicle> ordered, IReadOnlyDictionary<Vehicle, Vector3> places,
        Vector3 target, int convoy)
    {
        var sent = ordered.Where(v => v.Definition.Medium == VehicleMedium.Ground && v.Definition.Walker is null && places.TryGetValue(v, out var place)
            && v.Route.Goal == place && v.Route.Final is null && v.Route.Forced == 0 && !v.Route.Steering && v.GroundSpeed < StandSpeed).ToList();
        var bodies = sent.ToDictionary(v => v, v => { var discs = new List<ColumnExits.Disc>(); ColumnExits.Discs(v.Train, discs); return discs; });
        var members = sent.Where(v => sent.Any(o => o != v && ColumnExits.Gap(v.Train, bodies[o]) < ClusterGap)).ToList();
        // One sent alone from among parked ones sets off on a way out too: squeezing out on its own way, it pushed against them.
        if (sent.Count == 1 && Parked(sent[0], system.All).Any()) members = sent;
        if (members.Count == 0 || members.Count < 2 && sent.Count > 1) return;

        var column = new VehicleColumn { Scatter = true };
        Head(column, members, target);
        foreach (var v in members) column.Places[v] = places[v];
        columns.Register(column, convoy);

        var first = Next(columns, column, system.All, system.GroundMap);
        var gone = new HashSet<Vehicle>();
        for (var next = first; next is { } leaves; next = Next(columns, column, system.All, system.GroundMap, gone))
        {
            PlanAhead(leaves.Vehicle, Points(leaves.Vehicle, leaves.Way));
            gone.Add(leaves.Vehicle);
        }

        if (first is null) LetGo(world, column, members[0], null);
        else LetGo(world, column, first.Value.Vehicle, first.Value.Way);
        foreach (var v in members)
            if (!column.Departures[v].Released) Hold(v);
        if (CombatTrace.On) CombatTrace.State(world, column.Departed[0], "column-formed", $"set-off {string.Join(",", members.Select(m => m.Id.Value))}");
    }

    /// <summary>
    /// The standing ground vehicles <paramref name="v"/> and those it tows stand among (within <see cref="ClusterGap"/>), none it rides on or that
    /// rides.
    /// </summary>
    static IEnumerable<Vehicle> Parked(Vehicle v, IReadOnlyList<Vehicle> all)
    {
        foreach (var other in all)
        {
            if (other.Head == v || other.Carrier is not null || v.Carrier is not null || other.Aloft || other.Definition.Medium != VehicleMedium.Ground
                || other.GroundSpeed >= StandSpeed || other.Id.Value == v.Under) continue;

            var discs = new List<ColumnExits.Disc>();
            ColumnExits.Discs(ColumnExits.Body.Of(other), discs);
            if (ColumnExits.Gap(v.Train, discs) < ClusterGap) yield return other;
        }
    }

    /// <summary>
    /// A setting-off group's tick (<see cref="Scatter"/>): one sent elsewhere or stopped leaves it, the others go on setting off; whether it
    /// is still setting any off.
    /// </summary>
    internal static bool Scattering(World world, VehicleColumns columns, VehicleColumn column, IReadOnlyList<Vehicle> all, GroundMap? map, float dt)
    {
        foreach (var gone in column.Members.Where(v => v.Route.Goal != column.Places[v]).ToArray()) VehicleColumns.Release(column, gone);
        if (column.Members.Count == 0) return false;

        Depart(world, columns, column, all, map, dt);
        foreach (var v in column.Members)
            if (!column.Departures[v].Released) Hold(v);

        if (column.Members.Any(v => column.Departures[v] is { Released: false } or { Out: false })) return true;

        if (CombatTrace.On) CombatTrace.State(world, column.Members[0], "column-done", $"set off, {column.Members.Count} left");
        foreach (var v in column.Members.ToArray()) VehicleColumns.Release(column, v);
        return false;
    }

    /// <summary>
    /// Each tick of a ground column: the members on their way out checked (out at their way's end, when backing off something cleared it
    /// or after <see cref="ExitSeconds"/>: then a leader drives its way to its goal and a follower finds its to the trail), and the next one let
    /// go. Nobody moves until the ways planned from their ways out are in (<see cref="PlanAhead"/>), nor while they wait for steam
    /// (<see cref="Vehicle.Awaits"/>).
    /// </summary>
    internal static void Depart(World world, VehicleColumns columns, VehicleColumn column, IReadOnlyList<Vehicle> all, GroundMap? map, float dt)
    {
        if (column.Members.Any(v => Planning(v) || v.Awaits))
        {
            // Sent elsewhere while on its way out, it stands until its new way is in and then goes on out as it was.
            foreach (var v in column.Members)
                if (column.Departures[v] is { Released: true, Out: false } waits)
                {
                    Hold(v);
                    (waits.Seconds, waits.Backing) = (0, waits.Backed ? null : waits.Backing);
                }

            return;
        }

        foreach (var v in column.Members)
        {
            var d = column.Departures[v];
            if (!d.Released || d.Out) continue;

            d.Seconds += dt;
            if (Exiting(v, d) is not { } why) continue;

            d.Out = true;
            VehicleColumns.Free(v);
            // Out before its way's end, it finds its way onto the one planned from there.
            v.Route.Rejoin = why != AtEnd && v.Route.PlanFor is not null;
            if (CombatTrace.On) CombatTrace.State(world, v, "column-out", string.Create(CultureInfo.InvariantCulture, $"{why} after {d.Seconds:0.0} s"));
        }

        if (column.Departures.Values.All(d => d.Released)) return;
        if ((column.Look -= dt) > 0) return;

        column.Look = LookSeconds;
        if (Next(columns, column, all, map) is { } next)
        {
            column.Idle = 0;
            LetGo(world, column, next.Vehicle, next.Way);
            return;
        }

        bool still = column.Members.All(m => m.GroundSpeed < StandSpeed);
        column.Idle = still ? column.Idle + LookSeconds : 0;
        if (column.Idle < IdleSeconds) return;

        column.Idle = 0;
        var foremost = column.Members.Where(m => !column.Departures[m].Released).MaxBy(m => Vector2.Dot(Flat(m.Position), column.Way))!;
        LetGo(world, column, foremost, null);
    }

    /// <summary>
    /// Why a member is out when it got to the end of its way out (<see cref="Exiting(Vehicle, VehicleColumn.Departure)"/>).
    /// </summary>
    const string AtEnd = "end";

    /// <summary>
    /// Keeps <paramref name="v"/> on its way out (its backing leg's path, then the way ahead); why it is out (null: it is not): at the end,
    /// its path cleared (it got stuck and backed off something) or <see cref="ExitSeconds"/> passed.
    /// </summary>
    static string? Exiting(Vehicle v, VehicleColumn.Departure d)
    {
        var route = v.Route;
        if (d.Exit is not { } exit) return "no way";
        if (d.Seconds >= ExitSeconds) return "time";
        if (route.Reversing > 0) return null;

        if (d.Backing is { } backing && !d.Backed && Vector2.Dot(Flat(v.Position) - d.From, -d.Heading) < d.Back - BackEnd)
        {
            if (ReferenceEquals(route.Path, backing)) return null;
            if (d.Seconds > ExitStart) return "path gone";   // it backed off something: it finds its own way

            route.Trail(backing, [], route.Beyond);
            return null;
        }

        d.Backed = true;
        if (Ended(v, exit)) return AtEnd;
        if (ReferenceEquals(route.Path, exit)) return null;
        if (!ReferenceEquals(route.Path, d.Backing) && (d.Backing is not null || d.Seconds > ExitStart)) return "path gone";

        route.Trail(exit, [], route.Beyond);
        return null;
    }

    /// <summary>
    /// Whether <paramref name="v"/> is at the end of its way out: within half its length and <see cref="ExitEnd"/> of its last point, or past
    /// the line across it there.
    /// </summary>
    static bool Ended(Vehicle v, IReadOnlyList<Vector3> exit)
    {
        var end = Flat(exit[^1]);
        var along = end - Flat(exit[^2]);
        float reach = v.Definition.Size.Z / 2 + ExitEnd;
        if (Vector2.Distance(Flat(v.Position), end) < reach) return true;

        return along.LengthSquared() > NoDirection && Vector2.Dot(Flat(v.Position) - end, Vector2.Normalize(along)) >= 0;
    }

    /// <summary>
    /// The next one to set off and its way out, or null: nobody while one let go is still among those waiting (on its way out or past its end),
    /// else as <see cref="Depart"/> says. The ways out of those still on theirs block it, whichever order sent them:
    /// two groups sent at once from one cluster set off into each other's ways. As if those of <paramref name="gone"/> had left already.
    /// </summary>
    static (Vehicle Vehicle, ColumnExits.Way Way)? Next(VehicleColumns columns, VehicleColumn column, IReadOnlyList<Vehicle> all, GroundMap? map,
        HashSet<Vehicle>? gone = null)
    {
        var waiting = column.Members.Where(m => !column.Departures[m].Released && gone?.Contains(m) != true).ToList();
        if (waiting.Count == 0) return null;

        var waitingDiscs = new List<ColumnExits.Disc>();
        foreach (var w in waiting) ColumnExits.Discs(w.Train, waitingDiscs);
        foreach (var m in column.Members)
        {
            var d = column.Departures[m];
            // Out at a short way's end or with none, it still drives through the others on its own way: the next one's way out, found past
            // its body, had them meet.
            if (d.Released && ColumnExits.Gap(m.Train, waitingDiscs) < ClusterGap) return null;
        }

        Func<Vector2, bool>? open = map is null ? null : p =>
        {
            var cell = map.CellAt(GroundMap.CellOf(p.X), GroundMap.CellOf(p.Y));
            return cell.Cost != GroundMap.Closed && cell.Cost <= ExitRough;
        };

        (Vehicle Vehicle, ColumnExits.Way Way, float Front)? best = null;
        foreach (var v in waiting)
        {
            var blocks = new List<ColumnExits.Disc>();
            foreach (var other in all)
            {
                if (other.Head == v || other.Carrier is not null || gone?.Contains(other.Head) == true) continue;
                if (Vector2.Distance(Flat(other.Position), Flat(v.Position)) > ExitReach) continue;

                ColumnExits.Discs(ColumnExits.Body.Of(other), blocks);
                if ((columns.Of(other) ?? column).Departures.TryGetValue(other, out var d) && d is { Released: true, Out: false, Exit: { } exit })
                    // What it tows still comes after it over the way it has behind it.
                    ColumnExits.Sweep([.. exit.Select(Flat)], ReferenceEquals(other.Route.Path, exit) && other.Towing is null ? other.Route.Next : 0,
                        other.Definition.Size.Z, 2 * TrainShape.HalfWidth(other), blocks);
            }

            // Past the front of those still waiting; the last to go, or one alone, past the parked ones it stands among.
            var cluster = waiting.Count > 1 ? all.Where(o => o.Head != v && waiting.Contains(o.Head)) : Parked(v, all);
            float front = cluster.Select(w => Vector2.Dot(Flat(w.Position), column.Way) + w.Definition.Radius).DefaultIfEmpty(float.MinValue).Max();
            var body = ColumnExits.Body.Of(v) with { Width = 2 * TrainShape.HalfWidth(v) };
            float circle = TrainShape.Circle(v);
            var found = ColumnExits.Find(body, circle, column.Way, front, blocks, open, out int bodies, out int ground, backs: v.Towing is null);
            if (RouteTrace.On)
                RouteTrace.Write($"column-exit {v.Definition.Id}#{v.Id.Value} turning {circle:0}: {(found is null ? "none" : $"{found.Length:0} back {found.Back:0}")} (ways met a body {bodies}, bad ground {ground})");
            if (found is null) continue;

            float ahead = Vector2.Dot(body.At, column.Way);
            if (best is { } b && (found.Length > b.Way.Length || found.Length == b.Way.Length && ahead <= b.Front)) continue;

            best = (v, found, ahead);
        }

        return best is { } chosen ? (chosen.Vehicle, chosen.Way) : null;
    }

    /// <summary>
    /// <paramref name="v"/>'s turn to set off came: on <paramref name="way"/> (null: none, it is out at once and finds its own way), next
    /// in the column's order after those let go before it; the first is the leader.
    /// </summary>
    static void LetGo(World world, VehicleColumn column, Vehicle v, ColumnExits.Way? way)
    {
        var d = column.Departures[v];
        (d.Released, d.Out, d.Backed, d.Seconds, d.Exit, d.Backing, d.Back) = (true, way is null, false, 0, null, null, 0);
        if (way is not null)
        {
            float y = v.Position.Y;
            var body = ColumnExits.Body.Of(v);
            (d.From, d.Heading, d.Back) = (body.At, body.Forward, way.Back);
            d.Exit = Points(v, way);
            // The backing leg's path runs half a body on past its end: the driver holds that far short of a path's end.
            var end = body.At - body.Forward * (way.Back + body.Length / 2);
            if (way.Back > 0) d.Backing = [v.Position, new Vector3(end.X, y, end.Y)];
        }

        column.Departed.Add(v);
        Arrange(column);
        if (way is null)
        {
            v.Route.Planned = null;   // planned from a way out it does not have
            VehicleColumns.Free(v);
        }

        if (CombatTrace.On)
            CombatTrace.State(world, v, "column-set-off",
                $"#{column.Departed.Count} " + (way is null ? "own way" : string.Create(CultureInfo.InvariantCulture, $"way out {way.Length / 10:0} m, back {way.Back / 10:0.#} m")));
    }

    static List<Vector3> Points(Vehicle v, ColumnExits.Way way) => way.Points.Select(p => new Vector3(p.X, v.Position.Y, p.Y)).ToList();

    /// <summary>
    /// The members in the column's order: those let go in the order they were, then those waiting as they were.
    /// </summary>
    static void Arrange(VehicleColumn column)
    {
        var order = column.Departed.Where(column.Members.Contains).Concat(column.Members.Where(m => !column.Departed.Contains(m))).ToList();
        column.Members.Clear();
        column.Members.AddRange(order);
        foreach (var m in column.Members.Skip(1))
            if (!column.Followers.ContainsKey(m)) column.Followers[m] = new VehicleColumn.Follower();
    }

    /// <summary>
    /// A member that waits its turn: it stands where it is and searches nothing.
    /// </summary>
    internal static void Hold(Vehicle v)
    {
        var route = v.Route;
        if (route.Trailing && route.Path.Count == 0 && route.Chase is null) return;

        route.Trail([], [], route.Beyond);
    }
}
