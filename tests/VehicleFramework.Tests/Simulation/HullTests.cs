using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A boat on the test lake.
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
}
