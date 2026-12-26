using System.Numerics;
using BepuPhysics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What keeps a walker up on its feet and what doesn't: the hold of its feet on the ground (<see cref="Hold"/>, <see cref="Slip"/>), and for
/// one that stands by itself (<see cref="WalkerStance"/>) the plane its feet stand on, its body over it and its weight between them
/// (<see cref="Lie"/>, <see cref="Borne"/>, <see cref="Tip"/>).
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
    /// <summary>
    /// How far under a hip the ground may lie for a leg that hangs to feel for it (a share of the leg's length).
    /// </summary>
    const float HangDepth = 2;
    const float LeastTall = 15;
    /// <summary>
    /// How far over the ground its belly is kept (units).
    /// </summary>
    const float BellyClear = 5;
    /// <summary>
    /// What sliding costs one that balances over its feet: the way slid that takes all its balance (units).
    /// </summary>
    const float SlideFall = 60;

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
    /// How deep a foot is drawn in the ground it digs into, on level ground and on the steepest it holds on (shares of its ankle's height), and the
    /// share of a step it comes out of it and goes into it in.
    /// </summary>
    const float SunkLevel = 0.15f, SunkSteep = 0.4f, SunkIn = 0.15f;

    /// <summary>
    /// How deep the foot of <paramref name="leg"/> is drawn in the ground (units). Only drawn: under the ground, its foot would be caught by it as it
    /// steps.
    /// </summary>
    public static float Sunk(VehicleDefinition d, LegDefinition leg, in LegState state)
    {
        if (!(d.Walker!.Dig > 0) || !state.Planted && !state.Swings) return 0;

        float gone = state.Planted ? 0 : Math.Clamp(state.Swung / MathF.Max(state.Lasts, ShortestSwing), 0, 1);
        float into = Smooth(MathF.Max(0, 1 - MathF.Min(gone, 1 - gone) / SunkIn));
        return into * Soft(state.Ground) * leg.Ankle * float.Lerp(SunkLevel, SunkSteep, MathF.Min(1, state.Slope.Length() / Hold(d, state.Ground)));
    }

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
    /// How much of their length its steps keep, standing as it does.
    /// </summary>
    static float Share(WalkerDefinition walker, WalkState walk) => WalkerStance.Stands(walker) ? walk.Stance.Share : 1;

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
    static float Lie(WalkerDefinition walker, WalkState walk, in Frame frame, in Ground under, float dt)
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
    /// How high the centre of mass of one that stands by itself is at least for its belly to clear the ground under it, where it is and where it
    /// will be in <see cref="LookAhead"/>: a crest between its feet is over the plane they stand on.
    /// </summary>
    static float Clear(Vehicle v, VehiclePhysics physics, in Frame frame, Vector2 forward)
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

    /// <summary>
    /// The height the legs of one that stands by itself carry its centre of mass at over the plane its feet stand on (<paramref name="plane"/>
    /// under it), as its stance and its gait have it, and the lowest and the highest those that stand let it.
    /// </summary>
    static (float Height, float Bottom, float Top) Borne(VehicleDefinition d, WalkState walk, in Frame frame, float plane, Vector2 forward, in Rhythm rhythm)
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
    /// Where a foot of leg <paramref name="i"/> of one that stands by itself has its place on the slope it lies along (as <see cref="Place"/>).
    /// </summary>
    static Vector3 Placed(VehicleDefinition d, WalkerDefinition walker, int i, WalkState walk, Vector3 centre, float yaw)
    {
        var place = Place(d, walker, i, centre, yaw);
        var put = WalkerStance.Put(walk.Stance, walk.Lies, new Vector2(place.X - centre.X, place.Z - centre.Z));
        return new Vector3(centre.X + put.X, centre.Y, centre.Z + put.Y);
    }

    /// <summary>
    /// The balance of one that stands by itself: a weight on its legs that tips as gravity has it out of what its feet span, those on the
    /// ground and those on their way down where they land. Its steps go after it (<see cref="WalkState.Stagger"/>); further out than one catches,
    /// or with no foot on the ground for a while, it falls. So its feet's bad footing by itself costs it nothing, and a side with no foot left
    /// on the ground goes down.
    /// </summary>
    static void Tip(WalkerDefinition walker, WalkState walk, in Frame frame, float plane, float dt)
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
