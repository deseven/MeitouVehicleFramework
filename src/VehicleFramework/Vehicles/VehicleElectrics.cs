namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's electricity: its engine's generator (<see cref="VehiclePower.Generates"/>) makes, while the engine runs, what is
/// drawn aboard and no more, and each unit made takes <see cref="VehiclePower.UnitWatts"/> off the drive (<see cref="Vehicle.Watts"/>).
/// The generators built on its deck add what the game has them make now (wind, fuel, their switch), engine or no engine, and are
/// used first: what they cover costs the drive nothing. The batteries built there give what the generators and the engine do not
/// cover, each up to its rate while it holds charge, and charge from what is left over (the engine's spare too, at the drive's
/// cost, though no driver keeps an engine running to charge them), by the game's own figures.
/// What draws: its lamps while they shine (<see cref="VehicleLight.Draw"/>), each turret while it is manned
/// (<see cref="TurretSeat.Draw"/>) and the buildings it carries on its deck that draw power as the game has them (a lamp by
/// night, a turret always; switched off at the building, none). When more is asked than the generator makes, whole consumers go
/// without until the rest fits: the deck's buildings from the last taken aboard back, then the turrets from the last seat back, the
/// lamps last. A turret without power is not manned (<see cref="Vehicle.Mans"/>: its seat is an ordinary one meanwhile), lamps
/// without do not shine, a building without is as one the game gives no power. Found again every tick from what is saved: no
/// state of its own.
/// <para>A carried building is the vehicle's to supply: the game has it on no town's power, and what the vehicle gives is written
/// over what the game's power step, which runs before the vehicles', left it with (<see cref="Supply"/>, <see cref="Load"/>).</para>
/// </summary>
internal static class VehicleElectrics
{
    /// <summary>
    /// What <paramref name="v"/>'s lamps draw together while they shine (units).
    /// </summary>
    public static float LampDraw(VehicleDefinition d)
    {
        float draw = 0;
        foreach (var light in d.Lights) draw += light.Draw;
        return draw;
    }

    /// <summary>
    /// What the turret of <paramref name="seat"/> asks for now (units): its draw while somebody mans it who acts there.
    /// </summary>
    static float TurretDraw(Vehicle v, int seat) =>
        v.Definition.Seats[seat].Turret is { Draw: > 0 } turret && !v.Riders[seat].IsNone && !v.Passive[seat] ? turret.Draw : 0;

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
    /// and holds charge, as the game counts one on a grid.
    /// </summary>
    static float DeckStores(World world, Vehicle v)
    {
        float gives = 0;
        foreach (string id in v.Cargo)
            if (Machine(world, v, id) is { Data.IsBattery: true } battery) gives += Gives(battery);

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
    /// The electricity asked for aboard <paramref name="v"/> that its driver keeps the engine running for (units): the manned
    /// turrets' and the deck's buildings', less what the deck's generators and batteries give. Not the lamps': they go out with the engine.
    /// </summary>
    public static float Wanted(World world, Vehicle v)
    {
        float wanted = 0;
        for (int s = 0; s < v.Riders.Length; s++) wanted += TurretDraw(v, s);
        foreach (string id in v.Cargo) wanted += Carried(world, v, id)?.Draw ?? 0;

        return MathF.Max(0, wanted - DeckMakes(world, v) - DeckStores(world, v));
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
        var d = v.Definition;
        float deck = DeckMakes(world, v), stores = DeckStores(world, v);
        float engine = runs && d.Power.Source == PowerSource.Engine ? d.Power.Generates : 0;
        float capacity = deck + engine + stores, left = capacity, asked = 0;
        float lamps = LampDraw(d);
        bool shining = lamps > 0 && night && !v.LightsOff && !v.Broken && !v.Driver.IsNone;
        v.LampsDead = shining && lamps > left;
        if (shining)
        {
            asked += lamps;
            if (!v.LampsDead) left -= lamps;
        }

        for (int s = 0; s < v.Riders.Length; s++)
        {
            float draw = TurretDraw(v, s);
            v.Dead[s] = draw > left;
            asked += draw;
            if (!v.Dead[s]) left -= draw;
        }

        v.DeckDead = 0;
        foreach (string id in v.Cargo)
        {
            if (Carried(world, v, id) is not var (machine, draw)) continue;

            bool given = draw <= left;
            asked += draw;
            if (given) left -= draw;
            else v.DeckDead++;
            Supply(machine, draw, given);
        }

        float used = capacity - left, fromDeck = MathF.Min(used, deck), fromEngine = MathF.Min(used - fromDeck, engine);
        float drawn = used - fromDeck - fromEngine;
        float charged = Store(world, v, drawn, stores, deck + engine - fromDeck - fromEngine);
        float spare = MathF.Min(charged, deck - fromDeck);
        Load(world, v, fromDeck + spare, deck);
        (v.ElectricAsked, v.ElectricLoad, v.EngineLoad, v.DeckMakes) = (asked, used, fromEngine + charged - spare, deck + stores);
        v.DeckFlow = charged - drawn;
        if (v.EngineLoad > 0) v.Watts = MathF.Max(0, v.Watts - v.EngineLoad * d.Power.UnitWatts);
    }
}
