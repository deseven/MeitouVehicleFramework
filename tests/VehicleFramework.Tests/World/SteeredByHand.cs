using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle steered as a player does with the button held (direct control).
/// </summary>
static class SteeredByHand
{
    /// <summary>
    /// The test vehicles with a bike quick enough to have to slow for its turns (100 km/h).
    /// </summary>
    public static readonly Dictionary<string, VehicleDefinition> Quick = new(TestVehicles.All)
    {
        [TestVehicles.Bike] = TestVehicles.BikeDefinition with { Power = VehiclePower.Engine(40000), TopSpeed = 280 },
    };

    /// <summary>
    /// One tick with the point held 40 m away, <paramref name="degrees"/> off the nose.
    /// </summary>
    public static void Hold(SimWorld sim, Vehicle v, float degrees)
    {
        float yaw = v.Yaw + degrees * MathF.PI / 180;
        var goal = v.Position + new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw)) * 400;
        sim.InTick(_ =>
        {
            v.Route.Set(goal);
            (v.Route.Steering, v.Route.SinceOrder) = (true, 0);
        });
    }

    /// <summary>
    /// Straight on until it goes <paramref name="speed"/>.
    /// </summary>
    public static void UpTo(SimWorld sim, Vehicle v, float speed)
    {
        for (int tick = 0; tick < 1200 && v.Speed < speed; tick++) Hold(sim, v, 0);
        Assert.True(v.Speed >= speed, $"made only {v.Speed:0}");
    }
}
