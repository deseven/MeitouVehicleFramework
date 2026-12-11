namespace VehicleFramework.Vehicles;

/// <summary>
/// Whether a vehicle's engine runs. Only its driver starts and stops it: it starts when the driver sits down, when the vehicle is
/// sent somewhere and when something aboard asks for electricity (<see cref="VehicleElectrics.Wanted"/>), and stops after standing
/// for a time of its own (<see cref="IdleFor"/>) with nowhere to go and nothing to supply. A start takes
/// <see cref="StartSeconds"/> (an air vehicle's <see cref="AirStartSeconds"/>, before its rotor's own run-up), and the vehicle
/// does not drive until it is over. With nobody driving it stays as it was left, running or not; broken or inoperable
/// (<see cref="VehicleDefinition.Operable"/>) it is off, and an air vehicle's never stops off the ground. A vehicle that is
/// not driven by an engine runs whenever it is crewed. Saved with the vehicle.
/// </summary>
internal static class VehicleEngines
{
    /// <summary>
    /// How long a start takes, an air vehicle's, and the least and the most an engine idles with nothing to do before it stops
    /// (seconds of game time).
    /// </summary>
    public const float StartSeconds = 1, AirStartSeconds = 0.5f, IdleLeast = 10, IdleMost = 30;
    /// <summary>
    /// The speed over the ground under which a vehicle counts as standing (units per second).
    /// </summary>
    const float StillSpeed = 2;

    /// <summary>
    /// How long a start of <paramref name="d"/>'s engine takes (seconds).
    /// </summary>
    public static float StartFor(VehicleDefinition d) => d.Medium == VehicleMedium.Air ? AirStartSeconds : StartSeconds;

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
    /// One tick of <paramref name="v"/>'s engine; whether it drives the vehicle now (running, its start over:
    /// <see cref="Vehicle.EngineRuns"/>).
    /// </summary>
    public static bool Step(World world, Vehicle v)
    {
        var d = v.Definition;
        bool works = !v.Broken && d.Operable;
        var driver = works ? v.Driver : CharacterId.None;
        // The driver a loaded vehicle had is not a new one: its engine stays as it was saved.
        bool boarded = !driver.IsNone && driver != v.EngineDriver && !v.EngineResumed;
        if (!driver.IsNone) v.EngineResumed = false;
        v.EngineDriver = driver;
        if (d.Power.Source != PowerSource.Engine)
        {
            v.EngineOn = !driver.IsNone;
            return v.EngineRuns = true;
        }

        if (!works) v.EngineOn = false;
        else if (!driver.IsNone)
        {
            bool wanted = v.Route.Goal is not null || v.Route.Final is not null || v.Flight is { Phase: not FlightPhase.Parked }
                || VehicleElectrics.Wanted(world, v) > 0;
            if (!v.EngineOn && (boarded || wanted)) (v.EngineOn, v.EngineStarted, v.EngineIdle) = (true, world.Tick, 0);
            else if (wanted || v.GroundSpeed > StillSpeed) v.EngineIdle = 0;
            else if (v.EngineOn && ++v.EngineIdle > IdleFor(v) / world.TickSeconds) v.EngineOn = false;
        }

        return v.EngineRuns = v.EngineOn && (world.Tick - v.EngineStarted) * world.TickSeconds >= StartFor(d);
    }
}
