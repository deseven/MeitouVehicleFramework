using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// Where walkers are planned: by what their own feet take (<see cref="WalkerFooting"/>), in every search a way goes through and where it is pulled
/// straight.
/// </summary>
public class WalkerPathTests
{
    /// <summary>
    /// The ground's height, far over the water; and how far each side of a point its slope is measured here, about a walker's stance (units).
    /// </summary>
    const float Land = SyntheticWorld.Land + 5000, Stance = 25;
    const float Degree = MathF.PI / 180;

    static readonly VehicleDefinition Two = TestVehicles.WalkerDefinition, Six = WalkerSlopeTests.SixLegged();

    static float Grade(float degrees) => MathF.Tan(degrees * Degree);

    static GroundMap MapFor(VehicleDefinition d, Func<float, float, float> height, IEnumerable<Vector3>? stones = null)
    {
        var environment = new TerrainEnvironment(new FlatGround(0, null, height));
        if (stones is not null) environment.Grow(stones);
        return new GroundMap(SyntheticWorld.Terrain(height), environment, null, GroundMap.Reach.Of(d));
    }

    static RoutePlanner.Ask Ask(VehicleDefinition d, Vector3 from, Vector3 to) =>
        new(from, Vector2.UnitX, to, d.HalfWidth, 0, ClimbLimits.Of(d, d.Mass), null, []) { TopSpeed = d.TopSpeed, Length = d.Size.Z };

    /// <summary>
    /// The whole plan of <paramref name="d"/> from one point to another, as an order makes it.
    /// </summary>
    static RoutePlanner.Plan Plan(VehicleDefinition d, Func<float, float, float> height, Vector2 from, Vector2 to, IEnumerable<Vector3>? stones = null)
    {
        Vector3 At(Vector2 p) => new(p.X, height(p.X, p.Y), p.Y);
        var terrain = SyntheticWorld.Terrain(height);
        var fine = MapFor(d, height, stones);
        return RoutePlanner.Find(new TripPaths.Map(terrain, null, null, fine.Depth), new CoarsePaths.Map(terrain, null, fine.Depth, fine.Feet), fine,
            Ask(d, At(from), At(to)), () => false, wait: false);
    }

    /// <summary>
    /// The slope of the ground a stance spans at a point (rise over run), whichever way it falls.
    /// </summary>
    static float Slope(Func<float, float, float> height, Vector3 p) =>
        new Vector2(height(p.X + Stance, p.Z) - height(p.X - Stance, p.Z), height(p.X, p.Z + Stance) - height(p.X, p.Z - Stance)).Length() / (2 * Stance);

    static bool EndsAt(RoutePlanner.Plan plan, Vector2 goal) => plan.Reached && Vector2.Distance(new(plan.Points[^1].X, plan.Points[^1].Z), goal) < 2 * GroundMap.Cell;

    /// <summary>
    /// A ridge <paramref name="high"/> across the way at <paramref name="x"/> whose faces are 40 degrees steep, too steep for two legs and not for
    /// six that dig in, with a level pass through it at <paramref name="pass"/>, <paramref name="wide"/> each side: by a near search alone, by
    /// the far ones and across the world.
    /// </summary>
    [Theory]
    [InlineData(350, 100, 450, 60)]
    [InlineData(2000, 300, 1700, 250)]
    [InlineData(12000, 800, 7000, 700)]
    public void TwoLegsArePlannedRoundASlopeSixArePlannedOver(float x, float high, float pass, float wide)
    {
        float Ridge(float px, float pz) => Land + (MathF.Abs(pz - pass) < wide ? 0 : MathF.Max(0, high - Grade(40) * MathF.Abs(px - x)));
        Vector2 from = Vector2.Zero, to = new(2 * x, 0);

        RoutePlanner.Plan two = Plan(Two, Ridge, from, to), six = Plan(Six, Ridge, from, to);

        Assert.True(EndsAt(two, to), $"two legs: {two.Why}");
        Assert.True(EndsAt(six, to), $"six legs: {six.Why}");
        Assert.All(SyntheticWorld.Samples(two.Points, 5), p => Assert.True(Slope(Ridge, p) < Grade(30), $"{p} is on the ridge's face"));
        Assert.Contains(SyntheticWorld.Samples(six.Points, 5), p => Ridge(p.X, p.Z) > Land + 0.8f * high);
        Assert.True(SyntheticWorld.Length(six.Points) < SyntheticWorld.Length(two.Points));
    }

    /// <summary>
    /// Hills up to 50 degrees steep, their tops about 100 m apart.
    /// </summary>
    static float Hills(float x, float z) => Land + 130 * MathF.Sin(x / 210) * MathF.Cos(z / 260) + 50 * MathF.Sin(x / 90 + z / 130);

    /// <summary>
    /// The most level place of the hills round a point.
    /// </summary>
    static Vector2 Level(Vector2 round) =>
        (from i in Enumerable.Range(-20, 41) from k in Enumerable.Range(-20, 41) select round + new Vector2(i, k) * 20).MinBy(p => Slope(Hills, new(p.X, 0, p.Y)));

    [Fact]
    public void NoWayCrossesGroundSteeperThanItsFeetTakeHoweverItIsPulled()
    {
        var from = Level(Vector2.Zero);
        foreach (var d in new[] { Two, WalkerTests.FourLegged(splayed: false), Six })
        {
            float most = WalkerFooting.Of(d)[GroundType.Dirt], steepest = 0;
            for (int k = 0; k < 4; k++)
            {
                var (sin, cos) = MathF.SinCos(k * MathF.PI / 2 + 0.2f);
                var plan = Plan(d, Hills, from, Level(from + new Vector2(sin, cos) * 2500));
                // The steep ground shuts some of these places in for two legs.
                Assert.True(plan.Reached || d == Two, $"{d.Walker!.Legs.Count} legs, way {k}: {plan.Why}");
                if (!plan.Reached) continue;

                steepest = MathF.Max(steepest, SyntheticWorld.Samples(plan.Points, 5).Max(p => Slope(Hills, p)));
            }

            // The map's cells are 10 units: a sample beside a cell's middle measures a little more.
            Assert.InRange(steepest, 0.5f * most, 1.1f * most);
        }
    }

    [Fact]
    public void ABankTooSteepForItsFeetIsNotCutAlongButMayLieBesideTheWay()
    {
        // The points left of a way round (100, 0), over ground flat but for a bank of 45 degrees between two lines along the way.
        int Left(VehicleDefinition d, float from, float to)
        {
            float Bank(float x, float z) => Land + Math.Clamp(z, from, to) - from;
            Vector3 At(float x, float z) => new(x, Bank(x, z), z);
            List<Vector3> points = [At(0, 0), At(100, 150), At(200, 0)];
            RoutePlanner.Pull(MapFor(d, Bank), Ask(d, points[0], points[2]), points, [1, 10, 10]);
            return points.Count;
        }

        Assert.Equal(3, Left(Two, -60, 60));
        Assert.Equal(2, Left(Six, -60, 60));
        // Its body needs no room beside ground only too steep for its feet, as it does beside a wall.
        Assert.Equal(2, Left(Two, 25, 145));
    }

    [Fact]
    public void AGoalOnASlopeItStandsOnIsKeptAndALedgeNoWayLeadsToIsNot()
    {
        float Slant(float x, float z) => Land + Grade(24) * x;
        var goal = new Vector3(300, Slant(300, 0), 0);
        Assert.Equal(goal, GoalFit.Find(MapFor(Two, Slant), goal, 30, ClimbLimits.Of(Two, Two.Mass)));

        // A wall of 70 degrees with a shelf 80 wide halfway up it.
        float Shelf(float x, float z) => Land + Grade(70) * (Math.Clamp(x, 0, 100) + Math.Clamp(x, 180, 280) - 180);
        var plan = Plan(Two, Shelf, new Vector2(-900, 0), new Vector2(140, 0));
        Assert.True(plan.Reached, plan.Why);
        Assert.True(plan.Points[^1].X < 0, $"it is to end at {plan.Points[^1]}");
    }

    /// <summary>
    /// The face of a terrace, steeper than two legs are planned over and less than they hold: from the middle of it the way goes off it first and
    /// then to the goal, below it or above it by a ramp.
    /// </summary>
    [Theory]
    [InlineData(-1500)]
    [InlineData(1500)]
    public void AWalkerThatStandsOnTooSteepGroundGetsOffItAndGoesOn(float goal)
    {
        const float high = 200;
        float Terrace(float x, float z) => Land + Math.Clamp((z is > 900 and < 1700 ? Grade(12) : Grade(33)) * x, 0, high);
        Vector2 from = new(high / Grade(33) / 2, 0), to = new(goal, 0);
        Assert.True(Slope(Terrace, new Vector3(from.X, 0, from.Y)) > WalkerFooting.Of(Two)[GroundType.Dirt]);

        var plan = Plan(Two, Terrace, from, to);

        Assert.True(EndsAt(plan, to), plan.Why);
        Assert.All(SyntheticWorld.Samples(plan.Points, 5).Where(p => SyntheticWorld.Flat(p, plan.Points[0]) > high / Grade(33)),
            p => Assert.True(Slope(Terrace, p) < Grade(30), $"{p} is on the face again"));
    }

    /// <summary>
    /// A ridge from far south to where it ends 1.2 km north, the goal right behind it: a far search sees half as far to its side.
    /// </summary>
    [Fact]
    public void TheWayRoundALongRidgeIsFound()
    {
        const float end = 12000;
        float Ridge(float x, float z) => Land + (z > end ? 0 : MathF.Max(0, 250 - Grade(50) * MathF.Abs(x - 500)));
        var to = new Vector2(1000, 0);

        var plan = Plan(Two, Ridge, Vector2.Zero, to);

        Assert.True(EndsAt(plan, to), plan.Why);
        Assert.InRange(SyntheticWorld.Length(plan.Points), 2 * end, 2.4f * end);
    }

    [Fact]
    public void OnlyAGoalNoWayLeadsUpToIsShutIn()
    {
        float Mesa(float x, float z, bool ramp) =>
            Land + Math.Clamp((ramp && z is > -300 and < 300 && x < 0 ? Grade(15) : Grade(70)) * (2500 - MathF.Max(MathF.Abs(x), MathF.Abs(z))), 0, 400);

        bool Shut(VehicleDefinition d, bool ramp, Vector2 to)
        {
            var map = new TripPaths.Map(SyntheticWorld.Terrain((x, z) => Mesa(x, z, ramp)), null, null);
            return TripPaths.Shut(map, new Vector3(-9000, Land, 0), new Vector3(to.X, Mesa(to.X, to.Y, ramp), to.Y), ClimbLimits.Of(d, d.Mass), WalkerFooting.Of(d));
        }

        Assert.True(Shut(Two, false, Vector2.Zero));
        Assert.True(Shut(Six, false, Vector2.Zero));
        Assert.False(Shut(Two, true, Vector2.Zero));
        Assert.False(Shut(Two, false, new Vector2(9000, 0)));
    }

    /// <summary>
    /// The faces of a box, both ways round.
    /// </summary>
    static IEnumerable<Vector3> Stone(Vector3 lo, Vector3 hi)
    {
        Vector3[] ring = [new(lo.X, 0, lo.Z), new(hi.X, 0, lo.Z), new(hi.X, 0, hi.Z), new(lo.X, 0, hi.Z)];
        for (int k = 0; k < 4; k++)
        {
            Vector3 a = ring[k] with { Y = lo.Y }, b = ring[(k + 1) % 4] with { Y = lo.Y }, c = b with { Y = hi.Y }, d = a with { Y = hi.Y };
            foreach (var p in (Vector3[])[a, b, c, a, c, d, a, c, b, a, d, c, a with { Y = hi.Y }, c, ring[(k + 2) % 4] with { Y = hi.Y }]) yield return p;
        }
    }

    [Fact]
    public void LowStonesAreGoneRoundOnTwoLegsWhereThereIsRoomAndOverOnSix()
    {
        // A row of stones across the way with a gap in it, as far beside the way as given: whether the way goes through the gap (null: none).
        bool? Round(VehicleDefinition d, float high, float gap)
        {
            var row = Stone(new(290, Land - 5, -2000), new(310, Land + high, gap - 60)).Concat(Stone(new(290, Land - 5, gap + 60), new(310, Land + high, 2000)));
            var plan = Plan(d, (_, _) => Land, Vector2.Zero, new Vector2(600, 0), row);
            return !EndsAt(plan, new Vector2(600, 0)) ? null : SyntheticWorld.Samples(plan.Points, 5).Any(p => MathF.Abs(p.X - 300) < 5 && MathF.Abs(p.Z - gap) < 60);
        }

        float two = WalkerFooting.Of(Two).Step, six = WalkerFooting.Of(Six).Step;
        Assert.True(Round(Two, two - 1, 180));
        Assert.False(Round(Two, two - 1, 500));
        Assert.False(Round(Six, two - 1, 180));
        // What its legs don't step over stops it as a wall does.
        Assert.True(Round(Two, two + 8, 500));
        Assert.True(Round(Six, six + 8, 500));
    }

    [Fact]
    public void WhatItsFeetTakeOfTheGroundIsLessThanTheyHoldAndMoreTheDeeperTheyDig()
    {
        foreach (var d in new[] { Two, WalkerTests.FourLegged(splayed: true), Six })
        {
            var feet = WalkerFooting.Of(d);
            foreach (var type in Enum.GetValues<GroundType>().Where(t => (int)t >= 0 && (int)t < GroundResponse.Count))
                Assert.True(feet[type] < WalkerDynamics.Hold(d, type) && feet[type] <= feet[GroundType.Dirt], $"{d.Id} on {type}: {feet[type]}");
        }

        Assert.True(WalkerFooting.Of(Six)[GroundType.Dirt] > WalkerFooting.Of(WalkerSlopeTests.SixLegged(dig: 0.3f))[GroundType.Dirt]);
    }

    [Fact]
    public void SteeperGroundCostsAWalkerMoreAndIsTakenSlower()
    {
        const float top = 300;
        var feet = WalkerFooting.Of(Two);
        float cost = 0, pace = float.MaxValue;
        for (float share = 0; share <= 1; share += 0.05f)
        {
            Assert.True(feet.Cost(share) >= cost && feet.Pace(top, share) <= pace, $"at {share}");
            (cost, pace) = (feet.Cost(share), feet.Pace(top, share));
        }

        Assert.Equal(1, feet.Cost(0));
        Assert.Equal(top, feet.Pace(top, 0));
        Assert.InRange(pace, 1, feet.Walk);
        Assert.InRange(feet.Pace(top, float.PositiveInfinity), 1, pace);
        Assert.Equal(0.7f, feet.Share(feet.Cost(0.7f)), 0.01f);
    }

    [Fact]
    public void AConvoyWithWheelsInItKeepsTheirRules()
    {
        GroundMap.Reach car = GroundMap.Reach.Of(TestVehicles.CarDefinition), two = GroundMap.Reach.Of(Two), six = GroundMap.Reach.Of(Six);

        Assert.Null(car.With(six).Feet);
        Assert.Null(six.With(car).Feet);
        Assert.Equal(two.Feet![GroundType.Dirt], six.With(two).Feet![GroundType.Dirt]);
        // On a slope closed to it a car has no cell closed for feet alone, beside which it would go without room.
        var map = new GroundMap(SyntheticWorld.Terrain((x, _) => Land + Grade(35) * x), null, null, car.With(six));
        Assert.Equal((GroundMap.Closed, false), (map.CellAt(3, 3).Cost, map.CellAt(3, 3).Sheer));
    }

    [Fact]
    public void ShallowWaterDoesNotSlowAWalkersFeet()
    {
        float Bed(float x, float z) => WorldWater.Height - 3;
        float Rough(VehicleDefinition d)
        {
            var map = MapFor(d, Bed);
            return map.Roughness(35, 35, map.CellAt(3, 3).Cost / GroundMap.Unit);
        }

        Assert.Equal(1, Rough(Two), 0.01f);
        Assert.True(Rough(TestVehicles.CarDefinition) > 1);
    }
}
