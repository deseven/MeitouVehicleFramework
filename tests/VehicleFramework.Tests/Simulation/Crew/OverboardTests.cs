using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Riders put out of a hull into water deeper than they stand in: thrown in, swimmer or not, as onto land (a knocked-out ragdoll going on as
/// its seat moved); on its feet a rider who gets out stands at the surface, not on the bed.
/// </summary>
public class OverboardTests
{
    /// <summary>
    /// The lake's bed: 5 m under the water, deeper than anyone stands in.
    /// </summary>
    const float LakeBed = WorldWater.Height - 50;

    const string OpenBoat = "test-open-boat";
    const int Seat = 1;

    /// <summary>
    /// The test boat with open seats, whose riders a capsize throws out.
    /// </summary>
    static readonly Dictionary<string, VehicleDefinition> Definitions = new(TestVehicles.All)
    {
        [OpenBoat] = TestVehicles.BoatDefinition with
        {
            Id = OpenBoat,
            Seats = [.. TestVehicles.BoatDefinition.Seats.Select(s => s with { Secured = false })],
        },
    };

    static CharacterCold Cold(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!;
    }

    static CharacterHot Hot(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Previous[slot];
    }

    /// <summary>
    /// A boat on the lake with a rider of a race that swims or not in its seat.
    /// </summary>
    static (SimWorld Sim, VehicleId Boat, CharacterId Rider) Afloat(bool swims)
    {
        var sim = new SimWorld(definitions: Definitions, lakeBed: LakeBed);
        var (x, z) = (FlatGround.LakeCentre.X, FlatGround.LakeCentre.Y);
        var boat = sim.Spawn(OpenBoat, x, z);
        var rider = sim.AddCharacter(x + 20, z, player: true);
        var cold = Cold(sim, rider);
        cold.Medical = new MedicalState([]);
        cold.Race = new RaceData { StringId = "test-race", Swims = swims };
        Assert.True(sim.Seat(boat, rider, Seat));
        sim.RunSeconds(2);
        return (sim, boat, rider);
    }

    /// <summary>
    /// The boat turned over (<paramref name="axis"/>: on its side or end over end) going ahead at 5 m/s over deep water: its open seat's rider,
    /// a swimmer or not, is thrown as onto land, knocked out, its ragdoll going on at its seat's motion with the capsize's push.
    /// </summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void ACapsizeUnderWayThrowsAnyRiderAsARagdollGoingOnAsItsSeatMoved(bool swims, int axis)
    {
        var (sim, boat, rider) = Afloat(swims);
        using var _ = sim;
        var v = sim.Get(boat);
        var over = Quaternion.CreateFromAxisAngle(axis == 0 ? Vector3.UnitZ : Vector3.UnitX, 150 * MathF.PI / 180);
        var ahead = v.Forward with { Y = 0 };
        sim.Send(tick => new PlaceVehicle(boat, v.Position, v.Rotation * over) { Velocity = Vector3.Normalize(ahead) * 50, Tick = tick });
        for (int t = 0; t < 10 && v.Riders[Seat] == rider; t++) sim.Run(1);

        var cold = Cold(sim, rider);
        Assert.True(v.Riders[Seat].IsNone, "not thrown");
        Assert.Null(cold.Riding);
        Assert.True(cold.Medical!.Incapacitated, "not knocked out");
        var launch = Assert.IsType<Vector3>(cold.Launch);
        var along = Vector2.Dot(new(launch.X, launch.Z), Vector2.Normalize(new(ahead.X, ahead.Z)));
        Assert.True(along > 30, $"launched at {launch}: it lost the hull's way");
        Assert.True(Hot(sim, rider).Position.Y > WorldWater.Height - 30, "put on the bed");
    }

    [Fact]
    public void ARiderWhoGetsOutAtSeaIsAtTheSurface()
    {
        var (sim, boat, rider) = Afloat(swims: true);
        using var _ = sim;
        sim.Send(tick => new LeaveVehicleOrder([rider]) { Tick = tick });
        sim.RunSeconds(1);

        Assert.True(sim.Get(boat).Riders[Seat].IsNone);
        Assert.Equal(WorldWater.Height, Hot(sim, rider).Position.Y, 0.01f);
    }
}
