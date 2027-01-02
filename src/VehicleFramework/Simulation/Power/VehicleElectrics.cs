namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's electricity: its engine's generator (<see cref="VehiclePower.Generates"/>) makes, while the engine runs, what is
/// drawn aboard and no more, and each unit made takes <see cref="VehiclePower.UnitWatts"/> off the drive (<see cref="Vehicle.Watts"/>).
/// The generators built on its deck add what the game has them make now (wind, fuel, their switch), engine or no engine, and are
/// used first: what they cover costs the drive nothing. The batteries built there give what the generators and the engine do not
/// cover, each up to its rate while it holds charge, and charge from what is left over (the engine's spare too, at the drive's
/// cost: a driver keeps a running engine on until they are charged, <see cref="Charges"/>), by the game's own figures.
/// What draws: its lamps while they shine (<see cref="VehicleLight.Draw"/>), each weapon station while somebody sits at it (its armed
/// weapons' <see cref="WeaponDefinition.Draw"/>) and the buildings it carries on its deck that draw power as the game has them (a lamp by
/// night, a turret always; switched off at the building, none); last of all, with what everything else leaves over, the batteries of the vehicles
/// plugged in on its deck (<see cref="VehicleCharging"/>). When more is asked than the generator makes, whole consumers go
/// without until the rest fits: the deck's buildings from the last taken aboard back, then the stations from the last back, the
/// lamps last. A station without power is not worked (<see cref="Vehicle.Mans"/>: its operator is an ordinary rider meanwhile), lamps
/// without do not shine, a building without is as one the game gives no power. Found again every tick from what is saved: no
/// state of its own. With <see cref="VehicleCheat.FreePower"/> every consumer has what it asks for and nothing is taken for it: the engine
/// makes none, the deck's batteries only charge, from the deck's generators.
/// <para>An electric drive (<see cref="VehiclePower.Electric"/>) has no generator: as long as its own batteries hold charge they give all that the
/// deck's generators don't, drive on or off, before the deck's batteries do, and the drive has its power all the same
/// (<see cref="VehicleFuel"/> takes it out of them).</para>
/// <para>A carried building is the vehicle's to supply: the game has it on no town's power, and what the vehicle gives is written
/// over what the game's power step, which runs before the vehicles', left it with (<see cref="Supply"/>, <see cref="Load"/>).</para>
/// </summary>
internal static class VehicleElectrics
{
    /// <summary>
    /// What the lamps of a vehicle of <paramref name="d"/> draw together while they shine (units).
    /// </summary>
    public static float LampDraw(VehicleDefinition d)
    {
        float draw = 0;
        foreach (var light in d.Lights) draw += light.Draw;
        return draw;
    }

    /// <summary>
    /// The machine of the building <paramref name="id"/> on <paramref name="v"/>'s deck when it draws power, and what it asks
    /// for now (units; 0: not active, or switched off).
    /// </summary>
    static (Production.Machine Machine, float Draw)? Carried(World world, Vehicle v, string id) =>
        Machine(world, v, id) is { Data.IsConsumer: true } machine ? (machine, machine.Active && machine.PowerOn ? -machine.Data.PowerOutput : 0) : null;

    /// <summary>
    /// The machine of the finished building <paramref name="id"/> that <paramref name="v"/> carries, if it has one.
    /// </summary>
    static Production.Machine? Machine(World world, Vehicle v, string id) =>
        world.Buildings.Find(id) is { Complete: true, Destroyed: false, Carried: { } mount } && mount.Carrier == v.Id.Carrier
            ? world.Machines.Find(id)
            : null;

    /// <summary>
    /// What the generators on <paramref name="v"/>'s deck make now together (units), as the game's power step left each.
    /// </summary>
    static float DeckMakes(World world, Vehicle v)
    {
        float makes = 0;
        foreach (string id in v.Cargo)
            if (Machine(world, v, id) is { Data.IsGenerator: true } generator) makes += generator.OutputNow;

        return makes;
    }

    /// <summary>
    /// What the batteries on <paramref name="v"/>'s deck give now together at most (units): each its rate while it is switched on
    /// and holds charge, as the game counts one on a grid, and here for more than <paramref name="lasting"/> seconds at that rate.
    /// </summary>
    static float DeckStores(World world, Vehicle v, float lasting = 0)
    {
        float gives = 0;
        foreach (string id in v.Cargo)
            if (Machine(world, v, id) is { Data.IsBattery: true } battery && battery.Charge > lasting) gives += Gives(battery);

        return gives;
    }

    /// <summary>
    /// What one battery gives at most now.
    /// </summary>
    static float Gives(Production.Machine battery) => battery.PowerOn && battery.Charge > 0 ? battery.Health * battery.Rated : 0;

    /// <summary>
    /// The deck's batteries for one tick, as the game's power step has those of a grid: with <paramref name="drawn"/> taken from them
    /// (of the <paramref name="gives"/> they give together) each loses its share; else those switched on and not full share
    /// <paramref name="surplus"/>, each up to its rate. Returns what they took of the surplus.
    /// </summary>
    static float Store(World world, Vehicle v, float drawn, float gives, float surplus)
    {
        int left = 0;
        foreach (string id in v.Cargo)
            if (Machine(world, v, id) is { Data.IsBattery: true }) left++;

        float charged = 0;
        foreach (string id in v.Cargo)
        {
            if (Machine(world, v, id) is not { Data.IsBattery: true } battery) continue;

            float rate = battery.Rated, flow = 0;
            battery.Demand = Gives(battery);
            if (drawn > 0) flow = gives > 0 ? -drawn * battery.Demand / gives : 0;
            else if (surplus > 0 && battery.PowerOn && battery.Charge < battery.Store)
            {
                flow = MathF.Min(surplus / left, MathF.Abs(rate));
                surplus -= flow;
                charged += flow;
            }

            left--;
            battery.Granted = flow;
            if (rate > 0) battery.Charge = Math.Clamp(battery.Charge + flow / rate * world.TickSeconds, 0, battery.Store);
            (battery.OnGrid, battery.GridCharging, battery.GridDraining) = (true, flow > 0, flow < 0);
        }

        return charged;
    }

    /// <summary>
    /// What the game's generators on <paramref name="v"/>'s deck have of load, as its own power step leaves one on a grid: each its
    /// share of <paramref name="used"/> (of the <paramref name="made"/> they make together), by which it burns its fuel.
    /// </summary>
    static void Load(World world, Vehicle v, float used, float made)
    {
        foreach (string id in v.Cargo)
        {
            if (Machine(world, v, id) is not { Data.IsGenerator: true } generator) continue;

            generator.Demand = generator.OutputNow;
            generator.Usage = made > 0 && generator.Rated > 0 ? MathF.Min(1, generator.OutputNow / generator.Rated * used / made) : 0;
        }
    }

    /// <summary>
    /// The electricity asked for aboard <paramref name="v"/> that its driver keeps the engine running for (units, <see cref="Asks"/>), less what
    /// the deck's generators and batteries give. A battery about to run out counts as empty, so that the engine has started by then. None of an
    /// engine that makes no electricity.
    /// </summary>
    public static float Wanted(World world, Vehicle v, bool night) =>
        Free(v) || EngineMakes(v, runs: true) <= 0 ? 0
            : MathF.Max(0, Asks(world, v, night) - DeckMakes(world, v) - DeckStores(world, v, 2 * VehicleEngines.StartFor(v.Definition)));

    /// <summary>
    /// Whether anything of <paramref name="v"/>'s makes electricity, running or not: its engine, or a generator built on its deck. Asked of the
    /// machines and not of its cargo, which a loaded vehicle has only from its first step on.
    /// </summary>
    public static bool HasGenerator(World world, Vehicle v) =>
        !v.Destroyed && (EngineMakes(v, runs: true) > 0 || world.Machines.All.Any(m => m.Data.IsGenerator && Machine(world, v, m.Site) == m));

    /// <summary>
    /// What <paramref name="v"/>'s lamps, manned turrets and the buildings on its deck ask for now (units). The lamps shine only while somebody
    /// drives: nobody leaves the engine on for them (decided by the user).
    /// </summary>
    static float Asks(World world, Vehicle v, bool night)
    {
        float asked = LampsAsk(v, night);
        for (int i = 0; i < v.Stations.Length; i++) asked += VehicleWeapons.Asks(v, i);
        foreach (string id in v.Cargo) asked += Carried(world, v, id)?.Draw ?? 0;

        return asked;
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s engine, running, charges the batteries on its deck, those of the vehicles plugged in there too: one switched on
    /// is not full, the generators there leave too little for it, and the engine makes more than is asked for (<see cref="Asks"/>).
    /// </summary>
    public static bool Charges(World world, Vehicle v, bool night)
    {
        float takes = VehicleCharging.Ask(v.Fed);
        foreach (string id in v.Cargo)
            if (Machine(world, v, id) is { Data.IsBattery: true, PowerOn: true } battery && battery.Charge < battery.Store) takes += MathF.Max(0, battery.Rated);

        if (takes <= 0 || Free(v)) return false;

        float spare = DeckMakes(world, v) - Asks(world, v, night);
        return takes > spare && spare + EngineMakes(v, runs: true) > 0;
    }

    /// <summary>
    /// What the game's machine <paramref name="machine"/> has of power, as its own power step leaves a consumer on a grid:
    /// all it asks for or none.
    /// </summary>
    static void Supply(Production.Machine machine, float draw, bool given)
    {
        machine.Demand = draw;
        machine.Granted = given ? draw : 0;
        machine.Power = given || draw <= 0 ? 1 : 0;
        machine.HasPower = given && machine.PowerOn;
        machine.NoTown = false;
    }

    /// <summary>
    /// One tick, after the engine's (<paramref name="runs"/>: <see cref="VehicleEngines.Step"/>): who gets power, what is made and
    /// what that leaves of the drive's power.
    /// </summary>
    public static void Step(World world, Vehicle v, bool runs, bool night)
    {
        bool free = Free(v), battery = !free && OnBattery(v);
        float deck = DeckMakes(world, v), stores = DeckStores(world, v), engine = free ? 0 : EngineMakes(v, runs);
        float capacity = deck + engine + stores, left = capacity;
        bool Given(float draw) => free || battery || Take(ref left, draw);
        float asked = LampsAsk(v, night);
        v.LampsDead = !Given(asked);
        for (int i = 0; i < v.Stations.Length; i++)
        {
            float draw = VehicleWeapons.Asks(v, i);
            v.Stations[i].Unpowered = !Given(draw);
            asked += draw;
        }

        v.DeckDead = 0;
        foreach (string id in v.Cargo)
        {
            if (Carried(world, v, id) is not var (machine, draw)) continue;

            bool given = Given(draw);
            asked += draw;
            if (!given) v.DeckDead++;
            Supply(machine, draw, given);
        }

        float used = battery ? asked : capacity - left, fromDeck = MathF.Min(used, deck);
        float fromEngine = battery ? used - fromDeck : MathF.Min(used - fromDeck, engine);
        float drawn = used - fromDeck - fromEngine;
        float charged = Store(world, v, drawn, stores, deck + engine - fromDeck - fromEngine);
        // What the vehicles plugged in there take comes last: of the deck's generators first, as all of it.
        float fed = v.FedLoad = VehicleCharging.Give(v.Fed, deck + engine - fromDeck - fromEngine - charged, charged);
        float spare = MathF.Min(charged + fed, deck - fromDeck);
        Load(world, v, fromDeck + spare, deck);
        (v.ElectricAsked, v.ElectricLoad, v.EngineLoad, v.DeckMakes) = (asked, used, fromEngine + charged + fed - spare, deck + stores);
        v.DeckFlow = charged - drawn;
        if (v.EngineLoad > 0 && !battery) v.Watts = MathF.Max(0, v.Watts - v.EngineLoad * v.Definition.Power.UnitWatts);
    }

    /// <summary>
    /// Which of <paramref name="v"/>'s stations ask for electricity and get none as things stand, by the rule of <see cref="Step"/> without a
    /// tick: for the display, whose paused game shows a switch or a load at once.
    /// </summary>
    public static bool[] Unpowered(World world, Vehicle v, bool night)
    {
        var without = new bool[v.Stations.Length];
        if (Free(v) || OnBattery(v)) return without;

        float left = DeckMakes(world, v) + DeckStores(world, v) + EngineMakes(v, VehicleEngines.Runs(world, v));
        Take(ref left, LampsAsk(v, night));
        for (int i = 0; i < without.Length; i++) without[i] = VehicleWeapons.Sitter(world, v, i).Acts && !Take(ref left, VehicleWeapons.Draw(v, i));

        return without;
    }

    /// <summary>
    /// Whether its electricity comes from nothing (<see cref="VehicleCheat.FreePower"/>).
    /// </summary>
    static bool Free(Vehicle v) => v.Cheats.Contains(VehicleCheat.FreePower);

    /// <summary>
    /// Whether its electricity is its drive's batteries' to give: an electric one's, while they hold charge.
    /// </summary>
    static bool OnBattery(Vehicle v) => v.Definition.Power.Electric is not null && !v.Dry;

    /// <summary>
    /// What its engine's generator can make now (units).
    /// </summary>
    static float EngineMakes(Vehicle v, bool runs) => runs && v.Definition.Power is { Source: PowerSource.Engine } power ? power.Generates : 0;

    /// <summary>
    /// What its lamps ask for now (units; 0: they are not to shine).
    /// </summary>
    static float LampsAsk(Vehicle v, bool night) => night && !v.LightsOff && !v.Broken && !v.Driver.IsNone ? LampDraw(v.Definition) : 0;

    /// <summary>
    /// Takes <paramref name="draw"/> of what is <paramref name="left"/> if there is as much; whether there was.
    /// </summary>
    static bool Take(ref float left, float draw)
    {
        if (draw > left) return false;

        left -= draw;
        return true;
    }
}
