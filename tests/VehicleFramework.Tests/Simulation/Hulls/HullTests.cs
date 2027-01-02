using System.Text.Json.Nodes;
using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A boat on the test lake: how deep it floats, how its screw answers and how it stops.
/// </summary>
public class HullTests
{
    /// <summary>
    /// The lake's bed: 5 m under the water.
    /// </summary>
    const float LakeBed = WorldWater.Height - 50;

    /// <summary>
    /// How near its draft an empty boat floats (units: 3 cm).
    /// </summary>
    const float DraftTolerance = 0.3f;

    [Fact]
    public void ABoatFloatsAtItsDraftEmptyAndDeeperWithItsCrewAboard()
    {
        const float apart = 500;
        using var sim = new SimWorld(lakeBed: LakeBed);
        var (x, z) = (FlatGround.LakeCentre.X, FlatGround.LakeCentre.Y);
        var empty = sim.Get(sim.Spawn(TestVehicles.Boat, x, z));
        var crewed = sim.Get(sim.Spawn(TestVehicles.Boat, x + apart, z));
        for (int seat = 0; seat < crewed.Definition.Seats.Count; seat++)
            Assert.True(sim.Seat(crewed.Id, sim.AddCharacter(x + apart + 10 * seat, z), seat));

        sim.RunSeconds(4);

        static float Draft(Vehicle v) => WorldWater.Height - (v.Position.Y - v.Definition.Size.Y / 2);
        Assert.Equal(TestVehicles.BoatDraft, Draft(empty), DraftTolerance);
        Assert.True(crewed.Load > 0);
        Assert.True(Draft(crewed) > Draft(empty) + DraftTolerance, $"a crewed boat floats at {Draft(crewed)}, an empty one at {Draft(empty)}");
        Assert.True(Draft(crewed) < crewed.Definition.Size.Y, "the crewed boat sank");
    }

    /// <summary>
    /// The boat with a brake that gives little of itself (as the mods' boats have it): what stops it is its screw.
    /// </summary>
    static readonly VehicleDefinition Slow = TestVehicles.BoatDefinition with { Braking = 10 };

    /// <summary>
    /// A heavy boat on a weak screw: it keeps its way for a long while, a ship's way, and its screw stops it slowly.
    /// </summary>
    static readonly VehicleDefinition Drifting = TestVehicles.BoatDefinition with
    {
        Mass = 1500, Braking = 0.5f, Power = VehiclePower.Engine(8000), Hull = new WaterHull { Draft = 4, Drag = 0.5f },
    };

    /// <summary>
    /// A world with <paramref name="boat"/> (<see cref="Slow"/>) crewed on the lake, at <paramref name="z"/> off its middle, its engine started.
    /// </summary>
    static (SimWorld Sim, Vehicle Boat) Crewed(float z, VehicleDefinition? boat = null)
    {
        var definitions = TestVehicles.All.ToDictionary();
        definitions[TestVehicles.Boat] = boat ?? Slow;
        var sim = new SimWorld(definitions: definitions, lakeBed: LakeBed);
        var (x, at) = (FlatGround.LakeCentre.X, FlatGround.LakeCentre.Y + z);
        var id = sim.Spawn(TestVehicles.Boat, x, at);
        Assert.True(sim.Seat(id, sim.AddCharacter(x, at)));
        sim.RunSeconds(2);
        return (sim, sim.Get(id));
    }

    /// <summary>
    /// One tick with the driver steering at <paramref name="goal"/> (as a held button gives orders).
    /// </summary>
    static void Steer(SimWorld sim, Vehicle boat, Vector3 goal) => sim.InTick(_ => HullRide.Steer(boat, goal));

    /// <summary>
    /// Asked astern at speed, the driver turns the screw astern at once, with no braking first (decided by the user), but the screw comes round
    /// through idle at its response's rate; slower from there on, then astern.
    /// </summary>
    [Fact]
    public void ABoatAtSpeedAskedAsternTurnsItsScrewAgainstItsWayAtOnce()
    {
        var (sim, boat) = Crewed(-1000);
        using var _ = sim;
        float dt = sim.World.TickSeconds, response = HullDynamics.ResponseOf(boat.Definition);
        var ahead = boat.Position + Vector3.UnitZ * 2000;
        for (int tick = 0; tick < 10 / dt && boat.Speed < 0.8f * boat.Definition.TopSpeed; tick++) Steer(sim, boat, ahead);
        Assert.Equal(1, boat.ScrewShare);

        // A point held just astern.
        var heading = boat.Forward;
        float last = boat.Speed;
        for (int tick = 0; tick < 10 / dt && boat.Speed > -20; tick++)
        {
            float before = boat.ScrewShare;
            Steer(sim, boat, boat.Position - heading * (boat.Definition.Size.Z / 2 + 50));
            Assert.True(boat.Input.Throttle < 0 && boat.Input.Brake == 0, $"throttle {boat.Input.Throttle} brake {boat.Input.Brake}");
            Assert.True(before - boat.ScrewShare <= 2 * dt / response * 1.01f, $"tick {tick}: the screw went from {before} to {boat.ScrewShare}");
            if (boat.ScrewShare < 0) Assert.True(boat.Speed < last, $"tick {tick}: {last} then {boat.Speed}");
            last = boat.Speed;
        }

        Assert.True(boat.Speed <= -20, $"only {boat.Speed} astern");
    }

    /// <summary>
    /// The screw as it turns is saved and hashed: a world loaded mid-shift has it as it was, one with the screw turned otherwise hashes
    /// otherwise, and a save without it (an older one) loads with the screw idle.
    /// </summary>
    [Fact]
    public void TheScrewAsItTurnsIsSavedAndHashed()
    {
        var (sim, boat) = Crewed(-1000);
        using var _ = sim;
        var ahead = boat.Position + Vector3.UnitZ * 1500;
        for (int tick = 0; tick < 10; tick++) Steer(sim, boat, ahead);
        float screw = boat.ScrewShare;
        Assert.InRange(screw, 0.01f, 0.99f);

        ulong hash = sim.Hash();
        boat.ScrewShare = screw / 2;
        Assert.NotEqual(hash, sim.Hash());
        boat.ScrewShare = screw;

        var definitions = TestVehicles.All.ToDictionary();
        definitions[TestVehicles.Boat] = Slow;
        byte[] save = sim.Save();
        using (var loaded = new SimWorld(definitions: definitions, lakeBed: LakeBed, save: save))
            Assert.Equal(screw, loaded.Get(boat.Id).ScrewShare);

        var file = JsonNode.Parse(save)!;
        file["Vehicles"]!.AsArray().First(v => v!["Definition"]!.GetValue<string>() == TestVehicles.Boat)!.AsObject().Remove("Screw");
        using var older = new SimWorld(definitions: definitions, lakeBed: LakeBed, save: System.Text.Encoding.UTF8.GetBytes(file.ToJsonString()));
        Assert.Equal(0, older.Get(boat.Id).ScrewShare);
    }

    [Fact]
    public void AHullSlowToGatherWayIsNotCountedStuckBeforeItMoves()
    {
        // A ship's: its screw takes many seconds to come up, and it gathers way slowly after that.
        var ship = Drifting with { Hull = Drifting.Hull! with { Response = 12 } };
        var (sim, boat) = Crewed(-1200, ship);
        using var _ = sim;
        Assert.True(HullDynamics.Gathering(ship, boat.Mass, boat.Watts, 3) > 4 * 2.5f, "it gathers way quickly: nothing to test");
        sim.Vehicles.DriveTo(boat.Id, boat.Position + Vector3.UnitZ * 2000);
        float fastest = 0;
        for (int tick = 0; tick < 40 / sim.World.TickSeconds && boat.Route.Goal is not null; tick++)
        {
            sim.Run(1);
            fastest = MathF.Max(fastest, boat.Speed);
            Assert.True(boat.Route.Retries == 0, $"counted stuck at {boat.Speed} after {tick * sim.World.TickSeconds} s");
        }

        Assert.True(fastest > 10, $"only {fastest}");
    }

    [Fact]
    public void AHullThatKeepsItsWayStopsAtItsGoalNotPastIt()
    {
        var (sim, boat) = Crewed(-1200, Drifting);
        using var _ = sim;
        float stopping = HullDynamics.Stopping(boat.Definition, boat.Mass, boat.Watts, 1);
        var goal = boat.Position + Vector3.UnitZ * 2000;
        sim.Vehicles.DriveTo(boat.Id, goal);
        float fastest = 0, farthest = float.MinValue;
        for (int tick = 0; tick < 90 / sim.World.TickSeconds && (boat.Route.Goal is not null || MathF.Abs(boat.Speed) > 1); tick++)
        {
            sim.Run(1);
            (fastest, farthest) = (MathF.Max(fastest, boat.Speed), MathF.Max(farthest, boat.Position.Z + boat.Definition.Size.Z / 2 - goal.Z));
        }

        // Its way takes it some lengths to lose on its screw: a stop planned by its middle had it reach the goal at speed and go on.
        Assert.True(fastest * fastest / (2 * stopping) > 2 * boat.Definition.Size.Z, $"stops in {fastest * fastest / (2 * stopping)}: no drift to test");
        Assert.Null(boat.Route.Goal);
        Assert.True(MathF.Abs(boat.Speed) <= 1, $"still at {boat.Speed}");
        Assert.True(farthest < boat.Definition.Size.Z / 2, $"its bow went {farthest} past its goal");
        Assert.True(MathF.Abs(boat.Position.Z - goal.Z) < 1.5f * boat.Definition.Size.Z, $"stopped {boat.Position.Z - goal.Z} from its goal");
    }
}
