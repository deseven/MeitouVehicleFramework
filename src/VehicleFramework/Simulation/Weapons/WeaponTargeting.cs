namespace VehicleFramework.Vehicles;

/// <summary>
/// The framework's choice of target for a station.
/// </summary>
public static class WeaponTargeting
{
    /// <summary>
    /// The game's turret's choice in the operator's name, one target for every station of one operator that takes it (an operator aims at one
    /// thing at a time, decided by the user; a station with a targeting of its own chooses alone): the target the player ordered while one of those
    /// stations can bear on it (<see cref="StationTick.CanBear"/>), or always while no weapon of theirs fires at will; else, with one that does,
    /// whoever the game's own turret would take from there (the operator's senses and its squad's orders, the game's scores) among the
    /// candidates one of them can bear on, keeping the current target while one can and dropping it at once when none can; else the
    /// ordered one, which they follow toward their stops until it comes into their arcs; else the game's choice among all, followed the same
    /// way without shooting.
    /// </summary>
    public static IWeaponTargeting Game { get; } = new GameChoice();

    sealed class GameChoice : IWeaponTargeting
    {
        public int Choose(StationTick tick)
        {
            int ordered = tick.Ordered;
            bool atWill = tick.MatesAtWill;
            if (ordered >= 0 && (!atWill || tick.MatesBear(ordered))) return ordered;
            if (!atWill) return ordered;

            int bearable = tick.GameChoice(bearable: true);
            if (bearable >= 0) return bearable;

            return ordered >= 0 ? ordered : tick.GameChoice(bearable: false);
        }
    }
}
