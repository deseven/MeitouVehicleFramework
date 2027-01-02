using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The world seen from above (<c>using static</c>).
/// </summary>
internal static class TopView
{
    /// <summary>
    /// The squared length under which a stretch has no direction.
    /// </summary>
    internal const float NoDirection = 1e-6f;

    internal static Vector2 Flat(Vector3 p) => new(p.X, p.Z);

    /// <summary>
    /// The way <paramref name="v"/>'s nose points (unit).
    /// </summary>
    internal static Vector2 Nose(Vehicle v) => Vector2.Normalize(Flat(v.Forward) + new Vector2(0, 1e-6f));

    /// <summary>
    /// The middles of the discs <paramref name="v"/>'s body closes to the others' searches: a row along its length, each as wide as the body.
    /// </summary>
    internal static List<Vector2> BodyDiscs(Vehicle v)
    {
        var size = v.Definition.Size;
        int count = Math.Max(1, (int)MathF.Ceiling(size.Z / size.X));
        var along = Flat(v.Forward);
        var discs = new List<Vector2>(count);
        for (int k = 0; k < count; k++)
        {
            float offset = count == 1 ? 0 : (k / (float)(count - 1) - 0.5f) * (size.Z - size.X);
            discs.Add(Flat(v.Position) + along * offset);
        }

        return discs;
    }
}
