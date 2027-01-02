using System.Numerics;
using BepuPhysics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a walker that is down gets up by itself (user): still lying it draws its legs in under its belly (<see cref="Tucked"/>), rolls over its own
/// edges along the ground until it lies on them, and stands up from that squat. It is carried all the way, not simulated, but it goes as its
/// weight has it: it rolls over what of it touches the ground furthest that way, and that point stays where it is; it heaves itself up slowly until
/// its weight is over that point, and from there falls onto its next side, where landing takes most of its turn. It rolls the way that costs it the
/// least and has room (<see cref="Way"/>), over its back too where that is the only one.
/// Turned upright on the spot while its feet were set under it, it hung in the air, and on its back it could not get up at all.
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// The share of the slope its feet hold on that it gets up on at most (<see cref="Gets"/>).
    /// </summary>
    const float RiseHold = 0.55f;
    /// <summary>
    /// Standing up from its squat (shares of the time): until when it is brought level over its feet, from when it goes up, and until when the feet are set
    /// right that landed further than <see cref="RiseSlide"/> units off where they will stand, lifted by <see cref="SquatLift"/> step heights; and how far
    /// over its hip a knee that bends outward comes at most (a share of its thigh).
    /// </summary>
    const float SquatLevel = 0.35f, SquatUp = 0.15f, SquatSet = 0.5f, RiseSlide = 3, SquatLift = 0.7f, SquatKnee = 0.6f;
    /// <summary>
    /// One that collapsed (shares of the time): until <see cref="RiseTurned"/> its body is turned upright and brought over its feet, as low as
    /// its knees bend, while its feet are set under it a group at a time (from <see cref="RiseFeetFrom"/> on); then it stands up.
    /// <see cref="RiseBump"/> of its body's height is how far it is lifted over the straight way while it turns, so that it does
    /// not go through the ground, and <see cref="RiseLift"/> step heights how high a foot is lifted on its way.
    /// </summary>
    const float RiseTurned = 0.55f, RiseFeetFrom = 0.1f, RiseBump = 0.2f, RiseLift = 2;
    /// <summary>
    /// How soon its legs stop what is left of its turn once it has landed on its feet (seconds).
    /// </summary>
    const float RollGive = 0.3f;
    /// <summary>
    /// How often its stand is worked out anew for the ground its feet then come down on (<see cref="Upright"/>), and its way for the ground it then
    /// comes to (<see cref="Way"/>).
    /// </summary>
    const int UprightPasses = 3, WayPasses = 3;

    /// <summary>
    /// The steepest <paramref name="type"/> of ground <paramref name="d"/> gets up on (rise over run): a share of what its feet hold on there and its
    /// weight stays between them on. Drawn in under it they carry it on a narrower stand than walking.
    /// </summary>
    internal static float Gets(VehicleDefinition d, GroundType type) => RiseHold * MathF.Min(Hold(d, type), Steepest(d));

    /// <summary>
    /// Whether a fallen walker can get up from how it lies: on its belly or with room to roll onto it, and on ground it gets up on by
    /// <paramref name="level"/> where it does. With <paramref name="starts"/> it starts to, and its legs are no bodies any more.
    /// </summary>
    public static bool Rise(Vehicle v, VehiclePhysics physics, VehicleDynamics.Surfaces ground, Func<Vector3, bool> level, bool starts)
    {
        if (v.Walk is not { Fallen: true } walk || v.Definition.Walker is not { } walker) return false;

        var body = physics.Simulation.Bodies[v.Body];
        var frame = new BodyFrame(v.Definition, body.Pose, body.Velocity);
        var turn = frame.Pose.Orientation;
        // One that collapsed lies between its feet and needs no rolling.
        bool gathers = walker.Collapses && !walk.Legs[0].Jointed && !Fallen(walker, turn);
        int way = 0;
        if (!gathers)
        {
            Span<LegPose> limbs = stackalloc LegPose[walker.Legs.Count];
            for (int i = 0; i < limbs.Length; i++) limbs[i] = Tucked(walker, walker.Legs[i]);
            Lying.Shape(v.Definition, limbs);
            if (Lying.Lay(physics, v.Id.Value, frame.Pose.Position, turn, Bed(v, physics, frame.Pose.Position).Up).Wedged) return false;
            if (Way(v, physics, Lying, frame.Pose.Position, turn, level) is not { } rolls) return false;

            way = rolls;
        }

        if (!starts) return true;

        v.Limbs?.Remove(physics);
        v.Limbs = null;
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            ref var leg = ref walk.Legs[i];
            (leg.From, leg.FromYaw, leg.Planted, leg.Swings, leg.Jointed, leg.Locked, leg.Push, leg.Rests, leg.Blocked) = (leg.Foot, leg.Yaw, false, false, false, false, 0, 0, false);
        }

        (walk.Rise, walk.RiseFrom, walk.RiseTurn) = (1e-4f, frame.Origin, turn);
        (walk.Stage, walk.RollWay, walk.RollSpin, walk.RollStill) = (gathers ? RiseStage.Gathers : RiseStage.Rolls, way, 0, 0);
        (walk.Toppling, walk.Balance, walk.Stagger, walk.Speed, walk.Pull, walk.Turn, walk.Striking, walk.StrikeAsk) = (false, 0, Vector2.Zero, 0, 0, 0, -1, null);
        if (gathers) Upright(v, walker, walk, physics, ground, frame.Pose.Position, VehicleRecovery.Heading(turn), stays: false);
        return true;
    }

    /// <summary>
    /// One step of getting up: its body is carried along its way (not by physics: it is set there) and its legs with it.
    /// </summary>
    static void Rising(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground, BodyReference body, float dt)
    {
        var (origin, turn) = walk.Stage == RiseStage.Rolls ? Rolling(v, walker, walk, physics, ground, dt) : StandingUp(v, walker, walk, physics, ground, dt);
        body.Pose = new RigidPose(origin + Vector3.Transform(v.Definition.CentreOfMass, turn), turn);
        body.Velocity = default;
        body.Awake = true;
    }

    /// <summary>
    /// How much of what is left of a way eased in and out is gone from <paramref name="from"/> to <paramref name="to"/> (shares of its time): taken step
    /// by step it needs no memory of where it began.
    /// </summary>
    static float Left(float from, float to)
    {
        if (to >= 1) return 1;

        float gone = Smooth(MathF.Max(from, 0));
        return (Smooth(to) - gone) / (1 - gone);
    }

    /// <summary>
    /// Works out how a walker that gets up will stand, heading <paramref name="yaw"/>, as its gait carries one that stands still there: with its weight over
    /// <paramref name="at"/>, or over its feet where they are now (<paramref name="stays"/>). Where its origin is (<see cref="WalkState.RiseTo"/>), its
    /// heading (<see cref="WalkState.RiseYaw"/>), the slope its body lies along (<see cref="WalkState.Lies"/>) and its feet's places
    /// (<see cref="LegState.Mark"/>).
    /// </summary>
    static void Upright(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground, Vector3 at, float yaw, bool stays)
    {
        var d = v.Definition;
        bool stands = WalkerStance.Stands(walker);
        var forward = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
        var rhythm = Rhythm.At(walker, 0);
        var had = walk.Legs.ToArray();
        float height = at.Y;
        for (int pass = 0; pass < UprightPasses; pass++)
        {
            var frame = new BodyFrame(d, new RigidPose(at with { Y = height }, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)), default);
            var under = Under(v, walker, physics, frame, forward);
            if (pass == 0 || !stands) walk.Lies = stands ? under.Grade : Leans(walker, under.Grade, forward);
            frame = new BodyFrame(d, frame.Pose with { Orientation = Along(walk.Lies, yaw) }, default);
            if (stands) walk.Stance = WalkerStance.On(d, Turned(walk.Lies, forward));
            var gait = new Gait(v, walker, walk, physics, ground, frame, default, under.Grade, 0);
            var plane = new GroundPlane();
            var off = Vector3.Zero;
            float wanted = float.MinValue, most = float.MaxValue;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                gait.Set(i, null);
                var foot = walk.Legs[i].Foot;
                plane.Add(new Vector2(foot.X - at.X, foot.Z - at.Z), foot.Y - at.Y);
                off += (had[i].Foot - foot) / had.Length;
                var (asks, reaches) = Carried(walker, i, walk.Legs[i], frame, forward, rhythm);
                (wanted, most) = (MathF.Max(wanted, asks), MathF.Min(most, reaches));
            }

            if (stands)
            {
                (walk.Lies, float middle, _) = plane.Fit(under.Grade, PlaneHold);
                walk.Stance = WalkerStance.On(d, Turned(walk.Lies, forward));
                height = MathF.Max(at.Y + middle + walk.Stance.Over * MathF.Sqrt(1 + walk.Lies.LengthSquared()), Clear(v, physics, frame, forward));
            }
            else height = MathF.Min(wanted, most) + (frame.Pose.Position.Y - frame.Origin.Y);

            if (stays && pass < UprightPasses - 1) at += Flat(off);
        }

        for (int i = 0; i < had.Length; i++) walk.Legs[i] = had[i] with { Mark = walk.Legs[i].Foot };
        var turn = Along(walk.Lies, yaw);
        (walk.RiseTo, walk.RiseYaw) = (at with { Y = height } - Vector3.Transform(d.CentreOfMass, turn), yaw);
    }

    /// <summary>
    /// The up of <paramref name="walker"/>'s body where it stands heading <paramref name="yaw"/> on ground whose up is <paramref name="up"/>.
    /// </summary>
    static Vector3 Upward(WalkerDefinition walker, Vector3 up, float yaw)
    {
        if (WalkerStance.Stands(walker)) return up;

        var slope = Leans(walker, new Vector2(-up.X, -up.Z) / up.Y, new Vector2(MathF.Sin(yaw), MathF.Cos(yaw)));
        return Vector3.Normalize(new Vector3(-slope.X, 1, -slope.Y));
    }

    /// <summary>
    /// The slope the body of one that balances over its feet stands along on ground of <paramref name="grade"/>, heading <paramref name="forward"/>
    /// (<see cref="Carry"/>).
    /// </summary>
    static Vector2 Leans(WalkerDefinition walker, Vector2 grade, Vector2 forward)
    {
        var across = new Vector2(forward.Y, -forward.X);
        float rising = Vector2.Dot(grade, forward), tilting = Vector2.Dot(grade, across);
        bool long_ = walker.ForeAndAft;
        return forward * (rising * (long_ ? 1 : PitchShare) - (long_ ? 0 : Math.Clamp(rising, -MostHill, MostHill) * HillLean)) + across * (tilting * RollShare);
    }

    /// <summary>
    /// The turn of a body that heads <paramref name="yaw"/> and lies along <paramref name="slope"/> (world, rise per unit along x and z).
    /// </summary>
    static Quaternion Along(Vector2 slope, float yaw)
    {
        var up = Vector3.Normalize(new Vector3(-slope.X, 1, -slope.Y));
        var ahead = Vector3.Normalize(new Vector3(MathF.Sin(yaw), slope.X * MathF.Sin(yaw) + slope.Y * MathF.Cos(yaw), MathF.Cos(yaw)));
        return WalkerLimbs.Turn(Vector3.Cross(up, ahead), up, ahead);
    }

    /// <summary>
    /// One step of standing up to where <see cref="Upright"/> has it: from its squat, brought level over its feet, which are set right where they will
    /// stand, and then straight up; one that collapsed sets its feet under it a group at a time first. At the end its gait takes over as if it had stood
    /// there. Returns where its origin is and how it is turned.
    /// </summary>
    static (Vector3 Origin, Quaternion Turn) StandingUp(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground, float dt)
    {
        var d = v.Definition;
        bool squats = walk.Stage == RiseStage.Stands;
        float seconds = MathF.Max(walker.RiseSeconds, 0.1f) * (squats ? 1 - TuckShare : 1), before = walk.Rise / seconds;
        walk.Rise += dt;
        float s = MathF.Min(1, walk.Rise / seconds), set = squats ? SquatLevel : RiseTurned, from = squats ? SquatUp : RiseTurned;
        float turned = Smooth(Math.Clamp(s / set, 0, 1)), raised = Smooth(Math.Clamp((s - from) / (1 - from), 0, 1));
        var stood = Along(walk.Lies, walk.RiseYaw);
        var final = new BodyFrame(d, new RigidPose(walk.RiseTo + Vector3.Transform(d.CentreOfMass, stood), stood), default);
        if (WalkerStance.Stands(walker)) walk.Stance = WalkerStance.On(d, Turned(walk.Lies, Level(final.Forward)));

        float drop = float.MaxValue;
        for (int i = 0; i < walker.Legs.Count; i++)
        {
            var leg = walker.Legs[i];
            if (squats)
            {
                var ankle = Vector3.Transform(walk.Legs[i].Mark + Vector3.UnitY * leg.Ankle - walk.RiseTo, Quaternion.Conjugate(stood)) - leg.Hip;
                drop = MathF.Min(drop, -ankle.Y - Crouched(walker, leg, SquatKnee, Vector3.Dot(ankle, Folds(leg))));
            }
            else drop = MathF.Min(drop, walker.Rise(leg, WalkerStance.Stands(walker) ? walk.Stance.Stand : walker.Stand) - walker.Rise(leg, walker.Fold));
        }

        var crouch = walk.RiseTo - Vector3.UnitY * MathF.Max(0, drop);
        var at = Vector3.Lerp(walk.RiseFrom, crouch, turned);
        if (!squats) at += Vector3.UnitY * (RiseBump * d.Size.Y * MathF.Sin(MathF.PI * turned));
        at = Vector3.Lerp(at, walk.RiseTo, raised);
        var turn = Quaternion.Normalize(Quaternion.Slerp(walk.RiseTurn, stood, turned));
        if (squats && walk.RollWay > 0)
        {
            // What was left of its turn as it landed on its feet carries it on over them a little, until its legs have stopped it.
            var give = Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Transform(RollAxes[walk.RollWay - 1], walk.RiseTurn)),
                walk.RollSpin * walk.Rise * MathF.Exp(-walk.Rise / RollGive));
            var under = Vector3.Zero;
            foreach (var leg in walk.Legs) under += leg.Mark / walk.Legs.Length;
            (at, turn) = (under + Vector3.Transform(at - under, give), Quaternion.Normalize(give * turn));
        }

        var gait = new Gait(v, walker, walk, physics, ground, final, default, Vector2.Zero, dt);
        int groups = Math.Max(1, walker.Groups);
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            float first = squats ? 0 : RiseFeetFrom, window = ((squats ? SquatSet : set) - first) / groups, begins = first + window * Math.Clamp(leg.Group, 0, groups - 1);
            // A foot that lands where it will stand settles there at once, the others are set right in their groups' turn.
            float far = Flat(state.From - state.Mark).Length();
            bool lands = squats && far <= RiseSlide;
            if (lands) (begins, window) = (0, SquatUp);
            // Its knee comes over from the way it folded to the way its gait has it.
            if (squats) state.Bend = Vector3.Transform(Vector3.Lerp(Folds(leg), KneeWay(leg, Quaternion.Identity), raised), turn);
            float p = Math.Clamp((s - begins) / window, 0, 1), last = Math.Clamp((before - begins) / window, 0, 1);
            if (last >= 1 || p <= 0 && !squats) continue;

            var normal = state.Normal;
            gait.Set(i, state.Mark);
            (state.Planted, state.Marked) = (lands || p >= 1, false);
            if (p >= 1)
            {
                if (!squats) state.Bend = default;
                continue;
            }

            float along = Smooth(p), lift = lands ? 0 : (squats ? SquatLift : RiseLift) * walker.StepHeight * MathF.Sin(MathF.PI * p);
            state.Foot = Vector3.Lerp(state.From, state.Foot, along) + Vector3.UnitY * lift;
            state.Yaw = state.FromYaw + Turn(state.Yaw - state.FromYaw) * along;
            if (!squats) state.Bend = Vector3.Lerp(state.Bend, KneeWay(leg, turn), Left(last, p));
            normal = Vector3.Lerp(normal, state.Normal, Left(last, p));
            state.Normal = normal.LengthSquared() > 1e-6f ? Vector3.Normalize(normal) : Vector3.UnitY;
            state.Rests = 0;
            if (!squats) continue;

            // No nearer to its hip than its leg folds, as its body comes down over it.
            var ankle = Vector3.Transform(Ankle(leg, state) - at, Quaternion.Conjugate(turn)) - leg.Hip;
            float over = ankle.Y + Crouched(walker, leg, SquatKnee, Vector3.Dot(ankle, Folds(leg)));
            if (over > 0) state.Foot.Y -= over / Vector3.Transform(Vector3.UnitY, turn).Y;
            if (physics.Floor(state.Foot.X, state.Foot.Z, at.Y, v.Id.Value) is { } under) state.Foot.Y = MathF.Max(state.Foot.Y, under.Y);
        }

        if (s < 1) return (at, turn);

        for (int i = 0; i < walk.Legs.Length; i++) walk.Legs[i].Bend = default;
        (walk.Fallen, walk.Rise, walk.Lain, walk.Rises, walk.Phase, walk.Swinging, walk.Set, walk.Lift, walk.Surge, walk.Rocking) =
            (false, 0, 0, false, LongestPhase, -1, Vector3.Zero, 0, 0, Vector3.Zero);
        // Only one that stands by itself keeps a slope to lie along.
        if (!WalkerStance.Stands(walker)) walk.Lies = Vector2.Zero;
        v.Crash.Clear();
        return (at, turn);
    }

    readonly partial struct Gait
    {
        /// <summary>
        /// Lays the sole of leg <paramref name="i"/> on the ground at <paramref name="place"/> (null: where it stands under the body as it is).
        /// </summary>
        public void Set(int i, Vector3? place)
        {
            float yaw = _frame.Yaw;
            var at = place ?? Place(i, yaw);
            Lay(i, at with { Y = GroundAt(at, _frame.Origin.Y)?.Y ?? _frame.Origin.Y - VehicleFitting.Stance(v.Definition) }, yaw + walker.Legs[i].Toes);
        }
    }
}
