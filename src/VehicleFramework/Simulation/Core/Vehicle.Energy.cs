namespace VehicleFramework.Vehicles;

/// <summary>
/// What a vehicle runs on: its own tanks and every tank's switches, what its engine uses, its boiler, its engine, its electricity.
/// </summary>
internal sealed partial class Vehicle
{
    /// <summary>
    /// The litres in the chassis' own regular tank (a new vehicle's is full; none where it has built-in tanks instead) and its own transport
    /// tank (empty), which have no item; saved and hashed. A fuel slot's tank keeps its litres in its item (<see cref="FuelTanks"/>).
    /// </summary>
    public float OwnFuel { get; set; } = definition.BuiltInTanks.Count > 0 ? 0 : FuelTanks.Own(definition, FuelPool.Tanks);
    public float OwnCargo { get; set; }
    /// <summary>
    /// The litres in each of the chassis' built-in tanks (<see cref="VehicleDefinition.BuiltInTanks"/>; a new vehicle's full) and their
    /// switches (starting <see cref="FuelTanks.BuiltInDefault"/>), by index; saved and hashed.
    /// </summary>
    public float[] BuiltIn { get; set; } = [.. definition.BuiltInTanks.Select(t => t.Capacity)];
    public FuelTap[] BuiltInTaps { get; set; } = [.. definition.BuiltInTanks.Select(_ => FuelTanks.BuiltInDefault)];
    /// <summary>
    /// The litres in the tanks its engine burns (<see cref="FuelTanks.Used"/>), and in its transport tanks.
    /// </summary>
    public float Fuel => FuelTanks.Used(this);
    public float FuelCargo => FuelTanks.Total(this, FuelPool.Cargo);
    /// <summary>
    /// What its engine uses of each kind of store it works on, in the order of its definition's <see cref="VehicleDefinition.Feed"/> (one that
    /// does nothing for a vehicle that works on none).
    /// </summary>
    internal FeedState[] Feeds { get; private set; } = FeedState.Refit([], definition);
    /// <summary>
    /// The first feed's figures: an engine's fuel, a steam engine's water, a drive's charge.
    /// </summary>
    public float FuelBurn { get => Feeds[0].Burn; set => Feeds[0].Burn = value; }
    public float FuelOwed { get => Feeds[0].Owed; set => Feeds[0].Owed = value; }
    /// <summary>
    /// The work its drive did this tick on its wheels, its legs or a rotor's way (joules): summed over the physics steps, taken by
    /// <see cref="VehicleFuel.Step"/> after them, so 0 between ticks.
    /// </summary>
    internal float DriveWork { get; set; }
    /// <summary>
    /// The switches of each of its <see cref="VehicleDefinition.FuelSlots"/>' tanks, by index (saved and hashed; a tank put in starts as its
    /// component says, <see cref="FuelSlot.Default"/>): what the engine and workers do with it (<see cref="FuelTanks"/>, <see cref="VehicleRefuels"/>).
    /// </summary>
    public FuelTap[] Taps { get; set; } = [.. definition.FuelSlots.Select(s => s.Default)];
    /// <summary>
    /// The seconds of the window its feeds' rates are averaged over (<see cref="FeedState.Rate"/>), and the way (units) and the seconds of its
    /// travelling that their use on 100 km is told by (<see cref="Per100Km"/>), the older the fainter. Shown only: not saved or hashed.
    /// </summary>
    internal float RateSeconds { get; set; }
    internal float TripWay { get; set; }
    internal float TripSeconds { get; set; }
    /// <summary>
    /// What it uses of feed <paramref name="index"/> on 100 km as it last travelled (<see cref="VehicleFuel.Tell"/>; negative: not far enough yet
    /// to tell), kept while it stands.
    /// </summary>
    internal float Per100Km(int index) => TripSeconds >= VehicleFuel.TripLeast ? Feeds[index].Trip / TripWay * VehicleFuel.UnitsPer100Km : -1;
    /// <summary>
    /// The first feed's rate standing and its use on 100 km.
    /// </summary>
    public float FuelRate => Feeds[0].Rate;
    public float FuelPer100Km => Per100Km(0);
    /// <summary>
    /// The kind of store its engine works on and has nothing left of in those it uses (no such store at all included; the first, of several; null:
    /// none). Never with <see cref="VehicleCheat.FreeFuel"/>.
    /// </summary>
    internal FuelPool? Lacking
    {
        get
        {
            var d = Definition;
            if (d.Feeds == 0 || Cheats.Contains(VehicleCheat.FreeFuel)) return null;

            for (int i = 0; i < d.Feeds; i++)
                if (d.Feed(i).Pool is var pool && !(FuelTanks.Used(this, pool) > 0)) return pool;

            return null;
        }
    }
    /// <summary>
    /// Whether what its engine works on ran out (<see cref="Lacking"/>): fuel, a steam engine's water or carbon, a drive's charge. Its engine does
    /// not run and it takes no move order.
    /// </summary>
    public bool Dry => Lacking is not null;
    /// <summary>
    /// A steam engine's boiler (null: no steam engine).
    /// </summary>
    internal BoilerState? Boiler { get; private set; } = definition.Power.Steam is null ? null : new BoilerState();
    /// <summary>
    /// Whether it draws water out of a lake or a river now (<see cref="VehicleWater"/>).
    /// </summary>
    internal bool DrawsWater => Boiler is { Draws: true };
    /// <summary>
    /// Whether it could go, but for its boiler, which isn't hot enough yet: its fire is lit, and it takes orders.
    /// </summary>
    internal bool Heating => Boiler is { Ready: false } && Able;
    /// <summary>
    /// Whether it is under way by an order and waits for steam, its own or that of another one the same order sent (<see cref="VehicleBoiler.Await"/>):
    /// it stands or lies where it is, and nothing counts as stuck or lost meanwhile. Found again every tick, not saved.
    /// </summary>
    internal bool Awaits;
    /// <summary>
    /// Whether its engine runs or is starting (<see cref="VehicleEngines"/>; a steam engine's: whether its fire is lit), the tick its last start
    /// began, the ticks it has idled with nothing to do (all saved), and the driver it last had (a new one starts it; not saved:
    /// <see cref="EngineResumed"/>).
    /// </summary>
    public bool EngineOn { get; set; }
    public long EngineStarted { get; set; }
    public int EngineIdle { get; set; }
    public CharacterId EngineDriver { get; set; } = CharacterId.None;
    /// <summary>
    /// Whether it was loaded with a driver in its seat: the first driver it then has is that one, not a new one.
    /// </summary>
    public bool EngineResumed { get; set; }
    /// <summary>
    /// Whether its driver left the seat by itself since the engine's last step (<see cref="VehicleEngines.GetOut"/>). Not saved: riders get out
    /// before that step in the same tick.
    /// </summary>
    public bool EngineOffAsked { get; set; }
    /// <summary>
    /// Whether its engine drives it now: running, its start over (<see cref="VehicleEngines.Step"/>'s answer at the last tick).
    /// </summary>
    public bool EngineRuns { get; set; }
    /// <summary>
    /// The electricity asked for aboard, what is made of that now, the engine's share of it (with what it charges), what the generators and
    /// batteries on its deck can give now and what goes into its batteries (negative: out of them; units, <see cref="VehicleElectrics"/>), and whether its lamps ask and get none, and how many of its deck's
    /// buildings do. An electric drive's share is what its batteries give for it. Found again every tick.
    /// </summary>
    public float ElectricAsked, ElectricLoad, EngineLoad, DeckMakes, DeckFlow;
    /// <summary>
    /// The power that went into its batteries (<see cref="ComponentDefinition.Battery"/>) at the last tick, in kilowatts (negative: out of them,
    /// for its drive and for what is used aboard). Shown only: not saved or hashed.
    /// </summary>
    public float BatteryFlow;
    /// <summary>
    /// That it is plugged in (<see cref="VehicleCharging"/>; null: it isn't).
    /// </summary>
    internal PlugState? Plug;
    /// <summary>
    /// The vehicles on its deck that are plugged in to it, and what they get of its electricity (units). Found again every tick.
    /// </summary>
    internal readonly List<Vehicle> Fed = [];
    public float FedLoad;
    public bool LampsDead;
    public int DeckDead;
    /// <summary>
    /// The drive's power now in watts (<see cref="VehicleSystem"/>'s count each tick: an engine's, or the work of who drives, pushes and pulls).
    /// </summary>
    internal float Watts;
}
