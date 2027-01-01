using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Vehicles sent to a lake by the player, down a bank that falls evenly toward +z, its waterline at z = 0: one that draws water stops where it can, any
/// other, and one sent together with such, on dry ground.
/// </summary>
public class DriveToWaterTests
{
    const float Start = -400;

    static SimWorld Lake(float grade) => new(definitions: new[] { SteamCar, TestVehicles.CarDefinition }.ToDictionary(d => d.Id), components: Components,
        shape: (_, z) => WorldWater.Height - Math.Clamp(grade * z, -500, 60) - SimWorld.Ground);

    /// <summary>
    /// The deepest water under its body (units; below 0: it stands dry).
    /// </summary>
    static float Under(SimWorld sim, Vehicle v)
    {
        var half = v.Definition.Size / 2;
        return new[] { -1, 1 }.SelectMany(x => new[] { -1, 1 }.Select(z => v.Position + Vector3.Transform(new Vector3(x * half.X, 0, z * half.Z), v.Rotation)))
            .Max(p => WorldWater.Height - sim.Walk.Terrain(p.X, p.Z));
    }

    static List<Vehicle> Sent(SimWorld sim, float click, params string[] definitions)
    {
        var sent = definitions.Select((d, i) => Manned(sim, d, x: 80 * i, z: Start)).ToList();
        foreach (var (v, _) in sent.Where(s => s.V.Boiler is not null))
        {
            Heat(sim, v);
            Fill(sim, v, FuelPool.Water, TestDrives.Water / 2);
        }

        Order(sim, new Vector3(0, WorldWater.Height, click), [.. sent.Select(s => s.Driver)]);
        sim.RunSeconds(60);
        Assert.All(sent, s => Assert.True(s.V.Route.Goal is null && s.V.GroundSpeed < 1, $"{s.V.Definition.Id} still drives"));
        return [.. sent.Select(s => s.V)];
    }

    [Theory]
    [InlineData(0.02f, 0)]
    [InlineData(0.02f, 400)]
    [InlineData(0.1f, 20)]
    [InlineData(0.3f, 0)]
    [InlineData(0.3f, 400)]
    public void OneThatDrawsStopsWhereItCan(float grade, float click)
    {
        using var sim = Lake(grade);
        var v = Sent(sim, click, Steam).Single();

        Assert.Null(sim.Vehicles.View(sim.World, v.Id)!.DrawRefusal);
        Assert.True(Under(sim, v) <= GroundMap.Wade, $"{Under(sim, v)} deep under it");
    }

    [Fact]
    public void AnotherStaysDryAndSoDoesOneThatDrawsSentWithIt()
    {
        using var sim = Lake(0.1f);
        foreach (var v in Sent(sim, 100, Steam, TestVehicles.Car)) Assert.True(Under(sim, v) <= 0, $"{v.Definition.Id} stands in the water");
    }
}
