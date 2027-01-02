using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The damage water does to a ground vehicle that stands too deep in it.
/// </summary>
static class VehicleFlooding
{
    /// <summary>
    /// The water's damage to a ground vehicle, per second: none while its wheels' bottoms are less than their diameter under
    /// the water, from <see cref="FloodLeast"/> there rising evenly to <see cref="FloodMost"/> at <see cref="FloodDeepest"/> diameters and on.
    /// </summary>
    const float FloodLeast = 1, FloodMost = 1000, FloodDeepest = 10;

    /// <summary>
    /// The water's damage a second to a walker (or a body without wheels) whose whole body is just under it; deeper, it rises to
    /// <see cref="FloodMost"/> at <see cref="FloodDeepest"/> of its body's heights over its top.
    /// </summary>
    const float CabinFlood = 30;

    /// <summary>
    /// A ground vehicle in water deeper than its wheels are high takes the water's damage for the tick: the depth over its wheels' bottoms on
    /// average, in their average diameters. A walker's legs stand in the water unharmed: it is hurt only with its body under.
    /// </summary>
    internal static void Step(World world, VehicleSystem system, Vehicle v)
    {
        var d = v.Definition;
        if (d.Medium != VehicleMedium.Ground || v.Destroyed) return;

        // One on legs, or lying on its body: only with its whole body under the water, by how far over its top the water stands.
        if (d.Walker is not null || d.Wheels.Count == 0)
        {
            float over = WorldWater.Height - (v.Position.Y + MathF.Abs(Vector3.Transform(Vector3.UnitY, v.Rotation).Y) * d.Size.Y / 2);
            if (over > 0) system.Hurt(world, v, (CabinFlood + (FloodMost - CabinFlood) * MathF.Min(1, over / (FloodDeepest * d.Size.Y))) * world.TickSeconds, DamageCause.Flood);
            return;
        }

        float depth = 0, diameter = 0;
        for (int w = 0; w < d.Wheels.Count; w++)
        {
            var wheel = d.Wheels[w];
            var bottom = wheel.Mount - Vector3.UnitY * (wheel.Travel - v.Wheels[w].Compression + wheel.Radius);
            depth += WorldWater.Height - (v.Position + Vector3.Transform(bottom, v.Rotation)).Y;
            diameter += 2 * wheel.Radius;
        }

        float share = depth / diameter;
        if (share < 1) return;

        float rate = FloodLeast + (FloodMost - FloodLeast) * (MathF.Min(share, FloodDeepest) - 1) / (FloodDeepest - 1);
        system.Hurt(world, v, rate * world.TickSeconds, DamageCause.Flood);
    }
}
