using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The water line the surf and the bow spray go by (<see cref="HullOutline"/>) follows the hull's form, not its body box.
/// </summary>
public class HullOutlineTests
{
    static VehicleDefinition Formed(float entrance) => TestVehicles.BoatDefinition with
    {
        Size = new Vector3(50, 24, 220),
        Mass = 69180,
        Hull = new WaterHull { Draft = 14, Form = new HullForm { Entrance = entrance, Transom = 1 } },
    };

    [Fact]
    public void AFineBowsPointsComeInTowardTheStemAndAllFaceAwayFromTheHull()
    {
        var probes = HullOutline.Probes(Formed(0.45f));
        Assert.All(probes, p => Assert.InRange(MathF.Abs(p.At.X), 0, 25.01f));
        // Three quarters of the way along the entrance the form is under half its beam wide.
        Assert.All(probes.Where(p => p.At.Y > 85), p => Assert.True(MathF.Abs(p.At.X) < 13));
        Assert.Contains(probes, p => p.At.Y > 85);
        Assert.Contains(probes, p => MathF.Abs(p.At.X) > 24);
        Assert.All(probes.Where(p => MathF.Abs(p.At.X) > 1), p => Assert.True(p.Out.X * p.At.X > 0));
    }
}
