using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The shape of a hull as the water sees it (<see cref="HullShape"/>): by default made over the body box, its keel along the box's bottom
/// and its sheer along its top, narrowed toward the bow and the stern and with its bottom rising to the chines; or a closed mesh of the
/// mod's own. Its displacement need not be the vehicle's: the water is taken as dense as floats the design mass at the hull's
/// <see cref="WaterHull.Draft"/>, so the shape gives the hull its stability, its waterline and how it meets the water, and the draft and the
/// mass how deep it floats.
/// </summary>
public sealed record HullForm
{
    /// <summary>
    /// How steeply the bottom rises from the keel to the chines (radians; 0: flat, a barge or a skiff; 0.2 to 0.4 a deep V that enters the
    /// waves softly).
    /// </summary>
    public float Deadrise { get; init; } = 10 * MathF.PI / 180;
    /// <summary>
    /// The share of the length from the bow over which the hull narrows to its stem (0: a box's blunt bow, a pontoon's; 0.3 a boat's; 0.5 a
    /// fine ship's).
    /// </summary>
    public float Entrance { get; init; } = 0.3f;
    /// <summary>
    /// How far its bottom rises at the stem over the entrance, as a share of the body box's height (a raked bow, a skiff's or a landing
    /// craft's: 0.5 and more; a ship's forefoot 0.1): a raked bow is lifted by the water it runs into.
    /// </summary>
    public float BowRise { get; init; } = 0.4f;
    /// <summary>
    /// The width of its transom as a share of its beam (1: square, a skiff's or a barge's; 0.5 a ship's finer stern).
    /// </summary>
    public float Transom { get; init; } = 0.9f;
    /// <summary>
    /// The height of its deck's edge along its length (null: the body box's top all along): points of the vehicle's space, each its z and its
    /// y, in order from the stern, joined by straight lines and held level past the first and the last. What stands over the box's top (a
    /// raised forecastle, a bow's flare) is the hull's reserve of buoyancy: give it where the drawn hull has it, or a bow driven into a wave
    /// finds nothing to lift it there and goes under.
    /// </summary>
    public IReadOnlyList<Vector2>? Sheer { get; init; }
    /// <summary>
    /// A closed mesh of the mod's own in the vehicle's space in place of the made one (null: made): its corners and its triangles, three indices
    /// each, wound counter-clockwise seen from outside. Keep its triangles no smaller than they need to be (a few hundred for a ship) and no
    /// larger than the shortest waves it should feel.
    /// </summary>
    public IReadOnlyList<Vector3>? Vertices { get; init; }
    public IReadOnlyList<int>? Triangles { get; init; }

    /// <summary>
    /// The height of <paramref name="sheer"/> at <paramref name="z"/>.
    /// </summary>
    internal static float Along(IReadOnlyList<Vector2> sheer, float z)
    {
        if (z <= sheer[0].X) return sheer[0].Y;
        for (int i = 1; i < sheer.Count; i++)
            if (z <= sheer[i].X) return sheer[i - 1].Y + (sheer[i].Y - sheer[i - 1].Y) * (z - sheer[i - 1].X) / (sheer[i].X - sheer[i - 1].X);

        return sheer[^1].Y;
    }

    internal string? Problem()
    {
        if (!(Deadrise >= 0 && Deadrise < MathF.PI / 3) || !(Entrance is >= 0 and <= 1) || !(BowRise is >= 0 and < 1) || !(Transom is > 0 and <= 1))
            return "A hull form's deadrise must lie from 0 to 60 degrees, its entrance from 0 to 1, its bow rise from 0 to under 1, and its transom over 0 and at most 1.";
        if (Sheer is { } sheer && (sheer.Count == 0 || sheer.Any(p => !(float.IsFinite(p.X) && float.IsFinite(p.Y)))
            || sheer.Zip(sheer.Skip(1)).Any(p => !(p.Second.X > p.First.X))))
            return "A hull form's sheer needs finite points in order from the stern.";
        if ((Vertices is null) != (Triangles is null)) return "A hull form's mesh needs both its vertices and its triangles.";
        if (Vertices is not null && HullShape.MeshProblem(Vertices, Triangles!) is { } problem) return problem;

        return null;
    }
}
