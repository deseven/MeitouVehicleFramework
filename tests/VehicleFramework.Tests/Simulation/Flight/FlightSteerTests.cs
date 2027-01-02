using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Direct 3D steering (<see cref="FlightSteerOrder"/>) on an air vehicle: steering without terrain-clearance protection, touchdown,
/// timeout release via <see cref="VehicleRoute.SteerGap"/>, move-order takeover, combat AI yield, upward-only takeoff from parked,
/// and ignoring uncrewed aircraft.
/// </summary>
public class FlightSteerTests
{
    /// <summary>
    /// How fast one that has levelled out still rises or sinks at most (units per second).
    /// </summary>
    const float Level = 5;

    static (SimWorld Sim, VehicleId Id, Vehicle Heli) Hovering(FlightMode mode = FlightMode.Hover, bool player = false, bool combat = false)
    {
        var sim = new SimWorld(combat: combat);
        var id = sim.Spawn(TestVehicles.Heli);
        Assert.True(sim.Seat(id, sim.AddCharacter(-20, 0, player)));
        sim.Send(tick => new FlightModeOrder(id, mode) { Tick = tick });
        sim.RunSeconds(1);
        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 5));
        var heli = sim.Get(id);
        // It counts as hovering from most of the way up: its climb over, too.
        for (int i = 0; i < 20 && !(heli.Flight?.Phase == FlightPhase.Hover && MathF.Abs(heli.Velocity.Y) < Level); i++) sim.RunSeconds(1);
        Assert.Equal(FlightPhase.Hover, heli.Flight?.Phase);
        return (sim, id, heli);
    }

    static void SteerFor(SimWorld sim, VehicleId id, Vector3 steer, float seconds, float? yaw = null)
    {
        int steps = (int)MathF.Ceiling(seconds / 0.1f);
        for (int i = 0; i < steps; i++)
        {
            sim.Send(tick => new FlightSteerOrder(id, steer) { Tick = tick, Yaw = yaw });
            sim.RunSeconds(0.1f);
        }
    }

    [Fact]
    public void ItIsSteeredSidewaysNoFasterThanItsTopSpeedTurnedOnTheSpotAndLetGoAtOnce()
    {
        var (sim, id, heli) = Hovering();
        using var _ = sim;
        float start = heli.Position.X;

        SteerFor(sim, id, new Vector3(2, 0, 0), 4);
        Assert.True(heli.Position.X > start + 80, $"only moved to X={heli.Position.X:0.0} from {start:0.0}");
        Assert.True(heli.GroundSpeed <= heli.Definition.TopSpeed * 1.15f, $"at {heli.GroundSpeed:0.0} of {heli.Definition.TopSpeed:0.0}");
        Assert.True(heli.Flight!.DirectLeft > 0);

        sim.Send(tick => new FlightSteerOrder(id, Vector3.Zero) { Tick = tick });
        sim.RunSeconds(0.1f);
        Assert.Equal(0f, heli.Flight.DirectLeft);

        const float yaw = MathF.PI / 2;
        SteerFor(sim, id, Vector3.Zero, 3, yaw);
        Assert.True(MathF.Cos(heli.Yaw - yaw) > 0.97f, $"its nose at {heli.Yaw:0.00}, not {yaw:0.00}");
    }

    [Fact]
    public void DirectSteerClimbsAndTouchesDownIntoParkedWithoutClearanceFloor()
    {
        var (sim, id, heli) = Hovering();
        using var _ = sim;
        float hoverY = heli.Position.Y;

        SteerFor(sim, id, new Vector3(0, 1, 0), 2.5f);
        float highY = heli.Position.Y;
        Assert.True(highY > hoverY + 40, $"did not climb: {highY:0.0} vs {hoverY:0.0}");

        // No clearance floor while steering: diving straight down touches the ground and parks it.
        for (int i = 0; i < 120 && heli.Flight?.Phase != FlightPhase.Parked; i++)
        {
            sim.Send(tick => new FlightSteerOrder(id, new Vector3(0, -1, 0)) { Tick = tick });
            sim.RunSeconds(0.1f);
        }

        Assert.Equal(FlightPhase.Parked, heli.Flight?.Phase);
        Assert.Equal(0f, heli.Flight!.DirectLeft);
    }

    [Fact]
    public void TimeoutReleasesBackToStockHoverOrLandMode()
    {
        {
            var (sim, id, heli) = Hovering(FlightMode.Hover);
            using var _ = sim;
            SteerFor(sim, id, new Vector3(0, 0, 1), 2);
            Assert.True(heli.GroundSpeed > 20, $"expected speed while steering, got {heli.GroundSpeed:0.0}");

            // Stop sending orders: hold expires after VehicleRoute.SteerGap and settles in Hover.
            sim.RunSeconds(VehicleRoute.SteerGap + 6f);
            Assert.Equal(0f, heli.Flight!.DirectLeft);
            Assert.Equal(FlightPhase.Hover, heli.Flight.Phase);
            Assert.False(heli.Flight.Landing);
            Assert.True(heli.GroundSpeed < 15, $"did not settle back to hover: speed={heli.GroundSpeed:0.0}");
        }

        // In Land mode, timeout release invokes Arrive which starts looking for a landing spot.
        {
            var (sim, id, heli) = Hovering(FlightMode.Hover);
            using var _ = sim;
            sim.Send(tick => new FlightModeOrder(id, FlightMode.Land) { Tick = tick });
            SteerFor(sim, id, new Vector3(0, 0, 1), 1.5f);
            Assert.False(heli.Flight!.Landing);

            sim.RunSeconds(VehicleRoute.SteerGap + 0.5f);
            Assert.Equal(0f, heli.Flight.DirectLeft);
            Assert.True(heli.Flight.Landing || heli.Flight.Phase is FlightPhase.Descend or FlightPhase.Parked,
                $"expected Land mode to resume landing, got Phase={heli.Flight.Phase}, Landing={heli.Flight.Landing}");
        }
    }

    [Fact]
    public void MoveOrderTakesOverFromDirectSteer()
    {
        var (sim, id, heli) = Hovering();
        using var _ = sim;

        SteerFor(sim, id, new Vector3(1, 0, 0), 1.5f);
        Assert.True(heli.Flight!.DirectLeft > 0);

        // A regular move order to -X cancels direct steer and cruises toward the goal.
        var goal = new Vector3(heli.Position.X - 300, SimWorld.Ground, heli.Position.Z);
        float beforeX = heli.Position.X;
        sim.Vehicles.DriveTo(id, goal);
        sim.RunSeconds(0.2f);
        Assert.Equal(0f, heli.Flight.DirectLeft);
        Assert.Equal(FlightPhase.Cruise, heli.Flight.Phase);

        sim.RunSeconds(4);
        Assert.True(heli.Position.X < beforeX - 40, $"did not fly toward move goal: X={heli.Position.X:0.0} vs {beforeX:0.0}");
    }

    [Fact]
    public void DirectSteerYieldsCombatAiDuringAFight()
    {
        var (sim, id, heli) = Hovering(FlightMode.Hover, player: true, combat: true);
        using var _ = sim;
        // A real fight: a character besieging it starts the combat AI, which flies its own tactic.
        var foe = sim.AddCharacter(heli.Position.X + 120, heli.Position.Z);
        Assert.True(sim.World.Characters.TryResolveNext(foe, out int slot));
        sim.World.Characters.Cold(slot)!.SetMod(new VehicleSiege(id));
        for (int i = 0; i < 100 && heli.Route.Tactic is null; i++) sim.RunSeconds(0.1f);
        Assert.NotNull(heli.Route.Tactic);

        // Steered for longer than the AI yields to a single order: the steer holds the whole time.
        float startZ = heli.Position.Z;
        for (int i = 0; i < 150; i++)
        {
            sim.Send(tick => new FlightSteerOrder(id, new Vector3(0, 0, 1)) { Tick = tick });
            sim.RunSeconds(0.1f);
            Assert.Null(heli.Route.Tactic);
            Assert.True(heli.Flight!.DirectLeft > 0, $"combat AI cleared direct steer at {i * 0.1f:0.0} s");
        }

        Assert.True(heli.Combat!.PlayerDrives);
        Assert.True(heli.Position.Z > startZ + 200, $"combat AI interfered with steer: Z={heli.Position.Z:0.0} vs {startZ:0.0}");
    }

    [Fact]
    public void AParkedOneTakesOffOnlyWithAPilotAndOnlyWhenSteeredUp()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Heli);
        sim.RunSeconds(1);
        var heli = sim.Get(id);
        float startY = heli.Position.Y;

        SteerFor(sim, id, new Vector3(0, 1, 0), 3);
        Assert.Equal(FlightPhase.Parked, heli.Flight?.Phase);
        Assert.Equal(startY, heli.Position.Y, 0.5f);
        Assert.True(sim.Seat(id, sim.AddCharacter(-20, 0)));

        // Horizontal-only steer while parked does NOT take off.
        SteerFor(sim, id, new Vector3(1, 0, 0), 2);
        Assert.Equal(FlightPhase.Parked, heli.Flight?.Phase);
        Assert.Equal(startY, heli.Position.Y, 1.0f);

        // Upward steer takes off through stock spool and climb.
        SteerFor(sim, id, new Vector3(0, 1, 0), 6);
        Assert.True(heli.Position.Y > startY + 40, $"did not take off: Y={heli.Position.Y:0.0} vs {startY:0.0}");
        Assert.True(heli.Flight!.Airborne);
    }
}
