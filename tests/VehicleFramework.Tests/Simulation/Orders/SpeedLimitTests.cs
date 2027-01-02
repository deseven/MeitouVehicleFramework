using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Movement;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The vehicles' own speed limits (<see cref="SetSpeedLimit"/>): a share of what each makes, the lowest of them for all one order sent, whichever
/// way they go together; nothing under direct control; and the drivers' speed modes instead where <see cref="SetSpeedControl"/> says so.
/// </summary>
public class SpeedLimitTests
{
    public enum Going
    {
        Loose, Column, Sea, Wedge,
    }

    const string Slow = "test-slow";

    /// <summary>
    /// The kind of vehicle that goes each way, how far apart they start and how far they are sent (units).
    /// </summary>
    static (VehicleDefinition Kind, float Gap, float Far) Of(Going going) => going switch
    {
        Going.Loose => (TestVehicles.CarDefinition, 60, 1200),
        Going.Column => (TestVehicles.CarDefinition, 60, 3000),
        Going.Sea => (TestVehicles.BoatDefinition, 60, 2000),
        _ => (TestVehicles.HeliDefinition, 200, 4000),
    };

    /// <summary>
    /// A world with three vehicles of one kind, the middle one much slower than its mates, each with a player's driver.
    /// </summary>
    static (SimWorld Sim, List<Vehicle> Vehicles, CharacterId[] Drivers) Three(Going going)
    {
        var (kind, gap, _) = Of(going);
        var slow = kind with { Id = Slow, TopSpeed = kind.Medium == VehicleMedium.Water ? 0 : 100, Power = kind.Medium == VehicleMedium.Water ? VehiclePower.Engine(3000) : kind.Power };
        var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [Slow] = slow }, lakeBed: going == Going.Sea ? -100 : null);
        var start = Start(going);
        var vehicles = new List<Vehicle>();
        var drivers = new List<CharacterId>();
        for (int i = 0; i < 3; i++)
        {
            float x = start.X + (i - 1) * gap;
            var v = sim.Get(sim.Spawn(i == 1 ? Slow : kind.Id, x, start.Y));
            drivers.Add(sim.AddCharacter(x - 20, start.Y, player: true));
            Assert.True(sim.Seat(v.Id, drivers[^1]));
            vehicles.Add(v);
        }

        sim.RunSeconds(1);
        return (sim, vehicles, [.. drivers]);
    }

    static Vector2 Start(Going going) => going == Going.Sea ? FlatGround.LakeCentre - new Vector2(0, 1200) : Vector2.Zero;

    static void Limit(SimWorld sim, Vehicle v, SpeedLimit limit) => sim.Send(tick => new SetSpeedLimit(v.Id, limit) { Tick = tick });

    static void Order(SimWorld sim, Going going, CharacterId[] drivers)
    {
        var start = Start(going);
        sim.Send(tick => new MoveOrder(drivers, new Vector3(start.X, SimWorld.Ground, start.Y + Of(going).Far)) { Tick = tick });
        sim.RunClick();
    }

    /// <summary>
    /// Runs until all are there, or for <paramref name="most"/> seconds: the fastest their middle went along the way over any 5 seconds, and the fastest each went
    /// over any of them.
    /// </summary>
    static (float Together, float[] Each) Driven(SimWorld sim, List<Vehicle> vehicles, int most = 400)
    {
        const int Stretch = 5;
        var was = new List<float[]> { vehicles.Select(v => v.Position.Z).ToArray() };
        for (int second = 0; second < most && vehicles.Any(v => v.Route.Goal is not null); second++)
        {
            sim.RunSeconds(1);
            was.Add(vehicles.Select(v => v.Position.Z).ToArray());
        }

        var stretches = Enumerable.Range(0, was.Count - Stretch).Select(k => was[k + Stretch].Zip(was[k], (a, b) => (a - b) / Stretch).ToArray()).ToList();
        return (stretches.Max(s => s.Average()), [.. vehicles.Select((_, i) => stretches.Max(s => s[i]))]);
    }

    /// <summary>
    /// The rule for a convoy: its slowest at half speed is the convoy's pace, however fast the others are.
    /// </summary>
    [Theory]
    [InlineData(Going.Loose)]
    [InlineData(Going.Column)]
    [InlineData(Going.Sea)]
    [InlineData(Going.Wedge)]
    public void ThreeAtHalfSpeedGoAtHalfOfWhatTheSlowestMakes(Going going)
    {
        var (sim, vehicles, drivers) = Three(going);
        using var _ = sim;
        foreach (var v in vehicles) Limit(sim, v, SpeedLimit.Half);
        Order(sim, going, drivers);
        sim.RunSeconds(1);
        float slowest = vehicles.Min(v => v.Makes);
        Assert.Equal(vehicles[1].Makes, slowest);
        Assert.True(vehicles[0].Makes > 1.3f * slowest, $"{vehicles[0].Makes} and {slowest}: not a slow one among fast ones");
        Assert.Equal(going is Going.Column or Going.Sea, sim.Vehicles.Columns.Of(vehicles[0]) is { Scatter: false });

        var (together, each) = Driven(sim, vehicles);

        Assert.All(vehicles, v => Assert.True(v.Route is { Goal: null, Failure: RouteFailure.None }, $"{v.Id.Value} at {v.Position}: {v.Route.Failure}"));
        Assert.InRange(together, 0.3f * slowest, 0.53f * slowest);
        for (int i = 0; i < vehicles.Count; i++) Assert.True(each[i] < 0.55f * vehicles[i].Makes, $"{i} went at {each[i]} of {vehicles[i].Makes}");
    }

    /// <summary>
    /// Each has a ceiling of its own: a fast one at a quarter holds back the rest, whose limits are higher or none.
    /// </summary>
    [Theory]
    [InlineData(Going.Column)]
    [InlineData(Going.Wedge)]
    public void TheLowestCeilingIsTheConvoysWhoeversItIs(Going going)
    {
        var (sim, vehicles, drivers) = Three(going);
        using var _ = sim;
        Limit(sim, vehicles[0], SpeedLimit.Quarter);
        Limit(sim, vehicles[2], SpeedLimit.Half);
        Order(sim, going, drivers);
        sim.RunSeconds(1);
        float ceiling = vehicles[0].Makes / 4;
        Assert.True(ceiling < vehicles.Min(v => v.Makes));

        var (together, _) = Driven(sim, vehicles, most: 60);

        Assert.InRange(together, 0.5f * ceiling, 1.1f * ceiling);
    }

    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Heli)]
    [InlineData(TestVehicles.Walker)]
    public void ALimitChangedUnderWayIsTakenUpAtOnce(string kind)
    {
        using var sim = new SimWorld();
        var v = sim.Get(sim.Spawn(kind));
        var driver = sim.AddCharacter(-20, 0, player: true);
        Assert.True(sim.Seat(v.Id, driver));
        sim.Send(tick => new MoveOrder([driver], new Vector3(0, SimWorld.Ground, 30000)) { Tick = tick });
        sim.RunSeconds(25);
        Assert.True(v.GroundSpeed > 0.8f * v.Makes, $"at {v.GroundSpeed} of {v.Makes}");

        Limit(sim, v, SpeedLimit.Quarter);
        sim.RunSeconds(10);
        Assert.InRange(v.GroundSpeed, 0.1f * v.Makes, 0.32f * v.Makes);

        Limit(sim, v, SpeedLimit.Max);
        sim.RunSeconds(20);
        Assert.True(v.GroundSpeed > 0.8f * v.Makes, $"at {v.GroundSpeed} of {v.Makes}");
        Assert.NotNull(v.Route.Goal);
    }

    /// <summary>
    /// Direct control is direct control: neither its own limit nor that of another it is steered with.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Heli)]
    [InlineData(TestVehicles.Boat)]
    public void SteeredByHandItGoesAsFastAsItMakes(string kind)
    {
        const float Quick = 0.1f;
        bool sea = kind == TestVehicles.Boat;
        using var sim = new SimWorld(lakeBed: sea ? -100 : null);
        var start = Start(sea ? Going.Sea : Going.Loose);
        var v = sim.Get(sim.Spawn(kind, start.X, start.Y));
        var driver = sim.AddCharacter(start.X - 20, start.Y, player: true);
        Assert.True(sim.Seat(v.Id, driver));
        Limit(sim, v, SpeedLimit.Quarter);
        float fastest = 0;
        for (float t = 0; t < 20; t += Quick)
        {
            sim.Send(tick => new MoveOrder([driver], v.Position with { Y = SimWorld.Ground } + Vector3.UnitZ * 1500) { Tick = tick });
            sim.RunSeconds(Quick);
            fastest = MathF.Max(fastest, v.GroundSpeed);
        }

        Assert.True(v.Route.Steering);
        Assert.False(VehicleOrders.Ordered(v));
        Assert.True(fastest > 0.6f * v.Makes, $"only {fastest} of {v.Makes}");
    }

    [Fact]
    public void AFlightSteeredByAModGoesAsFastAsItMakes()
    {
        using var sim = new SimWorld();
        var v = sim.Get(sim.Spawn(TestVehicles.Heli));
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(-20, 0, player: true)));
        Limit(sim, v, SpeedLimit.Quarter);
        for (int k = 0; k < 200; k++)
        {
            sim.Send(tick => new FlightSteerOrder(v.Id, new Vector3(0, k < 40 ? 1 : 0, 1)) { Tick = tick });
            sim.RunSeconds(0.1f);
        }

        Assert.True(v.GroundSpeed > 0.6f * v.Makes, $"only {v.GroundSpeed} of {v.Makes}");
    }

    /// <summary>
    /// One slow of itself (a walk's pace) still gets there at a quarter, and is not taken for lost on the way: that takes more than the 50 m it must
    /// come nearer in its time.
    /// </summary>
    [Fact]
    public void ASlowOneAtAQuarterStillGetsThere()
    {
        var slow = TestVehicles.CarDefinition with { Id = Slow, TopSpeed = 16 };
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [Slow] = slow });
        var v = sim.Get(sim.Spawn(Slow));
        var driver = sim.AddCharacter(-20, 0, player: true);
        Assert.True(sim.Seat(v.Id, driver));
        Limit(sim, v, SpeedLimit.Quarter);
        var goal = new Vector3(0, SimWorld.Ground, 700);
        sim.Send(tick => new MoveOrder([driver], goal) { Tick = tick });
        sim.RunClick();
        for (int second = 0; second < 600 && v.Route.Goal is not null; second++) sim.RunSeconds(1);

        Assert.True(Vector3.Distance(v.Position with { Y = SimWorld.Ground }, goal) < 60, $"ended at {v.Position} ({v.Route.Failure})");
    }

    static void Mode(SimWorld sim, CharacterId driver, byte mode) => sim.InTick(world =>
    {
        Assert.True(world.Characters.TryResolveNext(driver, out int slot));
        world.Characters.Cold(slot)!.RunSpeed = mode;
    });

    /// <summary>
    /// The fastest one car goes with its driver in <paramref name="mode"/>.
    /// </summary>
    static float Alone(byte mode, bool characters, SpeedLimit limit = SpeedLimit.Max)
    {
        using var sim = new SimWorld();
        var v = sim.Get(sim.Spawn(TestVehicles.Car));
        var driver = sim.AddCharacter(-20, 0, player: true);
        Assert.True(sim.Seat(v.Id, driver));
        Mode(sim, driver, mode);
        sim.Send(tick => new SetSpeedControl(characters) { Tick = tick });
        Limit(sim, v, limit);
        sim.Send(tick => new MoveOrder([driver], new Vector3(0, SimWorld.Ground, 6000)) { Tick = tick });
        float fastest = 0;
        for (int second = 0; second < 20; second++)
        {
            sim.RunSeconds(1);
            fastest = MathF.Max(fastest, v.GroundSpeed);
        }

        return fastest / v.Makes;
    }

    [Fact]
    public void TheDriversSpeedModeIsNothingToTheVehicleUnlessTheCharactersSetTheSpeeds()
    {
        float free = Alone(SpeedMode.Free, characters: false);
        Assert.True(free > 0.9f);
        Assert.Equal(free, Alone(SpeedMode.Walk, characters: false));

        Assert.True(Alone(SpeedMode.Walk, characters: true) < 0.15f);
        Assert.InRange(Alone(SpeedMode.Run, characters: true), 0.2f, 0.55f);
        // The vehicle's own limit is left alone, and holds nothing.
        Assert.True(Alone(SpeedMode.Free, characters: true, SpeedLimit.Quarter) > 0.9f);
    }

    /// <summary>
    /// Where the characters set the speeds only those in group speed go together, as a column.
    /// </summary>
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void VehiclesOfOneFarOrderAreAColumnUnlessTheCharactersSayOtherwise(bool characters, bool group, bool column)
    {
        var (sim, vehicles, drivers) = Three(Going.Column);
        using var _ = sim;
        sim.Send(tick => new SetSpeedControl(characters) { Tick = tick });
        foreach (var driver in drivers) Mode(sim, driver, group ? SpeedMode.Group : SpeedMode.Free);

        Order(sim, Going.Column, drivers);

        Assert.All(vehicles, v => Assert.Equal(column, sim.Vehicles.Columns.Of(v) is { Scatter: false }));
    }
}
