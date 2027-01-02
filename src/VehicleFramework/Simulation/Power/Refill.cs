using Meitou.Data.Gameplay.Ai;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What workers carry to a vehicle's stores of one kind (<see cref="VehicleRefuels"/>).
/// </summary>
/// <param name="Supply">The items that fill them (<see cref="VehicleSystem.Supplies"/>).</param>
/// <param name="Unit">What one of the game's own items holds (litres, kilograms): what is drawn at a time, and the least stores must lack to be
/// filled and hold to be drawn from.</param>
/// <param name="Seconds">The game seconds a litre or a kilogram takes at a store that isn't shared (<see cref="VehicleRefuels.Pace"/>).</param>
/// <param name="Givers">The kinds of store it is drawn from, the first before the next of a vehicle as near.</param>
internal sealed record Goods(Supply Supply, float Unit, float Seconds, IReadOnlyList<FuelPool> Givers)
{
    static readonly Goods s_fuel = new(Supply.Fuel, VehicleFrameworkMod.GameFuelLitres, VehicleRefuels.SecondsPerLitre, [FuelPool.Cargo, FuelPool.Tanks]),
        s_water = new(Supply.Water, VehicleFrameworkMod.GameWaterLitres, 0.3f, [FuelPool.Water]),
        s_carbon = new(Supply.Carbon, VehicleFrameworkMod.GameCarbonKilograms, 0.5f, [FuelPool.Carbon]);

    /// <summary>
    /// What workers carry to stores of <paramref name="pool"/>; not for batteries, which are nobody's work (<see cref="FuelTanks.BatteryTap"/>).
    /// </summary>
    public static Goods Of(FuelPool pool) => pool switch
    {
        FuelPool.Tanks or FuelPool.Cargo => s_fuel,
        FuelPool.Water => s_water,
        FuelPool.Carbon => s_carbon,
        _ => throw new ArgumentOutOfRangeException(nameof(pool), pool, "No worker carries this."),
    };
}

/// <summary>
/// One of the two works <see cref="VehicleRefuels"/> does, each a job and an order of its own: which stores it fills and what it tells the player.
/// Whoever does one leaves the other's stores alone.
/// </summary>
/// <param name="Type">The framework's job type and its act-out's row (a task type number of its own, docs/modding.md "Mod jobs").</param>
/// <param name="Name">The job's name in the jobs list and on the HUD's Goal line.</param>
/// <param name="Site">The site its jobs are given with (not a building: a load drops it, and the job needs none).</param>
/// <param name="Pools">The stores it fills, in their order.</param>
internal sealed record Refill(TaskType Type, string Name, string Site, IReadOnlyList<FuelPool> Pools)
{
    /// <summary>
    /// Fuel: into the regular tanks, then into the transport ones.
    /// </summary>
    public static readonly Refill Fuel = new(VehicleRefuels.Type, VehicleRefuels.Name, VehicleRefuels.Site, [FuelPool.Tanks, FuelPool.Cargo])
    {
        Pouring = _ => Texts.Tr(VehicleRefuels.Name),
        Drawing = _ => Texts.Tr("Drawing fuel"),
        None = (d, _) => VehicleRefuels.NoFuelText(d),
        Taken = VehicleRefuels.TakenText,
        NoTake = VehicleRefuels.NoTakeText,
        Spare = VehicleRefuels.SpareText,
    };

    /// <summary>
    /// Water and carbon, for steam engines.
    /// </summary>
    public static readonly Refill Boilers = new((TaskType)7304, "Refilling boilers", "vehicle-refill", [FuelPool.Water, FuelPool.Carbon])
    {
        NeediestFirst = true,
        Pouring = pool => pool == FuelPool.Water ? Texts.Tr("Refilling water") : Texts.Tr("Refilling carbon"),
        Drawing = pool => pool == FuelPool.Water ? Texts.Tr("Drawing water") : Texts.Tr("Taking carbon"),
        None = (d, dry) => dry is [var only]
            ? only == Supply.Water
                ? Texts.Tr("No water for {1}: none carried, in its storage or in a vehicle standing near.", d.Text(d.Name))
                : Texts.Tr("No carbon for {1}: none carried, in its storage or in a vehicle standing near.", d.Text(d.Name))
            : Texts.Tr("No water or carbon for {1}: none carried, in its storage or in a vehicle standing near.", d.Text(d.Name)),
        Taken = d => Texts.Tr("Somebody is refilling {1} already.", d.Text(d.Name)),
        NoTake = d => Texts.Tr("{1}'s stores that lack water or carbon do not take any.", d.Text(d.Name)),
        Spare = d => Texts.Tr("{1}'s stores that lack water or carbon take only what is spare, and other vehicles still need it.", d.Text(d.Name)),
    };

    /// <summary>
    /// Whether the kind of store that lacks the larger share comes first (false: <see cref="Pools"/> in their order): an engine that works on all of
    /// them stands still with any one empty.
    /// </summary>
    public bool NeediestFirst { get; private init; }

    /// <summary>
    /// The bar's caption while it fills a kind of store, and while it draws for one.
    /// </summary>
    public required Func<FuelPool, string> Pouring { get; init; }
    public required Func<FuelPool, string> Drawing { get; init; }

    /// <summary>
    /// What a player is told of a vehicle when there is nothing to be had of what it lacks.
    /// </summary>
    public required Func<VehicleDefinition, IReadOnlyList<Supply>, string> None { get; init; }

    /// <summary>
    /// What a player is told when the vehicle has a worker already; when its stores that lack something are switched not to take any; and when they
    /// take only what is spare and another vehicle could still be filled.
    /// </summary>
    public required Func<VehicleDefinition, string> Taken { get; init; }
    public required Func<VehicleDefinition, string> NoTake { get; init; }
    public required Func<VehicleDefinition, string> Spare { get; init; }
}
