using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Characters in seats: boarding, getting out, facing the seat's way, the clip held while moving and a driver taking the car to its goal.
/// </summary>
public class RiderTests
{
    const int DriverSeat = 0, PassengerSeat = 1;

    /// <summary>
    /// The character's state as the last tick left it.
    /// </summary>
    static CharacterHot Hot(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Previous[slot];
    }

    static CharacterCold Cold(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!;
    }

    /// <summary>
    /// The angle from <paramref name="from"/> to <paramref name="to"/>, within half a turn either way (radians).
    /// </summary>
    static float Turn(float from, float to) => MathF.IEEERemainder(to - from, MathF.Tau);

    [Fact]
    public void RidersSitAtTheirSeatsFacingTheSeatsWayAndBoardingIsTold()
    {
        const float yaw = 2.5f, near = 0.5f, angle = 0.01f;
        var listener = new RecordingListener();
        using var sim = new SimWorld([listener]);
        var id = sim.Spawn(TestVehicles.Car, yaw: yaw);
        var driver = sim.AddCharacter(-20, 0);
        var passenger = sim.AddCharacter(20, 0);
        listener.Events.Clear();

        Assert.True(sim.Seat(id, driver));
        Assert.True(sim.Seat(id, passenger));
        sim.RunSeconds(1);

        var v = sim.Get(id);
        var seats = v.Definition.Seats;
        Assert.Equal([$"Boarded {id.Value} seat {DriverSeat}", $"Boarded {id.Value} seat {PassengerSeat}"], listener.Events);
        Assert.Equal(driver, v.Driver);
        Assert.True(Vector3.Distance(Hot(sim, driver).Position, v.Position + Vector3.Transform(seats[DriverSeat].Position, v.Rotation)) < near);
        Assert.True(Vector3.Distance(Hot(sim, passenger).Position, v.Position + Vector3.Transform(seats[PassengerSeat].Position, v.Rotation)) < near);
        Assert.Equal(0, Turn(v.Yaw, Hot(sim, driver).Yaw), angle);
        Assert.Equal(seats[PassengerSeat].Yaw, Turn(v.Yaw, Hot(sim, passenger).Yaw), angle);
    }

    [Fact]
    public void ARiderWhoGetsOutStandsOnTheGroundBesideTheCarAndLeavingIsTold()
    {
        var listener = new RecordingListener();
        using var sim = new SimWorld([listener]);
        var id = sim.Spawn(TestVehicles.Car);
        var passenger = sim.AddCharacter(20, 0);
        Assert.True(sim.Seat(id, passenger, PassengerSeat));
        sim.RunSeconds(1);
        listener.Events.Clear();

        bool left = false;
        sim.InTick(world => left = sim.Vehicles.Unseat(world, passenger));
        sim.RunSeconds(1);

        Assert.True(left);

        var v = sim.Get(id);
        var at = Hot(sim, passenger).Position;
        Assert.Equal([$"Left {id.Value} seat {PassengerSeat}"], listener.Events);
        Assert.Null(Cold(sim, passenger).Riding);
        Assert.True(v.Riders[PassengerSeat].IsNone);
        Assert.Equal(SimWorld.Ground, at.Y, 0.5f);
        Assert.True(MathF.Abs(at.X - v.Position.X) > v.Definition.Size.X / 2, $"got out inside the body at {at}");
    }

    [Fact]
    public void ADriverWithAGoalDrivesThereHoldingTheMovingClipOnlyOnTheWay()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        var driver = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, driver));
        sim.Run(1);
        var seat = TestVehicles.CarDefinition.Seats[DriverSeat];
        Assert.Equal(seat.Clip, Cold(sim, driver).ModClip?.Name);

        var goal = new Vector3(0, SimWorld.Ground, 250);
        sim.Vehicles.DriveTo(id, goal);
        var v = sim.Get(id);
        bool drivingClip = false;
        int tick = 0;
        for (; tick < 600 && v.Route.Goal is not null; tick++)
        {
            sim.Run(1);
            drivingClip |= Cold(sim, driver).ModClip?.Name == seat.MovingClip;
        }
        sim.RunSeconds(2);

        Assert.True(drivingClip, "the driver never held the moving clip");
        Assert.True(Vector2.Distance(new(v.Position.X, v.Position.Z), new(goal.X, goal.Z)) < 30, $"stopped at {v.Position}");
        Assert.Equal(seat.Clip, Cold(sim, driver).ModClip?.Name);
    }

    /// <summary>
    /// A car under way to a far goal with a driver and a passenger, once it is too fast to get out of.
    /// </summary>
    static (SimWorld Sim, Vehicle Car, CharacterId Passenger) UnderWay()
    {
        var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        var driver = sim.AddCharacter(-20, 0);
        var passenger = sim.AddCharacter(20, 0);
        Assert.True(sim.Seat(id, driver));
        Assert.True(sim.Seat(id, passenger, PassengerSeat));
        sim.Run(1);
        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 1500));
        var v = sim.Get(id);
        for (int tick = 0; tick < 300 && !VehicleExits.Moving(v); tick++) sim.Run(1);
        Assert.True(VehicleExits.Moving(v), "the car never got under way");
        return (sim, v, passenger);
    }

    static void RunToTheStop(SimWorld sim, Vehicle v)
    {
        for (int tick = 0; tick < 3000 && v.Route.Goal is not null; tick++) sim.Run(1);
        Assert.Null(v.Route.Goal);
        sim.RunSeconds(5);
    }

    [Fact]
    public void APassengersOrderGivenOnALongDriveIsNotCarriedOutAtItsEnd()
    {
        var (sim, v, passenger) = UnderWay();
        using var _ = sim;
        sim.Send(tick => new MoveOrder([passenger], new Vector3(300, SimWorld.Ground, 0)) { Tick = tick });
        sim.RunSeconds(VehicleExits.OrderSeconds + 1);
        Assert.True(VehicleExits.Moving(v), "the drive was too short to outlast the order");

        RunToTheStop(sim, v);

        Assert.Equal(passenger, v.Riders[PassengerSeat]);
        Assert.Equal(0, sim.Vehicles.Exits.Count);
    }

    [Fact]
    public void APassengerToldToLeaveOnALongDriveGetsOutAtItsEnd()
    {
        var (sim, v, passenger) = UnderWay();
        using var _ = sim;
        sim.Send(tick => new LeaveVehicleOrder([passenger]) { Tick = tick });
        sim.RunSeconds(VehicleExits.OrderSeconds + 1);
        Assert.Equal(passenger, v.Riders[PassengerSeat]);

        RunToTheStop(sim, v);

        Assert.True(v.Riders[PassengerSeat].IsNone);
    }

    [Fact]
    public void WhileItsDriverIsAfterAnOrderNobodyGetsOutOfAStandingCarButByThePlayersOrder()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        var driver = sim.AddCharacter(-20, 0);
        var passenger = sim.AddCharacter(20, 0);
        Assert.True(sim.Seat(id, driver));
        Assert.True(sim.Seat(id, passenger, PassengerSeat));
        sim.RunSeconds(VehicleExits.GraceSeconds + 1);
        var v = sim.Get(id);
        bool MayLeave(int seat, bool ordered)
        {
            bool may = false;
            sim.InTick(world => may = VehicleExits.MayLeave(world, v, seat, ordered));
            sim.Run(1);
            return may;
        }

        Assert.True(MayLeave(PassengerSeat, ordered: false));

        // Its goal given, standing still (as one waiting its turn in a column or for the others).
        bool moving = true, rider = true, driving = true, told = false;
        sim.InTick(world =>
        {
            v.Route.Set(new Vector3(0, SimWorld.Ground, 1500));
            (moving, rider, driving, told) = (VehicleExits.Moving(v), VehicleExits.MayLeave(world, v, PassengerSeat, false),
                VehicleExits.MayLeave(world, v, 0, false), VehicleExits.MayLeave(world, v, PassengerSeat, true));
        });
        sim.Run(1);
        Assert.False(moving);
        Assert.False(rider);
        Assert.False(driving);
        Assert.True(told);

        sim.InTick(_ => v.Route.Set(null));
        sim.RunSeconds(5);
        Assert.True(MayLeave(PassengerSeat, ordered: false));
    }

    [Fact]
    public void RidersStayForASecondAfterTheDriversOrderEndsButThePlayersOrderGetsThemOutAtOnce()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        Assert.True(sim.Seat(id, sim.AddCharacter(-20, 0)));
        Assert.True(sim.Seat(id, sim.AddCharacter(20, 0), PassengerSeat));
        sim.RunSeconds(VehicleExits.GraceSeconds + 1);
        var v = sim.Get(id);
        sim.InTick(_ => v.Route.Set(new Vector3(0, SimWorld.Ground, 1500)));
        sim.Run(3);

        // The order ends with the car standing: not free yet, but free once the second has passed with no task.
        bool free = true, told = false;
        sim.InTick(world =>
        {
            v.Route.Set(null);
            (free, told) = (VehicleExits.MayLeave(world, v, PassengerSeat, false), VehicleExits.MayLeave(world, v, PassengerSeat, true));
        });
        sim.Run(1);
        Assert.False(free);
        Assert.True(told);

        int ticks = (int)(VehicleExits.CommitSeconds / sim.World.TickSeconds);
        sim.Run(ticks - 3);
        sim.InTick(world => free = VehicleExits.MayLeave(world, v, PassengerSeat, false));
        sim.Run(1);
        Assert.False(free);

        sim.Run(3);
        sim.InTick(world => free = VehicleExits.MayLeave(world, v, PassengerSeat, false));
        sim.Run(1);
        Assert.True(free);
    }

    /// <summary>
    /// Whether a blow of <paramref name="source"/> by <paramref name="attacker"/> is let through to land.
    /// </summary>
    static bool Lands(SimWorld sim, CharacterId attacker, CharacterId victim, Meitou.Simulation.Combat.CombatHitSource source)
    {
        var hit = new Meitou.Simulation.Combat.PendingHit { Source = source, Attacker = attacker, Victim = victim };
        sim.InTick(world => sim.Vehicles.HitLanding(world, ref hit));
        sim.Run(1);
        return !hit.Cancelled;
    }

    [Fact]
    public void AHeldSeatsRiderShootsButLandsNoMeleeBlowAndAnOpenSeatsDoes()
    {
        using var sim = new SimWorld();
        var held = sim.AddCharacter(-20, 0);
        var open = sim.AddCharacter(-20, 60);
        var foe = sim.AddCharacter(30, 0);
        Assert.True(sim.Seat(sim.Spawn(TestVehicles.Car), held));
        Assert.True(sim.Seat(sim.Spawn(TestVehicles.Bike, z: 60), open));
        sim.Run(1);

        Assert.False(Lands(sim, held, foe, Meitou.Simulation.Combat.CombatHitSource.Melee));
        Assert.True(Lands(sim, held, foe, Meitou.Simulation.Combat.CombatHitSource.Projectile));
        Assert.True(Lands(sim, open, foe, Meitou.Simulation.Combat.CombatHitSource.Melee));
        Assert.False(Lands(sim, foe, held, Meitou.Simulation.Combat.CombatHitSource.Melee));   // nor takes one
    }

    [Fact]
    public void AStrayBoltSparesTheRidersOfTheShootersGroupButNotOfAnotherVehicle()
    {
        using var sim = new SimWorld();
        var shooter = sim.AddCharacter(-20, 0);
        var mate = sim.AddCharacter(-20, 200);
        var a = sim.Spawn(TestVehicles.Car);
        var b = sim.Spawn(TestVehicles.Car, z: 200);
        Assert.True(sim.Seat(a, shooter));
        Assert.True(sim.Seat(b, mate));
        sim.Run(1);

        bool Stray()
        {
            var hit = new Meitou.Simulation.Combat.PendingHit
                { Source = Meitou.Simulation.Combat.CombatHitSource.Projectile, Attacker = shooter, Victim = mate, Intended = false };
            sim.InTick(world => sim.Vehicles.HitLanding(world, ref hit));
            sim.Run(1);
            return !hit.Cancelled;
        }

        Assert.True(Stray());   // two vehicles of no one order
        sim.Get(a).Convoy = sim.Get(b).Convoy = 7;
        Assert.False(Stray());
    }

    /// <summary>
    /// Whether the engine's ask lets <paramref name="attacker"/> take on <paramref name="target"/> now.
    /// </summary>
    static bool Engages(SimWorld sim, CharacterId attacker, CharacterId target)
    {
        bool allowed = false;
        var ask = new Meitou.Simulation.Combat.EngageAsk(sim.Tick, attacker, target, Meitou.Simulation.Combat.EngageKind.Start, false, false);
        sim.InTick(world => allowed = sim.Vehicles.Allows(world, ask));
        sim.Run(1);
        return allowed;
    }

    [Fact]
    public void ADriverTakesUpNoFightWhileItDrivesNorAShutInPassengerUnderWayAndBothDoOnceTheCarStands()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        var driver = sim.AddCharacter(-20, 0);
        var passenger = sim.AddCharacter(20, 0);
        var foe = sim.AddCharacter(30, 30);
        Assert.True(sim.Seat(id, driver));
        Assert.True(sim.Seat(id, passenger, PassengerSeat));
        sim.Run(1);
        Assert.True(Engages(sim, driver, foe));
        Assert.True(Engages(sim, passenger, foe));

        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 1500));
        var v = sim.Get(id);
        sim.Run(1);
        Assert.False(Engages(sim, driver, foe));   // it has somewhere to go, before it moves
        for (int tick = 0; tick < 300 && !VehicleExits.Moving(v); tick++) sim.Run(1);
        Assert.False(Engages(sim, driver, foe));
        Assert.False(Engages(sim, passenger, foe));   // no crossbow: it could only strike
        Assert.True(Engages(sim, foe, passenger));

        RunToTheStop(sim, v);
        Assert.True(Engages(sim, driver, foe));
        Assert.True(Engages(sim, passenger, foe));
    }

    [Fact]
    public void AVehicleBacksUpToANearPointBehindOnlySoFarThenTurnsRoundUntilItHasFacedItsWay()
    {
        using var sim = new SimWorld();
        var v = sim.Get(sim.Spawn(TestVehicles.Car));
        float length = v.Definition.Size.Z, behind = MathF.PI, ahead = 0, near = 2 * length;
        v.Route.Set(v.Position - new Vector3(0, 0, 100 * length));
        v.Speed = -length;   // a length a second, stern first

        // A point that stays near behind it (it moves on as the vehicle comes): backed up to for four lengths, no farther.
        float backed = 0;
        for (int second = 0; second < 20 && VehicleDriver.Backing(v, v.Route, behind, near, 1); second++) backed += length;
        Assert.InRange(backed, 3 * length, 5 * length);
        Assert.False(VehicleDriver.Backing(v, v.Route, behind, near, 1));

        // Once it has faced its way it may back again.
        Assert.False(VehicleDriver.Backing(v, v.Route, ahead, near, 1));
        Assert.True(VehicleDriver.Backing(v, v.Route, behind, near, 1));
    }
}
