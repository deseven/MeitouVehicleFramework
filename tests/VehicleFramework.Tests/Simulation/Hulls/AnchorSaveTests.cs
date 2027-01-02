using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// An anchor's state in the save and the state hash: a new field of it goes into both.
/// </summary>
public class AnchorSaveTests
{
    static (SimWorld Sim, Vehicle Boat) Anchored()
    {
        var made = TestVehicles.BoatDefinition with
        {
            Hull = new WaterHull { Draft = TestVehicles.BoatDraft, Anchors = new AnchorGear { Places = [new AnchorPlace(new Vector3(4, 2, 16))], Size = 3, ChainLength = 500 } },
        };
        var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition> { [made.Id] = made }, shape: HullRide.Deep);
        return (sim, sim.Get(sim.Spawn(made.Id)));
    }

    /// <summary>
    /// An anchor as every save since there are any has it: its numbers never change places.
    /// </summary>
    [Fact]
    public void AnAnchorIsReadAsItWasAlwaysWritten()
    {
        float[] numbers = [(float)AnchorPhase.Falling, 2, 0.5f, 4, 5, 6, 7, 8, 9];
        var (sim, boat) = Anchored();
        using var _ = sim;
        VehicleAnchors.Restore(boat, [numbers]);

        var anchor = boat.Anchors[0];
        Assert.Equal((AnchorPhase.Falling, 2, 0.5f, new Vector3(4, 5, 6), 7, 8, 9),
            (anchor.Phase, anchor.Wait, anchor.Out, anchor.Position, anchor.Sink, anchor.Yaw, anchor.Chain));
        Assert.Equal(numbers, VehicleAnchors.Saved(boat)![0]);
    }

    [Fact]
    public void EveryFieldTellsInTheSaveAndInTheStateHash()
    {
        var (sim, boat) = Anchored();
        using var _ = sim;
        var (saved, hash) = (VehicleAnchors.Saved(boat)![0], sim.Hash());
        foreach (var field in StateFields.Of(typeof(AnchorState)))
        {
            var was = field.GetValue(boat.Anchors[0]);
            float next = 1000;
            field.SetValue(boat.Anchors[0], StateFields.Other(field, boat.Anchors[0], ref next));
            Assert.False(saved.AsSpan().SequenceEqual(VehicleAnchors.Saved(boat)![0]), $"{field.Name} is not in the save: add it to AnchorState.Pass");
            Assert.True(hash != sim.Hash(), $"{field.Name} is not in the state hash: add it to VehicleAnchors.Hash");
            field.SetValue(boat.Anchors[0], was);
        }
    }
}
