namespace VehicleFramework.Vehicles;

/// <summary>
/// What ends a vehicle's way against its driver's will, and how the player is told.
/// </summary>
public sealed partial class VehicleSystem
{
    /// <summary>
    /// <paramref name="v"/> was sent somewhere and does not move (as fitted, or out of fuel), however the goal came: it is dropped,
    /// and a player's driver is told <paramref name="why"/>. A grounded vehicle only: one in the air keeps flying on what it has, or
    /// comes down as its pilot has it (<see cref="FlightPilot"/>).
    /// </summary>
    internal void Refuse(World world, Vehicle v, string why)
    {
        if (v.Airborne) return;

        RouteTrace.Refused(v, why);
        Stopped(v);
        if (world.Characters.TryResolveNext(v.Driver, out int slot) && world.Characters.Cold(slot) is { IsPlayer: true }) world.Post(why);
    }

    /// <summary>
    /// The driver of <paramref name="v"/> gave its order up (<see cref="VehicleRoute.Failure"/>): a player's is told why.
    /// </summary>
    void GiveUp(World world, Vehicle v)
    {
        var why = v.Route.Failure;
        if (CombatTrace.On) CombatTrace.State(world, v, "give-up", why.ToString());
        v.Route.Failure = RouteFailure.None;
        if (v.Route is { Goal: null, Final: null }) v.Route.Halt(v);
        bool convoy = Halt(world, v, why.ToString());
        // The combat AI's own near search (a walker's way to open ground) ends unheard: the AI asks again.
        if (why == RouteFailure.Cancelled || v.Combat is { Engaged: true, Seeking: true }) return;
        if (!world.Characters.TryResolveNext(v.Driver, out int slot) || world.Characters.Cold(slot) is not { IsPlayer: true }) return;

        string who = Who(world, v);
        world.Post((why, convoy) switch
        {
            (RouteFailure.Stuck, false) when v.Towing is { Definition: var towed } =>
                Texts.Tr("{1} got stuck and stopped: nobody backs up by themselves with {2} attached.", who, towed.Text(towed.Name)),
            (RouteFailure.Stuck, false) => Texts.Tr("{1} got stuck and stopped.", who),
            (RouteFailure.Stuck, true) => Texts.Tr("The convoy stopped: {1} got stuck.", who),
            (RouteFailure.Aground, false) => Texts.Tr("{1} ran aground and stopped.", who),
            (RouteFailure.Aground, true) => Texts.Tr("The convoy stopped: {1} ran aground.", who),
            (RouteFailure.NoTime, false) => Texts.Tr("{1} found no way in time and stopped.", who),
            (RouteFailure.NoTime, true) => Texts.Tr("The convoy stopped: {1} found no way in time.", who),
            (_, false) => Texts.Tr("{1} found no way on and stopped.", who),
            (_, true) => Texts.Tr("The convoy stopped: {1} found no way on.", who),
        });
    }

    /// <summary>
    /// <paramref name="v"/>, on its way by an order, does not go on for <paramref name="why"/> (its own order is the caller's): everyone sent
    /// with it stops. Whether it stopped any.
    /// </summary>
    internal bool Halt(World world, Vehicle v, string why) => Columns.Cancel(world, v, why) | VehicleConvoys.Halt(v, _vehicles);

    /// <summary>
    /// The character in <paramref name="slot"/> is thrown from <paramref name="v"/> (out of its seat or off its feet on its deck) while it
    /// is on its way: the order ends, its column's too, an air vehicle hovers where it is, and the player is
    /// told when the character or the driver is theirs. Nothing for a vehicle going nowhere or driven by the combat AI. Called before the character leaves.
    /// </summary>
    internal void Lost(World world, Vehicle v, int slot)
    {
        // Under the combat AI the vehicle fights on: stopping there for a rider would give the vehicle up to the enemies. A player's order
        // stops for it, attacked or not.
        if (v.Route.Goal is null && v.Route.Final is null || v.Route.Tactic is not null || v.Combat is { Engaged: true } or { Homing: true }) return;

        var table = world.Characters;
        bool players = table.Cold(slot) is { IsPlayer: true }
            || table.TryResolveNext(v.Driver, out int driver) && table.Cold(driver) is { IsPlayer: true };
        string name = table.Cold(slot)?.Name ?? "";
        bool convoy = Halt(world, v, "rider thrown");
        v.Route.Halt(v);
        if (v.Flight is { Airborne: true, Phase: not FlightPhase.Falling } f)
            (f.Target, f.Landing, f.Spot, f.Phase, f.Station, f.Yaw) = (null, false, null, FlightPhase.Hover, v.Position, v.Yaw);
        if (!players) return;

        world.Post(convoy
            ? Texts.Tr("The convoy stopped: {1} was thrown from {2}.", name, v.Definition.Text(v.Definition.Name))
            : Texts.Tr("{1} was thrown from {2}: it stopped.", name, v.Definition.Text(v.Definition.Name)));
    }

    /// <summary>
    /// <paramref name="v"/> no longer works or moves (a required component gone, no power, no fuel): its goal is dropped, and its convoy stops by
    /// <see cref="VehicleConvoys.Check"/>.
    /// </summary>
    internal static void Stopped(Vehicle v) => v.Route.Set(null);

    /// <summary>
    /// What a player is told of a vehicle that does not move as fitted (<see cref="VehicleDefinition.Powerless"/>).
    /// </summary>
    internal static string PowerlessText(VehicleDefinition d) => Texts.Tr("{1} can't move: not enough power for what is fitted.", d.Text(d.Name));

    /// <summary>
    /// What a player is told of a vehicle that lacks components it needs (<see cref="VehicleDefinition.Operable"/>).
    /// </summary>
    internal static string LacksText(VehicleDefinition d) => Texts.Tr("{1} can't move without: {2}.", d.Text(d.Name), string.Join(", ", Lacks(d)));

    /// <summary>
    /// The names of the slots <paramref name="d"/> can't do without and that are empty (<see cref="VehicleDefinition.Missing"/>), those of which one
    /// is enough in one name ("front motor or rear motor").
    /// </summary>
    internal static IEnumerable<string> Lacks(VehicleDefinition d) => d.Missing
        .GroupBy(s => (s.OneOf, s.OneOf is null ? s.Id : ""))
        .Select(several => several.Select(s => s.Name.Length > 0 ? d.Text(s.Name) : s.Id).Aggregate((one, other) => Texts.Tr("{1} or {2}", one, other)));

    /// <summary>
    /// What a player is told of a vehicle with nothing left of what its engine works on (<paramref name="lacking"/>, <see cref="Vehicle.Lacking"/>):
    /// with <paramref name="elsewhere"/>, that it has some only in stores its engine does not use.
    /// </summary>
    internal static string DryText(VehicleDefinition d, bool elsewhere, FuelPool lacking = FuelPool.Tanks)
    {
        string name = d.Text(d.Name);
        return (lacking, elsewhere) switch
        {
            (FuelPool.Water, false) => Texts.Tr("{1} can't move: it is out of water.", name),
            (FuelPool.Water, true) => Texts.Tr("{1} can't move: it is out of water in the tanks its engine uses.", name),
            (FuelPool.Carbon, false) => Texts.Tr("{1} can't move: it is out of carbon.", name),
            (FuelPool.Carbon, true) => Texts.Tr("{1} can't move: it is out of carbon in the stores its engine uses.", name),
            (FuelPool.Battery, _) when !(d.BatteryCapacity > 0) => Texts.Tr("{1} can't move: it has no battery.", name),
            (FuelPool.Battery, _) => Texts.Tr("{1} can't move: its battery is empty.", name),
            (_, true) => Texts.Tr("{1} can't move: it is out of fuel in the tanks its engine uses.", name),
            _ => Texts.Tr("{1} can't move: it is out of fuel.", name),
        };
    }

    /// <summary>
    /// The same of <paramref name="v"/> as it is now (null: it isn't dry).
    /// </summary>
    internal static string? DryText(Vehicle v) => v.Lacking is { } lacking
        ? DryText(v.Definition, FuelTanks.Of(v).Any(t => Serves(t.Pool, lacking) && FuelTanks.Litres(v, t) > 0), lacking)
        : null;

    /// <summary>
    /// Whether what a store of <paramref name="pool"/> holds is what an engine out of <paramref name="lacking"/> needs: a transport tank's fuel is,
    /// though the engine can't get at it.
    /// </summary>
    internal static bool Serves(FuelPool pool, FuelPool lacking) => pool == lacking || lacking == FuelPool.Tanks && pool == FuelPool.Cargo;

    /// <summary>
    /// What the player is told of a convoy that stopped because <paramref name="v"/> can't go on (<see cref="Vehicle.Able"/>).
    /// </summary>
    internal static string HaltText(World world, Vehicle v)
    {
        string name = v.Definition.Text(v.Definition.Name);
        return v.Broken ? Texts.Tr("The convoy stopped: {1} is broken.", name)
            : v.Driver.IsNone ? Texts.Tr("The convoy stopped: {1} lost its driver.", name)
            : v.Lacking is { } lacking ? StoppedText(v, lacking, flight: false)
            : VehicleAnchors.Holding(v) ? Texts.Tr("The convoy stopped: {1} lies at anchor.", name)
            : v.PluggedIn is { Definition: var plugged } ? Texts.Tr("The convoy stopped: {1} is plugged in.", plugged.Text(plugged.Name))
            : Texts.Tr("The convoy stopped: {1} can't go on.", Who(world, v));
    }

    /// <summary>
    /// What the player is told of a convoy, or of a <paramref name="flight"/>, that stopped because <paramref name="v"/> has nothing left of what its
    /// engine works on (<paramref name="lacking"/>, <see cref="Vehicle.Lacking"/>).
    /// </summary>
    internal static string StoppedText(Vehicle v, FuelPool lacking, bool flight)
    {
        string name = v.Definition.Text(v.Definition.Name);
        return (lacking, flight) switch
        {
            (FuelPool.Water, false) => Texts.Tr("The convoy stopped: {1} is out of water.", name),
            (FuelPool.Water, true) => Texts.Tr("The flight stopped: {1} is out of water.", name),
            (FuelPool.Carbon, false) => Texts.Tr("The convoy stopped: {1} is out of carbon.", name),
            (FuelPool.Carbon, true) => Texts.Tr("The flight stopped: {1} is out of carbon.", name),
            (FuelPool.Battery, false) => Texts.Tr("The convoy stopped: the battery of {1} is empty.", name),
            (FuelPool.Battery, true) => Texts.Tr("The flight stopped: the battery of {1} is empty.", name),
            (_, false) => Texts.Tr("The convoy stopped: {1} is out of fuel.", name),
            (_, true) => Texts.Tr("The flight stopped: {1} is out of fuel.", name),
        };
    }

    /// <summary>
    /// Who a message about <paramref name="v"/>'s driving names: its driver, with the vehicle ("Beep (on Mule)"); the
    /// vehicle alone without one.
    /// </summary>
    internal static string Who(World world, Vehicle v) =>
        world.Characters.NameOf(v.Driver) is { Length: > 0 } driver ? Texts.Tr("{1} (on {2})", driver, v.Definition.Text(v.Definition.Name)) : v.Definition.Text(v.Definition.Name);
}
