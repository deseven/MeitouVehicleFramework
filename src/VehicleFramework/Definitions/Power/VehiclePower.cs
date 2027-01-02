using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a vehicle's drive power comes from.
/// </summary>
public enum PowerSource : byte
{
    /// <summary>
    /// An engine of <see cref="VehiclePower.Watts"/>, whoever drives.
    /// </summary>
    Engine,

    /// <summary>
    /// The driver's own work (a cart, a bicycle): <see cref="VehiclePower.ManualWatts"/> by the driver's strength, times
    /// <see cref="VehiclePower.Efficiency"/>.
    /// </summary>
    Manual,

    /// <summary>
    /// It has none: a trailer. Such a vehicle has no driver's seat and goes only where another one tows it (<see cref="VehicleDefinition.Drawbar"/>).
    /// </summary>
    None,
}

/// <summary>
/// A vehicle's drive power: an engine's watts, or the driver's by strength, or none.
/// </summary>
public sealed record VehiclePower
{
    /// <summary>
    /// Where the power comes from.
    /// </summary>
    public PowerSource Source { get; init; } = PowerSource.Engine;
    /// <summary>
    /// An engine's power at the wheels, in watts.
    /// </summary>
    public float Watts { get; init; } = 20000;
    /// <summary>
    /// The power a driver of strength 0 and of strength 100 works at (watts, lerped by strength): about a sustained cyclist's 75 to 400 W.
    /// </summary>
    public Vector2 ManualWatts { get; init; } = new(75, 400);
    /// <summary>
    /// The share of a driver's work that reaches the wheels (a bicycle about 0.95, a hand cart less).
    /// </summary>
    public float Efficiency { get; init; } = 0.9f;
    /// <summary>
    /// The most electricity an engine's generator makes while the engine runs, in the game's power units (a generator building's
    /// <c>power output</c>; 0: none). The engines of a vehicle add up. It makes only what is drawn (<see cref="VehicleElectrics"/>).
    /// </summary>
    public float Generates { get; init; }
    /// <summary>
    /// The drive power each unit of electricity made takes from the engine (watts).
    /// </summary>
    public float UnitWatts { get; init; } = 1000;
    /// <summary>
    /// The boiler its engine has its steam from (null: none), <see cref="Source"/> staying <see cref="PowerSource.Engine"/>: it works on water and
    /// carbon instead of fuel, once the boiler is hot (<see cref="VehicleBoiler"/>). The chassis' to say; a component adds its watts as ever.
    /// </summary>
    public SteamPlant? Steam { get; init; }
    /// <summary>
    /// Electric motors in place of an engine (null: none), <see cref="Source"/> staying <see cref="PowerSource.Engine"/>: they work on the
    /// vehicle's batteries, start at once and use nothing at rest; what is used aboard comes out of the batteries too, motors on or off
    /// (<see cref="VehicleElectrics"/>). The chassis' to say; a component adds its watts as ever. With neither this nor <see cref="Steam"/> its
    /// engine burns fuel (<see cref="VehicleDefinition.Burn"/>).
    /// </summary>
    public ElectricDrive? Electric { get; init; }

    /// <summary>
    /// What is wrong with its steam or its electric drive, or null.
    /// </summary>
    internal string? Problem()
    {
        if (Steam is null && Electric is null) return null;
        if (Steam is not null && Electric is not null) return "A drive is steam or electric, not both.";
        if (Source != PowerSource.Engine) return "Only an engine is a steam engine or an electric drive.";
        if (Electric is not null && Generates > 0) return "An electric drive has no generator: what is used aboard comes out of its batteries.";

        return Steam?.Problem() ?? Electric?.Problem();
    }

    /// <summary>
    /// An engine of <paramref name="watts"/>.
    /// </summary>
    public static VehiclePower Engine(float watts) => new() { Source = PowerSource.Engine, Watts = watts };

    /// <summary>
    /// Driven by the driver's strength, at <paramref name="efficiency"/>.
    /// </summary>
    public static VehiclePower Manual(float efficiency = 0.9f) => new() { Source = PowerSource.Manual, Efficiency = efficiency };

    /// <summary>
    /// No drive: a trailer's.
    /// </summary>
    public static VehiclePower None { get; } = new() { Source = PowerSource.None, Watts = 0 };

    /// <summary>
    /// The watts at the wheels for a driver of <paramref name="strength"/> (0..100; read only for <see cref="PowerSource.Manual"/>).
    /// </summary>
    public float WattsFor(float strength) => Source switch
    {
        PowerSource.Engine => Watts,
        PowerSource.Manual => float.Lerp(ManualWatts.X, ManualWatts.Y, Math.Clamp(strength / 100, 0, 1)) * Efficiency,
        _ => 0,
    };
}

/// <summary>
/// A ground vehicle's gearing (a gearbox's): no simulated gears, only what they make of the drive. <see cref="TopSpeed"/> caps the
/// vehicle's top speed (the engine at its fastest in top gear); under <see cref="PullSpeed"/> the drive no longer grows as power over
/// speed (first gear's: the lower, the harder it pulls from rest and up a slope); <see cref="Gears"/> are heard only.
/// </summary>
public sealed record Gearing
{
    /// <summary>
    /// Its redline in top gear (units per second): a rev limiter that cuts the drive past it, whatever the power (gravity may still carry
    /// the vehicle past it), and the cap on the vehicle's figure.
    /// </summary>
    public float TopSpeed { get; init; } = float.PositiveInfinity;
    /// <summary>
    /// The speed under which the drive's pull no longer grows (units per second): its pull from rest is the power over it.
    /// </summary>
    public float PullSpeed { get; init; } = 5;
    /// <summary>
    /// How many gears its engine is heard shifting through.
    /// </summary>
    public int Gears { get; init; } = 4;

    internal string? Problem() => !(TopSpeed > 0) || !(PullSpeed > 0) || !float.IsFinite(PullSpeed) || Gears < 1
        ? "A gearing's top speed and pull speed must be positive, and it must have a gear." : null;
}
