using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Which way a leg's knee bends: forward as a person's, backward as a bird's, or up and out from the body as a spider's (for a leg
/// that stands splayed, <see cref="LegDefinition.Splay"/>).
/// </summary>
public enum KneeBend
{
    Forward,
    Backward,
    Outward,
}

/// <summary>
/// One leg of a walker: a thigh from its hip to its knee, a shin from there to its ankle and a foot under it.
/// </summary>
/// <param name="Hip">Where it hangs from the body (vehicle space).</param>
public sealed record LegDefinition(Vector3 Hip)
{
    /// <summary>
    /// The thigh's and the shin's lengths (units).
    /// </summary>
    public float Thigh { get; init; } = 20;
    public float Shin { get; init; } = 20;
    /// <summary>
    /// How high the ankle stands over the sole (units).
    /// </summary>
    public float Ankle { get; init; } = 3;
    /// <summary>
    /// The sole's width (X) and length (Y) (units): what the foot stands on.
    /// </summary>
    public Vector2 Sole { get; init; } = new(8, 12);
    /// <summary>
    /// How far the sole's middle is ahead of the ankle (units).
    /// </summary>
    public float SoleAhead { get; init; } = 1;
    /// <summary>
    /// Which legs step together (0, 1, ...): a biped's legs are 0 and 1, four legs trot in two diagonal pairs and crawl in four groups. Leave room
    /// between the feet of legs in line in different groups: they shorten each other's steps.
    /// </summary>
    public int Group { get; init; }
    /// <summary>
    /// Which way its knee bends.
    /// </summary>
    public KneeBend Knee { get; init; }
    /// <summary>
    /// Where its foot stands from under its hip (vehicle space: X across, Y ahead; units): none for a leg that stands under its
    /// body, out to its side and ahead or behind for one that stands splayed round it, as a spider's.
    /// </summary>
    public Vector2 Splay { get; init; }
    /// <summary>
    /// Which way its toes point from the body's heading (radians, to the body's right over 0): a splayed leg's foot points out.
    /// </summary>
    public float Toes { get; init; }
    /// <summary>
    /// The meshes of the thigh (origin at the hip), the shin (origin at the knee), both hanging down their local -y with their front
    /// toward +z, and the foot (origin at the ankle, standing on its sole with its toes toward +z). Null: not drawn. The bones'
    /// fronts are drawn toward the body's front whether the knee bends forward or backward, and toward the knee's side (up and out)
    /// of a leg whose knee bends outward.
    /// </summary>
    public string? ThighMesh { get; init; }
    public string? ShinMesh { get; init; }
    public string? FootMesh { get; init; }
}
