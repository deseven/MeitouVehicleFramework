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

    /// <summary>
    /// The power against what resists it sets the speed, never a figure given (<see cref="VehicleDefinition.TopSpeed"/>).
    /// </summary>
    [Theory]
    [MemberData(nameof(Engined))]
    public void WhatResistsMoreAndWhatWeighsMoreIsSlowerWhateverTheFigureGiven(string what, Func<VehicleDefinition> make)
    {
        var d = make();
        var dragged = d switch
        {
            { Hull: { } hull } => d with { Hull = hull with { Drag = 2 * hull.Drag } },
            { Flight.Gas: not null } => d with { Drag = 2 * d.Drag },
            _ => d with { Resistance = 2 * d.Resistance },
        };
        float top = TopSpeeds.Of(d);

        Assert.True(TopSpeeds.Of(dragged) < top, what);
        Assert.Equal(top, TopSpeeds.Of(d with { TopSpeed = 1 }));
        // An airship's gas carries its weight.
        if (d.Flight?.Gas is not null) Assert.Equal(top, TopSpeeds.Of(d with { Mass = d.Mass * 2 }));
        else
        {
            Assert.True(TopSpeeds.Of(d with { Mass = d.Mass * 1.2f }) < top, what);
            Assert.True(TopSpeeds.Of(d with { DesignLoad = d.DesignLoad + 200 }) < top, what);
        }
    }

    [Fact]
    public void AnEngineHullMakesItsTopSpeedAndAPaddledOneNoMoreThanItsOwn()
    {
        var boat = TestVehicles.Boat().Stocked;
        var paddled = (TestVehicles.Boat() with { Power = VehiclePower.Manual(), TopSpeed = 30 }).Stocked;

        Assert.Equal(boat.TopSpeed, HullDynamics.Attainable(boat, boat.Power.Watts, boat.DesignMass));
        Assert.True(HullDynamics.Attainable(boat, boat.Power.Watts, boat.DesignMass * 0.7f) > boat.TopSpeed);
        Assert.Equal(30, paddled.TopSpeed);
        Assert.Equal(30, HullDynamics.Attainable(paddled, 1e6f, paddled.DesignMass));
        Assert.True(HullDynamics.Attainable(paddled, 50, paddled.DesignMass) < 30);
    }

    /// <summary>
    /// What the vehicle's window breaks the figure down into is one computation with it, a gearbox's cap included: they never disagree.
    /// </summary>
    [Fact]
    public void AGearboxCapsTheTopSpeedAndTheLimitsToldGiveTheSame()
    {
        float free = Top(Car(), 40000);
        foreach (float cap in (float[])[free / 2, free * 2])
        {
            var geared = Car() with { Gearing = new Gearing { TopSpeed = cap }, Power = VehiclePower.Engine(40000) };
            var limits = TopSpeeds.Limits(geared)!;
            Assert.Equal(MathF.Min(cap, free), TopSpeeds.Of(geared));
            Assert.Equal((MathF.Min(cap, free), free, cap < free), (limits.Speed, limits.Power, limits.ByGearbox));
        }
    }

    /// <summary>
    /// What a hull's driver plans its stops by is no more than its brake gives at any speed it goes: its screw against its way
    /// (astern a share of its push) and the drag, and never less than its own braking.
    /// </summary>
    [Fact]
    public void AHullsPlannedStopIsNoMoreThanItsBrakeGivesAtAnySpeed()
    {
        var boat = (TestVehicles.Boat() with { Braking = 10, Hull = new WaterHull { ScrewDiameter = 6 } }).Stocked;
        var hull = boat.Hull!;
        float watts = boat.Power.Watts, mass = boat.Mass;
        foreach (float way in new[] { 1f, -1f })
        {
            float planned = HullDynamics.Stopping(boat, mass, watts, way), share = way > 0 ? hull.Astern : 1;
            float top = way > 0 ? boat.TopSpeed : TopSpeeds.Astern(boat);
            for (float speed = 0; speed <= top; speed++)
            {
                float gives = (MathF.Max(boat.Braking * mass, share * HullScrew.Thrust(boat, watts, 0)) + HullDynamics.Resistance(boat, speed, mass)) / mass;
                Assert.True(planned <= gives * 1.001f, $"way {way} at {speed}: planned {planned}, gives {gives}");
            }

            Assert.True(planned > boat.Braking, $"way {way}: only its own braking");
        }

        Assert.True(HullDynamics.Stopping(boat, mass, watts, -1) > HullDynamics.Stopping(boat, mass, watts, 1));
        Assert.Equal(boat.Braking, HullDynamics.Stopping(boat, mass, 0, 1));
    }

    /// <summary>
    /// The figure and the pilot's check are one rule: a helicopter makes way exactly when it takes off with what it is fitted for.
    /// </summary>
    [Theory]
    [InlineData(0.2f)]
    [InlineData(0f)]
    public void AHelicopterMakesWayExactlyWhenItTakesOffAsFitted(float resistance)
    {
        // A figure given with no resistance stands for one only where it takes off (TopSpeeds.Resolved): else it is none too.
        var d = Helicopter() with { Resistance = resistance };
        float laden = d.Mass + d.DesignLoad, hover = d.Flight!.HoverPower(laden);

        Assert.Equal(0, Top(d, hover * 0.95f));
        foreach (float share in (float[])[0.5f, 1, 1.02f, 1.05f, 1.08f, 1.1f, 3])
            Assert.Equal(d.Flight.TakesOff(hover * share, laden), Top(d, hover * share) > 0);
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

    /// <summary>
    /// A figure given without a resistance (an engine on wheels, a rotor craft) stands for the resistance that makes it the outcome with
    /// the design mass and the power fitted, so it is a figure of ideal conditions and no limit; muscle keeps its figure as its pace.
    /// </summary>
    [Fact]
    public void AFigureGivenWithoutAResistanceIsWhatTheResistanceItStandsForMakes()
    {
        var car = (TestVehicles.Car() with { TopSpeed = 150, DesignLoad = 100 }).Stocked;
        var heli = (TestVehicles.Helicopter() with { TopSpeed = 150, DesignLoad = 200 }).Stocked;
        var cart = (TestVehicles.Car() with { Power = VehiclePower.Manual(), TopSpeed = 40 }).Stocked;

        foreach (var d in (VehicleDefinition[])[car, heli])
        {
            Assert.True(d.Resistance > 0, d.Id);
            Assert.Equal(150, d.TopSpeed, 0.01f);
            Assert.Equal(150, TopSpeeds.Attainable(d, d.DesignMass, d.Power.Watts), 0.01f);
        }

        Assert.Equal(0, cart.Resistance);
        Assert.Equal(40, cart.TopSpeed);
        Assert.Equal(40, TopSpeeds.Attainable(cart, cart.Mass * 3, 1));
        Assert.Equal(40, TopSpeeds.DriveLimit(cart));
        Assert.True(float.IsPositiveInfinity(TopSpeeds.DriveLimit(car)));
        Assert.Equal(90, TopSpeeds.DriveLimit(car with { Gearing = new Gearing { TopSpeed = 90 } }));
    }

    /// <summary>
    /// What a vehicle makes now is its figure with its design mass and rated power, more lighter or with power to spare, less laden.
    /// </summary>
    [Fact]
    public void ALighterVehicleMakesMoreThanItsFigureAndALadenOneLess()
    {
        foreach (var d in (VehicleDefinition[])[Car().Stocked, Helicopter().Stocked, (TestVehicles.Car() with { DesignLoad = 100 }).Stocked])
        {
            float figure = d.TopSpeed, watts = d.Power.Watts;
            Assert.Equal(figure, TopSpeeds.Attainable(d, d.DesignMass, watts), 0.01f);
            Assert.True(TopSpeeds.Attainable(d, d.DesignMass - 100, watts) > figure, d.Id);
            Assert.True(TopSpeeds.Attainable(d, d.DesignMass + 100, watts) < figure, d.Id);
            Assert.True(TopSpeeds.Attainable(d, d.DesignMass, watts * 0.8f) < figure, d.Id);
        }
    }

    /// <summary>
    /// What resists the way is the larger of the resistance and the body's air drag, in the figure as in the physics: a drag over the
    /// fitted resistance lowers the figure to what it gives, so the window never shows more than the vehicle makes.
    /// </summary>
    [Fact]
    public void ADragOverTheResistanceLowersTheFigureToWhatTheDragGives()
    {
        var car = Car();
        Assert.Equal(TopSpeeds.Of(car), TopSpeeds.Of(car with { Drag = car.Resistance / 2 }));
        Assert.Equal(TopSpeeds.Of(car with { Resistance = 0.6f }), TopSpeeds.Of(car with { Drag = 0.6f }), 0.001f);

        var heli = Helicopter();
        Assert.Equal(TopSpeeds.Of(heli with { Resistance = 0.5f }), TopSpeeds.Of(heli with { Drag = 0.5f }), 0.001f);
    }
}
