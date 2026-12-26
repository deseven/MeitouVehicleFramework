using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A top speed is what a vehicle makes in ideal conditions, never a limit of the physics: its power against what resists it sets how fast
/// it goes, so one lighter than its design load or running downhill goes faster than its figure and a laden one slower; its driver still
/// stops where it is sent. Only real limits hold it: a puller's pace.
/// </summary>
public class IdealSpeedTests
{
    const string Runner = "test-ideal-runner", Slow = "test-ideal-slow", Puller = "test-ideal-puller";

    /// <summary>
    /// The test car with its speed worked out of its power, fitted for <paramref name="designLoad"/> kilograms: its driver alone is
    /// lighter than a big design load, and heavier than none.
    /// </summary>
    static VehicleDefinition Car(string id, float designLoad) => TestVehicles.CarDefinition with { Id = id, Resistance = 0.18f, DesignLoad = designLoad };

    static SimWorld World(Func<float, float, float>? shape = null, byte[]? save = null, params VehicleDefinition[] more) =>
        new(definitions: TestVehicles.All.Values.Concat(more).ToDictionary(d => d.Id), shape: shape, save: save);

    static (SimWorld Sim, Vehicle Car, CharacterId Driver) Crewed(VehicleDefinition d, Func<float, float, float>? shape = null)
    {
        var sim = World(shape, null, d);
        var car = sim.Get(sim.Spawn(d.Id));
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(car.Id, driver));
        sim.RunSeconds(2);
        return (sim, car, driver);
    }

    /// <summary>
    /// On a long flat run it settles at what its power makes for the load it has now (<see cref="Vehicle.Attainable"/>): past its figure
    /// with a load under its design load, short of it over it.
    /// </summary>
    [Theory]
    [InlineData(400f)]
    [InlineData(0f)]
    public void OnTheFlatItMakesWhatItsPowerGivesForTheLoadItHas(float designLoad)
    {
        const float near = 1;
        var (sim, car, driver) = Crewed(Car(Runner, designLoad));
        using var _ = sim;
        float figure = car.Definition.TopSpeed;
        sim.Send(tick => new MoveOrder([driver], car.Position + car.Forward * 100000) { Tick = tick });
        sim.RunSeconds(120);

        Assert.True(MathF.Abs(car.Speed - car.Attainable) < near, $"settled at {car.Speed}, makes {car.Attainable}");
        if (designLoad > 0) Assert.True(car.Speed > figure + 2, $"light, it settled at {car.Speed} of its {figure}");
        else Assert.True(car.Attainable < figure && car.Speed < figure, $"laden, it settled at {car.Speed} of its {figure}");
    }

    /// <summary>
    /// The ground falls 8 degrees for 600 m, then lies flat to the goal.
    /// </summary>
    static float Hill(float x, float z) => -MathF.Tan(8 * MathF.PI / 180) * Math.Clamp(z, 0, 6000);

    /// <summary>
    /// Runs <paramref name="ticks"/> at most with <paramref name="car"/>'s driver steering straight at <paramref name="goal"/> (an order a
    /// tick, as a held button gives them; no path, so no ground it slows for) until <paramref name="done"/>; how many it ran.
    /// </summary>
    static int Steer(SimWorld sim, Vehicle car, Vector3 goal, int ticks, Func<bool> done)
    {
        int tick = 0;
        for (; tick < ticks && !done(); tick++)
            sim.InTick(_ =>
            {
                if (car.Route.Goal != goal) car.Route.Set(goal);
                (car.Route.Steering, car.Route.SinceOrder) = (true, 0);
            });
        return tick;
    }

    /// <summary>
    /// Down a long hill gravity takes it past its figure, and under direct control past what its driver lets it run to by itself too: only the
    /// player holds it back. Sent to a goal on the flat below at that speed it still stops there.
    /// </summary>
    [Fact]
    public void DownhillItRunsPastItsFigureAndStillStopsAtItsGoal()
    {
        var (sim, car, driver) = Crewed(Car(Runner, 80), Hill);
        using var _ = sim;
        float figure = car.Definition.TopSpeed, fastest = 0, ceiling = 0;
        Steer(sim, car, new Vector3(0, SimWorld.Ground, 30000), 3600, () =>
        {
            (fastest, ceiling) = (MathF.Max(fastest, car.Speed), MathF.Max(ceiling, VehicleDriver.Full(car)));
            return car.Position.Z > 6000;
        });

        Assert.True(fastest > figure + 10, $"went no faster than {fastest} downhill, its figure {figure}");
        Assert.True(fastest > ceiling, $"held at {fastest}, its driver's ceiling {ceiling}");

        var goal = new Vector3(car.Position.X, SimWorld.Ground + Hill(0, 6000), 9000);
        sim.Send(tick => new MoveOrder([driver], goal) { Tick = tick });
        sim.Run(2);
        for (int tick = 0; tick < 60 / sim.World.TickSeconds && car.Route.Goal is not null; tick++) sim.Run(1);

        Assert.Null(car.Route.Goal);
        Assert.True(Vector2.Distance(new(car.Position.X, car.Position.Z), new(goal.X, goal.Z)) < 60, $"stopped at {car.Position}");
        Assert.True(car.Speed < 3, $"still going {car.Speed}");
        Assert.False(VehicleSystem.Recoverable(sim.World, car), "it went over");
    }

    /// <summary>
    /// A vehicle pulled or pedalled keeps its figure as its puller's pace: its drive gives nothing past it, however strong the puller.
    /// </summary>
    [Fact]
    public void APullersPaceStaysALimit()
    {
        const float pace = 6;
        var cart = TestVehicles.CartDefinition with { Id = Puller, Mass = 100, TopSpeed = pace };
        var (sim, v, driver) = Crewed(cart);
        using var _ = sim;
        sim.Send(tick => new MoveOrder([driver], v.Position + v.Forward * 5000) { Tick = tick });

        float fastest = 0;
        for (int tick = 0; tick < 30 / sim.World.TickSeconds; tick++)
        {
            sim.Run(1);
            fastest = MathF.Max(fastest, v.Speed);
        }

        Assert.True(fastest > pace * 0.8f, $"only went {fastest}");
        Assert.True(fastest < pace + 0.5f, $"went {fastest}, past its pace {pace}");
    }

    /// <summary>
    /// Two sent together whose real speeds differ from their figures (one fitted for a load it does not carry) keep together and both get
    /// there: the column goes by what its members make now.
    /// </summary>
    [Fact]
    public void AColumnWhoseMembersMakeOtherThanTheirFiguresKeepsTogether()
    {
        using var sim = World(null, null, Car(Runner, 80), Car(Slow, 400));
        var cars = new List<Vehicle>();
        foreach (var (id, x) in new[] { (Runner, 0f), (Slow, 40f) })
        {
            var v = sim.Get(sim.Spawn(id, x, 0));
            Assert.True(sim.Seat(v.Id, sim.AddCharacter(x - 20, -30)));
            cars.Add(v);
        }

        sim.RunSeconds(1);
        var target = new Vector3(20, SimWorld.Ground, 6000);
        VehicleConvoys.Send(sim.World, sim.Vehicles, cars, target, 1);
        Assert.NotEqual(cars[0].Definition.TopSpeed, cars[1].Definition.TopSpeed);

        float widest = 0;
        for (int tick = 0; tick < 150 / sim.World.TickSeconds && cars.Any(v => v.Route.Goal is not null); tick++)
        {
            sim.Run(1);
            if (cars.All(v => v.Position.Z > 600 && v.Position.Z < 5000))
                widest = MathF.Max(widest, MathF.Abs(cars[0].Position.Z - cars[1].Position.Z));
        }

        Assert.All(cars, v => Assert.Null(v.Route.Goal));
        Assert.All(cars, v => Assert.True(Vector2.Distance(new(v.Position.X, v.Position.Z), new(target.X, target.Z)) < 300, $"{v.Id.Value} ended at {v.Position}"));
        Assert.True(widest < 400, $"the column stretched to {widest}");
    }

    /// <summary>
    /// Running past its figure downhill is the same in two worlds alike, and two worlds loaded from a save made on the way stay in step:
    /// what a vehicle makes now and the resistance a figure stands for are worked out again, never saved.
    /// </summary>
    [Fact]
    public void RunningPastItsFigureIsDeterministicAndSurvivesASave()
    {
        var d = Car(Runner, 80);
        (SimWorld Sim, Vehicle Car) Start()
        {
            var (sim, car, _) = Crewed(d, Hill);
            return (sim, car);
        }

        var (one, car) = Start();
        var (two, _) = Start();
        using var a = one;
        using var b = two;
        var far = new Vector3(0, SimWorld.Ground, 30000);
        int ran = Steer(a, car, far, 3600, () => car.Speed > car.Definition.TopSpeed + 10);
        Steer(b, Assert.Single(b.Vehicles.All), far, ran, () => false);

        Assert.True(car.Speed > car.Definition.TopSpeed + 10, $"only {car.Speed}");
        Assert.Equal(a.Hash(), b.Hash());

        byte[] save = a.Save();
        using var first = World(Hill, save, d);
        using var second = World(Hill, save, d);
        Assert.Equal(car.Definition.Resistance, Assert.Single(first.Vehicles.All).Definition.Resistance);
        for (int tick = 0; tick < 150; tick++)
        {
            first.Run(1);
            second.Run(1);
            Assert.True(first.Hash() == second.Hash(), $"the loaded worlds parted at tick {tick}");
        }
    }
}
