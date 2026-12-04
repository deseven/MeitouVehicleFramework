using System.Numerics;
using Meitou.Simulation.Movement;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Vehicles driven together (README.md "Convoys", engine choice): the vehicles one move order sends make a convoy of their own
/// (<see cref="Vehicle.Convoy"/>), several of them each to its own place of a grid round the target, and those in group speed far from it a
/// column (<see cref="VehicleColumns"/>); each tick a player's driver keeps to its column's cap, else to the speed mode the HUD gives it (walk:
/// its walk speed, run: half its top speed by the ground's grip (<see cref="RunCap"/>), free: none, group: its convoy's, the slowest vehicle's
/// top speed, and for one ahead of the convoy's hindmost that one's speed, less the farther ahead it is), and keeps behind another vehicle of
/// its convoy on its way, at that one's speed along the way. Serial phases.
/// </summary>
internal static class VehicleConvoys
{
    /// <summary>
    /// The gap between neighbours of the grid, sideways and along the way (units).
    /// </summary>
    const float SideGap = 40, RowGap = 50;
    /// <summary>
    /// The share of its top speed a vehicle keeps to in run mode on the best ground (engine choice).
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

    #region Orders

    /// <summary>
    /// The vehicles one move order sends to <paramref name="target"/> (each by its deck lanes, <see cref="VehicleDeckRoutes.Start"/>), a new convoy (<paramref name="convoy"/>): alone, there; several, each to its
    /// place of a grid round it facing the way they go (from their middle), the nearest to the target in its front row, each row's places taken
    /// from left to right as they stand.
    /// </summary>
    public static void Send(World world, VehicleSystem system, IReadOnlyList<Vehicle> moved, Vector3 target, int convoy)
    {
        foreach (var v in moved) v.Convoy = convoy;

        // Air vehicles fly as a wedge of their own (one alone lands by its own point).
        var air = moved.Where(v => v.Flight is not null).ToList();
        foreach (var v in air) v.Flight!.Together = null;
        if (air.Count > 1)
        {
            system.Wedges.Form(world, system, air, target, convoy);
            moved = [.. moved.Except(air)];
            if (moved.Count == 0) return;
        }

        var places = new Dictionary<Vehicle, Vector3>();
        if (moved.Count == 1)
        {
            VehicleDeckRoutes.Start(system, moved[0], target);
            return;
        }

        var middle = moved.Aggregate(Vector2.Zero, (sum, v) => sum + Flat(v.Position)) / moved.Count;
        var way = Flat(target) - middle;
        var ahead = way.LengthSquared() > 1 ? Vector2.Normalize(way) : Vector2.UnitY;
        var right = new Vector2(ahead.Y, -ahead.X);
        float side = moved.Max(v => v.Definition.Size.X) + SideGap, row = moved.Max(v => v.Definition.Size.Z) + RowGap;
        int columns = (int)MathF.Ceiling(MathF.Sqrt(moved.Count));

        var byFront = moved.OrderByDescending(v => Vector2.Dot(Flat(v.Position), ahead)).ThenBy(v => v.Id.Value).ToList();
        for (int r = 0; r * columns < byFront.Count; r++)
        {
            var rank = byFront.Skip(r * columns).Take(columns).OrderBy(v => Vector2.Dot(Flat(v.Position), right)).ThenBy(v => v.Id.Value).ToList();
            for (int c = 0; c < rank.Count; c++)
            {
                var at = Flat(target) + right * (side * (c - (rank.Count - 1) / 2f)) - ahead * (row * r);
                places[rank[c]] = new Vector3(at.X, world.Walkability.GroundHeight(at.X, at.Y, target.Y), at.Y);
                VehicleDeckRoutes.Start(system, rank[c], places[rank[c]]);
            }
        }

        system.Columns.Form(world, system, byFront, places, target, convoy);

    }

    #endregion

    #region Speed

    /// <summary>
    /// Before the drivers drive: each vehicle's cap for this tick (<see cref="Vehicle.SpeedCap"/>), its speed mode's and its convoy's for a
    /// player's driver, and the one that keeps it behind another of its convoy on its way.
    /// </summary>
    public static void Step(World world, IReadOnlyList<Vehicle> vehicles, VehicleColumns columns, FlightWedges wedges)
    {
        var groups = Groups(world, vehicles);
        foreach (var v in vehicles)
        {
            (v.SpeedCap, v.SoftCap) = (float.MaxValue, false);
            if (v.Route.Goal is null || DriverOf(world, v) is not { } cold) continue;

            if (cold.IsPlayer && columns.Cap(v) is { } column) (v.SpeedCap, v.SoftCap) = (column, true);
            // A wedge keeps its own together (FlightWedges): group speed adds nothing to it.
            else if (cold.IsPlayer && !(cold.RunSpeed == SpeedMode.Group && wedges.Of(v) is not null)) v.SpeedCap = ModeCap(world, v, cold, groups);

            // Those who walk with it go no faster than the slowest of them does now (README.md "Walking seats").
            if (Legs(world, v) is var legs && legs < v.SpeedCap) (v.SpeedCap, v.SoftCap) = (legs, false);

            // Keeping behind is never soft.
            float behind = FollowCap(v, vehicles, columns);
            if (behind < v.SpeedCap) (v.SpeedCap, v.SoftCap) = (behind, false);
        }
    }

    /// <summary>
    /// The top speed now of the slowest rider of <paramref name="v"/>'s walking seats: the game's own running speed (athletics, the weight carried, injuries); none: no limit.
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
    /// The cap of a player's driver's speed mode: its walk speed, <see cref="RunCap"/>, none, or in group speed its convoy's slowest top speed, and past
    /// <see cref="LeadSlack"/> ahead of the convoy's hindmost that one's ground speed less <see cref="FallBack"/> of the rest (at least
    /// <see cref="LeadCreep"/>).
    /// </summary>
    static float ModeCap(World world, Vehicle v, CharacterCold cold, Dictionary<int, Convoy> groups)
    {
        switch (cold.RunSpeed)
        {
            case SpeedMode.Walk:
                return world.Characters.TryResolveNext(v.Driver, out int slot) ? world.Characters.Next[slot].WalkSpeed : float.MaxValue;
            case SpeedMode.Run:
                return RunCap(v);
            case SpeedMode.Group when groups.TryGetValue(v.Convoy, out var group):
                float ahead = group.Left - VehicleDriver.Remaining(v) - LeadSlack;
                return ahead <= 0 ? group.Top : MathF.Min(group.Top, MathF.Max(LeadCreep, group.HindSpeed - ahead * FallBack));
            default:
                return float.MaxValue;
        }
    }

    /// <summary>
    /// The run mode's cap: <see cref="RunShare"/> of the top speed times the grip of the ground under the wheels (their mean, by the ground each
    /// met last; concrete's 1, sand's 0.55), so a buggy keeps to half its top speed on a road and slows down on sand; a boat's is the share alone.
    /// </summary>
    static float RunCap(Vehicle v)
    {
        var d = v.Definition;
        if (v.Wheels.Length == 0 || v.Flight is not null) return d.TopSpeed * RunShare;

        var response = d.Ground ?? GroundResponse.Default;
        float grip = 0;
        foreach (var wheel in v.Wheels) grip += response[wheel.Ground].Grip;

        return d.TopSpeed * RunShare * grip / v.Wheels.Length;
    }

    /// <summary>
    /// A convoy this tick: its slowest top speed, the most way any of it has left (its hindmost's) and the hindmost's ground speed.
    /// </summary>
    readonly record struct Convoy(float Top, float Left, float HindSpeed);

    /// <summary>
    /// The convoys of the player's drivers in group speed, by convoy (its members on their way).
    /// </summary>
    static Dictionary<int, Convoy> Groups(World world, IReadOnlyList<Vehicle> vehicles)
    {
        var groups = new Dictionary<int, Convoy>();
        foreach (var v in vehicles)
        {
            if (v.Route.Goal is null || DriverOf(world, v) is not { IsPlayer: true, RunSpeed: SpeedMode.Group }) continue;

            float left = VehicleDriver.Remaining(v);
            var had = groups.GetValueOrDefault(v.Convoy, new Convoy(float.MaxValue, -1, 0));
            var hind = left > had.Left ? (left, v.GroundSpeed) : (had.Left, had.HindSpeed);
            groups[v.Convoy] = new Convoy(MathF.Min(had.Top, v.Definition.TopSpeed), hind.Item1, hind.Item2);
        }

        return groups;
    }

    #endregion

    #region Keeping behind

    /// <summary>
    /// The fastest <paramref name="v"/> may go to stay behind the nearest vehicle of its convoy on its way, one still going: that one's speed
    /// along the way plus <see cref="CloseRate"/> of the gap past <see cref="FollowGap"/>; none without one. Two on each other's way (meeting or
    /// crossing): the one ahead in their column goes first, else the one with the lower id.
    /// </summary>
    static float FollowCap(Vehicle v, IReadOnlyList<Vehicle> vehicles, VehicleColumns columns)
    {
        float cap = float.MaxValue;
        foreach (var other in vehicles)
        {
            if (other == v || other.Convoy != v.Convoy || other.Carrier is not null) continue;
            if (columns.Of(v) is { } column && columns.Of(other) == column) continue;   // the column spaces them along its trail
            if (other.Route.Goal is null && other.GroundSpeed < ParkedSpeed) continue;
            if (Gap(v, other) is not { } gap) continue;
            if (Gap(other, v) is not null && First(v, other, columns)) continue;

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
    /// The gap between <paramref name="v"/>'s body and <paramref name="other"/> when that one is on its way (ahead the way it goes, within
    /// <see cref="LookSeconds"/> of its speed past its length, beside its middle line within both half widths and <see cref="WayMargin"/>); null
    /// otherwise.
    /// </summary>
    static float? Gap(Vehicle v, Vehicle other)
    {
        var local = Vector3.Transform(other.Position - v.Position, Quaternion.Conjugate(v.Rotation));
        float way = v.Speed >= 0 ? 1 : -1, reach = other.Definition.Radius;
        float gap = local.Z * way - v.Definition.Size.Z / 2 - reach;
        if (local.Z * way <= 0 || gap > MathF.Abs(v.Speed) * LookSeconds + v.Definition.Size.Z) return null;

        return MathF.Abs(local.X) <= v.Definition.Size.X / 2 + reach + WayMargin ? MathF.Max(0, gap) : null;
    }

    /// <summary>
    /// The way <paramref name="v"/> goes: its forward, or its back while it backs.
    /// </summary>
    static Vector3 Way(Vehicle v) => v.Speed >= 0 ? v.Forward : -v.Forward;

    /// <summary>
    /// <paramref name="v"/>'s velocity over the ground (along its length at its speed).
    /// </summary>
    static Vector3 Velocity(Vehicle v) => v.Forward * v.Speed;

    #endregion

    /// <summary>
    /// The driver of <paramref name="v"/>, or null without one.
    /// </summary>
    static CharacterCold? DriverOf(World world, Vehicle v) =>
        world.Characters.TryResolveNext(v.Driver, out int slot) ? world.Characters.Cold(slot) : null;

    /// <summary>
    /// A point's X and Z.
    /// </summary>
    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
