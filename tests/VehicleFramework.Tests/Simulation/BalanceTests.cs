using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle on wheels in one line: upright while it stands or is ridden, leaning into its turns, down once it is pushed too far, and
/// stood up again by whoever takes its seat.
/// </summary>
public class BalanceTests
{
    const float Degree = MathF.PI / 180;
    static readonly float FallTilt = TestVehicles.BikeDefinition.Balance!.FallTilt / Degree;

    static Quaternion Rolled(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees * Degree);

    static float Lean(Vehicle v) => VehicleBalance.Lean(v.Rotation) / Degree;

    static CharacterCold Cold(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!;
    }

    /// <summary>
    /// Puts <paramref name="v"/> where it is, rolled by <paramref name="degrees"/>.
    /// </summary>
    static void Roll(SimWorld sim, Vehicle v, float degrees)
    {
        sim.Send(tick => new PlaceVehicle(v.Id, v.Position, v.Rotation * Rolled(degrees)) { Tick = tick });
        sim.Run(1);
    }

    [Fact]
    public void ABikeWithNobodyOnItStaysUprightAndParks()
    {
        using var sim = new SimWorld();
        var bike = sim.Get(sim.Spawn(TestVehicles.Bike));

        sim.RunSeconds(10);

        Assert.InRange(Lean(bike), -1, 1);
        Assert.False(bike.Down);
        Assert.True(bike.Held);
    }

    [Fact]
    public void ABikeItsRiderLeftStandsWhereItStopped()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Bike);
        var rider = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, rider));
        sim.RunSeconds(3);

        sim.InTick(world => sim.Vehicles.Unseat(world, rider));
        sim.RunSeconds(10);

        var bike = sim.Get(id);
        Assert.InRange(Lean(bike), -1, 1);
        Assert.False(bike.Down);
    }

    [Fact]
    public void ARiddenBikeLeansIntoItsTurnsAndArrivesUpright()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Bike);
        var rider = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, rider));
        sim.RunSeconds(2);
        var bike = sim.Get(id);
        var goal = new Vector3(400, SimWorld.Ground, 400);
        sim.Vehicles.DriveTo(id, goal);

        float most = 0, into = 0;
        for (int tick = 0; tick < 1200 && bike.Route.Goal is not null; tick++)
        {
            sim.Run(1);
            most = MathF.Max(most, MathF.Abs(Lean(bike)));
            // Turning right (its yaw growing) it leans right.
            if (bike.Speed > 30) into = MathF.Max(into, Lean(bike));
        }

        sim.RunSeconds(3);

        Assert.Null(bike.Route.Goal);
        Assert.True(Vector2.Distance(new(bike.Position.X, bike.Position.Z), new(goal.X, goal.Z)) < 40, $"stopped at {bike.Position}");
        Assert.True(into > 5, $"leaned only {into:0.0} degrees into its turn");
        Assert.True(most < FallTilt, $"leaned {most:0.0} degrees");
        Assert.False(bike.Down);
        Assert.Equal(rider, bike.Driver);
        Assert.InRange(Lean(bike), -2, 2);
    }

    [Fact]
    public void ARiderBringsBackABikePushedALittleOffItsBalance()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Bike);
        var rider = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, rider));
        sim.RunSeconds(2);
        var bike = sim.Get(id);

        Roll(sim, bike, 10);
        sim.RunSeconds(3);

        Assert.InRange(Lean(bike), -2, 2);
        Assert.False(bike.Down);
        Assert.Equal(rider, bike.Driver);
    }

    [Fact]
    public void ARiderAtSpeedSteersUnderABikePushedWellOffItsBalance()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Bike);
        var rider = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, rider));
        sim.RunSeconds(2);
        var bike = sim.Get(id);
        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 3000));
        sim.RunSeconds(6);

        sim.Send(tick => new PlaceVehicle(bike.Id, bike.Position, bike.Rotation * Rolled(35)) { Tick = tick, Velocity = bike.Velocity });
        sim.RunSeconds(4);

        Assert.False(bike.Down);
        Assert.Equal(rider, bike.Driver);
        Assert.InRange(Lean(bike), -3, 3);
    }

    [Theory]
    [InlineData(35)]
    [InlineData(60)]
    public void AStandingRiderHoldsABikePushedOffItsBalance(float degrees)
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Bike);
        var rider = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, rider));
        sim.RunSeconds(2);
        var bike = sim.Get(id);

        Roll(sim, bike, degrees);
        sim.RunSeconds(3);

        Assert.InRange(Lean(bike), -2, 2);
        Assert.False(bike.Down);
        Assert.Equal(rider, bike.Driver);
    }

    [Fact]
    public void ABikeKnockedPastItsFallTiltAtSpeedGoesDownAndThrowsItsRider()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Bike);
        var rider = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, rider));
        sim.RunSeconds(2);
        var bike = sim.Get(id);
        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 3000));
        sim.RunSeconds(6);
        Assert.True(bike.Speed > 100, $"going {bike.Speed:0}");

        sim.Send(tick => new PlaceVehicle(bike.Id, bike.Position, bike.Rotation * Rolled(FallTilt + 10)) { Tick = tick, Velocity = bike.Velocity });
        sim.RunSeconds(4);

        Assert.True(bike.Down);
        Assert.True(bike.Driver.IsNone);
        Assert.Null(Cold(sim, rider).Riding);
        Assert.Null(bike.Route.Goal);
    }

    [Fact]
    public void TheSteeringFollowsTheLeanAheadAndBacking()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Bike);
        Assert.True(sim.Seat(id, sim.AddCharacter(-20, 0)));
        var bike = sim.Get(id);
        float lockAt = bike.Definition.MaxSteer;
        const float fast = 150, leaning = 0.3f;

        var upright = VehicleBalance.Lock(bike, fast, 0);
        var leaned = VehicleBalance.Lock(bike, fast, leaning);

        // Upright at speed it turns only a little either way; leaning, further that way, and no less than the lean needs.
        Assert.True(upright.Most < lockAt && upright.Least > -lockAt, $"upright it turns {upright}");
        Assert.Equal(-upright.Least, upright.Most, 4);
        Assert.True(leaned.Most > upright.Most && leaned.Least > 0, $"leaning it turns {leaned}");
        Assert.Equal(leaned, VehicleBalance.Lock(bike, -fast, leaning));
        // At a crawl the lock is the wheels' own.
        Assert.Equal((-lockAt, lockAt), VehicleBalance.Lock(bike, 5, 0));
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(1)]
    [InlineData(2)]
    public void ABikeSteeredByHandFromSideToSideStaysUp(float seconds)
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Bike);
        var rider = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, rider));
        sim.RunSeconds(2);
        var bike = sim.Get(id);

        // A held button swung hard to one side of its nose, then the other, as a player's does.
        float most = 0;
        for (int swing = 0; swing < 24 / seconds; swing++)
        {
            var right = Vector3.Transform(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, bike.Yaw));
            var goal = bike.Position + bike.Forward * 150 + right * (swing % 2 == 0 ? 400 : -400);
            for (int tick = 0; tick < seconds / sim.World.TickSeconds; tick++)
            {
                sim.InTick(_ =>
                {
                    if (bike.Route.Goal != goal) bike.Route.Set(goal);
                    (bike.Route.Steering, bike.Route.SinceOrder) = (true, 0);
                });
                most = MathF.Max(most, MathF.Abs(Lean(bike)));
            }
        }

        Assert.False(bike.Down, $"fell; leaned {most:0.0} degrees");
        Assert.Equal(rider, bike.Driver);
        Assert.True(most > 10, $"leaned only {most:0.0} degrees");
    }

    /// <summary>
    /// How far <paramref name="v"/> slides off its nose (degrees).
    /// </summary>
    static float Slide(Vehicle v) => MathF.Abs(MathF.IEEERemainder(MathF.Atan2(v.Velocity.X, v.Velocity.Z) - v.Yaw, MathF.Tau)) / Degree;

    [Theory]
    [InlineData(10)]
    [InlineData(-20)]
    [InlineData(40)]
    [InlineData(110)]
    public void ARiderSlowingForATurnKeepsTheRearWheelBehind(float degrees)
    {
        using var sim = new SimWorld(definitions: SteeredByHand.Quick);
        var id = sim.Spawn(TestVehicles.Bike);
        var rider = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, rider));
        sim.RunSeconds(2);
        var bike = sim.Get(id);
        SteeredByHand.UpTo(sim, bike, 230);

        // Too fast for the turn asked: it brakes and leans at once.
        float slid = 0;
        for (int tick = 0; tick < 120 && !bike.Down; tick++)
        {
            SteeredByHand.Hold(sim, bike, tick < 60 ? degrees : 0);
            slid = MathF.Max(slid, Slide(bike));
        }

        Assert.False(bike.Down, $"fell; slid {slid:0} degrees off its nose");
        Assert.Equal(rider, bike.Driver);
        Assert.True(slid < 15, $"slid {slid:0} degrees off its nose");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void ItsForkTurnsIntoASlideAndCatchesIt(int side)
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Bike);
        var rider = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, rider));
        sim.RunSeconds(2);
        var bike = sim.Get(id);
        SteeredByHand.UpTo(sim, bike, 150);

        var aside = Vector3.Transform(bike.Velocity, Quaternion.CreateFromAxisAngle(Vector3.UnitY, side * 20 * Degree));
        sim.Send(tick => new PlaceVehicle(bike.Id, bike.Position, bike.Rotation) { Tick = tick, Velocity = aside });
        float into = 0;
        for (int tick = 0; tick < 90 && !bike.Down; tick++)
        {
            SteeredByHand.Hold(sim, bike, 0);
            if (tick < 10) into = MathF.Max(into, side * bike.Wheels[0].Steer / Degree);
        }

        Assert.True(into > 5, $"its fork turned only {into:0.0} degrees into the slide");
        Assert.False(bike.Down);
        Assert.Equal(rider, bike.Driver);
        Assert.True(Slide(bike) < 5, $"still slides {Slide(bike):0} degrees off its nose");
    }

    [Fact]
    public void ABikeTurnedInTheAirComesDownUpright()
    {
        // Off an edge 1 m high, the turn asked once it has left the ground: from a higher one it comes down on its nose, and falls or not by chance.
        const float edge = 1500;
        using var sim = new SimWorld(shape: (_, z) => z < edge ? 0 : -10);
        var id = sim.Spawn(TestVehicles.Bike);
        var rider = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, rider));
        sim.RunSeconds(2);
        var bike = sim.Get(id);

        float leaned = 0;
        int flown = 0;
        for (int tick = 0; tick < 900 && !bike.Down && bike.Position.Z < edge + 1000; tick++)
        {
            bool flies = bike.Position.Z > edge && bike.Wheels.All(w => !w.Grounded);
            SteeredByHand.Hold(sim, bike, flies ? 60 : 0);
            if (!flies) continue;

            flown++;
            leaned = MathF.Max(leaned, MathF.Abs(Lean(bike)));
        }

        Assert.True(flown > 5, $"flew only {flown} ticks");
        Assert.True(leaned < 10, $"leaned {leaned:0} degrees in the air");
        Assert.False(bike.Down);
        Assert.Equal(rider, bike.Driver);
    }

    [Fact]
    public void ItsRiderBrakesWithWhatTheLeanLeaves()
    {
        var bike = TestVehicles.BikeDefinition;
        const float grip = 0.6f;
        float upright = VehicleBalance.Braking(bike, 0, grip), leaning = VehicleBalance.Braking(bike, 15 * Degree, grip), most = VehicleBalance.Braking(bike, 45 * Degree, grip);

        Assert.Equal(grip * VehiclePhysics.Gravity / bike.Braking, upright, 3);
        Assert.True(upright > leaning && leaning > most && most > 0, $"{upright}, {leaning}, {most}");
        Assert.Equal(leaning, VehicleBalance.Braking(bike, -15 * Degree, grip));
        Assert.Equal(1, VehicleBalance.Braking(bike, 0, 2));
    }

    static readonly Dictionary<string, VehicleDefinition> s_tall = new(TestVehicles.All) { [TestVehicles.TallBike] = TestVehicles.TallBikeDefinition };

    [Fact]
    public void ATallBikeRidesStraightWithoutShakingOnItsTyres()
    {
        using var sim = new SimWorld(definitions: s_tall);
        var id = sim.Spawn(TestVehicles.TallBike);
        Assert.True(sim.Seat(id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(2);
        var bike = sim.Get(id);
        sim.Vehicles.DriveTo(id, new Vector3(100, SimWorld.Ground, 4000));
        sim.RunSeconds(8);

        // Shaking, a tyre pushes with all its grip to one side and then to the other.
        float most = 0;
        for (int tick = 0; tick < 60; tick++)
        {
            sim.Run(1);
            foreach (var wheel in bike.Wheels) most = MathF.Max(most, MathF.Abs(wheel.Forces.Across) / MathF.Max(wheel.Forces.Limit, 1));
        }

        Assert.False(bike.Down);
        Assert.True(bike.Speed > 60, $"only {bike.Speed:0} units per second");
        Assert.True(most < 0.3f, $"its tyres push across with {most:P0} of their grip");
    }

    [Fact]
    public void AStrongBikeClimbingDoesNotGoOverBackward()
    {
        const float Climb = 0.25f;
        // Tyres that hold more than lifts its front wheel.
        var definitions = new Dictionary<string, VehicleDefinition>(TestVehicles.All)
        {
            [TestVehicles.TallBike] = TestVehicles.TallBikeDefinition with
            {
                Wheels = [.. TestVehicles.TallBikeDefinition.Wheels.Select(w => w with { Grip = 1.8f })],
            },
        };
        using var sim = new SimWorld(definitions: definitions, shape: (_, z) => Climb * MathF.Max(0, z - 100) + 3 * MathF.Sin(z / 30));
        var id = sim.Spawn(TestVehicles.TallBike);
        Assert.True(sim.Seat(id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(2);
        var bike = sim.Get(id);
        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 3000));

        float highest = 0;
        for (int tick = 0; tick < 900 && !bike.Down; tick++)
        {
            sim.Run(1);
            highest = MathF.Max(highest, (MathF.Asin(bike.Forward.Y) - MathF.Atan(Climb)) / Degree);
        }

        Assert.False(bike.Down, $"down at {bike.Position}, its nose up {highest:0} degrees over the climb");
        Assert.True(bike.Position.Z > 1000, $"only got to {bike.Position}");
        Assert.True(highest < 30, $"its nose rose {highest:0} degrees over the climb");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABikeJustPastItsFallTiltLiesDownOnItsSide(bool ridden)
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Bike);
        if (ridden) Assert.True(sim.Seat(id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(2);
        var bike = sim.Get(id);

        Roll(sim, bike, FallTilt + 2);
        sim.RunSeconds(6);

        Assert.True(bike.Down);
        Assert.True(bike.Driver.IsNone);
        Assert.True(MathF.Abs(Lean(bike)) > 60, $"rests leaning {Lean(bike):0} degrees");
    }

    [Theory]
    [InlineData(70, 0)]
    [InlineData(-78, 0)]
    [InlineData(85, 0)]
    [InlineData(70, 0.27f)]
    [InlineData(-85, 0.27f)]
    public void ABikeThatCrashedAtSpeedLiesOnTheGroundNotInIt(float degrees, float slope)
    {
        float Height(float x, float z) => slope * x;
        using var sim = new SimWorld(shape: Height);
        var id = sim.Spawn(TestVehicles.Bike);
        Assert.True(sim.Seat(id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(2);
        var bike = sim.Get(id);
        SteeredByHand.UpTo(sim, bike, 120);

        sim.Send(tick => new PlaceVehicle(bike.Id, bike.Position + Vector3.UnitY, bike.Rotation * Rolled(degrees)) { Tick = tick, Velocity = bike.Velocity });
        sim.RunSeconds(8);

        Assert.True(bike.Down);
        var up = Vector3.Transform(Vector3.UnitY, bike.Rotation);
        float off = MathF.Acos(Math.Clamp(Vector3.Dot(up, Vector3.Normalize(new Vector3(-slope, 1, 0))), -1, 1)) / Degree;
        Assert.True(off > 45, $"rests upright, {off:0} degrees off the ground's normal");
        foreach (var wheel in bike.Definition.Wheels)
            for (int k = 0; k < 16; k++)
            {
                var (sin, cos) = MathF.SinCos(k * MathF.Tau / 16);
                var rim = bike.Position + Vector3.Transform(wheel.Mount + new Vector3(0, wheel.Radius * cos - wheel.Travel, wheel.Radius * sin), bike.Rotation);
                float under = SimWorld.Ground + Height(rim.X, rim.Z) - rim.Y;
                Assert.True(under < 1, $"a wheel is {under:0.0} units in the ground");
            }
    }

    [Fact]
    public void TakingTheSeatOfAFallenBikeStandsItUp()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Bike);
        var bike = sim.Get(id);
        Roll(sim, bike, 80);
        sim.RunSeconds(4);
        Assert.True(bike.Down);
        Assert.True(VehicleSystem.Recoverable(sim.World, bike));

        var rider = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, rider));
        sim.RunSeconds(3);

        Assert.False(bike.Down);
        Assert.InRange(Lean(bike), -2, 2);
        Assert.Equal(rider, bike.Driver);
        // On its springs again, not on the solid wheels it lay with.
        SteeredByHand.UpTo(sim, bike, 60);
        Assert.False(bike.Touching);
        Assert.All(bike.Wheels, w => Assert.True(w.Grounded));
    }

    [Fact]
    public void AFallenBikeIsStillDownAfterALoad()
    {
        using var sim = new SimWorld();
        var bike = sim.Get(sim.Spawn(TestVehicles.Bike));
        Roll(sim, bike, 80);
        sim.RunSeconds(6);
        Assert.True(bike.Down);

        using var loaded = new SimWorld(save: sim.Save());
        loaded.RunSeconds(1);

        var still = loaded.Vehicles.All.Single();
        Assert.True(still.Down);
        Assert.True(Vector3.Distance(still.Position, bike.Position) < 1, $"moved from {bike.Position} to {still.Position}");
    }

    [Fact]
    public void ARideIsTheSameEveryTime()
    {
        static ulong Ride()
        {
            using var sim = new SimWorld();
            var id = sim.Spawn(TestVehicles.Bike);
            Assert.True(sim.Seat(id, sim.AddCharacter(-20, 0)));
            sim.RunSeconds(2);
            sim.Vehicles.DriveTo(id, new Vector3(300, SimWorld.Ground, 200));
            sim.RunSeconds(8);
            return sim.Hash();
        }

        Assert.Equal(Ride(), Ride());
    }
}

/// <summary>
/// A vehicle steered as a player does with the button held (direct control).
/// </summary>
static class SteeredByHand
{
    /// <summary>
    /// The test vehicles with a bike quick enough to have to slow for its turns (100 km/h).
    /// </summary>
    public static readonly Dictionary<string, VehicleDefinition> Quick = new(TestVehicles.All)
    {
        [TestVehicles.Bike] = TestVehicles.BikeDefinition with { Power = VehiclePower.Engine(40000), TopSpeed = 280 },
    };

    /// <summary>
    /// One tick with the point held 40 m away, <paramref name="degrees"/> off the nose.
    /// </summary>
    public static void Hold(SimWorld sim, Vehicle v, float degrees)
    {
        float yaw = v.Yaw + degrees * MathF.PI / 180;
        var goal = v.Position + new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw)) * 400;
        sim.InTick(_ =>
        {
            v.Route.Set(goal);
            (v.Route.Steering, v.Route.SinceOrder) = (true, 0);
        });
    }

    /// <summary>
    /// Straight on until it goes <paramref name="speed"/>.
    /// </summary>
    public static void UpTo(SimWorld sim, Vehicle v, float speed)
    {
        for (int tick = 0; tick < 1200 && v.Speed < speed; tick++) Hold(sim, v, 0);
        Assert.True(v.Speed >= speed, $"made only {v.Speed:0}");
    }
}

/// <summary>
/// The bike with its sidecar: three wheels, standing by itself as a car does, by a car's rules.
/// </summary>
public class SidecarTests
{
    const float Degree = MathF.PI / 180;

    static float Tilt(Vehicle v) => MathF.Acos(Math.Clamp(Vector3.Transform(Vector3.UnitY, v.Rotation).Y, -1, 1)) / Degree;

    static Vehicle Rig(SimWorld sim)
    {
        var id = sim.Spawn(TestVehicles.Bike);
        sim.Fit(id, TestVehicles.SidecarSlot, TestVehicles.Sidecar);
        return sim.Get(id);
    }

    [Fact]
    public void ASidecarMakesTheBikeAThreeWheelerThatDoesNotBalance()
    {
        using var sim = new SimWorld();
        var rig = Rig(sim);

        Assert.Null(rig.Definition.Balance);
        Assert.Equal(3, rig.Wheels.Length);
        Assert.Equal(2, rig.Riders.Length);
        Assert.Equal(TestVehicles.BikeDefinition.Mass + 90, rig.Definition.Mass);
        Assert.Equal(TestVehicles.SidecarWheelX + 1, rig.Definition.HalfWidth, 3);
    }

    [Fact]
    public void TheRigStandsLevelOnItsThreeWheels()
    {
        using var sim = new SimWorld();
        var rig = Rig(sim);

        sim.RunSeconds(8);

        Assert.True(Tilt(rig) < 2, $"stands tilted {Tilt(rig):0.0} degrees");
        Assert.All(rig.Wheels, w => Assert.True(w.Grounded));
        Assert.True(rig.Held);
    }

    [Fact]
    public void TheRigDrivesRoundBothWaysWithoutRollingOver()
    {
        using var sim = new SimWorld();
        var rig = Rig(sim);
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(rig.Id, driver));
        sim.RunSeconds(2);

        float most = 0;
        foreach (var goal in (Vector3[])[new(300, SimWorld.Ground, 300), new(0, SimWorld.Ground, 600), new(-300, SimWorld.Ground, 300), new(0, SimWorld.Ground, 0)])
        {
            sim.Vehicles.DriveTo(rig.Id, goal);
            for (int tick = 0; tick < 1500 && rig.Route.Goal is not null; tick++)
            {
                sim.Run(1);
                most = MathF.Max(most, Tilt(rig));
            }

            Assert.True(Vector2.Distance(new(rig.Position.X, rig.Position.Z), new(goal.X, goal.Z)) < 50, $"stopped at {rig.Position} on the way to {goal}");
        }

        Assert.True(most < 15, $"tilted {most:0.0} degrees");
        Assert.Equal(driver, rig.Driver);
    }

    [Fact]
    public void TheRigTurnsNoHarderThanItTakesAtTheSpeedItHas()
    {
        using var sim = new SimWorld();
        var rig = Rig(sim);
        Assert.True(sim.Seat(rig.Id, sim.AddCharacter(-20, 0)));
        sim.RunSeconds(2);

        // Sent off to one side and the other at speed, before it has slowed for the turn.
        float most = 0, tip = Stability.Tip(rig.Definition);
        for (int leg = 0; leg < 6; leg++)
        {
            var ahead = Vector3.Normalize(rig.Forward with { Y = 0 });
            var right = new Vector3(ahead.Z, 0, -ahead.X);
            sim.Vehicles.DriveTo(rig.Id, rig.Position + (leg % 2 == 0 ? right * 600 + ahead * 900 : right * -600 + ahead * 150));
            for (int tick = 0; tick < (leg % 2 == 0 ? 240 : 120); tick++)
            {
                sim.Run(1);
                float pull = rig.Speed * rig.Speed * MathF.Tan(MathF.Abs(rig.Wheels[0].Steer)) / VehicleDriver.Wheelbase(rig.Definition);
                most = MathF.Max(most, pull / VehiclePhysics.Gravity);
            }
        }

        Assert.True(most < tip, $"turned at {most:0.00} g, tipping at {tip:0.00}");
    }

    [Theory]
    [InlineData(40)]
    [InlineData(-40)]
    [InlineData(110)]
    [InlineData(-110)]
    public void TheRigSteeredByHandAtSpeedStaysOnItsWheels(float degrees)
    {
        using var sim = new SimWorld(definitions: SteeredByHand.Quick);
        var rig = Rig(sim);
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(rig.Id, driver));
        sim.RunSeconds(2);
        SteeredByHand.UpTo(sim, rig, 200);

        float most = 0;
        for (int tick = 0; tick < 120; tick++)
        {
            SteeredByHand.Hold(sim, rig, tick < 60 ? degrees : 0);
            most = MathF.Max(most, Tilt(rig));
        }

        Assert.True(most < 15, $"tilted {most:0} degrees");
        Assert.Equal(driver, rig.Driver);
    }

    [Fact]
    public void AnOverturnedRigIsRecoveredAsACarNotByTakingItsSeat()
    {
        using var sim = new SimWorld();
        var rig = Rig(sim);
        sim.RunSeconds(1);
        sim.Send(tick => new PlaceVehicle(rig.Id, rig.Position + new Vector3(0, 10, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 150 * Degree)) { Tick = tick });
        sim.RunSeconds(5);
        Assert.True(Tilt(rig) > 60, $"lies at {Tilt(rig):0} degrees");

        Assert.False(rig.Down);
        Assert.False(sim.Seat(rig.Id, sim.AddCharacter(-20, 0)));
        Assert.True(VehicleSystem.Recoverable(sim.World, rig));

        sim.Send(tick => new RecoverVehicle(rig.Id) { Tick = tick });
        sim.RunSeconds(5);

        Assert.True(Tilt(rig) < 5, $"stands at {Tilt(rig):0} degrees");
    }

    [Fact]
    public void TakingTheSidecarOffAStandingRigLeavesABikeOnItsStand()
    {
        using var sim = new SimWorld();
        var rig = Rig(sim);
        sim.RunSeconds(4);

        sim.Fit(rig.Id, TestVehicles.SidecarSlot, null);
        sim.RunSeconds(6);

        Assert.NotNull(rig.Definition.Balance);
        Assert.Equal(2, rig.Wheels.Length);
        Assert.False(rig.Down);
        Assert.True(Tilt(rig) < 2, $"stands tilted {Tilt(rig):0.0} degrees");
    }
}
