using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A hull's side (tunnel) thrusters (<see cref="WaterHull.Thrusters"/>): one at the bow and one at the stern, pushing across, driven by
/// <paramref name="Watts"/> together (a motor of their own: not taken off the drive; they work while the engine runs). Their push is the
/// screw's actuator-disc rule on the tunnel's disc with the tunnel's losses, strong at rest and fading as the hull gathers way (half at
/// about 2 knots, little past 4), as a tunnel thruster's does.
/// </summary>
public sealed record HullThrusters(float Watts)
{
    /// <summary>
    /// Where the bow thruster is (null: on the middle line 0.4 of the length ahead of the middle, half the draft under the water).
    /// </summary>
    public Vector3? Bow { get; init; }
    /// <summary>
    /// Where the stern thruster is (null: as the bow's, astern).
    /// </summary>
    public Vector3? Stern { get; init; }
    /// <summary>
    /// The tunnels' diameter (units; null: as wide as their power needs, no more than <see cref="HullThrust.DraftShare"/> of the draft).
    /// </summary>
    public float? Diameter { get; init; }
}
