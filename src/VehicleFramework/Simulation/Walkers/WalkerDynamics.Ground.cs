using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The ground as a walker takes it: what lies round it and ahead of it (<see cref="Under"/>: the height its body stands at, the slope, a wall), how
/// much of a rise it still steps on (<see cref="Climbable"/>), and what its feet hold on (<see cref="Hold"/>).
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// How far ahead it takes the ground for its height (seconds of its motion: it goes down a slope before its feet do).
    /// </summary>
    const float LookAhead = 0.35f;
    const int DownSamples = 4;
    /// <summary>
    /// How much steeper than its legs take (<see cref="Steepest"/>) the ground may rise from where it stands before it is a wall, unless it is
    /// no higher than a step up (<see cref="StepUp"/>): no foot is put on it, its body is not lifted for it, and it stops short of it. Taken
    /// for ground, a cliff's top had its legs reach up the wall and it fell.
    /// </summary>
    const float WallOver = 1.1f;
    /// <summary>
    /// How far apart the ground ahead is looked at for a wall (units), and at how many places a lane.
    /// </summary>
    const float WallStep = 25;
    const int LeastWallLooks = 4, MostWallLooks = 12;
    /// <summary>
    /// How high over the ground it stands on (a share of its legs' reach) and how steep (rise per unit) what stops one driven by hand is.
    /// </summary>
    const float SheerOver = 0.75f, SheerFrom = 2;
    /// <summary>
    /// How far over the ground its belly is kept (units).
    /// </summary>
    const float BellyClear = 5;

    /// <summary>
    /// The feet's grip on the ground and what walking costs on it (as a tyre's rolling): a sole holds about as a tyre does on
    /// hard ground and better on soft, and walking costs much more than rolling.
    /// </summary>
    public static GroundResponse Feet { get; } = new(
    [
        new(0.22f, 0.65f),   // Sand
        new(0.14f, 0.8f),    // Grass
        new(0.1f, 0.9f),     // Concrete
        new(0.11f, 0.8f),    // Wood
        new(0.1f, 0.7f),     // Metal
        new(0.25f, 0.45f),   // Water
        new(0.15f, 0.7f),    // Mud
        new(0.15f, 0.6f),    // Snow (ash)
        new(0.12f, 0.8f),    // Dirt
    ]);

    /// <summary>
    /// The steepest <paramref name="type"/> of ground the feet of <paramref name="d"/> hold on (rise over run): by their grip and by how far its
    /// ankles lay its soles along it, and by what they dig into it (<see cref="WalkerDefinition.Dig"/>).
    /// </summary>
    internal static float Hold(VehicleDefinition d, GroundType type) =>
        MathF.Min(MathF.Tan(d.Walker!.AnkleTilt), (d.Ground ?? Feet)[type].Grip) + d.Walker.Dig * Soft(type);

    /// <summary>
    /// How well a foot digs into <paramref name="type"/> of ground (0: not at all, 1: as into earth).
    /// </summary>
    static float Soft(GroundType type) => type switch
    {
        GroundType.Dirt or GroundType.Grass or GroundType.Mud => 1,
        GroundType.Sand or GroundType.Snow or GroundType.Water => 0.5f,
        _ => 0,
    };

    /// <summary>
    /// The steepest ground <paramref name="d"/> walks on (rise over run): what its feet hold on dirt (<see cref="Hold"/>), and for one that stands
    /// by itself no steeper than its weight stays inside its feet on (<see cref="WalkerStance.Steepest"/>).
    /// </summary>
    internal static float Steepest(VehicleDefinition d) => s_steepest.GetValue(d, static d => new(
        WalkerStance.Stands(d.Walker!) ? MathF.Min(Hold(d, GroundType.Dirt), WalkerStance.Steepest(d)) : Hold(d, GroundType.Dirt))).Value;

    /// <summary>
    /// Worked out once for a definition.
    /// </summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VehicleDefinition, System.Runtime.CompilerServices.StrongBox<float>> s_steepest = [];

    /// <summary>
    /// The highest a walker steps up (units): from a leg stretched out to one folded as far as it stands on (<see cref="WalkerDefinition.Fold"/>).
    /// </summary>
    internal static float StepUp(WalkerDefinition walker) =>
        MathF.Max(walker.StepHeight, walker.Rise(walker.Legs[0], 1) - walker.Rise(walker.Legs[0], walker.Fold));

    /// <summary>
    /// The most the ground may rise over <paramref name="far"/> units from where a walker stands and still be stepped on.
    /// </summary>
    static float Climbable(VehicleDefinition d, float far) => MathF.Max(StepUp(d.Walker!), WallOver * Steepest(d) * far);

    /// <summary>
    /// The ground round the walker: the height its body stands at over it (its origin's, the mean of what each hip's place asks, there or
    /// where it will be in <see cref="LookAhead"/>, the lower) and its slope (level gradient: rise per unit along x and z), from what lies
    /// under its feet's places and half a stride ahead of them and behind (the plane through all of it: its rise from one point to another
    /// was any bump's there); how high that plane is under its middle and how far off it the ground lies (r.m.s.); and how steeply it goes
    /// down ahead; how low its centre of mass may be for its belly to clear what lies under it.
    /// </summary>
    readonly record struct Ground(float Height, Vector2 Grade, float Middle, float Rough, float Down, bool Wall, float Clear);

    static Ground Under(Vehicle v, WalkerDefinition walker, VehiclePhysics physics, in BodyFrame frame, Vector2 forward)
    {
        var centre = frame.Pose.Position;
        float fallback = frame.Origin.Y - VehicleFitting.Stance(v.Definition);
        float Top(Vector2 p) => physics.Floor(p.X, p.Y, centre.Y, v.Id.Value)?.Y ?? fallback;
        var c = new Vector2(centre.X, centre.Z);
        float here = Top(c);
        // What rises as a wall from where it stands counts no higher than ground it could step on.
        float At(Vector2 p) => MathF.Min(Top(p), here + Climbable(v.Definition, Vector2.Distance(p, c)));

        float yaw = MathF.Atan2(forward.X, forward.Y), height = 0, along = 1, across = 1;
        var plane = new GroundPlane();
        for (int i = 0; i < walker.Legs.Count; i++)
        {
            var leg = walker.Legs[i];
            var place = Place(v.Definition, walker, i, centre, yaw);
            var ahead = place + frame.Velocity.Linear * LookAhead;
            float at = At(new Vector2(place.X, place.Z)), lowest = MathF.Min(at, At(new Vector2(ahead.X, ahead.Z)));
            height += lowest + walker.HipHeight(leg) - leg.Hip.Y;
            float half = MathF.Max(1, walker.Stride(leg) / 2);
            along = MathF.Max(along, half);
            across = MathF.Max(across, MathF.Abs(leg.Hip.X));
            var from = new Vector2(place.X, place.Z) - c;
            plane.Add(from, at - here);
            plane.Add(from + forward * half, At(c + from + forward * half) - here);
            plane.Add(from - forward * half, At(c + from - forward * half) - here);
        }

        var side = new Vector2(forward.Y, -forward.X);
        var (grade, middle, rough) = plane.Fit(Vector2.Zero, 1);

        // How steeply the ground goes down the way it goes, at its steepest within as far ahead as it takes to slow down (0: not down).
        float going = Vector2.Dot(new Vector2(frame.Velocity.Linear.X, frame.Velocity.Linear.Z), forward);
        float far = along + going * going / (2 * v.Definition.Braking);
        float down = 0;
        for (int k = 1; k <= DownSamples; k++)
        {
            float reach = far * k / DownSamples;
            down = MathF.Max(down, (here - At(c + forward * (MathF.Sign(going) * reach))) / reach);
        }

        // A wall the way it walks or is asked to, in the lanes of its middle and its outer feet, within where it stops: from here, and from any
        // point on the way to the next (ground that steepens is no wall from its foot, and it was on it before it knew). By hand only what is
        // sheer, higher than its legs lift it and more than they step up is one: its feet have nowhere to go there. The way is its walk's, never
        // its body's own: that sways while it stands, and a wall ahead then held one that was asked to back away from it.
        bool wall = false, hand = v.Input.ByHand;
        float way = MathF.Sign(v.Walk!.Speed != 0 ? v.Walk.Speed : v.Input.Throttle), nose = v.Definition.Size.Z / 2, stops = nose + far + along;
        float lift = SheerOver * walker.Reach(walker.Legs[0]), step = StepUp(walker);
        int looks = Math.Clamp((int)(stops / WallStep), LeastWallLooks, MostWallLooks);
        Span<(float Gone, float Top)> seen = stackalloc (float, float)[MostWallLooks + 1];
        for (int lane = -1; lane <= 1 && way != 0 && !wall; lane++)
        {
            var from = c + side * (lane * across);
            seen[0] = (0, Top(from));
            for (int k = 1; k <= looks && !wall; k++)
            {
                float reach = nose + (stops - nose) * k / looks;
                var at = from + forward * (way * reach);
                // Nothing is known of what isn't built yet: a rock's wide faces may stand there already, with no ground round them.
                if (!physics.Tiles.Covered(new Vector3(at.X, 0, at.Y), 0)) break;

                float top = Top(at);
                seen[k] = (reach, top);
                wall = hand ? top - here > lift && Sheer(seen[..(k + 1)], step)
                    : top > seen[0].Top + Climbable(v.Definition, reach) || top > seen[k - 1].Top + Climbable(v.Definition, reach - seen[k - 1].Gone);
            }
        }

        return new Ground(height / walker.Legs.Count, grade, here + middle, rough, down, wall, Clear(v, physics, frame, forward));
    }

    /// <summary>
    /// Whether the last place <paramref name="seen"/> along a lane rises sheer from the one before it, at the top of something sheer that is higher
    /// than <paramref name="step"/> from its foot. Without the second, a stone of 3 m up a slope was a wall to a base on legs of 23 m.
    /// </summary>
    static bool Sheer(ReadOnlySpan<(float Gone, float Top)> seen, float step)
    {
        var (gone, top) = seen[^1];
        if (top - seen[^2].Top <= SheerFrom * (gone - seen[^2].Gone)) return false;

        foreach (var (before, foot) in seen[..^1])
            if (top - foot > MathF.Max(step, SheerFrom * (gone - before))) return true;

        return false;
    }

    /// <summary>
    /// How high the centre of mass of one that stands by itself is at least for its belly to clear the ground under it, where it is and where it
    /// will be in <see cref="LookAhead"/>: a crest between its feet is over the plane they stand on.
    /// </summary>
    static float Clear(Vehicle v, VehiclePhysics physics, in BodyFrame frame, Vector2 forward)
    {
        var (d, walk) = (v.Definition, v.Walk!);
        if (!WalkerStance.Stands(d.Walker!)) return float.MinValue;

        float lowest = -d.Size.Y / 2;
        foreach (var box in d.Boxes) lowest = MathF.Min(lowest, box.Centre.Y - box.Size.Y / 2);
        var centre = frame.Pose.Position;
        float belly = (d.CentreOfMass.Y - lowest) * MathF.Sqrt(1 + walk.Lies.LengthSquared()) + BellyClear, need = float.MinValue;
        var level = new Vector2(centre.X, centre.Z);
        var side = new Vector2(forward.Y, -forward.X);
        var going = new Vector2(frame.Velocity.Linear.X, frame.Velocity.Linear.Z) * LookAhead;
        for (int k = 0; k < 10; k++)
        {
            var off = (k % 5) switch
            {
                0 => Vector2.Zero,
                1 => forward * (d.Size.Z / 2),
                2 => forward * (-d.Size.Z / 2),
                3 => side * (d.Size.X / 2),
                _ => side * (-d.Size.X / 2),
            };
            if (k >= 5) off += going;
            var at = level + off;
            if (physics.Floor(at.X, at.Y, centre.Y, v.Id.Value) is { } under) need = MathF.Max(need, under.Y + belly - Vector2.Dot(walk.Lies, off));
        }

        return need;
    }
}
