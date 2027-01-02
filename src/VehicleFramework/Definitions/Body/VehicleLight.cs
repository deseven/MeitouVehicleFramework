using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A fixed lamp of a vehicle: a spot at <paramref name="Position"/> of the vehicle's space shining along
/// <paramref name="Direction"/>, drawn as the game's outdoor lamps are (only at night), while the vehicle's lights are on auto and its driver sits in
/// it. The defaults are a car's headlamp.
/// </summary>
/// <param name="Position">Where the light comes from, in the vehicle's space: a little ahead of the lamp's glass, so the lamp's own mesh casts
/// no shadow over it.</param>
/// <param name="Direction">The way it shines, in the vehicle's space (not normalised).</param>
public sealed record VehicleLight(Vector3 Position, Vector3 Direction)
{
    /// <summary>
    /// Its colour (each channel 0 to 1), as a LIGHT record's <c>diffuse</c>: a warm white.
    /// </summary>
    public Vector3 Colour { get; init; } = new(1, 0.92f, 0.75f);
    /// <summary>
    /// Its power, as a LIGHT record's <c>brightness</c> (the game's lamps: 0.2 to 1).
    /// </summary>
    public float Brightness { get; init; } = 0.8f;
    /// <summary>
    /// How far it reaches (units).
    /// </summary>
    public float Radius { get; init; } = 400;
    /// <summary>
    /// The full angles of its cone's bright core and of its edge (radians).
    /// </summary>
    public float Inner { get; init; } = 30 * MathF.PI / 180;
    public float Outer { get; init; } = 70 * MathF.PI / 180;
    /// <summary>
    /// How the light falls off from the core to the edge (1 linear, above 1 soft, below 1 hard).
    /// </summary>
    public float Falloff { get; init; } = 1;
    /// <summary>
    /// The electricity it draws while it shines, in the game's power units (a lamp building's <c>power output</c>, positive; 0: none,
    /// an oil lantern). A vehicle's lamps that draw any shine only while its engine supplies them (<see cref="VehicleElectrics"/>).
    /// </summary>
    public float Draw { get; init; }

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() =>
        !(Direction.LengthSquared() > 0) ? "A light needs a direction."
        : !(Draw >= 0) ? "A light's draw cannot be negative."
        : !(Radius > 0 && Brightness >= 0 && Falloff > 0) ? "A light needs a positive radius and falloff and no negative brightness."
        : !(Inner >= 0 && Outer > 0 && Inner <= Outer && Outer < MathF.PI) ? "A light's cones must be between 0 and 180 degrees, its core inside its edge."
        : null;
}

/// <summary>
/// A navigation light of a vehicle (a ship's red and green sidelights, its white masthead or stern light, an aircraft's wing lights): a
/// coloured glow shining at night while anybody is aboard (a seat or the deck), seen only within its arc (<see cref="Facing"/>,
/// <see cref="Arc"/>; all round without one). It lights nothing round it (decided by the user: a real light coloured the deck). It is display only
/// (decided by the user): it draws no electricity, ignores the lights row, and neither the save nor the state hash knows it. <see cref="PortSide"/>,
/// <see cref="StarboardSide"/>, <see cref="Masthead"/> and <see cref="Stern"/> make the convention's lights of a power-driven vessel.
/// </summary>
/// <param name="Position">Where it shines from, in the vehicle's space: just outside its lens, so the lantern's own mesh hides no glow.</param>
/// <param name="Colour">Its colour (each channel 0 to 1): <see cref="Port"/>, <see cref="Starboard"/>, <see cref="White"/> or any other.</param>
public sealed record NavigationLight(Vector3 Position, Vector3 Colour)
{
    /// <summary>
    /// The convention's colours: red on the port side (the vehicle's left, +x), green on starboard (-x), white for a masthead or a stern light.
    /// The white is dimmed to about the green's brightness to the eye, or it outshone the sidelights.
    /// </summary>
    public static readonly Vector3 Port = new(1, 0.1f, 0.06f), Starboard = new(0.1f, 1, 0.35f), White = new(0.62f, 0.6f, 0.54f);
    /// <summary>
    /// The arcs (full angles, radians), each the convention's and <see cref="Relaxed"/> more, half of it past each edge (decided by the
    /// user: cut off exactly, a light went out too soon for the eye): the convention's are a sidelight's from dead ahead to 22.5 degrees
    /// abaft the beam on its side, a masthead light's 225 degrees round ahead, a stern light's the 135 degrees round astern the sidelights
    /// leave. So both sidelights show from nearly ahead, and a sidelight and the stern light on the quarter.
    /// </summary>
    public const float Relaxed = 30 * MathF.PI / 180;
    public const float SideArc = 112.5f * MathF.PI / 180 + Relaxed, MastheadArc = 225 * MathF.PI / 180 + Relaxed, SternArc = 135 * MathF.PI / 180 + Relaxed;
    /// <summary>
    /// The width of an arc's edge (radians), over which its glow fades out: a real lantern's cut-off.
    /// </summary>
    public const float ArcEdge = 5 * MathF.PI / 180;
    /// <summary>
    /// Its glow's size (units) and strength (a multiple of its colour, up to the engine's <c>ModEffects.MaxTint</c> of 4).
    /// </summary>
    public float GlowSize { get; init; } = 3.5f;
    public float Glow { get; init; } = 1.5f;
    /// <summary>
    /// The middle of its arc, a way in the vehicle's space (its height is ignored); null: seen all round.
    /// </summary>
    public Vector3? Facing { get; init; }
    /// <summary>
    /// Its arc's full angle round <see cref="Facing"/> (radians; a full turn or more: all round).
    /// </summary>
    public float Arc { get; init; } = MathF.Tau;

    /// <summary>
    /// A red sidelight on the port side (+x) at <paramref name="at"/>.
    /// </summary>
    public static NavigationLight PortSide(Vector3 at) => new(at, Port) { Facing = Off((SideArc - Relaxed) / 2), Arc = SideArc };
    /// <summary>
    /// A green sidelight on the starboard side (-x) at <paramref name="at"/>.
    /// </summary>
    public static NavigationLight StarboardSide(Vector3 at) => new(at, Starboard) { Facing = Off(-(SideArc - Relaxed) / 2), Arc = SideArc };
    /// <summary>
    /// A white masthead light at <paramref name="at"/>, shining ahead.
    /// </summary>
    public static NavigationLight Masthead(Vector3 at) => new(at, White) { Facing = Vector3.UnitZ, Arc = MastheadArc };
    /// <summary>
    /// A white stern light at <paramref name="at"/>, shining astern.
    /// </summary>
    public static NavigationLight Stern(Vector3 at) => new(at, White) { Facing = -Vector3.UnitZ, Arc = SternArc };

    /// <summary>
    /// The way <paramref name="angle"/> (radians) off the bow toward +x.
    /// </summary>
    static Vector3 Off(float angle) => new(MathF.Sin(angle), 0, MathF.Cos(angle));

    /// <summary>
    /// How much of its glow is seen from <paramref name="toward"/> (the way from the light to the eye, in the vehicle's space; its height
    /// ignored): 1 inside its arc, 0 outside, eased over <see cref="ArcEdge"/> across its edge. All round, or seen from straight over or under it, 1.
    /// </summary>
    public float Seen(Vector3 toward)
    {
        if (Facing is not { } facing || Arc >= MathF.Tau) return 1;
        var flat = new Vector2(toward.X, toward.Z);
        var middle = new Vector2(facing.X, facing.Z);
        if (flat.LengthSquared() < 1e-12f || middle.LengthSquared() < 1e-12f) return 1;

        float off = MathF.Abs(MathF.Atan2(middle.X * flat.Y - middle.Y * flat.X, Vector2.Dot(middle, flat)));
        float t = Math.Clamp((Arc / 2 + ArcEdge / 2 - off) / ArcEdge, 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() =>
        !(Colour.X >= 0 && Colour.Y >= 0 && Colour.Z >= 0 && Colour.X <= 1 && Colour.Y <= 1 && Colour.Z <= 1) ? "A navigation light's colour must be 0 to 1 in each channel."
        : !(GlowSize > 0 && Glow is >= 0 and <= MaxGlow) ? "A navigation light needs a positive glow size and a glow from 0 to 4."
        : !(Arc > 0) ? "A navigation light's arc must be positive."
        : Facing is { } f && !(f.X * f.X + f.Z * f.Z > 0) ? "A navigation light's facing must point somewhere across the vehicle's level."
        : null;

    /// <summary>
    /// The most a glow is strengthened: the engine's largest effect tint.
    /// </summary>
    internal const float MaxGlow = 4;
}
