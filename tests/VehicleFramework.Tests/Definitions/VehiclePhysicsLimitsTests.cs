using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// What the vehicles' balance rests on, as properties of the maths rather than their values.
/// </summary>
public class VehiclePhysicsLimitsTests
{
    static readonly float[] Powers = [1000, 5000, 20000, 80000, 200000, 1000000];

    [Fact]
    public void MoreEnginePowerNeverLowersAHullsAttainableSpeedAndNeverPassesItsTopSpeed()
    {
        var boat = TestVehicles.Boat();

        var speeds = Powers.Select(watts => HullDynamics.Attainable(boat, watts)).ToList();

        Assert.Equal(speeds.OrderBy(s => s), speeds);
        Assert.All(speeds, s => Assert.InRange(s, 0, boat.TopSpeed));
        Assert.True(speeds[^1] > speeds[0]);
    }

    [Fact]
    public void ADraggierHullMakesNoMoreSpeedOnTheSamePower()
    {
        var slick = TestVehicles.Boat() with { TopSpeed = 10000, Hull = new WaterHull { Drag = 1 } };
        var blunt = slick with { Hull = new WaterHull { Drag = 4 } };

        Assert.True(HullDynamics.Attainable(blunt, 80000) < HullDynamics.Attainable(slick, 80000));
    }

    [Fact]
    public void AHelicoptersThrustGrowsWithPowerAndRotorRadius()
    {
        var small = new FlightDefinition { RotorRadius = 30 };
        var large = new FlightDefinition { RotorRadius = 60 };

        Assert.True(small.Thrust(200000) > small.Thrust(100000));
        Assert.True(large.Thrust(100000) > small.Thrust(100000));
    }

    [Fact]
    public void AHelicopterHasAMassAboveWhichItCannotClimb()
    {
        var flight = new FlightDefinition();
        const float watts = 400000;
        var masses = new[] { 500f, 1000, 2000, 4000, 8000, 16000, 64000 };

        var climbs = masses.Select(m => flight.Climb(watts, m)).ToList();

        Assert.True(climbs[0] > 0);
        Assert.True(climbs[^1] <= 0);
        Assert.Equal(climbs.OrderByDescending(c => c), climbs);
        Assert.All(climbs, c => Assert.True(c <= flight.MaxClimb));
    }

    [Fact]
    public void AnAirshipClimbsByItsSpareLiftWhateverItsPower()
    {
        var flight = new FlightDefinition { Gas = new GasLift(5000) { Spare = 1000 }, MaxClimb = 10 };

        Assert.Equal(flight.MaxClimb, flight.Climb(1000, 3000));
        Assert.Equal(flight.MaxClimb / 2, flight.Climb(1000, 4500), 0.01f);
        Assert.True(flight.Climb(1e9f, 5200) < 0);
        Assert.Equal(flight.Lifts(1000), flight.Lifts(1e6f));
    }

    [Fact]
    public void AnAirshipsPropellerPushesHarderWithPowerAndLessAtSpeed()
    {
        var flight = new FlightDefinition { Gas = new GasLift(5000) };

        Assert.True(flight.Push(120000, 0) > flight.Push(60000, 0));
        Assert.True(flight.Push(60000, 300) < flight.Push(60000, 0));
        Assert.Equal(0, new FlightDefinition().Push(60000, 0));
    }

    [Fact]
    public void ThePowerToHoverIsExactlyWhatLiftsThatWeight()
    {
        var flight = new FlightDefinition();
        const float mass = 3000, gravityUnits = 98.1f;

        float lifted = flight.Thrust(flight.HoverPower(mass));

        Assert.Equal(mass * gravityUnits, lifted, mass * gravityUnits * 0.01);
    }

    [Fact]
    public void ClimbLimitsAreLowerOnPoorerGroundAndWithMoreMass()
    {
        var car = TestVehicles.Car();
        var light = ClimbLimits.Of(car, 1500);
        var heavy = ClimbLimits.Of(car, 30000);

        Assert.True(light[(int)Meitou.Data.World.GroundType.Sand] < light[(int)Meitou.Data.World.GroundType.Concrete]);
        for (int type = 0; type < light.Length; type++) Assert.True(heavy[type] <= light[type]);
        Assert.Contains(Enumerable.Range(0, light.Length), type => heavy[type] < light[type]);
    }

    [Fact]
    public void AClimbCostRisesWithTheGradeAndForbidsWhatIsPastTheLimit()
    {
        const float limit = 0.4f;
        var costs = Enumerable.Range(0, 11).Select(i => ClimbLimits.Cost(limit * i / 10, limit)).ToList();

        Assert.Equal(1, costs[0]);
        Assert.Equal(costs.OrderBy(c => c), costs);
        Assert.True(costs[^1] > costs[0]);
        Assert.True(float.IsPositiveInfinity(ClimbLimits.Cost(limit * 1.01f, limit)));
        Assert.Equal(1, ClimbLimits.Cost(-0.2f, limit));
    }

    [Fact]
    public void ABlastsPushGrowsWithMassAndItsCountWithFootprintWithinItsBounds()
    {
        var blast = new BlastDefinition();

        Assert.True(blast.Push(4000) > blast.Push(1000));

        var counts = new[] { 10f, 50, 100, 200, 400, 2000 }.Select(side => blast.Count(new System.Numerics.Vector3(side, 5, side))).ToList();
        Assert.Equal(counts.OrderBy(c => c), counts);
        Assert.All(counts, c => Assert.InRange(c, 1, blast.Most));
        Assert.Equal(1, counts[0]);
        Assert.Equal(blast.Most, counts[^1]);
    }

    [Fact]
    public void ABlastOfNoMostStillCountsOnce()
    {
        Assert.Equal(1, new BlastDefinition { Most = 0 }.Count(new System.Numerics.Vector3(500, 5, 500)));
    }

    [Fact]
    public void AnAirVehicleBreaksAtHalfItsHealthAndOthersAtThreeTenthsUnlessTheDefinitionSays()
    {
        Assert.True(TestVehicles.Helicopter().BrokenAt < TestVehicles.Car().BrokenAt);
        Assert.Equal(TestVehicles.Car().BrokenAt, TestVehicles.Boat().BrokenAt);
        Assert.Equal(0.8f, (TestVehicles.Car() with { BreaksUnder = 0.2f }).BrokenAt, 5);
        Assert.Equal(0.8f, (TestVehicles.Helicopter() with { BreaksUnder = 0.2f }).BrokenAt, 5);
    }
}
