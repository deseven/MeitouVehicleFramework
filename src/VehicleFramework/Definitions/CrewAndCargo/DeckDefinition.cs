using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The deck characters stand and walk on: a rectangle of the vehicle's space at <see cref="Height"/>, fenced round but
/// for the ramps' gaps, with raised parts of its own (<see cref="Levels"/>). Body boxes standing on it (a cabin) are kept clear.
/// </summary>
/// <param name="Min">The rectangle's least x and z (units).</param>
/// <param name="Max">The rectangle's greatest x and z (units).</param>
/// <param name="Height">The deck's height in the vehicle's space (where feet go).</param>
public sealed record DeckDefinition(Vector2 Min, Vector2 Max, float Height)
{
    /// <summary>
    /// The tilt (radians from upright) past which everyone on the closed deck is knocked out and thrown.
    /// </summary>
    public float TiltLimit { get; init; } = 0.4f;
    /// <summary>
    /// How long those the tilt throws stay knocked out at least (seconds).
    /// </summary>
    public float KnockOutSeconds { get; init; } = 20;

    /// <summary>
    /// Pockets out of the deck's sides at its height: rectangles of x and z (Min, Max) each touching the rectangle's
    /// left (its Max.X its Min.X) or right side (its Min.X its Max.X); the side's fence opens onto each, and each is fenced round.
    /// </summary>
    public IReadOnlyList<DeckArea> Pockets { get; init; } = [];

    /// <summary>
    /// Whether the point <paramref name="local"/> of the vehicle's space stands on the deck: within its rectangle or one of its pockets and within
    /// <paramref name="reach"/> of its height.
    /// </summary>
    public bool Holds(Vector3 local, float reach = 6) => FloorAt(new Vector2(local.X, local.Z)) is { } floor && MathF.Abs(local.Y - floor) <= reach;

    /// <summary>
    /// The deck's raised parts and the slopes up to them (empty: one flat deck at <see cref="Height"/>). Each replaces the floor under it (a later
    /// one the earlier ones); together with the rectangle and the pockets they are the deck. A vehicle ordered onto a raised part drives up the
    /// slope when it fits there (<see cref="VehicleDeckRoutes"/>).
    /// </summary>
    public IReadOnlyList<DeckLevel> Levels { get; init; } = [];
    /// <summary>
    /// The largest step between neighbouring floors walked and driven over without a rail (units).
    /// </summary>
    public float Step { get; init; } = 3;

    /// <summary>
    /// The floor's height at the point (x, z) of the vehicle's space: the last level holding it, else <see cref="Height"/> in the rectangle or a
    /// pocket; null off the deck.
    /// </summary>
    public float? FloorAt(Vector2 xz)
    {
        for (int i = Levels.Count - 1; i >= 0; i--)
            if (Levels[i].Contains(xz)) return Levels[i].HeightAt(xz.Y);

        return new DeckArea(Min, Max).Holds(xz) || Pockets.Any(p => p.Holds(xz)) ? Height : null;
    }

    /// <summary>
    /// The floor's height at the point (x, z), or the main deck's height off it.
    /// </summary>
    internal float FloorOr(Vector2 xz) => FloorAt(xz) ?? Height;

    /// <summary>
    /// The least and greatest x and z of everything that is deck: the rectangle, its pockets and its levels.
    /// </summary>
    internal (Vector2 Min, Vector2 Max) Bounds()
    {
        var (min, max) = (Min, Max);
        foreach (var p in Pockets) (min, max) = (Vector2.Min(min, p.Min), Vector2.Max(max, p.Max));
        foreach (var l in Levels) (min, max) = (Vector2.Min(min, l.Min), Vector2.Max(max, l.Max));
        return (min, max);
    }

    /// <summary>
    /// The highest floor anywhere on the deck.
    /// </summary>
    internal float Top => Levels.Count == 0 ? Height : MathF.Max(Height, Levels.Max(l => MathF.Max(l.Aft, l.Fore)));

    /// <summary>
    /// Whether <paramref name="pocket"/> touches the rectangle's side: -1 its left, 1 its right, 0 neither.
    /// </summary>
    public int SideOf(DeckArea pocket) =>
        MathF.Abs(pocket.Max.X - Min.X) < 0.5f ? -1 : MathF.Abs(pocket.Min.X - Max.X) < 0.5f ? 1 : 0;
}

/// <summary>
/// A raised part of a deck (<see cref="DeckDefinition.Levels"/>): a rectangle of the vehicle's x and z whose floor rises evenly from its back
/// edge (<see cref="Aft"/>, at its least z) to its front edge (<see cref="Fore"/>; equal: flat). A slope up to a raised deck is a level too.
/// The vehicle's body under it is solid up to its floor.
/// </summary>
/// <param name="Min">Its least x and z (units).</param>
/// <param name="Max">Its greatest x and z (units).</param>
/// <param name="Aft">The floor's height at its back edge (the vehicle's space).</param>
/// <param name="Fore">The floor's height at its front edge.</param>
public sealed record DeckLevel(Vector2 Min, Vector2 Max, float Aft, float Fore)
{
    /// <summary>
    /// The floor's height at <paramref name="z"/> (clamped to the rectangle).
    /// </summary>
    public float HeightAt(float z) => Max.Y > Min.Y ? Aft + (Fore - Aft) * Math.Clamp((z - Min.Y) / (Max.Y - Min.Y), 0, 1) : Aft;

    /// <summary>
    /// Whether the point (x, z) lies in its rectangle.
    /// </summary>
    public bool Contains(Vector2 xz) => xz.X >= Min.X && xz.X <= Max.X && xz.Y >= Min.Y && xz.Y <= Max.Y;

    /// <summary>
    /// The floor's slope along z (radians; positive rises forward).
    /// </summary>
    public float Slope => MathF.Atan2(Fore - Aft, Max.Y - Min.Y);
}

/// <summary>
/// A rectangle of a vehicle's space in x and z (<see cref="DeckDefinition.Pockets"/>).
/// </summary>
/// <param name="Min">Its least x and z (units).</param>
/// <param name="Max">Its greatest x and z (units).</param>
public sealed record DeckArea(Vector2 Min, Vector2 Max)
{
    /// <summary>
    /// Whether the point (x, z) lies in it.
    /// </summary>
    public bool Holds(Vector2 at) => at.X >= Min.X && at.X <= Max.X && at.Y >= Min.Y && at.Y <= Max.Y;
}
