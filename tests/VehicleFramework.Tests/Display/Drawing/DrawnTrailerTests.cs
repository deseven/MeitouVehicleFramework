using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestTrailers;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A towed vehicle as it is drawn (<see cref="VehiclePieces"/>): its arm on the hitch, its front axle turned with the arm, its jack wheel folded up.
/// </summary>
public class DrawnTrailerTests
{
    const int Jack = 2;

    /// <summary>
    /// The wagon with its wheels drawn and a part at the end of its arm, moved as an arm is: raised about its pivot and then turned with the axle.
    /// </summary>
    static VehicleDefinition DrawnWagon
    {
        get
        {
            var bar = WagonDefinition.Drawbar!;
            var turned = new PartMotion(PartInput.DrawbarTurn) { Pivot = bar.Pivot, Turn = 1 };
            var raised = new PartMotion(PartInput.DrawbarTilt) { Pivot = bar.Pivot, Axis = -Vector3.UnitX, Turn = 1, Then = turned };
            return Drawn(WagonDefinition) with { Parts = [new VehiclePart("eye") { Offset = bar.Eye, Motion = raised }] };
        }
    }

    static VehicleDefinition Drawn(VehicleDefinition d) => d with { Wheels = [.. d.Wheels.Select(w => w with { Mesh = "wheel" })] };

    [Fact]
    public void InABendTheArmReachesTheHitchAndTheAxleStandsSquareToIt()
    {
        using var sim = World(more: DrawnWagon);
        var (lorry, all, _) = Train(sim, Lorry, Wagon);
        var pieces = new VehiclePieces(new EngineRevs());
        float turned = 0;
        Go(sim, lorry, 6, 15, 0.8f, () =>
        {
            var v = sim.Vehicles.View(sim.World, all[0].Id)!;
            pieces.Take(v, null, 1, 0, v.Position, v.Rotation);
            var (eye, left, right) = (pieces.Taken[0].Origin, pieces.Taken[1], pieces.Taken[2]);
            Assert.True(Vector3.Distance(Ball(lorry), eye) < 0.1f, $"the eye is {Vector3.Distance(Ball(lorry), eye)} off the hitch");

            // In the wagon's space, seen from above: its wheels hang at heights of their own.
            Vector3 Flat(Vector3 way) => Vector3.Transform(way, Quaternion.Conjugate(v.Rotation)) with { Y = 0 };
            var axle = Flat(left.Origin - right.Origin);
            var arm = Flat(eye - v.World(WagonDefinition.Drawbar!.Pivot));
            Assert.Equal(WagonDefinition.Wheels[0].Mount.X - WagonDefinition.Wheels[1].Mount.X, axle.Length(), 1e-2f);
            Assert.Equal(0, Vector3.Dot(Vector3.Normalize(axle), Vector3.Normalize(arm)), 1e-2f);
            Assert.Equal(1, Vector3.Dot(Vector3.Normalize(axle), Flat(Vector3.Transform(Vector3.UnitX, left.Turn))), 1e-2f);
            turned = MathF.Max(turned, MathF.Abs(MathF.Atan2(arm.X, arm.Z)));
        });
        Assert.True(turned > 0.2f, $"the bend turned it by {turned} only");
    }

    [Fact]
    public void AnyOtherWheelTurnsWhereItStands()
    {
        var hung = WagonDefinition with { Drawbar = WagonDefinition.Drawbar! with { Steers = false } };
        foreach (var (d, w) in new[] { (LorryDefinition, 0), (hung, 1), (WagonDefinition, 2) })
            Assert.Equal(d.Wheels[w].Mount - new Vector3(0, 2, 0), VehiclePieces.WheelPose(d, d.Wheels[w], new WheelView(0.7f, 0, 2)).Centre);
    }

    /// <summary>
    /// The trailer on its jack wheel, or towed with that folded, as the simulation shows them from one tick to the next.
    /// </summary>
    static VehicleSnapshot Trailer(bool towed)
    {
        var d = Drawn(TrailerDefinition);
        var (own, lorry) = (new VehicleId(2), new VehicleId(1));
        return new(own, d, Vector3.Zero, Quaternion.Identity,
            [.. d.Wheels.Select(w => new WheelView(0, 0, towed && w.Folds > 0 ? w.Travel - w.Folds : w.Travel / 2))], [])
        {
            Coupling = new CouplingView(towed ? lorry : VehicleId.None, VehicleId.None, towed ? lorry : own),
        };
    }

    [Fact]
    public void AJackWheelFoldsInItsTimeAndIsWhereItBelongsWhenItIsFirstSeen()
    {
        VehicleSnapshot standing = Trailer(towed: false), towed = Trailer(towed: true);
        float down = standing.Definition.Wheels[Jack].Mount.Y - standing.Wheels[Jack].Drop, up = towed.Definition.Wheels[Jack].Mount.Y - towed.Wheels[Jack].Drop;
        static float Height(VehiclePieces pieces, VehicleSnapshot now, VehicleSnapshot? before, float alpha, float seconds)
        {
            pieces.Take(now, before, alpha, seconds, Vector3.Zero, Quaternion.Identity);
            return pieces.Taken[Jack].Origin.Y;
        }

        foreach (var (from, to, was, end) in new[] { (standing, towed, down, up), (towed, standing, up, down) })
        {
            var pieces = new VehiclePieces(new EngineRevs());
            float last = Height(pieces, from, null, 1, 0);
            Assert.Equal(was, last, 1e-4f);

            // Two frames a tick: the coupling changes in the first.
            for (int frame = 0; frame < 66; frame++)
            {
                float height = Height(pieces, to, frame < 2 ? from : to, frame % 2 == 0 ? 0.5f : 1, 1 / 60f);
                Assert.True(MathF.Abs(height - last) < 0.5f, $"it jumps from {last} to {height}");
                if (frame == 30) Assert.InRange(height, MathF.Min(down, up) + 0.5f, MathF.Max(down, up) - 0.5f);
                last = height;
            }

            Assert.Equal(end, last, 1e-4f);
        }
    }
}
