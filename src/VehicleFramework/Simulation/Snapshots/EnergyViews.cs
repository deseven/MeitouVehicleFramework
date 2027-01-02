namespace VehicleFramework.Vehicles;

/// <summary>
/// One of a vehicle's tanks or other stores as the display reads it: its fuel slot's index (negative: the chassis' own), its kind, what it holds when
/// full and now (litres; a carbon store's kilograms, a battery's kilowatt hours), and its switches.
/// </summary>
public readonly record struct TankView(int Slot, FuelPool Pool, float Capacity, float Litres, FuelTap Tap)
{
    /// <summary>
    /// Whether it is a transport tank.
    /// </summary>
    public bool Transport => Pool == FuelPool.Cargo;
}

/// <summary>
/// What a vehicle's engine uses of one kind of store: what is in those of that kind it uses, and what they hold when full (litres, kilograms,
/// kilowatt hours).
/// </summary>
public readonly record struct FeedView(FuelPool Pool, float Amount, float Capacity)
{
    /// <summary>
    /// What is used of it now (an hour; a battery's with what is used aboard).
    /// </summary>
    public float Burn { get; init; }
    /// <summary>
    /// The same while it stands, averaged over the last seconds (negative: it travels, or nothing is used), and the use on 100 km as it last
    /// travelled (negative: not known yet).
    /// </summary>
    public float Rate { get; init; } = -1;
    public float Per100Km { get; init; } = -1;
}

/// <summary>
/// A steam engine's boiler as the display reads it: how hot it is (degrees C), whether its engine works at that, the seconds of game time until it
/// does with the fire lit (0: it does), whether the player has its fire kept (<see cref="KeepSteam"/>) and how hard that burns (0: out, 1: all the
/// carbon it takes).
/// </summary>
public readonly record struct BoilerView(float Temperature, bool Ready, float SecondsLeft, bool Keep, float Fire)
{
    /// <summary>
    /// What its fire burns only to keep steam up (kilograms of carbon an hour, as every use).
    /// </summary>
    public float Keeping { get; init; }
}

/// <summary>
/// An electric vehicle's plug as the display reads it (<see cref="VehicleCharging"/>): whether it is plugged in; if not, why the player's order to
/// (<see cref="PlugVehicle"/>) would be refused now (null: it wouldn't); and the name of the town, the outpost or the vehicle it is plugged in to, or
/// would be (null: none).
/// </summary>
public readonly record struct ChargeView(bool Plugged, string? Refusal, string? Place)
{
    /// <summary>
    /// What its batteries ask for as full as they are (kilowatts, which are units of electricity), plugged in or not.
    /// </summary>
    public float Asked { get; init; }
    /// <summary>
    /// What they get, averaged over the last seconds (kilowatts; null: not plugged in, or not known yet, for a second after it was). What is used
    /// aboard meanwhile still goes out of them (<see cref="VehicleSnapshot.BatteryFlow"/> is the sum).
    /// </summary>
    public float? Got { get; init; }
    /// <summary>
    /// What the place's own batteries take meanwhile (kilowatts): they come first, so until they are full there may be nothing for the vehicle.
    /// </summary>
    public float OwnBatteries { get; init; }
    /// <summary>
    /// The seconds of game time until they are full at that rate (0: they are; null: they don't fill).
    /// </summary>
    public float? SecondsLeft { get; init; }
}
