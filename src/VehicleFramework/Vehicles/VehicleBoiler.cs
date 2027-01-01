namespace VehicleFramework.Vehicles;

/// <summary>
/// A steam engine's boiler (<see cref="VehicleBoiler"/>).
/// </summary>
internal sealed class BoilerState
{
    /// <summary>
    /// How hot it is (degrees C; a new vehicle's is cold); saved and hashed.
    /// </summary>
    public float Temperature { get; set; } = SteamPlant.Ambient;
    /// <summary>
    /// The player's switch "Keep steam up" (<see cref="KeepSteam"/>): a lit fire isn't let go out as the driver leaves. Saved and hashed while it is on.
    /// </summary>
    public bool Keep { get; set; }
    /// <summary>
    /// How hard its fire burns (0: out, 1: all the carbon it takes), as of the last tick (<see cref="VehicleFuel"/>). Shown only: not saved.
    /// </summary>
    public float Fire { get; set; }
    /// <summary>
    /// Whether the player has been told that it gets up steam (<see cref="VehicleBoiler.Tell"/>), until it is ready or its fire goes out. Not saved.
    /// </summary>
    public bool Told { get; set; }
    /// <summary>
    /// Whether it draws water now (<see cref="VehicleWater"/>). Not saved; hashed while it does.
    /// </summary>
    public bool Draws { get; set; }
    /// <summary>
    /// What was wrong with the water round it at the last look (null: none since it stands there). Not saved: looked at again.
    /// </summary>
    public DrawHindrance? Shore { get; set; }
    /// <summary>
    /// Whether its engine works: it is hot enough.
    /// </summary>
    public bool Ready => Temperature >= SteamPlant.Ready;
}

/// <summary>
/// A steam engine's boiler (<see cref="VehiclePower.Steam"/>). While its fire is lit (<see cref="Vehicle.EngineOn"/>, <see cref="VehicleEngines"/>)
/// it heats up evenly, in <see cref="SteamPlant.HeatSeconds"/> from cold until its engine works, and on to the temperature it is kept at; with the
/// fire out it cools ever more slowly (<see cref="SteamPlant.CoolSeconds"/>). Until it is ready the engine gives nothing, no electricity either,
/// and the vehicle stands, but it takes orders: it sets off once it is, and the others of its order wait for it (<see cref="Await"/>). To
/// everybody who asks it can go (<see cref="Vehicle.Able"/>).
/// </summary>
internal static class VehicleBoiler
{
    /// <summary>
    /// How near <see cref="SteamPlant.Ambient"/> a cooling one is cold (degrees): what it loses a tick there is less than a float tells.
    /// </summary>
    const float Cold = 0.05f;

    /// <summary>
    /// One tick of <paramref name="v"/>'s boiler (one without is left alone), after its fire was seen to.
    /// </summary>
    public static void Step(Vehicle v, float seconds)
    {
        if (v.Boiler is not { } boiler || v.Definition.Power.Steam is not { } plant) return;

        if (v.EngineOn) boiler.Temperature = MathF.Min(SteamPlant.Working, boiler.Temperature + Rise(plant) * seconds);
        else
        {
            float over = (boiler.Temperature - SteamPlant.Ambient) * MathF.Exp(-seconds / plant.CoolSeconds);
            boiler.Temperature = SteamPlant.Ambient + (over < Cold ? 0 : over);
        }

        if (boiler.Ready || !v.EngineOn) boiler.Told = false;
    }

    /// <summary>
    /// The degrees a second its fire heats it by.
    /// </summary>
    static float Rise(SteamPlant plant) => (SteamPlant.Ready - SteamPlant.Ambient) / plant.HeatSeconds;

    /// <summary>
    /// The seconds of game time until <paramref name="v"/>'s engine works, its fire lit (0: it does, or it is no steam engine).
    /// </summary>
    public static float SecondsLeft(Vehicle v) =>
        v.Boiler is { Ready: false } boiler && v.Definition.Power.Steam is { } plant ? (SteamPlant.Ready - boiler.Temperature) / Rise(plant) : 0;

    /// <summary>
    /// <paramref name="v"/>'s boiler as it is shown (null: it has none).
    /// </summary>
    public static BoilerView? View(Vehicle v)
    {
        if (v.Boiler is not { } boiler) return null;

        var fire = Enumerable.Range(0, v.Definition.Feeds).Select(v.Definition.Feed).FirstOrDefault(f => f.Pool == FuelPool.Carbon);
        return new BoilerView(boiler.Temperature, boiler.Ready, SecondsLeft(v), boiler.Keep, boiler.Fire) { Keeping = fire.Full * fire.Idle };
    }

    /// <summary>
    /// <paramref name="seconds"/> as the player reads a wait: minutes and seconds, a started second as a whole one.
    /// </summary>
    public static string Clock(float seconds)
    {
        int whole = (int)MathF.Ceiling(seconds);
        return FormattableString.Invariant($"{whole / 60}:{whole % 60:00}");
    }

    /// <summary>
    /// Each tick before anybody drives: who waits for steam (<see cref="Vehicle.Awaits"/>): one on its way by an order whose boiler isn't ready, and
    /// the others of that order with it, since they go together (<see cref="VehicleConvoys"/>). Not under direct control, which has each go as far
    /// as it can, nor one the combat AI drives.
    /// </summary>
    public static void Await(IReadOnlyList<Vehicle> vehicles)
    {
        HashSet<int>? orders = null;
        foreach (var v in vehicles)
        {
            v.Awaits = v.Heating && Ordered(v);
            if (v.Awaits && v.Convoy != 0) (orders ??= []).Add(VehicleConvoys.OrderOf(v));
        }

        if (orders is null) return;

        foreach (var v in vehicles) v.Awaits |= v.Convoy != 0 && orders.Contains(VehicleConvoys.OrderOf(v)) && Ordered(v);
    }

    static bool Ordered(Vehicle v) => VehicleConvoys.UnderWay(v) && !v.Route.Steering && !VehicleCombat.Drives(v);

    /// <summary>
    /// Tells the player of <paramref name="sent"/>, which one order moves, that steam must be got up first, and how long that takes: by the one it
    /// takes longest, once until that one is ready. <paramref name="together"/>: they set off when it is (<see cref="Await"/>); not under direct
    /// control, which drives each as soon as it can.
    /// </summary>
    public static void Tell(World world, IReadOnlyList<Vehicle> sent, bool together)
    {
        if (sent.Where(v => v.Heating).MaxBy(SecondsLeft) is not { Boiler: { Told: false } boiler } last) return;

        boiler.Told = true;
        string name = last.Definition.Text(last.Definition.Name), wait = Clock(SecondsLeft(last));
        world.Post(!together ? Texts.Tr("{1} gets up steam: ready in {2}.", name, wait)
            : sent.Count > 1 ? Texts.Tr("{1} gets up steam: the convoy sets off in {2}.", name, wait)
            : Texts.Tr("{1} gets up steam and sets off in {2}.", name, wait));
    }
}
