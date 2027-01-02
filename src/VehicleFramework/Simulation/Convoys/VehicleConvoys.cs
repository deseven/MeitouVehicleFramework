using System.Numerics;
using Meitou.Simulation.Movement;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Vehicles driven together (engine choice): the vehicles one move order sends make a convoy of their own
/// (<see cref="Vehicle.Convoy"/>), several of them each to its own place of a grid round the target, and those going together
/// (<see cref="Together"/>) far from it a column (<see cref="VehicleColumns"/>); each tick a player's driver keeps to its column's cap, else to its
/// convoy's: what the slowest vehicle is taken at now (<see cref="Vehicle.Ceiling"/>: what it makes, less by its speed limit), and for one ahead of
/// the convoy's hindmost that one's speed, less the farther ahead it is; and it keeps behind another vehicle of
/// its convoy on its way, at that one's speed along the way. Where the characters' own speeds hold instead (<see cref="SetSpeedControl"/>),
/// it keeps to the speed mode the HUD gives it (walk: its walk speed, run: half its top speed by the ground's grip (<see cref="RunCap"/>),
/// free: none, group: the convoy's). A convoy stops as a whole when one of it can't go on (<see cref="Check"/>). Serial phases.
/// </summary>
internal static class VehicleConvoys
{
    /// <summary>
    /// The gap between neighbours of the grid, sideways and along the way (units).
    /// </summary>
    const float SideGap = 40, RowGap = 50;
    /// <summary>
    /// The share of what it makes now a vehicle keeps to in run mode on the best ground (engine choice).
    /// </summary>
    const float RunShare = 0.5f;
    /// <summary>
    /// How much farther along its way than its convoy's hindmost a vehicle may be before it keeps to the hindmost's speed (units), and how much
    /// slower than that it goes per unit farther (per second).
    /// </summary>
    const float LeadSlack = 150, FallBack = 0.25f;
    /// <summary>
    /// The least a vehicle far ahead of its convoy keeps to (units per second; it creeps on rather than stopping).
    /// </summary>
    const float LeadCreep = 5;
    /// <summary>
    /// How near its own place a vehicle is parking (units of way left): it goes on to it whatever the hindmost does. Held back there, the
    /// members bunched short of their places stood in the hindmost's way, and it crept behind them as they crept for it.
    /// </summary>
    const float ParkReach = 300;
    /// <summary>
    /// The gap a vehicle keeps behind another of its convoy on its way (units), how much faster than that one it may close per unit of gap past it
    /// (per second), and how far ahead it looks (seconds of its speed, past its own length).
    /// </summary>
    const float FollowGap = 25, CloseRate = 0.5f, LookSeconds = 3;
    /// <summary>
    /// How far past both bodies' sides another vehicle still counts as on the way (units).
    /// </summary>
    const float WayMargin = 10;
    /// <summary>
    /// The speed (units per second) under which another vehicle without a goal is a parked obstacle, not one to keep behind.
    /// </summary>
    const float ParkedSpeed = 2;

    #region Stopping together

    /// <summary>
    /// The move order <paramref name="v"/>'s convoy was sent by: a second column of one order (its hulls beside its cars) has a number of its own
    /// made from the order's (<see cref="VehicleColumns.Form"/>).
    /// </summary>
    internal static int OrderOf(Vehicle v) => v.Convoy < 0 ? -v.Convoy - 1 : v.Convoy;

    /// <summary>
    /// Whether <paramref name="v"/> is on its way by an order (its last stage or one on the way to it).
    /// </summary>
    internal static bool UnderWay(Vehicle v) => (v.Route.Goal is not null || v.Route.Final is not null) && v.Route.Tactic is null;

    /// <summary>
    /// Each tick before anybody drives: the first of each convoy that was on its way and no longer can go on (<see cref="Vehicle.Able"/>),
    /// whatever took it (out of fuel, broken, without a driver, a part or its footing): the others are to stop (<see cref="Halt"/>). Not one
    /// that was told to stop or got there, nor one that could not go when the order came. A wedge's members are its own to miss
    /// (<see cref="FlightWedges.Step"/>).
    /// </summary>
    public static List<Vehicle> Check(IReadOnlyList<Vehicle> vehicles, FlightWedges wedges)
    {
        var lost = new List<Vehicle>();
        foreach (var v in vehicles)
        {
            bool able = v.Able;
            if (!able && v.Bound != 0 && v.Bound == v.Convoy && !v.Route.Reached && wedges.Of(v) is null && !lost.Any(l => OrderOf(l) == OrderOf(v))) lost.Add(v);

            v.Bound = able && UnderWay(v) ? v.Convoy : 0;
        }

        return lost;
    }

    /// <summary>
    /// Ends the orders of all that were sent with <paramref name="v"/> and are still on their way: a convoy goes on whole or not at all (decided
    /// by the user). One on a ramp or a deck ends its leg there first (it would block the ramp). Whether it stopped any.
    /// </summary>
    public static bool Halt(Vehicle v, IReadOnlyList<Vehicle> vehicles)
    {
        v.Bound = 0;
        if (v.Convoy == 0) return false;

        bool any = false;
        foreach (var other in vehicles)
        {
            if (other == v || other.Convoy == 0 || OrderOf(other) != OrderOf(v) || !UnderWay(other)) continue;

            (any, other.Bound) = (true, 0);
            if (other.Route is { Forced: not 0, Trip.Kind: DeckTripKind.Leave }) other.Route.Final = other.Route.Goal;
            else if (other.Route.Forced == 0) other.Route.Halt(other);
        }

        return any;
    }

    #endregion

    #region Orders

    /// <summary>
    /// The vehicles one move order sends to <paramref name="target"/> (each by its deck lanes, <see cref="VehicleDeckRoutes.Start"/>), a
    /// new convoy (<paramref name="convoy"/>): alone, there (on a way out first from among parked vehicles,
    /// <see cref="ColumnSetOff.Scatter"/>); several, each to its place of a grid round it facing the way they go (from their middle), its
    /// places front row first and none under another vehicle that stands there, given so that their ways in all are the shortest
    /// (<see cref="Assign(IReadOnlyList{Vehicle}, IReadOnlyList{Vector2})"/>): taken by rank as they stood, their ways crossed. With
    /// <paramref name="steer"/> they are under direct control: each drives straight at its point, and no way is planned.
    /// </summary>
    public static void Send(World world, VehicleSystem system, IReadOnlyList<Vehicle> moved, Vector3 target, int convoy, bool steer = false)
    {
        // Under direct control each goes as soon as it can: one without steam yet would have those wait that follow it or keep behind it. Alone
        // until then: it is one of them again with the button's next order after.
        if (steer && moved.Count > 1 && moved.Any(v => v.Heating))
        {
            foreach (var v in moved.Where(v => v.Heating)) Send(world, system, [v], target, ++system.LastConvoy, steer: true);
            moved = [.. moved.Where(v => !v.Heating)];
            if (moved.Count == 0) return;
        }

        // The ways planned at once must know already that they wait for steam (VehicleBoiler.Await, each tick from then on).
        bool awaits = !steer && moved.Any(v => v.Heating);
        foreach (var v in moved) (v.Convoy, v.Awaits) = (convoy, awaits);

        // Air vehicles fly as a wedge of their own (one alone lands by its own point).
        var air = moved.Where(v => v.Flight is not null).ToList();
        foreach (var v in air) v.Flight!.Together = null;
        if (air.Count > 1)
        {
            system.Wedges.Form(world, system, air, target, convoy, steer);
            moved = [.. moved.Except(air)];
            if (moved.Count == 0) return;
        }

        // Ground vehicles sent onto a carrier's deck each find their own place there, one after another (VehicleDeckRoutes): no grid
        // round the point, whose places would lie off the deck. The nearest goes first.
        if (moved.Count > 1 && moved.Where(v => VehicleDeckRoutes.Onto(system, v, target)).ToList() is { Count: > 0 } aboard)
        {
            foreach (var v in aboard.OrderBy(v => Vector2.Distance(Flat(v.Position), Flat(target))).ThenBy(v => v.Id.Value))
            {
                VehicleDeckRoutes.Start(world, system, v, target, steer);
                v.Route.Group = true;
            }

            moved = [.. moved.Except(aboard)];
            if (moved.Count == 0) return;
        }

        var places = new Dictionary<Vehicle, Vector3>();
        if (moved.Count == 1)
        {
            VehicleDeckRoutes.Start(world, system, moved[0], target, steer);
            if (moved[0].Route.Goal is { } goal) ColumnSetOff.Scatter(world, system, system.Columns, moved, new Dictionary<Vehicle, Vector3> { [moved[0]] = goal }, target, convoy);
            return;
        }

        var middle = moved.Aggregate(Vector2.Zero, (sum, v) => sum + Flat(v.Position)) / moved.Count;
        var way = Flat(target) - middle;
        var ahead = way.LengthSquared() > 1 ? Vector2.Normalize(way) : Vector2.UnitY;
        var right = new Vector2(ahead.Y, -ahead.X);
        float side = moved.Max(v => 2 * TrainShape.HalfWidth(v)) + SideGap, row = moved.Max(TrainShape.Length) + RowGap;
        int columns = (int)MathF.Ceiling(MathF.Sqrt(moved.Count));

        var byFront = moved.OrderByDescending(v => Vector2.Dot(Flat(v.Position), ahead)).ThenBy(v => v.Id.Value).ToList();
        var spots = new List<Vector2>();
        float reach = moved.Max(v => v.Definition.Radius);
        for (int r = 0; spots.Count < moved.Count && r <= moved.Count; r++)
        {
            int count = Math.Min(columns, moved.Count - r * columns);
            if (count <= 0) count = columns;
            if (r == moved.Count) count = moved.Count - spots.Count;
            for (int c = 0; c < count; c++)
            {
                var at = Flat(target) + right * (side * (c - (count - 1) / 2f)) - ahead * (row * r);
                // The last row tried takes its places whatever stands there: every vehicle gets one.
                bool occupied = r < moved.Count && system.All.Any(o => !moved.Contains(o.Head) && o.Carrier is null && !o.Aloft
                    && Vector2.Distance(Flat(o.Position), at) < o.Definition.Radius + reach);
                if (!occupied) spots.Add(at);
            }
        }

        var byId = moved.OrderBy(v => v.Id.Value).ToList();
        var given = Assign(byId, spots);
        for (int k = 0; k < byId.Count; k++)
        {
            var at = spots[given[k]];
            places[byId[k]] = new Vector3(at.X, world.Walkability.GroundHeight(at.X, at.Y, target.Y), at.Y);
        }

        foreach (var v in byFront)
        {
            VehicleDeckRoutes.Start(world, system, v, places[v], steer);
            v.Route.Group = true;
        }

        system.Columns.Form(world, system, byFront, places, target, convoy, steer);
    }

    /// <summary>
    /// The spot of <paramref name="spots"/> each vehicle goes to (by its index), each its own, the sum of the straight ways from where they
    /// stand the least (the Hungarian method; such ways never cross). Deterministic: the vehicles come in order of their ids.
    /// </summary>
    internal static int[] Assign(IReadOnlyList<Vehicle> vehicles, IReadOnlyList<Vector2> spots)
    {
        var from = vehicles.Select(v => Flat(v.Position)).ToList();
        return Assign(from, spots);
    }

    internal static int[] Assign(IReadOnlyList<Vector2> from, IReadOnlyList<Vector2> spots)
    {
        int n = from.Count, m = spots.Count;
        if (m < n) throw new ArgumentException("fewer spots than vehicles");

        // Rows the vehicles, columns the spots, 1-based (e-maxx's form).
        var u = new double[n + 1];
        var w = new double[m + 1];
        var p = new int[m + 1];
        var way = new int[m + 1];
        for (int i = 1; i <= n; i++)
        {
            p[0] = i;
            int j0 = 0;
            var least = new double[m + 1];
            var used = new bool[m + 1];
            Array.Fill(least, double.MaxValue);
            do
            {
                used[j0] = true;
                int i0 = p[j0], j1 = 0;
                double delta = double.MaxValue;
                for (int j = 1; j <= m; j++)
                {
                    if (used[j]) continue;
                    double cost = Vector2.Distance(from[i0 - 1], spots[j - 1]) - u[i0] - w[j];
                    if (cost < least[j]) (least[j], way[j]) = (cost, j0);
                    if (least[j] < delta) (delta, j1) = (least[j], j);
                }

                for (int j = 0; j <= m; j++)
                {
                    if (used[j]) (u[p[j]], w[j]) = (u[p[j]] + delta, w[j] - delta);
                    else least[j] -= delta;
                }

                j0 = j1;
            } while (p[j0] != 0);

            do
            {
                int j1 = way[j0];
                p[j0] = p[j1];
                j0 = j1;
            } while (j0 != 0);
        }

        var given = new int[n];
        for (int j = 1; j <= m; j++)
            if (p[j] != 0) given[p[j] - 1] = j - 1;

        return given;
    }

    #endregion

    #region Speed

    /// <summary>
    /// Before the drivers drive: each vehicle's cap for this tick (<see cref="Vehicle.SpeedCap"/>), its convoy's and its own limit's for a
    /// player's driver (its speed mode's where the <paramref name="characters"/> set the speeds, <see cref="SetSpeedControl"/>), and the one that
    /// keeps it behind another of its convoy on its way; and the tip it drives by (<see cref="Vehicle.Tip"/>).
    /// </summary>
    public static void Step(World world, IReadOnlyList<Vehicle> vehicles, VehicleColumns columns, FlightWedges wedges, bool characters)
    {
        var groups = Groups(world, vehicles, characters);
        foreach (var v in vehicles)
        {
            (v.SpeedCap, v.SoftCap) = (float.MaxValue, false);
            v.Tip = columns.Tip(v) ?? Stability.Tip(v);
            if (v.Route.Goal is null || DriverOf(world, v) is not { } cold) continue;

            // The combat AI keeps to no speed mode nor convoy (VehicleCombat), its steer nor its near search's leg: only to those who walk with it.
            // A mod's steer (VehicleClaim) keeps to the vehicle's own limit too, which is none while the AI drives (SpeedLimits).
            if (v.Route.Tactic is not null || v.Combat is { Seeking: true } && v.Route.Chase is not null)
            {
                v.SpeedCap = MathF.Min(Legs(world, v), v.LimitShare < 1 ? v.Ceiling : float.MaxValue);
                continue;
            }

            if (cold.IsPlayer && columns.Cap(v) is { } column) (v.SpeedCap, v.SoftCap) = (column, true);
            // A wedge keeps its own together (FlightWedges): group speed adds nothing to it.
            else if (cold.IsPlayer && !(Together(cold, characters) && wedges.Of(v) is not null))
                v.SpeedCap = characters ? ModeCap(world, v, cold, groups) : GroupCap(v, groups);

            // Its own limit: whatever its convoy has it do to catch up, it goes no faster.
            if (cold.IsPlayer && v.LimitShare < 1 && v.Ceiling < v.SpeedCap) (v.SpeedCap, v.SoftCap) = (v.Ceiling, false);

            // Those who walk with it go no faster than the slowest of them does now.
            if (Legs(world, v) is var legs && legs < v.SpeedCap) (v.SpeedCap, v.SoftCap) = (legs, false);

            // Keeping behind is never soft.
            float behind = FollowCap(v, vehicles, columns);
            if (behind < v.SpeedCap) (v.SpeedCap, v.SoftCap) = (behind, false);
        }
    }

    /// <summary>
    /// The top speed now of the slowest rider of <paramref name="v"/>'s walking seats: the game's own running speed (athletics, the weight
    /// carried, injuries); none: no limit.
    /// </summary>
    static float Legs(World world, Vehicle v)
    {
        float slowest = float.MaxValue;
        for (int s = 0; s < v.Riders.Length; s++)
            if (v.Definition.Seats[s].Walks && world.Characters.TryResolveNext(v.Riders[s], out int slot))
                slowest = MathF.Min(slowest, world.Characters.Next[slot].MaxSpeed);

        return slowest;
    }

    /// <summary>
    /// Whether the vehicle <paramref name="driver"/> drives goes with the others its order sent: any player's driver's does; where the
    /// <paramref name="characters"/> set the speeds (<see cref="SetSpeedControl"/>), one in group speed.
    /// </summary>
    internal static bool Together(CharacterCold driver, bool characters) => driver.IsPlayer && (!characters || driver.RunSpeed == SpeedMode.Group);

    /// <summary>
    /// The cap of a player's driver's speed mode: its walk speed, <see cref="RunCap"/>, none, or in group speed its convoy's
    /// (<see cref="GroupCap"/>).
    /// </summary>
    static float ModeCap(World world, Vehicle v, CharacterCold cold, Dictionary<int, Convoy> groups) => cold.RunSpeed switch
    {
        SpeedMode.Walk => world.Characters.TryResolveNext(v.Driver, out int slot) ? world.Characters.Next[slot].WalkSpeed : float.MaxValue,
        SpeedMode.Run => RunCap(v),
        SpeedMode.Group => GroupCap(v, groups),
        _ => float.MaxValue,
    };

    /// <summary>
    /// The cap of one of a convoy going together: what its slowest is taken at now, and past
    /// <see cref="LeadSlack"/> ahead of the convoy's hindmost that one's ground speed less <see cref="FallBack"/> of the rest (at least
    /// <see cref="LeadCreep"/>; none of that within <see cref="ParkReach"/> of its place, nor for one the hindmost keeps behind). None for
    /// one in no such convoy.
    /// </summary>
    static float GroupCap(Vehicle v, Dictionary<int, Convoy> groups)
    {
        if (!groups.TryGetValue(v.Convoy, out var group)) return float.MaxValue;

        float left = PathPursuit.Remaining(v), ahead = group.Left - left - LeadSlack;
        // Nor one on the hindmost's way just ahead of it: that one keeps behind it (FollowCap), and held for it, both crept at the
        // lead creep and a converging group stood 35-55 m short of its places.
        bool before = group.Hind is { } hind && hind != v && OnWay(hind, v);
        return ahead <= 0 || left <= ParkReach || before ? group.Top : MathF.Min(group.Top, MathF.Max(LeadCreep, group.HindSpeed - ahead * FallBack));
    }

    /// <summary>
    /// The run mode's cap: <see cref="RunShare"/> of what it makes now (<see cref="Vehicle.Makes"/>) times the grip of the ground under the
    /// wheels (their mean, by the ground each met last; concrete's 1, sand's 0.55), so a buggy keeps to half its top speed on a road and
    /// slows down on sand; a boat's is the share alone.
    /// </summary>
    static float RunCap(Vehicle v)
    {
        var d = v.Definition;
        if (v.Wheels.Length == 0 || v.Flight is not null) return v.Makes * RunShare;

        var response = d.Ground ?? GroundResponse.Default;
        float grip = 0;
        foreach (var wheel in v.Wheels) grip += response[wheel.Ground].Grip;

        return v.Makes * RunShare * grip / v.Wheels.Length;
    }

    /// <summary>
    /// A convoy this tick: what its slowest is taken at now, the most way any of it has left (its hindmost's) and the hindmost's ground speed.
    /// </summary>
    readonly record struct Convoy(float Top, float Left, float HindSpeed, Vehicle? Hind, int Count);

    /// <summary>
    /// The convoys going together (<see cref="Together"/>), by convoy (its members on their way). One vehicle by itself is no group where the
    /// vehicles' own limits hold: a cap at what it makes would keep it off full throttle.
    /// </summary>
    static Dictionary<int, Convoy> Groups(World world, IReadOnlyList<Vehicle> vehicles, bool characters)
    {
        var groups = new Dictionary<int, Convoy>();
        foreach (var v in vehicles)
        {
            // One on its way aboard or about a deck goes by its stages and turn (VehicleDeckRoutes): no group to wait for.
            // Convoy 0 is no convoy (the combat AI's, a goal given by no order): each goes on its own.
            if (v.Convoy == 0 || v.Route.Goal is null || v.Route.Final is not null || DriverOf(world, v) is not { } cold || !Together(cold, characters)) continue;

            float left = PathPursuit.Remaining(v);
            var had = groups.GetValueOrDefault(v.Convoy, new Convoy(float.MaxValue, -1, 0, null, 0));
            groups[v.Convoy] = (left > had.Left ? new Convoy(MathF.Min(had.Top, v.Ceiling), left, v.GroundSpeed, v, 0)
                : had with { Top = MathF.Min(had.Top, v.Ceiling) }) with { Count = had.Count + 1 };
        }

        if (!characters)
            foreach (var (convoy, group) in groups)
                if (group.Count == 1) groups.Remove(convoy);

        return groups;
    }

    #endregion

    #region Keeping behind

    /// <summary>
    /// The fastest <paramref name="v"/> may go to stay behind the nearest vehicle of its convoy on its way, one still going: that one's speed
    /// along the way plus <see cref="CloseRate"/> of the gap past <see cref="FollowGap"/>; none without one. Two on each other's way (meeting or
    /// crossing), themselves or with what they tow: the one ahead in their column goes first, else the one with the lower id.
    /// </summary>
    static float FollowCap(Vehicle v, IReadOnlyList<Vehicle> vehicles, VehicleColumns columns)
    {
        float cap = float.MaxValue;
        if (v.Convoy == 0) return cap;

        foreach (var other in vehicles)
        {
            var head = other.Head;
            if (head == v || head.Convoy != v.Convoy || other.Carrier is not null) continue;
            if (columns.Of(v) is { } column && columns.Of(head) == column) continue;   // the column spaces them along its trail
            if (head.Route.Goal is null && other.GroundSpeed < ParkedSpeed) continue;
            if (Gap(v, other) is not { } gap) continue;
            if (OnWay(head, v) && First(v, head, columns)) continue;

            float along = MathF.Max(0, Vector3.Dot(Velocity(other), Way(v)));
            cap = MathF.Min(cap, along + MathF.Max(0, gap - FollowGap) * CloseRate);
        }

        return cap;
    }

    /// <summary>
    /// Whether <paramref name="v"/> goes before <paramref name="other"/> when they are on each other's way: the one ahead in their column, else
    /// the lower id.
    /// </summary>
    static bool First(Vehicle v, Vehicle other, VehicleColumns columns)
    {
        if (columns.Of(v) is { } column && column == columns.Of(other))
            return column.Members.IndexOf(v) < column.Members.IndexOf(other);

        return v.Id.Value < other.Id.Value;
    }

    /// <summary>
    /// Whether <paramref name="other"/>, or anything it tows, is on the way of <paramref name="v"/> (<see cref="Gap"/>).
    /// </summary>
    static bool OnWay(Vehicle v, Vehicle other)
    {
        foreach (var one in other.Train)
            if (Gap(v, one) is not null) return true;

        return false;
    }

    /// <summary>
    /// The gap between <paramref name="v"/>'s body and <paramref name="other"/> when that one is on its way (ahead the way it goes, within
    /// <see cref="LookSeconds"/> of its speed past its length, beside its middle line within both half widths and <see cref="WayMargin"/>); null
    /// otherwise.
    /// </summary>
    static float? Gap(Vehicle v, Vehicle other)
    {
        var local = Vector3.Transform(other.Position - v.Position, Quaternion.Conjugate(v.Rotation));
        float way = Sign(v), reach = other.Definition.Radius;
        float gap = local.Z * way - v.Definition.Size.Z / 2 - reach;
        if (local.Z * way <= 0 || gap > MathF.Abs(v.Speed) * LookSeconds + v.Definition.Size.Z) return null;

        return MathF.Abs(local.X) <= v.Definition.HalfWidth + reach + WayMargin ? MathF.Max(0, gap) : null;
    }

    static Vector3 Way(Vehicle v) => v.Forward * Sign(v);

    /// <summary>
    /// Which way <paramref name="v"/> goes: back (-1) once it really does, else ahead (1). The speed of one that stands is noise round 0, and by its sign
    /// alone it looked behind it half of the time.
    /// </summary>
    static float Sign(Vehicle v) => v.Speed > -ParkedSpeed ? 1 : -1;

    static Vector3 Velocity(Vehicle v) => v.Forward * v.Speed;

    #endregion

    static CharacterCold? DriverOf(World world, Vehicle v) =>
        world.Characters.TryResolveNext(v.Driver, out int slot) ? world.Characters.Cold(slot) : null;
}
