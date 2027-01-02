using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Ground vehicles keep clear of each other (<see cref="GroundAvoidance"/>): driven on flat ground toward each other, across each other's
/// way or at one parked on their way after they set off, their bodies never meet and they get where they were sent. And several sent to one
/// point each get a spot of their own, given so their ways in don't cross (<see cref="VehicleConvoys"/>).
/// </summary>
public class AvoidanceTests
{
    /// <summary>
    /// A car with its driver at (<paramref name="x"/>, <paramref name="z"/>) facing <paramref name="yaw"/>.
    /// </summary>
    static Vehicle Driven(SimWorld sim, float x, float z, float yaw)
    {
        var v = sim.Get(sim.Spawn(TestVehicles.Car, x, z, yaw));
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(x - 20, z)));
        return v;
    }

    /// <summary>
    /// Runs <paramref name="seconds"/>; the least gap between the cars' footprints meanwhile (units; negative: they overlapped).
    /// </summary>
    static float Closest(SimWorld sim, IReadOnlyList<Vehicle> cars, float seconds)
    {
        float least = float.MaxValue;
        for (int tick = 0; tick < seconds / sim.World.TickSeconds; tick++)
        {
            sim.Run(1);
            for (int i = 0; i < cars.Count; i++)
                for (int j = i + 1; j < cars.Count; j++) least = MathF.Min(least, Gap(cars[i], cars[j]));
        }

        return least;
    }

    static float Gap(Vehicle a, Vehicle b)
    {
        Span<Vector2> pa = stackalloc Vector2[4], pb = stackalloc Vector2[4];
        Corners(a, pa);
        Corners(b, pb);
        float best = float.MinValue;
        foreach (var poly in new[] { pa.ToArray(), pb.ToArray() })
            for (int e = 0; e < 2; e++)
            {
                var n = Vector2.Normalize(poly[e + 1] - poly[e]);
                float aMin = float.MaxValue, aMax = float.MinValue, bMin = float.MaxValue, bMax = float.MinValue;
                foreach (var p in pa) (aMin, aMax) = (MathF.Min(aMin, Vector2.Dot(p, n)), MathF.Max(aMax, Vector2.Dot(p, n)));
                foreach (var p in pb) (bMin, bMax) = (MathF.Min(bMin, Vector2.Dot(p, n)), MathF.Max(bMax, Vector2.Dot(p, n)));
                best = MathF.Max(best, MathF.Max(bMin - aMax, aMin - bMax));
            }

        return best;
    }

    static void Corners(Vehicle v, Span<Vector2> out4)
    {
        var f = Vector2.Normalize(new Vector2(v.Forward.X, v.Forward.Z)) * (v.Definition.Size.Z / 2);
        var r = new Vector2(f.Y, -f.X) / (v.Definition.Size.Z / 2) * (v.Definition.Size.X / 2);
        var c = new Vector2(v.Position.X, v.Position.Z);
        (out4[0], out4[1], out4[2], out4[3]) = (c + f + r, c + f - r, c - f - r, c - f + r);
    }

    static bool There(Vehicle v, Vector3 goal, float within) =>
        v.Route.Goal is null && Vector2.Distance(new Vector2(v.Position.X, v.Position.Z), new Vector2(goal.X, goal.Z)) < within;

    /// <summary>
    /// The combat AI's steer (straight at its point, at the speed it asks) brakes for a vehicle standing in its way: running down a mate is
    /// never what it means.
    /// </summary>
    [Fact]
    public void TheCombatSteerNeverDrivesIntoOneStandingInItsWay()
    {
        using var sim = new SimWorld();
        var a = Driven(sim, 0, 0, 0);
        var parked = sim.Get(sim.Spawn(TestVehicles.Car, 0, 500, MathF.PI / 2));
        sim.RunSeconds(1);
        var point = new Vector3(0, SimWorld.Ground, 1500);
        float least = float.MaxValue;
        for (int tick = 0; tick < 15 / sim.World.TickSeconds; tick++)
        {
            // As the AI does every look: its point and speed asked again.
            (a.Route.Goal, a.Route.Tactic) = (point, new TacticalSteer(a.Definition.TopSpeed, false));
            sim.Run(1);
            least = MathF.Min(least, Gap(a, parked));
        }

        Assert.True(least > 0, $"it drove into it: {least}");
    }

    [Fact]
    public void TwoMeetingHeadOnPassEachOther()
    {
        using var sim = new SimWorld();
        var a = Driven(sim, 0, 0, 0);
        var b = Driven(sim, 0, 1200, MathF.PI);
        var toA = new Vector3(0, SimWorld.Ground, 1500);
        var toB = new Vector3(0, SimWorld.Ground, -300);
        sim.RunSeconds(1);
        sim.Vehicles.DriveTo(a.Id, toA);
        sim.Vehicles.DriveTo(b.Id, toB);

        Assert.True(Closest(sim, [a, b], 40) > 0, "they met");
        Assert.True(There(a, toA, 100) && There(b, toB, 100), $"not there: {a.Position} {b.Position}");
    }

    [Fact]
    public void OfTwoCrossingOneGivesWayAndBothGetThere()
    {
        using var sim = new SimWorld();
        var a = Driven(sim, 0, 0, 0);
        var b = Driven(sim, -700, 700, MathF.PI / 2);
        var toA = new Vector3(0, SimWorld.Ground, 1500);
        var toB = new Vector3(800, SimWorld.Ground, 700);
        sim.RunSeconds(1);
        sim.Vehicles.DriveTo(a.Id, toA);
        sim.Vehicles.DriveTo(b.Id, toB);

        Assert.True(Closest(sim, [a, b], 40) > 0, "they met");
        Assert.True(There(a, toA, 100) && There(b, toB, 100), $"not there: {a.Position} {b.Position}");
    }

    /// <summary>
    /// A vehicle three times a car's length.
    /// </summary>
    static readonly VehicleDefinition s_truck = TestVehicles.CarDefinition with
    {
        Id = "test-truck", Name = "Truck", Size = new Vector3(24, 8, 78), Mass = 1500, Power = VehiclePower.Engine(60000),
        Wheels = [.. TestVehicles.Wheels().Select(w => w with { Mount = w.Mount with { X = w.Mount.X * 1.6f, Z = w.Mount.Z * 3.5f } })],
    };

    /// <summary>
    /// A car whose way meets a long one's slantwise, near where both set off, stops for it or goes first, wherever along its side they would
    /// meet: coming partly toward it (never all ahead of its nose, so it drove on into its side) or partly the same way (kept behind by the
    /// gap alone, one was run into as it came in from the side).
    /// </summary>
    [Theory]
    [InlineData(125, 80, 120)]
    [InlineData(125, 240, 250)]
    [InlineData(30, 160, 150)]
    public void ALongOneComingSlantwiseIsNotDrivenInto(float degrees, float on, float from)
    {
        var definitions = new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [s_truck.Id] = s_truck };
        using var sim = new SimWorld(definitions: definitions);
        var truck = sim.Get(sim.Spawn(s_truck.Id, 0, 0, 0));
        Assert.True(sim.Seat(truck.Id, sim.AddCharacter(-30, 0)));
        float slant = -degrees * MathF.PI / 180;
        var way = new Vector2(MathF.Sin(slant), MathF.Cos(slant));
        var meet = new Vector2(0, on);
        var start = meet - way * from;
        var end = meet + way * 700;
        var car = Driven(sim, start.X, start.Y, slant);
        var (toTruck, toCar) = (new Vector3(0, SimWorld.Ground, 1500), new Vector3(end.X, SimWorld.Ground, end.Y));
        sim.RunSeconds(1);
        sim.Vehicles.DriveTo(truck.Id, toTruck);
        sim.Vehicles.DriveTo(car.Id, toCar);

        float least = Closest(sim, [truck, car], 40);
        Assert.True(least > 5, $"they met: {least}");
        Assert.True(There(truck, toTruck, 100) && There(car, toCar, 100), $"not there: {truck.Position} {car.Position}");
    }

    [Fact]
    public void OneParkedOnItsWayAfterItSetOffIsGoneRound()
    {
        using var sim = new SimWorld();
        var a = Driven(sim, 0, 0, 0);
        var goal = new Vector3(0, SimWorld.Ground, 1500);
        sim.RunSeconds(1);
        sim.Vehicles.DriveTo(a.Id, goal);
        sim.RunSeconds(2);
        // Put on its path once its plan is made: only the driver can keep clear of it.
        var parked = sim.Get(sim.Spawn(TestVehicles.Car, 0, a.Position.Z + 500, MathF.PI / 2));

        Assert.True(Closest(sim, [a, parked], 40) > 0, "it ran into the parked car");
        Assert.True(There(a, goal, 100), $"not there: {a.Position}");
        Assert.Equal(0, a.Route.Retries);
    }

    /// <summary>
    /// Backing to a point close behind it, one is put between: it stops short of that one and comes round to the point ahead.
    /// </summary>
    [Fact]
    public void BackingWithOneParkedBehindItItComesRoundAhead()
    {
        using var sim = new SimWorld();
        var car = Driven(sim, 0, 0, 0);
        sim.RunSeconds(1);
        var goal = new Vector3(0, SimWorld.Ground, -VehicleDriver.BackLengths * car.Definition.Size.Z + 5);
        sim.Vehicles.DriveTo(car.Id, goal);
        for (int t = 0; t < 90 && car.Speed > -5; t++) sim.Run(1);
        Assert.True(car.Route.Backing);
        var parked = sim.Get(sim.Spawn(TestVehicles.Car, 0, goal.Z / 2, MathF.PI / 2));

        Assert.True(Closest(sim, [car, parked], 30) > 0, "it backed into the parked car");
        Assert.True(There(car, goal, 30), $"not there: {car.Position}");
    }

    [Fact]
    public void TwoWorldsAvoidingAlikeStayInStep()
    {
        static SimWorld Make()
        {
            var sim = new SimWorld();
            var a = Driven(sim, 0, 0, 0);
            var b = Driven(sim, -700, 700, MathF.PI / 2);
            var c = Driven(sim, 30, 1200, MathF.PI);
            sim.Vehicles.DriveTo(a.Id, new Vector3(0, SimWorld.Ground, 1500));
            sim.Vehicles.DriveTo(b.Id, new Vector3(800, SimWorld.Ground, 700));
            sim.Vehicles.DriveTo(c.Id, new Vector3(0, SimWorld.Ground, -300));
            return sim;
        }

        using var one = Make();
        using var two = Make();
        for (int tick = 0; tick < 600; tick++)
        {
            one.Run(1);
            two.Run(1);
            Assert.True(one.Hash() == two.Hash(), $"the worlds parted at tick {one.Tick}");
        }
    }

    [Fact]
    public void SpotsAreEachOnesOwnAndTheWaysInDoNotCross()
    {
        var random = new Random(1);
        for (int round = 0; round < 150; round++)
        {
            int n = random.Next(2, 9);
            var from = Enumerable.Range(0, n).Select(_ => new Vector2(random.Next(-100, 100), random.Next(-100, 100))).ToList();
            var spots = Enumerable.Range(0, n + random.Next(0, 3)).Select(_ => new Vector2(random.Next(400, 600), random.Next(-100, 100))).ToList();
            var given = VehicleConvoys.Assign(from, spots);

            Assert.Equal(n, given.Distinct().Count());
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    Assert.False(Cross(from[i], spots[given[i]], from[j], spots[given[j]]), $"ways {i} and {j} cross");
        }
    }

    static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        static float Side(Vector2 p, Vector2 q, Vector2 r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
    }
}
