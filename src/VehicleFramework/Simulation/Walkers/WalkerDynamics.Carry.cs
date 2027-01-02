using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a walking walker's body is carried on its legs: its height, its sway and its attitude, each step's velocity (<see cref="Carry"/>).
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// Put somewhere with no foot standing: how fast the body is brought to its height (per second of the gap) and the fastest it rises and
    /// sinks to it (units per second). Any time: the deepest a standing foot pulls it under the ground's height (a share of its standing
    /// height), and the fastest its legs move it up or down (units per second).
    /// </summary>
    const float HeightRate = 14, MostRise = 60, MostSink = 80, MostCrouch = 0.25f, MostBounce = 300;
    /// <summary>
    /// The body rides its legs as a mass on springs, bouncing once or so a step: the springs' damping (a share of critical; that of a run whose
    /// steps leap, which has its bounce from the leap; the attitude's own), the shortest and longest a bounce takes (seconds, its legs' rhythm
    /// between) and how fast a surge dies away (per second).
    /// </summary>
    const float BounceDamping = 0.35f, LeapDamping = 0.7f, RockDamping = 0.45f, QuickestBounce = 0.3f, SlowestBounce = 1, SurgeFade = 6;
    /// <summary>
    /// How a standing leg carries the body (shares of its standing height): walking, it rides over the foot and dips as far as the foot
    /// is ahead or behind at most; running, it gives under the body in the middle of its stance as a spring (leaping, by what it lands with:
    /// <see cref="Leap"/>).
    /// </summary>
    const float WalkDip = 0.07f, RunSquash = 0.02f;
    /// <summary>
    /// How far the body sways sideways over its standing foot (a share of its hips' spread, walking and running fully) and how far it
    /// rolls with it (radians).
    /// </summary>
    const float WalkSway = 0.2f, RunSway = 0.08f, SwayRoll = 0.04f;
    /// <summary>
    /// How far a leg pushing off rolls the body and leans it forward over itself (radians per radian of push).
    /// </summary>
    const float PushRoll = 0.06f, PushPitch = 0.06f;
    /// <summary>
    /// Running: how far it leans into the run (radians). Kept small, as <see cref="RunKick"/>: running as a person sprints, its legs folded up
    /// behind and its body thrown about, a heavy machine looked frantic.
    /// </summary>
    const float RunLean = 0.1f;
    /// <summary>
    /// The least rate its attitude springs back at (radians per second per radian of the gap), and the share of the ground's slope it takes along and
    /// across.
    /// </summary>
    const float AttitudeRate = 8, PitchShare = 0.85f, RollShare = 0.6f;
    /// <summary>
    /// Holding its balance on a slope along its heading: how far its body stands out over its feet toward the hill (a share of its hips'
    /// height per unit of grade) and leans into it (radians per unit of grade: nose down going up, up going down), and the steepest grade
    /// it does so for.
    /// </summary>
    const float HillShift = 0.35f, HillLean = 0.5f, MostHill = 0.6f;
    /// <summary>
    /// How far it leans with its stagger (radians per unit per second) and with its speeding up and its turns (radians per unit per second
    /// each second), and the most it leans by them.
    /// </summary>
    const float StaggerLean = 0.006f, PullLean = 0.0025f, MostLean = 0.35f;
    /// <summary>
    /// How far it leans the way it was thrown with all its balance lost (radians; by the square of what it lost).
    /// </summary>
    const float ReelLean = 0.12f;

    /// <summary>
    /// The body's velocity for this step. Level as planned (with its surge), and swaying over its standing foot. Up or down sprung on its
    /// standing legs toward the height they carry it at (<see cref="Carried"/>) and kicked by its feet pushing off and landing, no higher
    /// than they and its stepping feet reach (<paramref name="highest"/>) and no deeper than <see cref="MostCrouch"/> under the ground;
    /// with both feet up running, it flies the flight its rhythm gives; with none standing otherwise (just put somewhere), over the ground.
    /// Sprung toward an attitude that follows the ground and leans with its stagger, its speeding up (<paramref name="pulled"/>, units per
    /// second each second), its turn, its run, its sway and into a slope along its heading, and rocked by its feet. Gravity and the
    /// angular damping the step will take are given back in advance: its fall in the air is reckoned here.
    /// </summary>
    static void Carry(Vehicle v, WalkerDefinition walker, WalkState walk, BodyReference body, in BodyFrame frame, in Ground under, float plane, float highest,
        float pulled, float dt)
    {
        var d = v.Definition;
        bool stands = WalkerStance.Stands(walker);
        var rhythm = Rhythm.Of(v, walker, walk);
        float run = rhythm.Run, deepest = under.Height - MostCrouch * VehicleFitting.Stance(d);
        var forward = Level(frame.Forward);
        var along = new Vector3(forward.X, 0, forward.Y);
        var across = Vector3.Transform(Vector3.UnitX, frame.Pose.Orientation) with { Y = 0 };
        across = across.LengthSquared() > 1e-8f ? Vector3.Normalize(across) : Vector3.Cross(Vector3.UnitY, along);

        // The legs that stand carry it as high as the highest of them asks (a foot pushing off lifts it), as far as all of them reach;
        // a pushing leg lifts its own side.
        float height = float.MinValue, reached = float.MaxValue, rolled = 0, pushed = 0, folded = float.MinValue;
        bool standing = false, stepping = false;
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var state = walk.Legs[i];
            stepping |= state.Swings;
            if (!state.Planted) continue;

            standing = true;
            var (wanted, most) = Carried(walker, i, state, frame, forward, rhythm);
            (height, reached) = (MathF.Max(height, wanted), MathF.Min(reached, most));
            // No lower over a standing foot than its knee bends: let down after ground that falls away, it sat down on an edge with
            // a leg stretched out behind it. A foot that then does not reach the ground does not, and it falls.
            var limb = walker.Legs[i];
            // By the hip as the body has it: pitched down a slope, its hind hips are higher over the origin than its fore ones.
            folded = MathF.Max(folded, Ankle(limb, state).Y + walker.Rise(limb, walker.Fold) - (frame.World(limb.Hip).Y - frame.Origin.Y));
            rolled -= MathF.Sign(walker.Legs[i].Hip.X) * state.Push * PushRoll;
            pushed += state.Push * PushPitch;
        }

        deepest = MathF.Max(deepest, folded);
        float ceiling = MathF.Max(highest, deepest);
        height = MathF.Max(MathF.Min(MathF.Max(MathF.Min(height, reached), deepest), ceiling), folded);
        bool flying = !standing && stepping && run > 0;
        if (!standing) height = MathF.Min(under.Height - WalkerDefinition.RunCrouch * run * walker.Reach(walker.Legs[0]), ceiling);

        // Sprung on its legs: pulled toward the height they ask with the ground's rise under it, kicked by its feet, never past what they
        // reach. From the rise its legs gave it, not what it has: a body touching the ground lost it every step and could only crawl up.
        float offset = Vector3.Transform(d.CentreOfMass, frame.Pose.Orientation).Y, y = frame.Pose.Position.Y;
        float omega = Bounce(rhythm), rise;
        // In the air it flies as a thrown body does, the flight its rhythm gives (taken off as the last step started) and no other: taking
        // the rise it left the ground with, a stretched leg's pull down sent it into the ground.
        var leap = Leap.At(rhythm, walk.Phase);
        if (!standing && !flying) rise = Math.Clamp((height + offset - y) * HeightRate, -MostSink, MostRise);
        else if (stands)
        {
            // Over the plane its feet stand on, which moves smoothly. What its legs reach it eases into and is not stopped at: with six feet on
            // rough ground one of them or another held its body at every other step, and it shook.
            var (asked, bottom, top) = Borne(d, walk, frame, plane, forward, rhythm);
            asked = MathF.Max(asked, under.Clear);
            float now = walk.Lift, follows = Vector2.Dot(walk.Lies, new Vector2(frame.Velocity.Linear.X, frame.Velocity.Linear.Z));
            float sprung = now + Sprung(rhythm, asked - y, follows - now, leap) * dt + walk.KickUp;
            float most = follows + leap.Rise + ReachRate * (MathF.Min(top, highest == float.MaxValue ? highest : highest + offset) - y);
            float least = follows + leap.Rise + ReachRate * (bottom - y);
            rise = walk.Lift = Math.Clamp(MathF.Max(MathF.Min(sprung, most), least), now + (MathF.Min(leap.Pull, 0) - MostDrop) * dt, now + (MathF.Max(leap.Pull, 0) + MostPush) * dt);
        }
        else if (flying)
        {
            float now = walk.Lift, follows = Vector2.Dot(under.Grade, new Vector2(frame.Velocity.Linear.X, frame.Velocity.Linear.Z));
            rise = now + Sprung(rhythm, height + offset - y, follows - now, leap) * dt;
        }
        else
        {
            var level = new Vector2(frame.Velocity.Linear.X, frame.Velocity.Linear.Z);
            float now = walk.Lift, follows = Vector2.Dot(under.Grade, level);
            // Pushed no harder than its legs do it: up a slope, held low by the leg behind it, it was thrown up as the next one landed.
            float sprung = now + MathF.Min(Sprung(rhythm, height + offset - y, follows - now, leap), MathF.Max(leap.Pull, 0) + MostPush) * dt + walk.KickUp;
            float top = MathF.Max(MathF.Min(reached, ceiling), folded), bottom = MathF.Min(deepest, top);
            rise = Math.Clamp(sprung, (bottom + offset - y) / dt, (top + offset - y) / dt);
            // Held by a limit, the spring keeps its own speed but no more than toward it: it neither plunges on past it nor winds up.
            walk.Lift = Math.Clamp(sprung, MathF.Min(rise, 0), MathF.Max(rise, 0));
        }

        rise = Math.Clamp(rise, -MostBounce, MostBounce);
        if (!standing) walk.Lift = rise;
        walk.KickUp = 0;

        // Over the foot that stands through this step, out and back as the step goes.
        var (sway, swaying) = Sway(walker, walk, rhythm);
        var linear = frame.Velocity.Linear with { Y = rise } + across * swaying;

        float turn = frame.Velocity.Angular.Y;
        var pull = along * pulled + Vector3.Cross(Vector3.UnitY * turn, along * walk.Speed);
        var lean = new Vector3(walk.Stagger.X, 0, walk.Stagger.Y) * StaggerLean + (pull * PullLean + along * (MathF.Sign(walk.Speed) * run * RunLean)) * walker.Lean;
        if (lean.Length() > MostLean) lean *= MostLean / lean.Length();
        // Losing its balance, it reels the way it was thrown.
        lean += new Vector3(walk.Toward.X, 0, walk.Toward.Y) * (ReelLean * MathF.Min(walk.Balance * walk.Balance, 1));
        lean += (across * (sway * SwayRoll + rolled) + along * (MathF.Sign(walk.Speed) * pushed)) * walker.Lean;
        float rising = Vector2.Dot(under.Grade, forward), tilting = Vector2.Dot(under.Grade, new Vector2(across.X, across.Z));
        // On legs fore and aft its body lies along the slope: held nearer level, its fore feet did not reach the ground going down.
        bool long_ = walker.ForeAndAft;
        if (!long_) lean += along * (Math.Clamp(rising, -MostHill, MostHill) * HillLean);
        var up = Vector3.Normalize(stands ? new Vector3(-walk.Lies.X, 1, -walk.Lies.Y) + lean
            : Vector3.UnitY - along * (rising * (long_ ? 1 : PitchShare)) - across * (tilting * RollShare) + lean);

        // Its attitude springs toward that, rocked by its feet.
        float rock = MathF.Max(omega, AttitudeRate);
        var rocking = walk.Rocking + (Vector3.Cross(frame.Up, up) * (rock * rock) - walk.Rocking * (2 * RockDamping * rock)) * dt + walk.KickSpin;
        (walk.Rocking, walk.KickSpin) = (rocking with { Y = 0 }, Vector3.Zero);
        var angular = walk.Rocking + Vector3.UnitY * turn;

        walk.Set = linear;
        walk.Own = linear - frame.Velocity.Linear + along * walk.Surge;
        float lift = VehiclePhysics.Gravity * dt;
        body.Velocity = new BodyVelocity(linear + Vector3.UnitY * lift, angular * (1 + VehiclePhysics.AngularDamping * dt));
        body.Awake = true;
    }

    /// <summary>
    /// How hard the body is pulled up (units per second each second) toward a height <paramref name="off"/> over it and a rise
    /// <paramref name="slow"/> over its own, going as <paramref name="leap"/> has it meanwhile.
    /// </summary>
    static float Sprung(in Rhythm rhythm, float off, float slow, in Leap leap)
    {
        float omega = Bounce(rhythm);
        return leap.Pull + omega * omega * (off + leap.Height) + 2 * float.Lerp(BounceDamping, LeapDamping, rhythm.Leaps) * omega * (slow + leap.Rise);
    }

    /// <summary>
    /// The height a standing leg <paramref name="i"/> carries the body's origin at: walking, over its foot at its standing height, lower
    /// the further the foot is ahead or behind (<see cref="WalkDip"/>); running, lower and giving in the middle of the stance
    /// (<see cref="RunSquash"/>); and the highest it reaches (both the body's origin's heights).
    /// </summary>
    static (float Wanted, float Most) Carried(WalkerDefinition walker, int i, in LegState state, in BodyFrame frame, Vector2 forward, in Rhythm rhythm)
    {
        var limb = walker.Legs[i];
        Vector3 raised = Ankle(limb, state), hip = frame.World(limb.Hip);
        float reach = walker.Reach(limb), level = new Vector2(hip.X - raised.X, hip.Z - raised.Z).Length();
        float most = raised.Y + MathF.Sqrt(MathF.Max(0, reach * reach - level * level));
        // A foot pushing off lifts the body walking; running, its leg gives instead (the body bounced at every step).
        var ankle = Vector3.Lerp(raised, Ankle(limb, state with { Push = 0 }), rhythm.Run);
        float half = MathF.Max(1, walker.Travel(rhythm.Run) / 2);
        // From where the foot stands of itself (a splayed one's place is not under its hip: taken from the hip, its legs fore and aft
        // each asked another height and the body dropped as one of them stepped).
        var place = frame.World(limb.Hip + new Vector3(limb.Splay.X, 0, limb.Splay.Y));
        float u = Vector2.Dot(new Vector2(place.X - ankle.X, place.Z - ankle.Z), forward) / half, near = MathF.Min(u * u, 1);
        float walking = walker.Rise(limb, walker.Stand) * (1 - WalkDip * near);
        float running = walker.Rise(limb, walker.Stand - WalkerDefinition.RunCrouch) * (1 - RunSquash * (1 - rhythm.Leaps) * (1 - near));
        return (ankle.Y + float.Lerp(walking, running, rhythm.Run) - limb.Hip.Y, most - limb.Hip.Y);
    }

    /// <summary>
    /// How far the body is swayed over the foot that stands through the step under way (-1 to 1 of its sway, toward its +x over 0),
    /// and its sideways speed for that now (units per second): out and back within the step, so it sways about its way and never off it.
    /// </summary>
    static (float Share, float Speed) Sway(WalkerDefinition walker, WalkState walk, in Rhythm rhythm)
    {
        float between = rhythm.Swing + rhythm.Pause;
        if (walk.Swinging < 0 || between <= 0.01f || walk.Phase >= between) return (0, 0);

        float hips = 0, spread = 0;
        int legs = 0;
        foreach (var leg in walker.Legs)
        {
            spread += MathF.Abs(leg.Hip.X) / walker.Legs.Count;
            if (leg.Group == walk.Swinging) (hips, legs) = (hips + leg.Hip.X, legs + 1);
        }

        // Less the more feet stay down: over one foot of two it sways fully, off one of four by half.
        spread *= MathF.Min(1, 2f * legs / walker.Legs.Count);
        float side = -MathF.Sign(hips), going = Math.Clamp(MathF.Abs(walk.Speed) / 20, 0, 1);
        float most = going * spread * float.Lerp(WalkSway, RunSway, rhythm.Run), angle = MathF.PI * walk.Phase / between;
        return (side * going * MathF.Sin(angle), side * most * MathF.PI / between * MathF.Cos(angle));
    }
}
