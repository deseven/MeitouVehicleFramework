using Meitou.Simulation;
using Meitou.Simulation.Player;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Seats held as jobs: a crew told to get in (<see cref="BoardCrewsOrder"/>), and seats given to several at once
/// (<see cref="SeatJobOrder.Each"/>). The world has no chooser, so nobody goes to a seat for its job alone.
/// </summary>
public class CrewOrderTests
{
    const string Bus = "test-bus";
    const int DriverSeat = 0, Seats = 4;

    /// <summary>
    /// A world with a car of four seats at the origin.
    /// </summary>
    static (SimWorld Sim, VehicleId Bus) World()
    {
        var car = TestVehicles.CarDefinition;
        var definitions = TestVehicles.All.ToDictionary();
        definitions[Bus] = car with { Id = Bus, Name = "Bus", Seats = [car.Seats[0], .. Enumerable.Repeat(car.Seats[1], Seats - 1)] };
        var sim = new SimWorld(definitions: definitions);
        return (sim, sim.Spawn(Bus));
    }

    /// <summary>
    /// Characters of the player's standing round the origin, some way off.
    /// </summary>
    static CharacterId[] People(SimWorld sim, int count)
    {
        var people = Enumerable.Range(0, count).Select(k => sim.AddCharacter(-60 - 10 * k, 40, player: true)).ToArray();
        sim.Run(1);
        return people;
    }

    static CharacterCold Cold(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!;
    }

    static void Job(SimWorld sim, VehicleId vehicle, int seat, params CharacterId[] who)
    {
        sim.Send(tick => new SeatJobOrder(who, vehicle, seat) { Tick = tick });
        sim.Run(1);
    }

    static void Enter(SimWorld sim, params VehicleId[] vehicles)
    {
        sim.Send(tick => new BoardCrewsOrder(vehicles) { Tick = tick });
        sim.RunSeconds(10);
    }

    static void Down(SimWorld sim, CharacterId id) => sim.InTick(world => (Cold(sim, id).Medical = new Meitou.Simulation.Bodies.MedicalState([])).KnockOut(600));

    [Fact]
    public void TheCrewGetsInWithItsJobsSwitchedOffAndNobodyElseDoes()
    {
        var (sim, bus) = World();
        using var _ = sim;
        var people = People(sim, 3);
        Job(sim, bus, 2, people[0]);
        Job(sim, bus, DriverSeat, people[1]);
        foreach (var id in people) sim.InTick(world => Orders.SetJobs(Cold(sim, id), false));

        Enter(sim, bus);

        Assert.Equal([people[1], CharacterId.None, people[0], CharacterId.None], sim.Get(bus).Riders);
        Assert.False(Orders.Has(Cold(sim, people[0]), CharacterOrders.Jobs));
    }

    [Fact]
    public void OneInAnotherVehicleAndOneWhoIsDownStayWhereTheyAre()
    {
        var (sim, bus) = World();
        using var _ = sim;
        var people = People(sim, 3);
        var car = sim.Spawn(TestVehicles.Car, x: 200);
        for (int k = 0; k < people.Length; k++) Job(sim, bus, k, people[k]);
        Assert.True(sim.Seat(car, people[0]));
        Down(sim, people[1]);

        Enter(sim, bus);

        Assert.Equal(people[0], sim.Get(car).Driver);
        Assert.Equal([CharacterId.None, CharacterId.None, people[2], CharacterId.None], sim.Get(bus).Riders);
    }

    [Fact]
    public void OneWhoseSeatIsTakenGetsAnotherThatIsNobodysJob()
    {
        var (sim, bus) = World();
        using var _ = sim;
        var people = People(sim, 3);
        Job(sim, bus, DriverSeat, people[0]);
        Job(sim, bus, 1, people[1]);
        Assert.True(sim.Seat(bus, people[2], DriverSeat));

        Enter(sim, bus);

        Assert.Equal([people[2], people[1], people[0], CharacterId.None], sim.Get(bus).Riders);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OneAboardMovesToItsOwnSeatUnlessItIsDrivingSomewhere(bool driving)
    {
        var (sim, bus) = World();
        using var _ = sim;
        var people = People(sim, 1);
        Job(sim, bus, 1, people[0]);
        Assert.True(sim.Seat(bus, people[0], DriverSeat));
        if (driving) sim.Vehicles.DriveTo(bus, new System.Numerics.Vector3(0, SimWorld.Ground, 3000));
        sim.Run(1);

        sim.Send(tick => new BoardCrewsOrder([bus]) { Tick = tick });
        sim.Run(2);

        Assert.Equal(people[0], sim.Get(bus).Riders[driving ? DriverSeat : 1]);
        Assert.Equal(driving, sim.Get(bus).Route.Goal is not null);
    }

    [Fact]
    public void NobodyGetsIntoABrokenVehicleAndThePlayerIsToldOnlyWhenSomebodyWould()
    {
        var (sim, bus) = World();
        using var _ = sim;
        var people = People(sim, 2);
        sim.Hit(bus, 0.8f * sim.Get(bus).Definition.Health);
        Assert.True(sim.Get(bus).Broken);
        sim.World.TakeMessages();

        Enter(sim, bus);
        Assert.Empty(sim.World.TakeMessages());

        Job(sim, bus, DriverSeat, people[0]);
        Job(sim, bus, 1, people[1]);
        Enter(sim, bus);

        Assert.Equal(["Bus can't be boarded until it is repaired."], sim.World.TakeMessages());
        Assert.All(sim.Get(bus).Riders, rider => Assert.True(rider.IsNone));
    }

    [Fact]
    public void SeveralAreEachGivenASeatTheyHoldOrSitInOrTheNextFreeOne()
    {
        var (sim, bus) = World();
        using var _ = sim;
        var people = People(sim, 5);
        Job(sim, bus, 3, people[0]);
        Assert.True(sim.Seat(bus, people[1], 1));
        sim.InTick(world => Orders.SetJobs(Cold(sim, people[0]), false));

        Job(sim, bus, SeatJobOrder.Each, people[2], people[1], people[0], people[3], people[4]);

        Assert.Equal([3, 1, DriverSeat, 2], people[..4].Select(id => VehicleSeatJobs.Parse(Assert.Single(Cold(sim, id).Jobs).Site)!.Value.Seat));
        Assert.Empty(Cold(sim, people[4]).Jobs);   // no seat left
        Assert.All(people[..4], id => Assert.True(Orders.Has(Cold(sim, id), CharacterOrders.Jobs)));
    }

    [Fact]
    public void ToldToBoardTwiceEachKeepsTheSeatItIsOnItsWayTo()
    {
        var (sim, bus) = World();
        using var _ = sim;
        var people = People(sim, 2);
        for (int k = 0; k < 2; k++)
        {
            sim.Send(tick => new BoardOrder(people, bus) { Tick = tick });
            sim.Run(5);
        }

        sim.RunSeconds(10);

        Assert.Equal([people[0], people[1], CharacterId.None, CharacterId.None], sim.Get(bus).Riders);
    }
}
