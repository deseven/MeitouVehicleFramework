namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's electricity: its engine's generator (<see cref="VehiclePower.Generates"/>) makes, while the engine runs, what is
/// drawn aboard and no more, and each unit made takes <see cref="VehiclePower.UnitWatts"/> off the drive (<see cref="Vehicle.Watts"/>).
/// What draws: its lamps while they shine (<see cref="VehicleLight.Draw"/>), each turret while it is manned
/// (<see cref="TurretSeat.Draw"/>) and the buildings it carries on its deck that draw power as the game has them (a lamp by
/// night, a turret always; switched off at the building, none). When more is asked than the generator makes, whole consumers go
/// without until the rest fits: the deck's buildings from the last taken aboard back, then the turrets from the last seat back, the
/// lamps last. A turret without power is not manned (<see cref="Vehicle.Mans"/>: its seat is an ordinary one meanwhile), lamps
/// without do not shine, a building without is as one the game gives no power. Found again every tick from what is saved: no
/// state of its own.
/// <para>A carried building is the vehicle's to supply, whatever town it was built in, once the vehicle has a generator: the
/// game's power step, which runs before the vehicles', has given it its town's share or none, and what the vehicle gives is
/// written over that (<see cref="Supply"/>). Without a generator it is left as the game has it.</para>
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
    static (Production.Machine Machine, float Draw)? Carried(World world, Vehicle v, string id)
    {
        if (world.Buildings.Find(id) is not { Complete: true, Destroyed: false, Carried: { } mount } || mount.Carrier != v.Id.Carrier) return null;
        if (world.Machines.Find(id) is not { Data.IsConsumer: true } machine) return null;

        return (machine, machine.Active && machine.PowerOn ? -machine.Data.PowerOutput : 0);
    }

    /// <summary>
    /// Whether <paramref name="v"/> supplies the buildings on its deck: it has a generator.
    /// </summary>
    static bool Supplies(Vehicle v) => v.Cargo.Count > 0 && v.Definition.Power is { Source: PowerSource.Engine, Generates: > 0 };

    /// <summary>
    /// The electricity asked for aboard <paramref name="v"/> that its driver keeps the engine running for (units): the manned
    /// turrets' and the deck's buildings'. Not the lamps': they go out with the engine.
    /// </summary>
    public static float Wanted(World world, Vehicle v)
    {
        float wanted = 0;
        for (int s = 0; s < v.Riders.Length; s++) wanted += TurretDraw(v, s);
        if (Supplies(v))
            foreach (string id in v.Cargo) wanted += Carried(world, v, id)?.Draw ?? 0;

        return wanted;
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
        float capacity = runs && d.Power.Source == PowerSource.Engine ? d.Power.Generates : 0, left = capacity, asked = 0;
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
        if (Supplies(v))
        {
            foreach (string id in v.Cargo)
            {
                if (Carried(world, v, id) is not var (machine, draw)) continue;

                bool given = capacity > 0 && draw <= left;
                asked += draw;
                if (given) left -= draw;
                else if (draw > 0) v.DeckDead++;
                Supply(machine, draw, given);
            }
        }

        (v.ElectricAsked, v.ElectricLoad) = (asked, capacity - left);
        if (v.ElectricLoad > 0) v.Watts = MathF.Max(0, v.Watts - v.ElectricLoad * d.Power.UnitWatts);
    }
}
