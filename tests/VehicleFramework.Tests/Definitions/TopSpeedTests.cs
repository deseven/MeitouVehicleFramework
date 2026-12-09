using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// The top speed worked out of a vehicle's power (<see cref="TopSpeeds"/>), as properties of the model in each medium.
/// </summary>
public class TopSpeedTests
{
    static readonly float[] Powers = [2000, 10000, 30000, 90000, 250000, 800000];

    static readonly ComponentDefinition Engine = TestVehicles.Component("engine-a", "engine", 100) with { Watts = 40000 };

    static VehicleDefinition Car() => TestVehicles.Car() with { Resistance = 0.3f, DesignLoad = 100 };

    static VehicleDefinition Helicopter() => TestVehicles.Helicopter() with { Resistance = 0.2f, DesignLoad = 200 };

    static VehicleDefinition Airship() => TestVehicles.Helicopter() with { Drag = 3, Flight = new FlightDefinition { Gas = new GasLift(5000) } };

    public static TheoryData<string, Func<VehicleDefinition>> Engined => new()
    {
        { "car", Car }, { "boat", TestVehicles.Boat }, { "helicopter", Helicopter }, { "airship", Airship },
    };

    static float Top(VehicleDefinition d, float watts) => TopSpeeds.Of(d with { Power = VehiclePower.Engine(watts) });

    [Theory]
    [MemberData(nameof(Engined))]
    public void MorePowerIsNeverSlowerAndNoPowerIsNoSpeed(string what, Func<VehicleDefinition> make)
    {
        var speeds = Powers.Select(watts => Top(make(), watts)).ToList();

        Assert.Equal(speeds.OrderBy(s => s), speeds);
        Assert.True(speeds[^1] > speeds[0], what);
        Assert.All(speeds, s => Assert.True(float.IsFinite(s) && s >= 0, what));
        Assert.Equal(0, Top(make(), 0));
    }

    [Fact]
    public void AHeavierCarAndAHeavierHelicopterAreSlower()
    {
        foreach (var d in (VehicleDefinition[])[Car(), Helicopter()])
        {
            Assert.True(TopSpeeds.Of(d with { Mass = d.Mass * 1.2f }) < TopSpeeds.Of(d), d.Id);
            Assert.True(TopSpeeds.Of(d with { DesignLoad = d.DesignLoad + 200 }) < TopSpeeds.Of(d), d.Id);
        }
    }

    [Fact]
    public void AHullsAndAnAirshipsSpeedIsTheirPowerAgainstTheirDragWhateverTheyWeigh()
    {
        var boat = TestVehicles.Boat();
        var airship = Airship();

        Assert.Equal(TopSpeeds.Of(boat), TopSpeeds.Of(boat with { Mass = boat.Mass * 2, TopSpeed = 1 }));
        Assert.Equal(TopSpeeds.Of(airship), TopSpeeds.Of(airship with { Mass = airship.Mass * 2, TopSpeed = 1 }));
        Assert.True(TopSpeeds.Of(boat with { Hull = new WaterHull { Drag = 2 * boat.Hull!.Drag } }) < TopSpeeds.Of(boat));
        Assert.True(TopSpeeds.Of(airship with { Drag = 2 * airship.Drag }) < TopSpeeds.Of(airship));
    }

    [Fact]
    public void AnEngineHullMakesItsTopSpeedAndAPaddledOneNoMoreThanItsOwn()
    {
        var boat = TestVehicles.Boat().Stocked;
        var paddled = (TestVehicles.Boat() with { Power = VehiclePower.Manual(), TopSpeed = 30 }).Stocked;

        Assert.Equal(boat.TopSpeed, HullDynamics.Attainable(boat, boat.Power.Watts));
        Assert.Equal(30, paddled.TopSpeed);
        Assert.Equal(30, HullDynamics.Attainable(paddled, 1e6f));
        Assert.True(HullDynamics.Attainable(paddled, 50) < 30);
    }

    /// <summary>
    /// The figure and the pilot's check are one rule: a helicopter makes way exactly when it takes off with what it is fitted for.
    /// </summary>
    [Fact]
    public void AHelicopterMakesWayExactlyWhenItTakesOffAsFitted()
    {
        var d = Helicopter();
        float laden = d.Mass + d.DesignLoad, hover = d.Flight!.HoverPower(laden);

        Assert.Equal(0, Top(d, hover * 0.95f));
        foreach (float share in (float[])[0.5f, 0.9f, 1, 1.02f, 1.05f, 1.08f, 1.1f, 1.2f, 1.5f, 3])
            Assert.Equal(d.Flight.TakesOff(hover * share, laden), Top(d, hover * share) > 0);
        Assert.False(d.Flight.TakesOff(hover, laden));
        Assert.True(d.Flight.TakesOff(hover * 3, laden));
    }

    [Fact]
    public void ASpeedTooLowToCountIsNoneAndTheVehicleIsPowerless()
    {
        var car = Car() with { Power = VehiclePower.Engine(0), Slots = [TestVehicles.Slot("engine", "engine", Engine, required: true)] };
        var drained = car with { Slots = [TestVehicles.Slot("engine", "engine", Engine with { Watts = 1 }, required: true)] };

        Assert.True(car.Stocked.TopSpeed >= TopSpeeds.Least);
        Assert.False(car.Stocked.Powerless);
        Assert.Equal(0, drained.Stocked.TopSpeed);
        Assert.True(drained.Stocked.Powerless);
        // Without its engine it is inoperable, which is said another way.
        Assert.False(car.Stocked.With("engine", null).Powerless);
        // Muscle moves what it is given to.
        Assert.False((Car() with { Power = VehiclePower.Manual(), TopSpeed = 0.5f }).Stocked.Powerless);
    }

    [Fact]
    public void AGearingCapsTheTopSpeedAndThePowerDecidesUnderIt()
    {
        var car = Car();
        float free = Top(car, 40000);

        Assert.Equal(free / 2, Top(car with { Gearing = new Gearing { TopSpeed = free / 2 } }, 40000));
        Assert.Equal(free, Top(car with { Gearing = new Gearing { TopSpeed = free * 2 } }, 40000));
        // A gearbox's cap is its component's, the last slot's that has one.
        var box = TestVehicles.Component("box", "box", 20) with { Gearing = new Gearing { TopSpeed = free / 3 } };
        var geared = car with { Slots = [.. car.Slots, TestVehicles.Slot("box", "box", box)] };
        Assert.Equal(box.Gearing, geared.Stocked.Gearing);
    }

    [Fact]
    public void AGroundVehicleMovesOnlyWhenItsPullTakesItsLeastClimbAndLowGearsPullHarder()
    {
        const float climb = 15;
        var car = Car() with { LeastClimb = climb };
        float laden = car.Mass + car.DesignLoad, rolling = GroundResponse.Default[GroundType.Dirt].Rolling;
        // The power whose pull over the default pull speed just takes the slope.
        float slope = climb * MathF.PI / 180, just = laden * VehiclePhysics.Gravity * (MathF.Sin(slope) + rolling * MathF.Cos(slope)) * TopSpeeds.PullSpeed(car) / 100;

        Assert.True(Top(car, just * 1.01f) > 0);
        Assert.Equal(0, Top(car, just * 0.99f));
        Assert.True(Top(car with { LeastClimb = 0 }, just * 0.99f) > 0);
        // Half the pull speed pulls twice as hard: half the power takes the slope.
        Assert.True(Top(car with { Gearing = new Gearing { PullSpeed = TopSpeeds.PullSpeed(car) / 2 } }, just * 0.51f) > 0);
        Assert.True(TopSpeeds.Climbs(climb, rolling, just * 1.01f, TopSpeeds.PullSpeed(car), laden));
        Assert.False(TopSpeeds.Climbs(climb + 5, rolling, just * 1.01f, TopSpeeds.PullSpeed(car), laden));
        // A hull and a helicopter go by their own physics; muscle moves what it is given to.
        Assert.True(Top(TestVehicles.Boat() with { LeastClimb = 80 }, 100) > 0);
        Assert.Equal(Top(Helicopter(), 400000), Top(Helicopter() with { LeastClimb = 80 }, 400000));
        Assert.False((car with { Power = VehiclePower.Manual(), TopSpeed = 0.5f }).Stocked.Powerless);
    }

    [Fact]
    public void MoreResistanceIsSlowerOnWheelsAndUnderARotor()
    {
        foreach (var d in (VehicleDefinition[])[Car(), Helicopter()])
            Assert.True(TopSpeeds.Of(d with { Resistance = d.Resistance * 2 }) < TopSpeeds.Of(d), d.Id);
    }

    [Fact]
    public void ACarOnGroundThatRollsHarderIsSlower()
    {
        var car = Car();
        var soft = new GroundResponse([.. Enumerable.Range(0, GroundResponse.Count).Select(_ => new GroundGrip(0.09f, 0.8f))]);

        Assert.True(TopSpeeds.Of(car with { Ground = soft }) < TopSpeeds.Of(car));
    }

    /// <summary>
    /// A chassis is tuned by its resistance: the one that balances its stock power at the speed wanted gives that speed back.
    /// </summary>
    [Theory]
    [InlineData(11000, 920, 0.04f, 197)]
    [InlineData(110000, 4800, 0.04f, 180)]
    [InlineData(250000, 41000, 0.05f, 70)]
    public void TheResistanceFittedToAStockSpeedGivesThatSpeed(float watts, float mass, float rolling, float speed)
    {
        float resistance = (watts * 100 - rolling * mass * VehiclePhysics.Gravity * speed) / (speed * speed * speed);

        Assert.True(resistance > 0);
        Assert.Equal(speed, TopSpeeds.Ground(rolling, resistance, watts, mass), speed * 0.001f);
    }

    [Fact]
    public void TwoEnginesAddTheirPowerAndTheirWeight()
    {
        var twin = Car() with
        {
            Power = VehiclePower.Engine(0),
            Slots = [TestVehicles.Slot("left", "engine", Engine, required: true), TestVehicles.Slot("right", "engine")],
        };
        var both = twin.Stocked.With("right", Engine);
        var one = twin.Stocked.With("left", Engine with { Watts = 2 * Engine.Watts, Weight = 2 * Engine.Weight });

        Assert.True(both.TopSpeed > twin.Stocked.TopSpeed);
        Assert.Equal(one.TopSpeed, both.TopSpeed, 0.001f);
    }

    [Fact]
    public void AVehicleDrivenByMuscleKeepsTheSpeedGivenIt()
    {
        var cart = Car() with { Power = VehiclePower.Manual(), TopSpeed = 77 };

        Assert.Equal(77, cart.Stocked.TopSpeed);
    }

    /// <summary>
    /// The window's breakdown and the figure are one computation: they never disagree.
    /// </summary>
    [Fact]
    public void AGroundVehiclesLimitsGiveItsTopSpeed()
    {
        var car = Car();
        float free = Top(car, 40000);
        foreach (var d in (VehicleDefinition[])[car, car with { Gearing = new Gearing { TopSpeed = free / 2 } }, car with { Gearing = new Gearing { TopSpeed = free * 2 } }])
            foreach (float watts in Powers)
            {
                var powered = d with { Power = VehiclePower.Engine(watts) };
                Assert.Equal(TopSpeeds.Of(powered), TopSpeeds.Limits(powered)?.Speed ?? 0);
            }

        Assert.Null(TopSpeeds.Limits(TestVehicles.Boat()));
        Assert.Null(TopSpeeds.Limits(Helicopter()));
        Assert.Null(TopSpeeds.Limits(car with { Resistance = 0, TopSpeed = 50 }));
        Assert.Null(TopSpeeds.Limits(car with { Power = VehiclePower.Engine(1) }));
    }

    [Fact]
    public void TheLimitsSayWhetherThePowerOrTheGearboxSetsTheTopSpeed()
    {
        var car = Car();
        float free = Top(car, 40000);
        var engined = car with { Power = VehiclePower.Engine(40000) };

        var geared = TopSpeeds.Limits(engined with { Gearing = new Gearing { TopSpeed = free / 2 } })!;
        Assert.True(geared.ByGearbox);
        Assert.Equal(free / 2, geared.Speed);
        Assert.Equal(free, geared.Power);

        var powered = TopSpeeds.Limits(engined with { Gearing = new Gearing { TopSpeed = free * 2 } })!;
        Assert.False(powered.ByGearbox);
        Assert.Equal(free, powered.Speed);

        var plain = TopSpeeds.Limits(engined)!;
        Assert.False(plain.ByGearbox);
        Assert.Null(plain.Gearbox);
    }

    [Fact]
    public void TheDragIsTheFittedResistanceOverTheChassis()
    {
        var car = Car();
        var body = TestVehicles.Component("body", "body", 50, made => made with { Resistance = made.Resistance * 2.4f });

        Assert.Equal(1, TopSpeeds.Limits(car.Stocked)!.Drag);
        Assert.Equal(2.4f, TopSpeeds.Limits((car with { Slots = [.. car.Slots, TestVehicles.Slot("body", "body", body)] }).Stocked)!.Drag, 0.0001f);
    }
}
