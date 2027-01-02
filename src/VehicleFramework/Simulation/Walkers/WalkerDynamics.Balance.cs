using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What keeps a walker up on its feet and what doesn't: its slide where they don't hold (<see cref="Slip"/>), and for one that stands by itself
/// (<see cref="WalkerStance"/>) the plane its feet stand on, its body over it and its weight between them (<see cref="Lie"/>, <see cref="Borne"/>,
/// <see cref="Tip"/>).
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// How hard the plane of its feet is held toward the ground's round it (units: as by points that far out, one a foot), and how fast its
    /// body comes to lie along it (per second).
    /// </summary>
    const float PlaneHold = 8, LieRate = 6;
    /// <summary>
    /// How fast its body eases into what its legs reach (per second of the gap), and the most they push it up and let it down by (units per
    /// second each second).
    /// </summary>
    const float ReachRate = 8, MostPush = 250, MostDrop = 150;
    /// <summary>
    /// How far its weight is out of what its feet span when no step catches it any more (a share of a leg's length; its speed that way
    /// counted in by the time it takes to fall) and how long it is so before it is down (seconds: it may still find a foothold), the least
    /// height it is counted to stand over them (units) and how long it is up with no foot on the ground (seconds).
    /// </summary>
    const float TipReach = 0.6f, TipSeconds = 0.2f, AloftSeconds = 0.4f;
    const float LeastTall = 15;
    /// <summary>
    /// What sliding costs one that balances over its feet: the way slid that takes all its balance (units).
    /// </summary>
    const float SlideFall = 60;

    /// <summary>
    /// <paramref name="slope"/> (world, along x and z) as a body heading <paramref name="forward"/> has it: toward its left and ahead.
    /// </summary>
    static Vector2 Turned(Vector2 slope, Vector2 forward) => new(slope.X * forward.Y - slope.Y * forward.X, Vector2.Dot(slope, forward));

    /// <summary>
    /// The slope (rise along x and z) something lies along whose up is <paramref name="up"/> (none for one on its side).
    /// </summary>
    internal static Vector2 Slope(Vector3 up) => up.Y > 0.1f ? new Vector2(-up.X / up.Y, -up.Z / up.Y) : Vector2.Zero;

    /// <summary>
    /// Its slide down the ground its feet stand on, for this step: down it where it is steeper than they hold (<see cref="Hold"/>), all of them
    /// together, and held back as hard as they do hold. One that balances over its feet loses its balance by it.
    /// </summary>
    static void Slip(Vehicle v, WalkerDefinition walker, WalkState walk, float dt)
    {
        var pull = Vector2.Zero;
        float held = 0;
        int standing = 0;
        foreach (var leg in walk.Legs)
        {
            if (!leg.Planted) continue;

            // Of its weight along the slope and square to it, what is level.
            float level = 1 / (1 + leg.Slope.LengthSquared());
            (pull, held, standing) = (pull - leg.Slope * level, held + Hold(v.Definition, leg.Ground) * level, standing + 1);
        }

        if (standing == 0) return;

        float gravity = VehiclePhysics.Gravity / standing * dt;
        var slide = walk.Slide + pull * gravity;
        float fast = slide.Length(), stops = held * gravity;
        walk.Slide = fast <= stops ? Vector2.Zero : slide * (1 - stops / fast);
        if (!WalkerStance.Stands(walker)) Disturb(walk, walk.Slide.Length() * dt / SlideFall, walk.Slide, Drain.Slide);
    }

    /// <summary>
    /// The plane its feet stand on (its height under the centre of mass): through where they stand, and for one in the air a point that goes
    /// with it from where it left to where it comes down, so that nothing jumps as it leaves or lands. Its body comes to lie along it
    /// (<see cref="WalkState.Lies"/>).
    /// </summary>
    static float Lie(WalkerDefinition walker, WalkState walk, in BodyFrame frame, in Ground under, float dt)
    {
        var centre = frame.Pose.Position;
        var plane = new GroundPlane();
        bool any = false;
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var state = walk.Legs[i];
            var at = state.Foot;
            if (!state.Planted)
            {
                if (walk.Aims[i] is not { } aim) continue;

                // One that hangs: the ground at its place, toward which its body comes down until it reaches it. One that steps left the ground
                // with its heel lifted: its middle was that much over it.
                var from = state.From - Vector3.UnitY * (MathF.Sin(state.Push) * walker.Legs[i].Sole.Y / 2);
                at = state.Swings ? Vector3.Lerp(from, aim, Smooth(Math.Clamp(state.Swung / MathF.Max(state.Lasts, ShortestSwing), 0, 1))) : aim;
            }

            plane.Add(new Vector2(at.X - centre.X, at.Z - centre.Z), at.Y - centre.Y);
            any = true;
        }

        if (!any) return under.Middle;

        var (grade, height, _) = plane.Fit(under.Grade, PlaneHold);
        walk.Lies = Vector2.Lerp(walk.Lies, grade, 1 - MathF.Exp(-LieRate * dt));
        return height + centre.Y;
    }

    /// <summary>
    /// The height the legs of one that stands by itself carry its centre of mass at over the plane its feet stand on (<paramref name="plane"/>
    /// under it), as its stance and its gait have it, and the lowest and the highest those that stand let it.
    /// </summary>
    static (float Height, float Bottom, float Top) Borne(VehicleDefinition d, WalkState walk, in BodyFrame frame, float plane, Vector2 forward, in Rhythm rhythm)
    {
        var walker = d.Walker!;
        var stance = walk.Stance;
        var centre = frame.Pose.Position;
        float give = float.MinValue, bottom = float.MinValue, top = float.MaxValue, half = MathF.Max(1, walker.Travel(rhythm.Run) * stance.Share / 2);
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var state = walk.Legs[i];
            if (!state.Planted) continue;

            var leg = walker.Legs[i];
            Vector3 ankle = Ankle(leg, state), flat = Ankle(leg, state with { Push = 0 }), hip = frame.World(leg.Hip);
            float reach = walker.Reach(leg), level = Flat(hip - ankle).LengthSquared(), over = hip.Y - centre.Y, folded = LeastFold * walker.Fold * reach;
            float height = MathF.Sqrt(MathF.Max(0, reach * reach - level));
            top = MathF.Min(top, ankle.Y + height - over);
            // Let down no further than its leg folds under it. A foot beside its hip or over it (up a steep slope) only holds it from sinking
            // past the leg's length: taken for one under it, it lifted the body off the slope and off its other feet.
            bottom = MathF.Max(bottom, (hip.Y > ankle.Y ? ankle.Y + MathF.Sqrt(MathF.Max(0, folded * folded - level)) : ankle.Y - height) - over);
            // Walking it dips as far as the foot is ahead of its place or behind it; running it gives in the middle of the stance.
            var off = Flat(Placed(d, walker, i, walk, centre, frame.Yaw) - state.Foot);
            float u = (off.X * forward.X + off.Z * forward.Y) / half;
            // A foot pushing off lifts the body walking; running, its leg gives instead (the body bounced at every step).
            give = MathF.Max(give, (ankle.Y - flat.Y) * (1 - rhythm.Run) + Given(leg, MathF.Min(u * u, 1), rhythm));
        }

        // In the air between two steps as it left the ground and lands: taken as standing, it was pushed up with no foot down.
        if (give == float.MinValue)
            foreach (var leg in walker.Legs) give = MathF.Max(give, Given(leg, 1, rhythm));

        return (plane + stance.Over * MathF.Sqrt(1 + walk.Lies.LengthSquared()) + give, bottom, top);

        float Given(LegDefinition leg, float near, in Rhythm rhythm)
        {
            float stands = walker.Rise(leg, stance.Stand), walking = stands * (1 - WalkDip * near);
            float running = walker.Rise(leg, stance.Stand - WalkerDefinition.RunCrouch) * (1 - RunSquash * (1 - rhythm.Leaps) * (1 - near));
            return float.Lerp(walking, running, rhythm.Run) - stands;
        }
    }

    /// <summary>
    /// The balance of one that stands by itself: a weight on its legs that tips as gravity has it out of what its feet span, those on the
    /// ground and those on their way down where they land. Its steps go after it (<see cref="WalkState.Stagger"/>); further out than one catches,
    /// or with no foot on the ground for a while, it falls. So its feet's bad footing by itself costs it nothing, and a side with no foot left
    /// on the ground goes down.
    /// </summary>
    static void Tip(WalkerDefinition walker, WalkState walk, in BodyFrame frame, float plane, float dt)
    {
        for (int i = 0; i < walk.Legs.Length; i++)
            if (!walk.Legs[i].Planted && !walk.Legs[i].Swings) walk.Aims[i] = null;
        Soles(walker, walk, frame);
        var centre = new Vector2(frame.Pose.Position.X, frame.Pose.Position.Z);
        walk.Aloft = Support.Count == 0 ? walk.Aloft + dt : 0;
        if (Support.Count == 0)
        {
            if (walk.Aloft > AloftSeconds) Disturb(walk, 1, Level(frame.Velocity.Linear), Drain.Tip);
            return;
        }

        var out_ = centre - Support.Nearest(centre);
        float far = out_.Length();
        if (far <= 0) return;

        float quick = VehiclePhysics.Gravity / MathF.Max(LeastTall, frame.Pose.Position.Y - plane);
        walk.Stagger += out_ * (quick * dt);
        // What it falls on at, its speed that way counted in.
        float going = MathF.Max(0, Vector2.Dot(walk.Stagger, out_) / far);
        if (far + going / MathF.Sqrt(quick) > TipReach * walker.Reach(walker.Legs[0])) Disturb(walk, dt / TipSeconds, out_, Drain.Tip);
    }
}
