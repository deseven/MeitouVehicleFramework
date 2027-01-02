using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One wheel: a ray from its mount straight down the body holds the body up through a spring and a damper, and its tyre
/// grips the ground it stands on.
/// </summary>
public sealed record WheelDefinition(Vector3 Mount, float Radius)
{
    /// <summary>
    /// How far the wheel's centre may drop below its mount (units).
    /// </summary>
    public float Travel { get; init; } = 3;
    /// <summary>
    /// How far into its travel the spring is pressed at rest, as a share of it: the wheel droops the rest's share below that to follow a dip and
    /// is pressed the remainder above it (the spring's free length is set to give that, whatever its stiffness).
    /// </summary>
    public float Rest { get; init; } = 0.4f;
    /// <summary>
    /// The spring's natural frequency in hertz with the body's mass shared over the wheels (stiffer is higher; a car's is about 1.5).
    /// </summary>
    public float Frequency { get; init; } = 1.5f;
    /// <summary>
    /// The damper's share of critical damping (0.3..0.5 for a car).
    /// </summary>
    public float Damping { get; init; } = 0.4f;
    /// <summary>
    /// The tyre's width on its axle (units): the wheel's shape and how wide a track it leaves. Null: 0.7 of its radius.
    /// </summary>
    public float? Width { get; init; }
    /// <summary>
    /// The tyre's width with the default for none given.
    /// </summary>
    public float TreadWidth => Width ?? Radius * 0.7f;
    /// <summary>
    /// How much of the vehicle's weight the wheel carries beside the others (each wheel's share is its own over their sum; all 1: the
    /// same each): what its spring, its brake and its tyre's hold are made for, and a driven one's part of the drive. A wheel that
    /// stands far from the centre of mass (a sidecar's) carries less, and with an even share its spring would lift its corner.
    /// </summary>
    public float Share { get; init; } = 1;
    /// <summary>
    /// Whether the wheel turns with the steering.
    /// </summary>
    public bool Steers { get; init; }
    /// <summary>
    /// Whether the drive power reaches this wheel.
    /// </summary>
    public bool Driven { get; init; }
    /// <summary>
    /// The power of a motor of its own (watts; 0: none, a <see cref="Driven"/> wheel takes its <see cref="Share"/> of the vehicle's drive). It is
    /// part of the vehicle's <see cref="VehiclePower.Watts"/>, not on top of it, and of what the vehicle has of that now the motor gives the same
    /// share; the driven wheels without one share the rest.
    /// </summary>
    public float Watts { get; init; }
    /// <summary>
    /// How far the wheel is folded up while another vehicle tows this one (units; 0: it stays down): a trailer's jockey wheel, which holds up its nose
    /// only while it stands alone. Folded, it touches nothing and the others and the hitch carry the vehicle.
    /// </summary>
    public float Folds { get; init; }
    /// <summary>
    /// The tyre's grip factor on top of the ground's (1: an ordinary tyre).
    /// </summary>
    public float Grip { get; init; } = 1;
    /// <summary>
    /// The wheel's mesh (its axle along the mesh's x, centred on its bounds), or null for none drawn.
    /// </summary>
    public string? Mesh { get; init; }
    /// <summary>
    /// The radius (X) and the width along its axle (Y) the <see cref="Mesh"/> was modelled at (units): it is then drawn scaled to the
    /// wheel's <see cref="Radius"/> and <see cref="TreadWidth"/>, so one mesh serves wheels of any size. Null: drawn as modelled. A
    /// <see cref="Track"/> unit (not a long belt) is scaled with it as a whole: its wheels, belt and links as modelled for that size.
    /// </summary>
    public Vector2? MeshSize { get; init; }
    /// <summary>
    /// The scale the <see cref="Mesh"/> is drawn at along its own axes (<see cref="MeshSize"/>).
    /// </summary>
    internal Vector3 MeshScale => MeshSize is { } size ? new Vector3(TreadWidth / size.Y, Radius / size.X, Radius / size.X) : Vector3.One;
    /// <summary>
    /// Whether the mesh is mirrored across its x (a wheel on the left side of a mesh made for the right).
    /// </summary>
    public bool Mirrored { get; init; }
    /// <summary>
    /// A track unit drawn in the wheel's place (null: a wheel): <see cref="Mesh"/> is then its frame, which steers and follows the suspension but
    /// does not roll. Drawn only: on the ground it is still a wheel of <see cref="Radius"/>, the height of its hub over its belt's sole.
    /// </summary>
    public TrackDefinition? Track { get; init; }
}
