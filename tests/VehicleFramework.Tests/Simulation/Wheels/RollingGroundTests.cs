using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What goes over easily (a motorcycle, one on long forks with a strong engine, one with a sidecar) driven over uneven ground: its driver slows
/// for the crests, keeps its front wheel down and turns no harder than it takes.
/// </summary>
public class RollingGroundTests
{
    static (Vehicle V, CharacterId Rider) Ridden(SimWorld sim, string definition, bool sidecar)
    {
        var id = sim.Spawn(definition);
        if (sidecar) sim.Fit(id, TestVehicles.SidecarSlot, TestVehicles.Sidecar);
        var rider = sim.AddCharacter(-20, 0);
        Assert.True(sim.Seat(id, rider));
        sim.RunSeconds(3);
        return (sim.Get(id), rider);
    }

    /// <summary>
    /// Ridges 0.3 m high, 6 m apart, on a bike that makes 100 km/h on the flat: not slowed for them, both flew from crest to crest and went over.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQuickOneSlowsForAWashboardAndStaysUp(bool sidecar)
    {
        using var sim = new SimWorld(definitions: SteeredByHand.Quick, shape: (_, z) => z < 300 ? 0 : 1.5f * (1 - MathF.Cos((z - 300) * MathF.Tau / 60)));
        var (v, rider) = Ridden(sim, TestVehicles.Bike, sidecar);
        sim.Vehicles.DriveTo(v.Id, new Vector3(0, SimWorld.Ground, 8000));
        float upright = 1;
        for (int tick = 0; tick < 600; tick++)
        {
            sim.Run(1);
            upright = MathF.Min(upright, Vector3.Transform(Vector3.UnitY, v.Rotation).Y);
        }

        Assert.Equal(rider, v.Driver);
        Assert.True(MathF.Acos(upright) < 0.5f, $"tilted {MathF.Acos(upright)}");
        Assert.True(v.Position.Z > 1000, $"only got to {v.Position}");
    }

    /// <summary>
    /// Across ground that rolls both ways, its crests a few body lengths apart.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Bike, false)]
    [InlineData(TestVehicles.TallBike, false)]
    [InlineData(TestVehicles.Bike, true)]
    public void TheyGetAcrossRollingGroundUpright(string definition, bool sidecar)
    {
        var definitions = new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [TestVehicles.TallBike] = TestVehicles.TallBikeDefinition };
        using var sim = new SimWorld(definitions: definitions, shape: (x, z) => 3 * MathF.Sin(x / 23) + 4 * MathF.Sin(z / 24) + 12 * MathF.Sin((x - z) / 90));
        var (v, rider) = Ridden(sim, definition, sidecar);
        var goal = new Vector3(1000, SimWorld.Ground, 3000);
        sim.Vehicles.DriveTo(v.Id, goal);
        for (int tick = 0; tick < 3000 && v.Route.Goal is not null && v.Driver == rider; tick++) sim.Run(1);

        Assert.Equal(rider, v.Driver);
        Assert.False(v.Down);
        float left = Vector2.Distance(new(v.Position.X, v.Position.Z), new(goal.X, goal.Z));
        Assert.True(left < 100, $"stopped {left} short");
    }
}
