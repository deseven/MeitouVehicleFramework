using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The columns (<see cref="VehicleColumn"/>): made by a move order, stepped each tick, and ended. How one sets off from where its members stand is
/// <see cref="ColumnSetOff"/>'s, how a ground one drives <see cref="GroundColumn"/>'s and where it stops <see cref="ColumnParking"/>'s, how
/// hulls sail <see cref="HullColumn"/>'s. Serial phases.
/// </summary>
internal sealed class VehicleColumns
{
    /// <summary>
    /// How far from the target a move order must start to make a column (units).
    /// </summary>
    const float Far = 1500;

    readonly Dictionary<int, VehicleColumn> _columns = [];

    /// <summary>
    /// The column <paramref name="v"/> is in, or null.
    /// </summary>
    public VehicleColumn? Of(Vehicle v) => _columns.TryGetValue(v.Convoy, out var column) && column.Places.ContainsKey(v) ? column : null;

    /// <summary>
    /// What is left of the route of the column of hulls <paramref name="v"/> sails in, from where it is on it: its own path is only the piece of
    /// that it steers by. For a vehicle on its way out of a cluster, the way planned from there on. Else empty, also until the column has the
    /// route of its last order.
    /// </summary>
    public IReadOnlyList<Vector3> RouteAhead(Vehicle v)
    {
        if (v.Route.Planned is { } planned) return planned.Path;
        if (Of(v) is not { Water: true, Routed: true, Trail.Count: > 1 } column) return [];

        float arc = column.State(v).Arc;
        var ahead = new List<Vector3>();
        for (int k = 0; k < column.Trail.Count; k++)
            if (column.Arc[k] > arc) ahead.Add(new Vector3(column.Trail[k].X, v.Position.Y, column.Trail[k].Y));

        return ahead;
    }

    /// <summary>
    /// Whether <paramref name="v"/> is on its way out of its ground column's cluster (<see cref="ColumnSetOff.Depart"/>).
    /// </summary>
    public bool Exiting(Vehicle v) => Of(v) is { Water: false } column && column.Departures.TryGetValue(v, out var d) && d is { Released: true, Out: false };

    /// <summary>
    /// Whether <paramref name="v"/> and <paramref name="other"/> are on one ground column's trail (its leader or followers out of the cluster
    /// and not parking): the column keeps them apart, not <see cref="GroundAvoidance"/>.
    /// </summary>
    public bool Together(Vehicle v, Vehicle other)
    {
        if (v.Convoy != other.Convoy || Of(v) is not { Water: false, Scatter: false } column || Of(other) != column) return false;

        return OnTrail(column, v) && OnTrail(column, other);
    }

    static bool OnTrail(VehicleColumn column, Vehicle v) =>
        column.Departures.TryGetValue(v, out var d) && d.Out && (!column.Followers.TryGetValue(v, out var f) || f.Parking is null);

    /// <summary>
    /// The least tip of the members of the ground column <paramref name="v"/> is in (<see cref="Stability"/>; null: it is in none): the whole
    /// column takes its bends and tilted ground as its least stable member can, so the pace is one all of them hold.
    /// </summary>
    public float? Tip(Vehicle v) => Of(v) is { Water: false, Scatter: false } column ? column.Members.Min(m => Stability.Tip(m.Definition)) : null;

    /// <summary>
    /// The cap of <paramref name="v"/> as a member of a column (null: it is in none, or it is the leader of one that is there).
    /// </summary>
    public float? Cap(Vehicle v)
    {
        if (Of(v) is not { } column) return null;
        if (column.Scatter)
            return column.Departures.TryGetValue(v, out var setting) ? !setting.Released ? 0 : !setting.Out ? ColumnSetOff.ExitSpeed : null : null;
        if (column.Members[0] == v) return column.Finishing ? null : column.LeaderCap;
        if (!column.Followers.TryGetValue(v, out var f)) return null;

        return f.Parking is { } spot ? ColumnParking.Cap(v, spot) : f.Cap;
    }

    /// <summary>
    /// Whether <paramref name="v"/> comes after <paramref name="other"/> in their column and keeps clear of it: later in the column's
    /// order, or by the hulls' rules.
    /// </summary>
    public static bool After(VehicleColumn column, Vehicle v, Vehicle other)
    {
        if (!column.Water || !column.Routed) return column.Members.IndexOf(v) > column.Members.IndexOf(other);

        // One on its way to its place (on a way of its own, or in an outer lane) keeps clear of one that sails in its own; a flanker of the hulls of the middle (the large ones
        // hold their course, the small ones about them keep out of their way); else the one whose place is behind.
        var (mine, theirs) = (column.State(v), column.State(other));
        if (mine.Joined != theirs.Joined) return theirs.Joined;
        if (column.Layout is { } layout && layout.TryGetValue(v, out var slot) && layout.TryGetValue(other, out var their) && slot.Side == 0 != (their.Side == 0))
            return slot.Side != 0;

        return mine.Place < theirs.Place;
    }

    /// <summary>
    /// <paramref name="v"/>'s part in its column (null: in none): lead, wait (its turn has not come), exit (on its way out), follow or done.
    /// </summary>
    public string? Role(Vehicle v)
    {
        if (Of(v) is not { } column) return null;
        if (v.Route.Reached) return "done";
        if (column.Departures.TryGetValue(v, out var d) && !d.Released) return "wait";
        if (d is { Out: false }) return "exit";
        if (column.Scatter) return "out";

        return column.Members[0] == v ? "lead" : "follow";
    }

    /// <summary>
    /// <paramref name="v"/>'s state in its column for the console and the traces (null: in none).
    /// </summary>
    public string? Describe(Vehicle v)
    {
        if (Of(v) is not { } column || Role(v) is not { } role) return null;
        if (role == "done") return role;
        if (column.Scatter) return $"set-off {role} #{column.Departed.IndexOf(v) + 1}";

        int place = column.Members.IndexOf(v);
        if (column.Members[0] == v)
            return $"lead{(role == "exit" ? " exit" : "")} {column.Stretch:0}{(column.Forming ? " forming" : "")}{(column.Waiting ? " waiting" : "")}{(column.Finishing ? " finishing" : "")} c{column.LeaderCap:0}";
        if (role is "wait" or "exit") return $"{(role == "wait" ? "waiting" : "exit")} #{place}";

        var f = column.Followers[v];
        if (!f.Started) return $"waiting #{place}";

        return $"{(v.Route.Trailing ? "trail" : "rejoin")} {f.Behind:0} #{place} c{f.Cap:0}{(column.Water ? $" {(f.Own ? "own" : "line")} wide {f.Wide:0.00}" : "")}";
    }

    /// <summary>
    /// Whether <paramref name="v"/> sails on its line in a column of hulls (not on a way of its own to it).
    /// </summary>
    public bool Stationed(Vehicle v) => Of(v) is { Water: true, Routed: true } column && column.State(v).Joined;

    /// <summary>
    /// A hull's place in its column and how it comes to it, for the trace; null in none.
    /// </summary>
    public (Vector2 Spot, string Mode)? Traced(Vehicle v)
    {
        if (Of(v) is not { Water: true, Routed: true } column) return null;

        var f = column.State(v);
        return (f.Spot, HullColumn.Mode(f));
    }

    /// <summary>
    /// Whether <paramref name="v"/> is in a column of hulls on its way (not at its route's end, where a hull may beach).
    /// </summary>
    public bool Sailing(Vehicle v) => Of(v) is { Water: true, Routed: true, Pinned: false, Ending: false };

    /// <summary>
    /// A move order's vehicles (nearest the target first) and their places: those on plain drives there that go together (<see cref="Grouped"/>)
    /// make a column when they are at least two of one medium and start <see cref="Far"/> from the target, a ground column in the order its
    /// members get out of their cluster (<see cref="ColumnSetOff.Gather"/>), a sea column by <see cref="HullFormation.SeaLeader"/>; its
    /// leader is sent to the target itself. The same vehicles sent again while they are a column stay one, with its trail.
    /// </summary>
    public void Form(World world, VehicleSystem system, IReadOnlyList<Vehicle> ordered, IReadOnlyDictionary<Vehicle, Vector3> places, Vector3 target,
        int convoy, bool steer)
    {
        foreach (var medium in new[] { VehicleMedium.Ground, VehicleMedium.Water })
        {
            var members = ordered.Where(v => v.Definition.Medium == medium && Grouped(world, v, system.CharacterSpeeds) && places.TryGetValue(v, out var place)
                && v.Route.Goal == place && v.Route.Final is null && v.Route.Forced == 0 && !VehicleDeckRoutes.Aboard(system, v)).ToList();
            if (members.Count < 2 || Vector2.Distance(Flat(members[0].Position), Flat(target)) < Far)
            {
                if (medium == VehicleMedium.Ground) ColumnSetOff.Scatter(world, system, this, ordered, places, target, convoy);
                continue;
            }

            // Only a column is taken on: vehicles still setting off one at a time (Scatter) have no file to keep.
            var old = _columns.FirstOrDefault(c => !c.Value.Finishing && !c.Value.Scatter && c.Value.Members.Count == members.Count && members.All(c.Value.Members.Contains));
            var column = old.Value ?? new VehicleColumn();
            if (old.Value is not null) _columns.Remove(old.Key);
            else if (medium == VehicleMedium.Water)
            {
                column.Members.AddRange(members.OrderByDescending(v => v == HullFormation.SeaLeader(members)));
                foreach (var v in column.Members.Skip(1)) column.Followers[v] = new VehicleColumn.Follower();
            }
            else
            {
                ColumnSetOff.Gather(world, system, this, column, members, target);
                foreach (var v in column.Members.Skip(1)) column.Followers[v] = new VehicleColumn.Follower();
            }

            column.Places.Clear();
            column.Arrived.Clear();
            foreach (var v in column.Members) column.Places[v] = places[v];
            column.Routed = false;   // hulls: the route is taken anew from the leader's way to this order's point

            var leader = column.Members[0];
            VehicleDeckRoutes.Start(world, system, leader, target, steer);
            column.Places[leader] = target;
            if (medium == VehicleMedium.Ground && !steer && column.Departures[leader] is { Out: false, Exit: { } exit }) ColumnSetOff.PlanAhead(leader, exit);

            // Hulls whose turn to set off has not come lie still, and the leader's way is searched round them.
            if (medium == VehicleMedium.Water && !steer)
                foreach (var v in column.Members.Skip(1)) v.Route.Lying = !column.Followers[v].Released;

            Register(column, convoy);
            if (CombatTrace.On)
                CombatTrace.State(world, leader, "column-formed", $"{(medium == VehicleMedium.Water ? "water" : "ground")} order {string.Join(",", column.Members.Select(m => m.Id.Value))}");
        }
    }

    /// <summary>
    /// Takes <paramref name="column"/> on as one of the order's columns. Each has a number of its own: the convoy's for the first, and for the
    /// second (an order's hulls beside its ground vehicles) the one <see cref="VehicleConvoys.OrderOf"/> reads the convoy's from.
    /// </summary>
    internal void Register(VehicleColumn column, int convoy)
    {
        int key = convoy;
        while (_columns.ContainsKey(key)) key = -key - 1;
        foreach (var v in column.Members) v.Convoy = key;
        _columns[key] = column;
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s driver takes it along with the others of its order (<see cref="VehicleConvoys.Together"/>).
    /// </summary>
    static bool Grouped(World world, Vehicle v, bool characters) =>
        world.Characters.TryResolveNext(v.Driver, out int slot) && world.Characters.Cold(slot) is { } driver && VehicleConvoys.Together(driver, characters);

    /// <summary>
    /// Before the drivers drive: each column's members checked, a ground column's next member let go (<see cref="ColumnSetOff.Depart"/>),
    /// its trail grown, its followers' paths and everyone's caps set; once the leader is there the followers close up and stop, and with
    /// all of them stopped the column is gone. A column's member that was told to stop on the way stops the others too
    /// (<see cref="Cancel(World, Vehicle, string)"/>); one that can't go on stopped them before (<see cref="VehicleConvoys.Check"/>).
    /// <paramref name="characters"/>: the drivers' own speed modes hold (<see cref="SetSpeedControl"/>).
    /// </summary>
    public void Step(World world, IReadOnlyList<Vehicle> all, GroundMap? map, Func<float, float, float>? terrain, float dt, bool characters)
    {
        foreach (var (key, column) in _columns.ToArray())
        {
            foreach (var v in column.Members)
                if (Done(v)) column.Arrived.Add(v);

            // Vehicles only setting off together go on without one that was told to stop (ColumnSetOff.Scattering lets it go).
            if (!column.Scatter && Stopped(column) is { } stopped)
            {
                Cancel(world, key, column, stopped, "stopped");
                continue;
            }

            if (column.Scatter)
            {
                if (!ColumnSetOff.Scattering(world, this, column, all, map, dt)) _columns.Remove(key);
                continue;
            }

            // A member sent elsewhere or no longer going with the others (Grouped) goes its own way; when the leader does, the next one leads.
            foreach (var gone in column.Members.Where(v => !column.Arrived.Contains(v) && (v.Route.Goal != column.Places[v] || !Grouped(world, v, characters))).ToArray())
            {
                if (CombatTrace.On) CombatTrace.State(world, gone, "column-left", "sent elsewhere");
                Release(column, gone);
            }

            if (column.Members.Count < 2 || column.Members.All(column.Arrived.Contains))
            {
                if (CombatTrace.On && column.Members.Count > 0) CombatTrace.State(world, column.Members[0], "column-done", $"{column.Members.Count} left");
                foreach (var v in column.Members.ToArray()) Release(column, v);

                _columns.Remove(key);
                continue;
            }

            var leader = column.Members[0];
            if (column.Followers.Remove(leader, out var was)) Lead(world, column, leader, was);
            column.Finishing |= column.Arrived.Contains(leader);
            if (column.Water)
            {
                HullColumn.Sail(column, leader, terrain, dt);
                continue;
            }

            ColumnSetOff.Depart(world, this, column, all, map, dt);
            leader = column.Members[0];
            if (column.Followers.Remove(leader, out was)) Lead(world, column, leader, was);
            if (column.Departures[leader].Out) GroundColumn.Grow(column, leader, map);
            GroundColumn.Drive(world, column, leader, all, map, dt);
        }
    }

    /// <summary>
    /// A member whose goal was dropped on the way (not one that got there), or null.
    /// </summary>
    static Vehicle? Stopped(VehicleColumn column) => column.Members.FirstOrDefault(v => v.Route.Goal is null && !v.Route.Reached && !column.Arrived.Contains(v));

    /// <summary>
    /// Whether a member got there (its goal reached and dropped).
    /// </summary>
    internal static bool Done(Vehicle v) => v.Route.Goal is null && v.Route.Reached;

    /// <summary>
    /// A new leader (<paramref name="was"/>: its state as a follower). On the trail with the others behind it, the trail is kept up to where it
    /// is and goes on from there; else it starts again where it is, and the others find their way to it. Either way it finds its own way
    /// to its goal from here.
    /// </summary>
    static void Lead(World world, VehicleColumn column, Vehicle leader, VehicleColumn.Follower was)
    {
        bool keep = !column.Water && was.Started && leader.Route.Trailing && column.Trail.Count > 1
            && Vector2.Distance(Flat(leader.Position), column.Trail[Math.Min(was.At, column.Trail.Count - 1)]) < GroundColumn.RejoinFar;
        Free(leader);
        if (keep)
        {
            int count = Math.Min(was.At + 1, column.Trail.Count);
            column.Trail.RemoveRange(count, column.Trail.Count - count);
            column.Arc.RemoveRange(count, column.Arc.Count - count);
            column.Cost.RemoveRange(count, column.Cost.Count - count);
            foreach (var f in column.Followers.Values) f.At = Math.Min(f.At, count - 1);
        }
        else
        {
            column.Trail.Clear();
            column.Arc.Clear();
            column.Cost.Clear();
            (column.LeaderCap, column.Routed, column.Layout) = (-1, false, null);
            foreach (var f in column.Followers.Values) f.At = 0;
        }

        if (CombatTrace.On) CombatTrace.State(world, leader, "column-lead", keep ? "trail kept" : "trail anew");
    }

    /// <summary>
    /// Takes <paramref name="v"/> out of its column: it goes on its own way.
    /// </summary>
    internal static void Release(VehicleColumn column, Vehicle v)
    {
        column.Members.Remove(v);
        column.Places.Remove(v);
        column.Followers.Remove(v);
        column.Departures.Remove(v);
        column.Departed.Remove(v);
        Free(v);
    }

    /// <summary>
    /// <paramref name="v"/> no longer follows a trail: it drives the way planned ahead for it (<see cref="VehicleRoute.Planned"/>), or its searches
    /// find its way from here.
    /// </summary>
    internal static void Free(Vehicle v)
    {
        var route = v.Route;
        route.LeaveTrail();
        route.Chase = null;
        if (route.Planned is { } planned && route.Goal is { } goal) route.Drive(goal, planned.Path, planned.Costs);
        route.Ahead = null;
    }

    /// <summary>
    /// Ends the order of every vehicle of <paramref name="failed"/>'s column, which does not go on for <paramref name="why"/> (its own order is
    /// the caller's): a convoy stops as a whole (<see cref="VehicleConvoys.Halt"/>: the others one order sent). Members the combat AI took over
    /// left the column before and fight on. Whether it stopped any.
    /// </summary>
    public bool Cancel(World world, Vehicle failed, string why) => Of(failed) is { } column && Cancel(world, failed.Convoy, column, failed, why);

    bool Cancel(World world, int key, VehicleColumn column, Vehicle failed, string why)
    {
        if (CombatTrace.On) CombatTrace.State(world, failed, "column-cancel", why);
        var others = column.Members.Where(v => v != failed && !Done(v) && !column.Arrived.Contains(v)).ToList();
        foreach (var v in others) v.Route.Halt(v);

        _columns.Remove(key);
        return others.Count > 0;
    }

    /// <summary>
    /// Forgets <paramref name="v"/> (it was removed).
    /// </summary>
    public void Forget(Vehicle v)
    {
        if (Of(v) is { } column) Release(column, v);
    }
}
