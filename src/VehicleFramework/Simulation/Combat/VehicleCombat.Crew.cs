namespace VehicleFramework.Vehicles;

/// <summary>
/// Who of a vehicle's riders it fights by: whose enemies are its (<see cref="Reference"/>) and who takes its controls when nobody there can
/// (<see cref="TakeOver"/>).
/// </summary>
internal sealed partial class VehicleCombat
{
    /// <summary>
    /// Whose enemies are the vehicle's: its driver's, else the first rider's who acts.
    /// </summary>
    static int Reference(World world, Vehicle v)
    {
        if (world.Characters.TryResolveNext(v.Driver, out int slot)) return slot;

        for (int s = 0; s < v.Riders.Length; s++)
            if (!v.Passive[s] && world.Characters.TryResolveNext(v.Riders[s], out slot)) return slot;

        return -1;
    }

    /// <summary>
    /// The furthest the stations worked from <paramref name="seat"/> reach now (0: none).
    /// </summary>
    static float Reach(Vehicle v, int seat)
    {
        float most = 0;
        for (int i = 0; i < v.Stations.Length; i++)
            if (VehicleWeapons.Works(v, i) && VehicleWeapons.Seat(v, i) == seat) most = MathF.Max(most, v.Stations[i].Range);

        return most;
    }

    /// <summary>
    /// With nobody able at the controls in a fight, an able rider takes them: the driver's seat swaps riders with it (one down there goes to its
    /// seat), or it moves there when the seat is empty. One who mans no turret is taken first, else the gunner whose turret reaches least; the
    /// lowest seat on a tie. Not for a walking driver's seat (a team's puller). Whether one took over.
    /// </summary>
    static bool TakeOver(World world, Vehicle v)
    {
        int seat = v.Definition.DriverSeat;
        if (seat < 0 || v.Definition.Seats[seat].Walks || !v.Driver.IsNone) return false;

        var table = world.Characters;
        int best = -1;
        float bestCost = float.MaxValue;
        for (int s = 0; s < v.Riders.Length; s++)
        {
            if (s == seat || v.Riders[s].IsNone || v.Passive[s] || v.Definition.Seats[s].Walks || !table.TryResolveNext(v.Riders[s], out int slot)
                || table.Cold(slot) is not { } cold || !VehicleRiders.Takes(v, seat, cold))
            {
                continue;
            }

            // A gunner costs what its turret reaches.
            float cost = !v.Mans(s) ? 0 : MathF.Max(1, Reach(v, s));
            if (cost < bestCost) (best, bestCost) = (s, cost);
        }

        if (best < 0) return false;
        if (!v.Riders[seat].IsNone && table.TryResolveNext(v.Riders[seat], out int there) && table.Cold(there) is { } down && !VehicleRiders.Takes(v, best, down))
            return false;

        if (CombatTrace.On) CombatTrace.State(world, v, "ai-takeover", $"seat {best}");
        if (v.Riders[seat].IsNone && table.TryResolveNext(v.Riders[best], out int taker)) VehicleRiders.Switch(world, v, seat, taker);
        else VehicleRiders.Exchange(world, v, seat, best);
        return true;
    }
}
