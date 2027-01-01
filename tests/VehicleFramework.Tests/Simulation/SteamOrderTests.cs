using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Orders while a boiler heats up, for longer than any clock that takes a vehicle for stuck or lost (<see cref="VehicleBoiler.Await"/>): the vehicles
/// one order sent wait for it together, on land, at sea and in the air, and go together then; under direct control each goes as soon as it can;
/// and one that can't get its steam up stops the others with the reason.
/// </summary>
public class SteamOrderTests
{
    public enum Going
    {
        Loose, Column, Sea, Wedge,
    }

    /// <summary>
    /// The kind of vehicle that goes each way, how far apart they start, how far they are sent (units) and how long that takes at most (seconds).
    /// </summary>
    static (VehicleDefinition Kind, float Gap, float Far, float Most) Of(Going going) => going switch
    {
        Going.Loose => (TestVehicles.CarDefinition, 60, 1200, 90),
        Going.Column => (TestVehicles.CarDefinition, 60, 3000, 120),
        Going.Sea => (TestVehicles.BoatDefinition, 60, 2000, 200),
        _ => (TestVehicles.HeliDefinition, 200, 4000, 120),
    };

    /// <summary>
    /// <paramref name="kind"/> with its engine driven by steam, its boiler cold for <see cref="SlowHeat"/>.
    /// </summary>
    static VehicleDefinition Steamed(VehicleDefinition kind) => kind with
    {
        Id = kind.Id + "-steamed", Name = "Steamer", Power = kind.Power with { Steam = new SteamPlant { Water = 1, Carbon = 0.2f, HeatSeconds = SlowHeat } },
        Slots = [.. kind.Slots, .. SteamCar.Slots.Where(s => s.Id is WaterSlot or CarbonSlot)],
    };

    /// <summary>
    /// Three vehicles of one kind beside each other, the middle one driven by steam and cold, sent on by one order of the player's.
    /// </summary>
    static (SimWorld Sim, List<Vehicle> Vehicles, CharacterId[] Drivers) Sent(Going going)
    {
        var (kind, gap, far, _) = Of(going);
        var steamed = Steamed(kind);
        var sim = World(lakeBed: going == Going.Sea ? -100 : null, more: steamed);
        var start = going == Going.Sea ? FlatGround.LakeCentre - new Vector2(0, 1200) : Vector2.Zero;
        List<Vehicle> vehicles = [];
        List<CharacterId> drivers = [];
        for (int i = 0; i < 3; i++)
        {
            var (v, driver) = Manned(sim, i == 1 ? steamed.Id : kind.Id, start.X + (i - 1) * gap, start.Y);
            vehicles.Add(v);
            drivers.Add(driver);
        }

        sim.RunSeconds(1);
        Assert.Equal([false, true, false], vehicles.Select(v => v.Heating));
        Order(sim, new Vector3(start.X, SimWorld.Ground, start.Y + far), [.. drivers]);
        sim.RunClick();
        sim.Run(1);
        Assert.Equal(going is Going.Column or Going.Sea, sim.Vehicles.Columns.Of(vehicles[0]) is { Scatter: false });
        return (sim, vehicles, [.. drivers]);
    }

    static bool Going_(Vehicle v) => v.Route is { Goal: not null } or { Final: not null };

    static float Moved(Vector3 from, Vector3 to) => Vector2.Distance(new(from.X, from.Z), new(to.X, to.Z));

    [Theory]
    [InlineData(Going.Loose)]
    [InlineData(Going.Column)]
    [InlineData(Going.Sea)]
    [InlineData(Going.Wedge)]
    public void TheVehiclesOfOneOrderWaitForTheOneThatGetsUpSteamAndThenGoTogether(Going going)
    {
        var (sim, vehicles, _) = Sent(going);
        using var _ = sim;
        string told = Assert.Single(sim.World.TakeMessages());
        Assert.StartsWith(Text("{1} gets up steam: the convoy sets off in {2}.", vehicles[1], "2:2")[..^1], told);
        var from = vehicles.Select(v => v.Position).ToList();

        for (float t = 5; t < SlowHeat; t += 5)
        {
            sim.RunSeconds(5);
            if (vehicles[1].Boiler!.Ready) break;

            Assert.All(vehicles, v => Assert.True(v.Awaits && Going_(v), $"{v.Id.Value} doesn't wait after {t} s ({v.Route.Failure})"));
            Assert.All(vehicles.Zip(from), p => Assert.True(Moved(p.Second, p.First.Position) < 5, $"{p.First.Id.Value} set off after {t} s without the steamer"));
        }

        float most = Of(going).Most;
        for (float t = 0; t < most && vehicles.Any(Going_); t++)
        {
            sim.RunSeconds(1);
            Assert.DoesNotContain(vehicles, v => v.Awaits && vehicles[1].Boiler!.Ready);
        }

        Assert.All(vehicles, v => Assert.True(!Going_(v) && v.Route.Failure == RouteFailure.None, $"{v.Id.Value} at {v.Position}: {v.Route.Failure}"));
        Assert.All(vehicles.Zip(from), p => Assert.True(Moved(p.Second, p.First.Position) > 0.7f * Of(going).Far, $"{p.First.Id.Value} went {Moved(p.Second, p.First.Position)}"));
        Assert.Empty(sim.World.TakeMessages());
    }

    /// <summary>
    /// What ends a convoy's order on the way ends it while it waits for steam too.
    /// </summary>
    [Theory]
    [InlineData(Going.Loose)]
    [InlineData(Going.Column)]
    [InlineData(Going.Sea)]
    public void OutOfCarbonBeforeItsSteamIsUpItStopsThemAll(Going going)
    {
        var (sim, vehicles, _) = Sent(going);
        using var _ = sim;
        sim.RunSeconds(5);
        sim.World.TakeMessages();

        Fill(sim, vehicles[1], FuelPool.Carbon, 0);
        sim.Run(2);

        Assert.All(vehicles, v => Assert.False(Going_(v)));
        Assert.Contains(Text("The convoy stopped: {1} is out of carbon.", vehicles[1]), sim.World.TakeMessages());
    }

    /// <summary>
    /// Sent by an order of their own, others have nothing to do with it.
    /// </summary>
    [Fact]
    public void AnotherOrdersVehiclesDontWait()
    {
        using var sim = World();
        var (cold, coldDriver) = Manned(sim, SlowSteam);
        var (car, driver) = Manned(sim, TestVehicles.Car, 100);
        sim.RunSeconds(1);
        Order(sim, Ahead(cold, 600), coldDriver);
        sim.RunClick();
        sim.Run(1);
        Order(sim, Ahead(car, 600), driver);
        sim.RunSeconds(5);

        Assert.True(cold.Awaits);
        Assert.False(car.Awaits);
        Assert.True(car.GroundSpeed > 20);
    }

    /// <summary>
    /// On a slope it stands as one parked while it waits, minutes long, and then goes.
    /// </summary>
    [Fact]
    public void OnASlopeItWaitsWhereItStands()
    {
        using var sim = World(shape: (_, z) => 0.2f * z);
        var (v, driver) = Manned(sim, SlowSteam);
        sim.RunSeconds(1);
        Order(sim, Ahead(v, 600), driver);
        sim.RunClick();
        sim.RunSeconds(5);
        Assert.True(v.Awaits);
        var at = v.Position;

        sim.RunSeconds(SlowHeat - 15);
        Assert.True(v.Awaits);
        Assert.Equal(at, v.Position);

        sim.RunSeconds(25);
        Assert.True(Moved(at, v.Position) > 20, $"went {Moved(at, v.Position)}");
    }

    static void Hold(SimWorld sim, float seconds, Vector3 goal, params CharacterId[] drivers)
    {
        for (float time = 0; time < seconds; time += sim.World.TickSeconds)
        {
            Order(sim, goal, drivers);
            sim.Run(1);
        }
    }

    [Fact]
    public void UnderDirectControlEachGoesAsSoonAsItCan()
    {
        using var sim = World();
        var (cold, coldDriver) = Manned(sim, Steam);
        var (car, driver) = Manned(sim, TestVehicles.Car, 100);
        sim.RunSeconds(1);
        var from = cold.Position;

        Hold(sim, 6, new Vector3(50, SimWorld.Ground, 3000), coldDriver, driver);

        Assert.False(cold.EngineRuns);
        Assert.True(car.GroundSpeed > 20, $"the car waits at {car.GroundSpeed}");
        Assert.True(Moved(from, cold.Position) < 1);
        Assert.StartsWith(Text("{1} gets up steam: ready in {2}.", cold, "0:0")[..^2], Assert.Single(sim.World.TakeMessages()));

        // Its steam up, it is one of them again: it comes after the others, who wait for it as for any that is far behind.
        Hold(sim, 12, new Vector3(50, SimWorld.Ground, 3000), coldDriver, driver);
        Assert.True(Moved(from, cold.Position) > 50, $"with steam it went {Moved(from, cold.Position)}");
    }

    /// <summary>
    /// Direct control places a vehicle by hand: let go before its steam is up, it doesn't set off for the last point later.
    /// </summary>
    [Fact]
    public void TheButtonLetGoBeforeItsSteamIsUpItStaysWhereItIs()
    {
        using var sim = World();
        var (v, driver) = Manned(sim, Steam);
        sim.RunSeconds(1);
        var from = v.Position;
        Hold(sim, 3, new Vector3(0, SimWorld.Ground, 3000), driver);
        Assert.NotNull(v.Route.Goal);

        sim.RunSeconds(1);
        Assert.Null(v.Route.Goal);
        Assert.False(v.EngineRuns);
        sim.RunSeconds(Plant.HeatSeconds + 3);

        Assert.True(v.EngineRuns);
        Assert.True(Moved(from, v.Position) < 1, $"went {Moved(from, v.Position)}");
    }

    /// <summary>
    /// A mod's claim holds over the heating, and its vehicle goes where the mod sent it once it can.
    /// </summary>
    [Fact]
    public void AModsClaimOutlastsTheHeating()
    {
        using var sim = World();
        var (v, _) = Manned(sim, SlowSteam);
        VehicleClaim? claim = null;
        var goal = Ahead(v, 600);
        sim.InTick(world => Assert.True((claim = sim.Vehicles.Claim(world, v.Id)) is not null && claim.DriveTo(goal)));
        sim.RunSeconds(SlowHeat - 5);
        Assert.True(claim!.Driving);

        sim.RunSeconds(40);

        Assert.Equal((ClaimEnd.None, false), (v.Claim is null ? ClaimEnd.None : claim.Ended, claim.Driving));
        Assert.True(Moved(v.Position, goal) < 50, $"ended {Moved(v.Position, goal)} away");
    }
}
