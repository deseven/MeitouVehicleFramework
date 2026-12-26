using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The course the display is told of a vehicle under direct control (<see cref="VehicleSnapshot.Course"/>): the way it then goes.
/// </summary>
public class SteeredCourseTests
{
    /// <summary>
    /// A 40 m ship with side thrusters.
    /// </summary>
    static readonly VehicleDefinition Ship = TestVehicles.BoatDefinition with
    {
        Size = new Vector3(80, 50, 400), Mass = 400_000, Health = 5000, Power = VehiclePower.Engine(1_500_000), Braking = 1,
        Hull = new WaterHull
        {
            Draft = 15, TurnRate = 0.3f, Form = new HullForm { Deadrise = 0.2f, Entrance = 0.45f, BowRise = 0.15f, Transom = 0.6f },
            Thrusters = new HullThrusters(40_000),
        },
    };

    static (SimWorld Sim, Vehicle V, CharacterId Driver) Manned(string kind)
    {
        var definitions = TestVehicles.All.ToDictionary();
        definitions[TestVehicles.Boat] = Ship;
        var sim = new SimWorld(definitions: definitions, shape: kind == TestVehicles.Boat ? HullRide.Deep : null);
        var v = sim.Get(sim.Spawn(kind));
        var driver = sim.AddCharacter(-30, 0, player: true);
        Assert.True(sim.Seat(v.Id, driver));
        sim.RunSeconds(3);
        return (sim, v, driver);
    }

    /// <summary>
    /// The button held on the point <paramref name="local"/> of the vehicle (x to its left, z ahead) for <paramref name="seconds"/>.
    /// </summary>
    static void Hold(SimWorld sim, Vehicle v, CharacterId driver, Vector3 local, float seconds)
    {
        var goal = v.Position + Vector3.Transform(local, v.Rotation);
        for (float time = 0; time < seconds; time += sim.World.TickSeconds)
        {
            sim.Send(tick => new MoveOrder([driver], goal) { Tick = tick });
            sim.Run(1);
        }
    }

    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);

    [Theory]
    [InlineData(TestVehicles.Car, 0, 1000, 1)]
    [InlineData(TestVehicles.Car, 700, 700, 1)]
    [InlineData(TestVehicles.Car, 100, -1000, 1)]   // far behind: it comes round
    [InlineData(TestVehicles.Car, 20, -100, -1)]    // close behind: it backs
    [InlineData(TestVehicles.Walker, 20, -100, -1)]
    [InlineData(TestVehicles.Boat, 700, 1500, 1)]
    [InlineData(TestVehicles.Boat, 0, -400, -1)]
    public void ItSetsOffByItsNoseOrItsSternAndEndsUpTowardThePoint(string kind, float left, float ahead, int nose)
    {
        var (sim, v, driver) = Manned(kind);
        using var _ = sim;
        Hold(sim, v, driver, new Vector3(left, 0, ahead), PlayerMoves.HoldSeconds + 0.1f);
        var course = Assert.NotNull(VehicleDriver.Course(v));
        Assert.True(Vector2.Dot(course.SetsOff, Flat(v.Forward)) * nose > 0.99f, $"sets off {course.SetsOff}, its nose {v.Forward}");
        Assert.True(Vector2.Dot(course.EndsUp, Vector2.Normalize(Flat(v.Route.Goal!.Value - v.Position))) > 0.999f, $"ends up {course.EndsUp}");

        // A ship gathers way slowly.
        Hold(sim, v, driver, new Vector3(left, 0, ahead), kind == TestVehicles.Boat ? 10 : 2);
        Assert.True(v.Speed * nose > 1, $"goes at {v.Speed}");
    }

    [Theory]
    [InlineData(100)]
    [InlineData(-100)]
    public void AShipBesideItsPointSlidesThereWithoutATurn(float left)
    {
        var (sim, v, driver) = Manned(TestVehicles.Boat);
        using var _ = sim;
        Hold(sim, v, driver, new Vector3(left, 0, 0), PlayerMoves.HoldSeconds + 0.1f);
        var course = Assert.NotNull(VehicleDriver.Course(v));
        Assert.Equal(course.SetsOff, course.EndsUp);
        var side = Vector3.Transform(new Vector3(MathF.Sign(left), 0, 0), v.Rotation);
        Assert.True(Vector2.Dot(course.SetsOff, Flat(side)) > 0.99f, $"sets off {course.SetsOff}, its side {side}");

        // Always with all its thrusters give.
        Assert.Equal(1, course.Power);

        Hold(sim, v, driver, new Vector3(left, 0, 0), 4);
        Assert.True(Vector3.Dot(v.Velocity, side) > MathF.Abs(v.Speed), $"goes at {v.Velocity}");
    }

    /// <summary>
    /// Its power grows evenly from a metre off its body to its width of it, no less than 10 m and no more than 20.
    /// </summary>
    [Theory]
    [InlineData(80, 9, 0)]
    [InlineData(80, 55, 0.5f)]
    [InlineData(80, 100, 1)]
    [InlineData(150, 80, 0.5f)]
    [InlineData(150, 150, 1)]
    [InlineData(280, 105, 0.5f)]
    [InlineData(280, 200, 1)]
    [InlineData(280, 5000, 1)]
    public void ItsPowerIsHowFarThePointIsFromItsBody(float width, float far, float power)
    {
        var definitions = TestVehicles.All.ToDictionary();
        definitions[TestVehicles.Boat] = Ship with { Size = Ship.Size with { X = width } };
        using var sim = new SimWorld(definitions: definitions, shape: HullRide.Deep);
        var v = sim.Get(sim.Spawn(TestVehicles.Boat));
        var driver = sim.AddCharacter(-30, 0, player: true);
        Assert.True(sim.Seat(v.Id, driver));
        sim.RunSeconds(3);
        foreach (int way in (int[])[1, -1])
        {
            if (way < 0 && far > HelmZones.Depth(v.Definition.Size)) continue;

            Hold(sim, v, driver, new Vector3(0, 0, way * (v.Definition.Size.Z / 2 + far)), PlayerMoves.HoldSeconds + 0.1f);
            float shown = VehicleDriver.Course(v)?.Power ?? 0;
            Assert.Equal(power, shown, 0.02f);
        }
    }

    [Fact]
    public void AHelicopterTurnsItsNoseToAFarPointAndDriftsToANearOne()
    {
        var (sim, v, driver) = Manned(TestVehicles.Heli);
        using var _ = sim;
        Hold(sim, v, driver, new Vector3(1000, 0, 0), PlayerMoves.HoldSeconds + 0.1f);
        var far = Assert.NotNull(VehicleDriver.Course(v));
        Assert.True(Vector2.Dot(far.SetsOff, Flat(v.Forward)) > 0.99f && Vector2.Dot(far.EndsUp, far.SetsOff) < 0.5f, $"{far}");

        Hold(sim, v, driver, new Vector3(40, 0, 0), 0.1f);
        var near = Assert.NotNull(VehicleDriver.Course(v));
        Assert.Equal(near.SetsOff, near.EndsUp);
        Assert.True(far.Power == 1 && near.Power < 0.2f, $"{far}, {near}");
    }

    [Fact]
    public void ThereIsNoneAtItsBodyNorUnderAPlannedMove()
    {
        var (sim, v, driver) = Manned(TestVehicles.Car);
        using var _ = sim;
        Hold(sim, v, driver, Vector3.Zero, PlayerMoves.HoldSeconds + 0.1f);
        Assert.True(v.Route.Steering);
        Assert.Null(VehicleDriver.Course(v));

        sim.RunSeconds(1);
        Hold(sim, v, driver, new Vector3(0, 0, 3000), 0.1f);
        sim.RunSeconds(1);
        Assert.True(v.Route is { Steering: false, Goal: not null });
        Assert.Null(VehicleDriver.Course(v));
    }

    /// <summary>
    /// Backing, it backs on to a point a little less than a right angle off its nose; setting off for the same point it goes ahead.
    /// </summary>
    [Fact]
    public void ItKeepsBackingALittlePastARightAngle()
    {
        var (sim, v, driver) = Manned(TestVehicles.Car);
        using var _ = sim;
        var abeam = new Vector3(MathF.Sin(1.48f), 0, MathF.Cos(1.48f)) * 80;
        Hold(sim, v, driver, abeam, PlayerMoves.HoldSeconds + 0.1f);
        Assert.False(v.Route.Backing);
        Hold(sim, v, driver, new Vector3(0, 0, -80), 0.1f);
        Assert.True(v.Route.Backing);
        Hold(sim, v, driver, abeam, 0.1f);
        Assert.True(v.Route.Backing);
        Hold(sim, v, driver, new Vector3(0, 0, 80), 0.1f);
        Assert.False(v.Route.Backing);
    }
}
