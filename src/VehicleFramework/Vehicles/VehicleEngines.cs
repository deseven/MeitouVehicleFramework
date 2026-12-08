namespace VehicleFramework.Vehicles;

/// <summary>
/// Whether a vehicle's engine runs: it starts when its driver sits down,
/// stops after standing with nowhere to go for a time of its own (<see cref="IdleFor"/>) and starts again when it is sent somewhere. A start takes
/// <see cref="StartSeconds"/>, and the vehicle does not drive until it is over. Without a driver, broken or inoperable
/// (<see cref="VehicleDefinition.Operable"/>), it is off. A vehicle that is
/// not driven by an engine, and an air vehicle (its rotor has its own run-up), runs whenever it is crewed. Not saved: a loaded vehicle's
/// engine starts as its driver is seated again.
/// </summary>
internal static class VehicleEngines
{
    /// <summary>
    /// How long a start takes, and the least and the most an engine idles with nothing to do before it stops (seconds of game time).
    /// </summary>
    public const float StartSeconds = 1, IdleLeast = 10, IdleMost = 30;
    /// <summary>
    /// The speed over the ground under which a vehicle counts as standing (units per second).
    /// </summary>
    const float StillSpeed = 2;

    /// <summary>
    /// How long <paramref name="v"/>'s engine idles this time before it stops (seconds, <see cref="IdleLeast"/> to <see cref="IdleMost"/>):
    /// by the vehicle and its last start, so a convoy that stopped together does not switch off as one. The same on every run.
    /// </summary>
    static float IdleFor(Vehicle v)
    {
        uint h = unchecked((uint)v.Id.Value * 2654435761u ^ (uint)v.EngineStarted * 40503u);
        h ^= h >> 15;
        h *= 2246822519u;
        h ^= h >> 13;
        return IdleLeast + (IdleMost - IdleLeast) * (h & 0xFFFF) / 65535f;
    }

    /// <summary>
    /// One tick of <paramref name="v"/>'s engine; whether it drives the vehicle now (running, its start over).
    /// </summary>
    public static bool Step(World world, Vehicle v)
    {
        var driver = v.Broken || !v.Definition.Operable ? CharacterId.None : v.Driver;
        bool boarded = !driver.IsNone && driver != v.EngineDriver;
        v.EngineDriver = driver;
        if (v.Definition.Medium == VehicleMedium.Air || v.Definition.Power.Source != PowerSource.Engine)
        {
            v.EngineOn = !driver.IsNone;
            return true;
        }

        if (driver.IsNone)
        {
            v.EngineOn = false;
            return false;
        }

        bool wanted = v.Route.Goal is not null || v.Route.Final is not null;
        if (!v.EngineOn && (boarded || wanted)) (v.EngineOn, v.EngineStarted, v.EngineIdle) = (true, world.Tick, 0);
        else if (wanted || v.GroundSpeed > StillSpeed) v.EngineIdle = 0;
        else if (v.EngineOn && ++v.EngineIdle > IdleFor(v) / world.TickSeconds) v.EngineOn = false;

        return v.EngineOn && (world.Tick - v.EngineStarted) * world.TickSeconds >= StartSeconds;
    }
}
