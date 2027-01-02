using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a walker on four legs or more stands on a slope, by its geometry alone: its body along the slope, its feet put down the slope from their
/// places under it, so that they stay under its weight, and where its legs don't reach that far its body lower over them, and last with shorter
/// steps. With its feet left at their places its weight came to lie outside the lowest of them and it went over.
/// </summary>
internal static class WalkerStance
{
    /// <summary>
    /// A stance on a slope.
    /// </summary>
    /// <param name="Stand">How far its legs are stretched (a share of their length, as <see cref="WalkerDefinition.Stand"/>).</param>
    /// <param name="Over">How high its centre of mass is over the slope, square to it (units).</param>
    /// <param name="Shift">How far down the slope its feet are put from their places under its body (units along the slope).</param>
    /// <param name="Share">How much of their length its steps keep (a share, 1 on level ground).</param>
    /// <param name="Margin">How far inside its lowest feet's line its weight then lies (units along the slope; under 0: outside).</param>
    public readonly record struct Posture(float Stand, float Over, float Shift, float Share, float Margin);

    /// <summary>
    /// How much of the way from its stand to its deepest fold it goes down at most, and how much of its steps' length it keeps at least.
    /// </summary>
    const float MostCrouch = 0.9f, LeastStep = 0.4f;
    /// <summary>
    /// How far stretched a leg may stand at the end of its step (a share of its length), and how far inside its lowest feet's line it keeps
    /// its weight, if it can (a share of how far that line is from its middle on level ground).
    /// </summary>
    const float Stretch = 0.95f, Inside = 0.35f;
    const int Passes = 10;
    /// <summary>
    /// The slope under which it is level (rise per unit).
    /// </summary>
    const float Flat = 1e-3f;

    /// <summary>
    /// Whether <paramref name="walker"/> stands by itself, its weight between its feet, instead of balancing over them.
    /// </summary>
    public static bool Stands(WalkerDefinition walker) => walker.Legs.Count >= 4;

    /// <summary>
    /// The stance of <paramref name="d"/> on a slope of <paramref name="rise"/> (rise per unit toward its left and ahead of it).
    /// </summary>
    public static Posture On(VehicleDefinition d, Vector2 rise)
    {
        var walker = d.Walker!;
        float steep = rise.Length();
        if (steep < Flat) return At(d, walker, Vector2.UnitY, 0, 0, 0);

        var up = rise / steep;
        float edge = Edge(d, walker, -up), wanted = Inside * edge;
        var stance = At(d, walker, up, steep, edge, 0);
        if (stance.Margin >= wanted) return stance;

        // Lower and then with shorter steps, no more than it takes: its margin only grows with either.
        float low = 0, high = 1;
        for (int pass = 0; pass < Passes; pass++)
        {
            float mid = (low + high) / 2;
            if (At(d, walker, up, steep, edge, mid).Margin >= wanted) high = mid;
            else low = mid;
        }

        return At(d, walker, up, steep, edge, high);
    }

    /// <summary>
    /// The steepest slope <paramref name="d"/> stands on whichever way it faces, its weight inside its feet (rise over run).
    /// </summary>
    public static float Steepest(VehicleDefinition d)
    {
        const int Ways = 8;
        const float Most = 4;
        float low = 0, high = Most;
        for (int pass = 0; pass < Passes; pass++)
        {
            float mid = (low + high) / 2;
            bool holds = true;
            for (int k = 0; k < Ways && holds; k++)
            {
                float angle = MathF.Tau * k / Ways;
                var rise = new Vector2(MathF.Sin(angle), MathF.Cos(angle)) * mid;
                holds = On(d, rise).Margin > 0;
            }

            if (holds) low = mid;
            else high = mid;
        }

        return low;
    }

    /// <summary>
    /// Where a foot whose place under the body is <paramref name="place"/> (level, from the centre of mass) stands on a slope of
    /// <paramref name="rise"/> in <paramref name="stance"/> (level, from the centre of mass).
    /// </summary>
    public static Vector2 Put(in Posture stance, Vector2 rise, Vector2 place)
    {
        float steep = rise.Length();
        if (steep < Flat) return place;

        var up = rise / steep;
        float cos = 1 / MathF.Sqrt(1 + steep * steep), along = Vector2.Dot(place, up);
        return place + up * ((along - stance.Shift + stance.Over * steep) * cos - along);
    }

    /// <summary>
    /// The stance with <paramref name="effort"/> made to hold its weight inside its feet (0: none, its stand and its full step; to a half it
    /// goes down, from there its steps grow shorter).
    /// </summary>
    static Posture At(VehicleDefinition d, WalkerDefinition walker, Vector2 up, float steep, float edge, float effort)
    {
        float stand = float.Lerp(walker.Stand, walker.Fold, MostCrouch * MathF.Min(1, 2 * effort));
        float share = float.Lerp(1, LeastStep, MathF.Max(0, 2 * effort - 1)), room = walker.Travel(0) / 2 * share;
        float over = 0, give = float.MaxValue;
        foreach (var leg in walker.Legs)
        {
            float rise = walker.Rise(leg, stand), reach = Stretch * walker.Reach(leg), level = reach * reach - rise * rise;
            over += (d.CentreOfMass.Y - leg.Hip.Y + leg.Ankle + rise) / walker.Legs.Count;
            foreach (float step in (ReadOnlySpan<float>)[-room, room])
            {
                // How far down the slope the foot goes from the end of its step before its leg is out of length.
                var from = leg.Splay + new Vector2(0, step);
                float along = Vector2.Dot(from, up), left = along * along - from.LengthSquared() + level;
                give = MathF.Min(give, left > 0 ? MathF.Max(0, along + MathF.Sqrt(left)) : 0);
            }
        }

        float lies = over * steep, shift = MathF.Min(lies, give);
        return new Posture(stand, over, shift, share, edge + shift - lies);
    }

    /// <summary>
    /// How far toward <paramref name="way"/> (a unit vector: to its left and ahead) its feet's places reach from under its centre of mass
    /// (units): to the line between the outermost two it goes between.
    /// </summary>
    static float Edge(VehicleDefinition d, WalkerDefinition walker, Vector2 way)
    {
        float far = 0;
        var middle = new Vector2(d.CentreOfMass.X, d.CentreOfMass.Z);
        for (int i = 0; i < walker.Legs.Count; i++)
        {
            for (int k = 0; k < i; k++)
            {
                Vector2 a = Foot(walker.Legs[i]) - middle, side = Foot(walker.Legs[k]) - middle - a;
                float across = way.X * side.Y - way.Y * side.X;
                if (MathF.Abs(across) < 1e-3f) continue;

                float along = (a.X * side.Y - a.Y * side.X) / across, share = (a.X * way.Y - a.Y * way.X) / across;
                if (share is >= 0 and <= 1) far = MathF.Max(far, along);
            }
        }

        return far;

        Vector2 Foot(LegDefinition leg) => WalkerDynamics.Stood(walker, leg) is var at ? new Vector2(at.X, at.Z) : default;
    }
}
