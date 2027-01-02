namespace VehicleFramework.Vehicles;

/// <summary>
/// Whether a vehicle's engine runs. Only its driver starts and stops it (decided by the user): it starts when the driver sits down and
/// whenever it is needed (<see cref="Needed"/>), and stops when it has not been for a time of its own (<see cref="IdleFor"/>), the deck's
/// batteries charged, or as the driver gets out, unless it is needed still. The driver counts as the last of those who get out in the same
/// tick: a turret whose gunner leaves too needs nothing more, and the lamps go out with the driver. With nobody driving nothing touches it,
/// whoever else gets out: it does not start, and one left on for a turret or a building, or by a driver thrown out, killed or carried off,
/// runs on. A start takes <see cref="StartSeconds"/> (an air vehicle's <see cref="AirStartSeconds"/>, before its rotor's own run-up), and the
/// vehicle does not drive until it is over. Broken, inoperable (<see cref="VehicleDefinition.Operable"/>), out of fuel
/// (<see cref="Vehicle.Dry"/>) or towed it is off, and an air vehicle's never stops off the ground. A vehicle that is not driven by an engine runs
/// whenever it is crewed. Saved with the vehicle.
/// <para>An electric drive is on whenever somebody drives, at once: it uses nothing at rest, so nothing switches it off. A steam engine's fire
/// (<see cref="Vehicle.EngineOn"/>) is lit while it has a driver, at rest too, since heating up takes minutes. Without one it goes out, however
/// the driver left, unless the player's switch keeps it (<see cref="BoilerState.Keep"/>) or something aboard needs its dynamo
/// (<see cref="VehicleElectrics.Wanted"/>); nothing but a driver lights it. Its engine runs while the fire is lit and the boiler hot enough
/// (<see cref="VehicleBoiler"/>).</para>
/// </summary>
internal static class VehicleEngines
{
    /// <summary>
    /// How long a start takes, an air vehicle's, and the least and the most an engine idles with nothing to do before it stops
    /// (seconds of game time).
    /// </summary>
    public const float StartSeconds = 1, AirStartSeconds = 0.5f, IdleLeast = 10, IdleMost = 30;

    /// <summary>
    /// How long a start of <paramref name="d"/>'s engine takes (seconds): none of an electric drive's or a steam engine's.
    /// </summary>
    public static float StartFor(VehicleDefinition d) =>
        d.Power is { Steam: not null } or { Electric: not null } ? 0 : d.Medium == VehicleMedium.Air ? AirStartSeconds : StartSeconds;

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
    /// Whether <paramref name="v"/> needs its engine now: its driver has somewhere to go, stops it or flies it (or a test steers it), or
    /// something aboard asks for electricity that nothing else gives (<see cref="VehicleElectrics.Wanted"/>). Its speed says nothing: waves, or
    /// a deck it is carried on, move one that goes nowhere, and going by it such an engine never stopped.
    /// </summary>
    static bool Needed(World world, Vehicle v, bool night) =>
        v.Route.Goal is not null || v.Route.Final is not null || v.Route.Stopping || v.Manual is not null
        || v.Flight is { Phase: not FlightPhase.Parked } or { DirectLeft: > 0 }
        || VehicleElectrics.Wanted(world, v, night) > 0;

    /// <summary>
    /// The rider of <paramref name="seat"/> is about to leave it by itself: a driver has the engine stopped, if nothing needs it once everybody
    /// who gets out this tick is out (<see cref="Step"/>). Batteries still charging are no need then: nobody aboard could stop it once they are full.
    /// </summary>
    public static void GetOut(Vehicle v, int seat) => v.EngineOffAsked |= v.Steers(seat);

    /// <summary>
    /// One tick of <paramref name="v"/>'s engine and its boiler, at <paramref name="night"/> with its lamps to supply; whether it drives the
    /// vehicle now (running, its start over: <see cref="Vehicle.EngineRuns"/>).
    /// </summary>
    public static bool Step(World world, Vehicle v, bool night)
    {
        var d = v.Definition;
        bool works = !v.Broken && d.Operable && !v.Dry && !v.Towed, offAsked = v.EngineOffAsked;
        v.EngineOffAsked = false;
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

        if (d.Power is { Steam: not null } or { Electric: not null })
        {
            bool on = !driver.IsNone || works && v.EngineOn && v.Boiler is { } boiler && (boiler.Keep || VehicleElectrics.Wanted(world, v, night) > 0);
            if (on && !v.EngineOn) v.EngineStarted = world.Tick;
            v.EngineOn = on;
            VehicleBoiler.Step(v, world.TickSeconds);
        }
        else if (!works) v.EngineOn = false;
        else if (driver.IsNone)
        {
            if (offAsked && !Needed(world, v, night)) v.EngineOn = false;
        }
        else if (boarded || Needed(world, v, night))
        {
            v.EngineIdle = 0;
            if (!v.EngineOn) (v.EngineOn, v.EngineStarted) = (true, world.Tick);
        }
        else if (v.EngineOn && VehicleElectrics.Charges(world, v, night)) v.EngineIdle = 0;
        else if (v.EngineOn && ++v.EngineIdle > IdleFor(v) / world.TickSeconds) v.EngineOn = false;

        return v.EngineRuns = Runs(world, v);
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s engine drives it as things stand: running, its start over, a boiler ready. One not driven by an engine
    /// always does.
    /// </summary>
    public static bool Runs(World world, Vehicle v) =>
        v.Definition.Power.Source != PowerSource.Engine
        || v.EngineOn && v.Boiler is not { Ready: false } && (world.Tick - v.EngineStarted) * world.TickSeconds >= StartFor(v.Definition);
}
