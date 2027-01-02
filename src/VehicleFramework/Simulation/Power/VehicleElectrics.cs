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
/// <para>A train is one system: the engine of the one that pulls it and the generators and batteries on all its decks supply all of it, in the same
/// order of consumers, each kind from the first vehicle to the last. All that is worked out at the turn of the one that pulls; the towed ones only
/// have what they ask for and get (<see cref="Vehicle.ElectricLoad"/>) shown as theirs. But the batteries of an electric drive are no more shared
/// than fuel is: one that is towed lives on its own while they hold charge (<see cref="Next"/>).</para>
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
    /// The vehicle after <paramref name="m"/> of those on <paramref name="v"/>'s electricity, which begin with itself (null: that was the last).
    /// </summary>
    static Vehicle? Next(Vehicle v, Vehicle m)
    {
        if (v.Towed) return null;

        var next = m.Towing;
        while (next is not null && OnBattery(next)) next = next.Towing;
        return next;
    }

    /// <summary>
    /// The one on whose electricity <paramref name="v"/> is.
    /// </summary>
    static Vehicle Source(Vehicle v) => v.Towed && !OnBattery(v) ? v.Head : v;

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
    /// What the generators on all decks of those on <paramref name="v"/>'s electricity make, and what the batteries there give (<see cref="DeckStores"/>).
    /// </summary>
    static (float Makes, float Stores) Decks(World world, Vehicle v, float lasting = 0)
    {
        float makes = 0, stores = 0;
        for (Vehicle? m = v; m is not null; m = Next(v, m)) (makes, stores) = (makes + DeckMakes(world, m), stores + DeckStores(world, m, lasting));
        return (makes, stores);
    }

    /// <summary>
    /// The decks' batteries for one tick, as the game's power step has those of a grid: with <paramref name="drawn"/> taken from them
    /// (of the <paramref name="gives"/> they give together) each loses its share; else those switched on and not full share
    /// <paramref name="surplus"/>, each up to its rate. Returns what they took of the surplus.
    /// </summary>
    static float Store(World world, Vehicle v, float drawn, float gives, float surplus)
    {
        int left = 0;
        for (Vehicle? m = v; m is not null; m = Next(v, m))
            foreach (string id in m.Cargo)
                if (Machine(world, m, id) is { Data.IsBattery: true }) left++;
        if (left == 0) return 0;

        float charged = 0;
        for (Vehicle? m = v; m is not null; m = Next(v, m))
            foreach (string id in m.Cargo)
                if (Machine(world, m, id) is { Data.IsBattery: true } battery) One(battery);

        return charged;

        void One(Production.Machine battery)
        {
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
    }

    /// <summary>
    /// What the game's generators on the decks have of load, as its own power step leaves one on a grid: each its
    /// share of <paramref name="used"/> (of the <paramref name="made"/> they make together), by which it burns its fuel.
    /// </summary>
    static void Load(World world, Vehicle v, float used, float made)
    {
        for (Vehicle? m = v; m is not null; m = Next(v, m))
            foreach (string id in m.Cargo)
            {
                if (Machine(world, m, id) is not { Data.IsGenerator: true } generator) continue;

                generator.Demand = generator.OutputNow;
                generator.Usage = made > 0 && generator.Rated > 0 ? MathF.Min(1, generator.OutputNow / generator.Rated * used / made) : 0;
            }
    }

    /// <summary>
    /// The vehicles plugged in on the decks of those on <paramref name="v"/>'s electricity.
    /// </summary>
    static IReadOnlyList<Vehicle> Fed(Vehicle v)
    {
        if (v.Towed || v.Towing is null) return v.Fed;

        List<Vehicle> fed = [];
        for (Vehicle? m = v; m is not null; m = Next(v, m)) fed.AddRange(m.Fed);
        return fed;
    }

    /// <summary>
    /// The electricity asked for aboard <paramref name="v"/> that its driver keeps the engine running for (units, <see cref="Asks"/>), less what
    /// the deck's generators and batteries give. A battery about to run out counts as empty, so that the engine has started by then. None of an
    /// engine that makes no electricity.
    /// </summary>
    public static float Wanted(World world, Vehicle v, bool night)
    {
        if (Free(v) || EngineMakes(v, runs: true) <= 0) return 0;

        var (makes, stores) = Decks(world, v, 2 * VehicleEngines.StartFor(v.Definition));
        return MathF.Max(0, Asks(world, v, night) - makes - stores);
    }

    /// <summary>
    /// Whether anything makes the electricity <paramref name="v"/> is on, running or not: the engine that pulls it, or a generator built on a deck.
    /// Asked of the machines and not of its cargo, which a loaded vehicle has only from its first step on.
    /// </summary>
    public static bool HasGenerator(World world, Vehicle v)
    {
        var source = Source(v);
        for (Vehicle? m = source; m is not null; m = Next(source, m))
            if (!m.Destroyed && (!m.Towed && EngineMakes(m, runs: true) > 0 || world.Machines.All.Any(g => g.Data.IsGenerator && Machine(world, m, g.Site) == g))) return true;

        return false;
    }

    /// <summary>
    /// What the lamps, the manned turrets and the buildings on the decks of those on <paramref name="v"/>'s electricity ask for now (units). The
    /// lamps shine only while somebody drives: nobody leaves the engine on for them (decided by the user).
    /// </summary>
    static float Asks(World world, Vehicle v, bool night)
    {
        float asked = 0;
        for (Vehicle? m = v; m is not null; m = Next(v, m))
        {
            asked += LampsAsk(m, night);
            for (int i = 0; i < m.Stations.Length; i++) asked += VehicleWeapons.Asks(m, i);
            foreach (string id in m.Cargo) asked += Carried(world, m, id)?.Draw ?? 0;
        }

        return asked;
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s engine, running, charges the batteries on its deck, those of the vehicles plugged in there too: one switched on
    /// is not full, the generators there leave too little for it, and the engine makes more than is asked for (<see cref="Asks"/>).
    /// </summary>
    public static bool Charges(World world, Vehicle v, bool night)
    {
        float takes = VehicleCharging.Ask(Fed(v));
        for (Vehicle? m = v; m is not null; m = Next(v, m))
            foreach (string id in m.Cargo)
                if (Machine(world, m, id) is { Data.IsBattery: true, PowerOn: true } battery && battery.Charge < battery.Store) takes += MathF.Max(0, battery.Rated);

        if (takes <= 0 || Free(v)) return false;

        float spare = Decks(world, v).Makes - Asks(world, v, night);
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
    /// what that leaves of the drive's power. Nothing for one on another's electricity: that is done at the other's turn.
    /// </summary>
    public static void Step(World world, Vehicle v, bool runs, bool night)
    {
        if (Source(v) != v) return;

        bool free = Free(v), battery = !free && OnBattery(v);
        var (deck, stores) = Decks(world, v);
        float engine = free ? 0 : EngineMakes(v, runs), capacity = deck + engine + stores, left = capacity, asked = 0;
        for (Vehicle? m = v; m is not null; m = Next(v, m))
        {
            (m.ElectricAsked, m.ElectricLoad, m.EngineLoad, m.DeckFlow, m.FedLoad, m.DeckDead) = (0, 0, 0, 0, 0, 0);
            m.DeckMakes = DeckMakes(world, m) + DeckStores(world, m);
        }

        bool Given(Vehicle m, float draw)
        {
            bool given = free || battery || Take(ref left, draw);
            asked += draw;
            m.ElectricAsked += draw;
            if (given && !free) m.ElectricLoad += draw;
            return given;
        }

        for (Vehicle? m = v; m is not null; m = Next(v, m)) m.LampsDead = !Given(m, LampsAsk(m, night));
        for (Vehicle? m = v; m is not null; m = Next(v, m))
            for (int i = 0; i < m.Stations.Length; i++) m.Stations[i].Unpowered = !Given(m, VehicleWeapons.Asks(m, i));

        for (Vehicle? m = v; m is not null; m = Next(v, m))
            foreach (string id in m.Cargo)
            {
                if (Carried(world, m, id) is not var (machine, draw)) continue;

                bool given = Given(m, draw);
                if (!given) m.DeckDead++;
                Supply(machine, draw, given);
            }

        float used = battery ? asked : capacity - left, fromDeck = MathF.Min(used, deck);
        float fromEngine = battery ? used - fromDeck : MathF.Min(used - fromDeck, engine);
        float drawn = used - fromDeck - fromEngine;
        float charged = Store(world, v, drawn, stores, deck + engine - fromDeck - fromEngine);
        // What the vehicles plugged in there take comes last: of the deck's generators first, as all of it.
        float fed = v.FedLoad = VehicleCharging.Give(Fed(v), deck + engine - fromDeck - fromEngine - charged, charged);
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
        var source = Source(v);
        if (Free(source) || OnBattery(source)) return without;

        var (deck, stores) = Decks(world, source);
        float left = deck + stores + EngineMakes(source, VehicleEngines.Runs(world, source));
        for (Vehicle? m = source; m is not null; m = Next(source, m)) Take(ref left, LampsAsk(m, night));
        for (Vehicle? m = source; m is not null; m = Next(source, m))
            for (int i = 0; i < m.Stations.Length; i++)
            {
                bool dead = VehicleWeapons.Sitter(world, m, i).Acts && !Take(ref left, VehicleWeapons.Draw(m, i));
                if (m == v) without[i] = dead;
            }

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
    static float LampsAsk(Vehicle v, bool night) => night && !v.Broken && LampsOn(v) ? LampDraw(v.Definition) : 0;

    /// <summary>
    /// Whether <paramref name="v"/>'s lamps are on by night: somebody drives it, or what tows it, and neither is switched off.
    /// </summary>
    public static bool LampsOn(Vehicle v) => !v.LightsOff && v.Head is { LightsOff: false, Driver.IsNone: false };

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
