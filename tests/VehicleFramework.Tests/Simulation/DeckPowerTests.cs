using System.Numerics;
using System.Reflection;
using Meitou.Data.Gameplay.Construction;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Production;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The engine of a vehicle with powered buildings, batteries and generators on its deck: what of them its driver runs it for; and what of them an
/// electric one's own batteries feed.
/// </summary>
public class DeckPowerTests
{
    const string Base = "test-base";
    const float PastIdle = VehicleEngines.IdleMost + 2, Makes = 10, Draw = 5, Rate = 10, Store = 40;

    internal static readonly VehicleDefinition Lorry = new(Base)
    {
        Name = "Base", Size = new Vector3(100, 10, 300), Mass = 50_000, Health = 5000,
        Power = VehiclePower.Engine(500_000) with { Generates = Makes },
        Wheels = [.. new[] { -100f, 0, 100 }.SelectMany(z => new[] { new WheelDefinition(new Vector3(40, -5, z), 3) { Driven = true },
            new WheelDefinition(new Vector3(-40, -5, z), 3) { Driven = true } })],
        Seats = [new SeatDefinition(new Vector3(0, 12, 130)) { Name = "Driver", Driver = true }],
        Boxes = [new BodyBox(new Vector3(0, 15, 130), new Vector3(40, 20, 30))],
        Deck = new DeckDefinition(new Vector2(-48, -146), new Vector2(48, 100), 5),
        Ramp = new RampDefinition(new Vector3(0, 4.5f, -150), 60, 50) { Side = RampSide.Back, Slides = true, Lowered = 0.35f, Seconds = 1 },
    };

    static readonly VehicleDefinition ElectricLorry = Lorry with
    {
        Power = VehiclePower.Engine(500_000) with { Electric = new ElectricDrive() },
        Slots = [new SlotDefinition(TestDrives.BatterySlot) { Name = "Battery", Kind = "battery", Width = 2, Height = 2, Stock = TestDrives.Battery }],
    };

    static (SimWorld Sim, Vehicle V, CharacterId Driver) World(VehicleDefinition? lorry = null)
    {
        var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [Base] = lorry ?? Lorry }, components: TestDrives.Components);
        var v = sim.Get(sim.Spawn(Base));
        sim.RunSeconds(1);
        sim.Send(tick => new RampOrder(v.Id, true) { Tick = tick });
        sim.RunSeconds(2);
        return (sim, v, sim.AddCharacter(80, 0, player: true));
    }

    /// <summary>
    /// A machine on the deck of <paramref name="v"/>: a consumer (a negative <paramref name="output"/>), a generator or, with a
    /// <paramref name="store"/> (seconds at its rate), a battery. Set up as the game's power step does from its records, which the test world lacks.
    /// </summary>
    internal static Machine Put(SimWorld sim, Vehicle v, int number, float output, float store = 0, float charge = 0)
    {
        string id = $"{number}-zone0.0-INGAME";
        var site = new BuildSite { Id = id, Record = "test-machine", Materials = [], Complete = true };
        var machine = new Machine { Site = id, Data = new MachineData { Id = "test-machine", Name = "Machine", PowerOutput = output, PowerCapacity = store } };
        sim.InTick(world =>
        {
            world.Buildings.Add(site);
            world.Buildings.Move(site, v.Position + Vector3.Transform(new Vector3(number * 20 - 40, v.Definition.Deck!.Height, 0), v.Rotation), v.Rotation);
            typeof(MachineRegistry).GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(world.Machines, [machine]);
        });
        sim.RunSeconds(1);
        Assert.Contains(id, v.Cargo);
        if (store > 0) (machine.Rated, machine.Store, machine.Charge) = (output, store, charge);
        else if (output > 0) (machine.Rated, machine.OutputNow) = (output, output);
        return machine;
    }

    static void GetOut(SimWorld sim, CharacterId driver)
    {
        sim.Send(tick => new LeaveVehicleOrder([driver]) { Tick = tick });
        sim.Run(1);
    }

    /// <summary>
    /// Runs until the engine is as <paramref name="on"/> says, or for <paramref name="most"/> seconds, with the building lit all along.
    /// </summary>
    static void Until(SimWorld sim, Vehicle v, bool on, float most, Machine building)
    {
        for (float t = 0; t < most && v.EngineOn != on; t += sim.World.TickSeconds)
        {
            sim.Run(1);
            Assert.True(building.HasPower, $"dark after {t} s with the engine {(v.EngineOn ? "on" : "off")}");
        }

        Assert.Equal(on, v.EngineOn);
    }

    [Fact]
    public void TheDriverChargesTheBatteriesFullAndStartsAgainBeforeTheyAreEmptySoABuildingIsNeverDark()
    {
        var (sim, v, driver) = World();
        using var _ = sim;
        var building = Put(sim, v, 1, -Draw);
        var battery = Put(sim, v, 2, Rate, Store, Store / 4);
        Assert.True(sim.Seat(v.Id, driver, 0));
        sim.RunSeconds(1);

        for (int cycle = 0; cycle < 2; cycle++)
        {
            Assert.True(v.EngineOn);
            Until(sim, v, false, 2 * Store * Rate / (Makes - Draw), building);
            Assert.True(battery.Charge > Store - 1, $"stopped at {battery.Charge} of {Store}");
            Until(sim, v, true, 2 * Store * Rate / Draw, building);
            Assert.True(battery.Charge < Store / 4, $"started at {battery.Charge} of {Store}");
        }
    }

    [Fact]
    public void ADriverGettingOutDoesNotLeaveTheEngineOnToCharge()
    {
        var (sim, v, driver) = World();
        using var _ = sim;
        var battery = Put(sim, v, 1, Rate, 100 * Store, Store);
        Assert.True(sim.Seat(v.Id, driver, 0));
        sim.RunSeconds(PastIdle);
        Assert.True(v.EngineOn);
        Assert.InRange(battery.Charge, Store + 1, 100 * Store - 1);

        GetOut(sim, driver);

        Assert.False(v.EngineOn);
    }

    /// <summary>
    /// The engine adds nothing where the deck's generator gives the battery all it takes, where the battery is switched off, or where the building
    /// takes all it makes.
    /// </summary>
    [Theory]
    [InlineData(Rate, true, 0)]
    [InlineData(0, false, 0)]
    [InlineData(0, true, Makes)]
    public void TheDriverStopsAnEngineThatWouldChargeNothing(float generator, bool switchedOn, float draw)
    {
        var (sim, v, driver) = World();
        using var _ = sim;
        Put(sim, v, 1, Rate, 100 * Store, 50 * Store).PowerOn = switchedOn;
        if (generator > 0) Put(sim, v, 2, generator);
        if (draw > 0) Put(sim, v, 3, -draw);
        Assert.True(sim.Seat(v.Id, driver, 0));

        sim.RunSeconds(PastIdle);

        Assert.False(v.EngineOn);
    }

    [Fact]
    public void AnEngineLeftOnForABuildingRunsUntilADriverIsBack()
    {
        var (sim, v, driver) = World();
        using var _ = sim;
        var building = Put(sim, v, 1, -Draw);
        sim.RunSeconds(1);
        Assert.False(v.EngineOn);
        Assert.True(sim.Seat(v.Id, driver, 0));
        sim.RunSeconds(PastIdle);
        GetOut(sim, driver);
        Assert.True(v.Driver.IsNone && v.EngineOn && building.HasPower);

        building.PowerOn = false;
        sim.RunSeconds(PastIdle);
        Assert.True(v.EngineOn);

        Assert.True(sim.Seat(v.Id, driver, 0));
        GetOut(sim, driver);
        Assert.False(v.EngineOn);
    }

    /// <summary>
    /// With nobody aboard it gives what the deck's generator leaves uncovered, a kilowatt a unit, and the battery built there keeps its charge for
    /// when its own are empty.
    /// </summary>
    [Fact]
    public void AnElectricOneFeedsItsDeckAfterTheGeneratorsAndBeforeTheBatteriesThere()
    {
        const float Wind = 2;
        var (sim, v, _) = World(ElectricLorry);
        using var _ = sim;
        var building = Put(sim, v, 1, -Draw);
        Put(sim, v, 2, Wind);
        var battery = Put(sim, v, 3, Rate, Store, Store / 2);
        double before = TestDrives.Left(v, FuelPool.Battery);
        float charge = battery.Charge;

        sim.RunSeconds(60);

        Assert.True(building.HasPower);
        Assert.False(v.EngineOn);
        Assert.Equal((Draw - Wind) * 60 / 3600, before - TestDrives.Left(v, FuelPool.Battery), 1e-3);
        Assert.Equal(charge, battery.Charge);

        TestDrives.Fill(sim, v, FuelPool.Battery, 0);
        sim.RunSeconds(10);
        Assert.True(building.HasPower);
        Assert.Equal(charge - 10 * (Draw - Wind) / Rate, battery.Charge, 0.1f);
        sim.RunSeconds(charge * Rate / (Draw - Wind));
        Assert.False(building.HasPower);
    }
}
