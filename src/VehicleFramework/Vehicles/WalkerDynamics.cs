using System.Numerics;
using BepuPhysics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A walker's legs and body (<see cref="WalkerDefinition"/>), one physics step at a time. Standing, the body is carried: each step its
/// velocity is set to what the walker does (its speed along its heading, its turn, the height its legs carry it at, an attitude that
/// follows the ground and leans with its stagger, its speeding up and its turns), and the physics only answers what it meets. What the
/// physics did to that velocity by the next step (a crash, a blast, a wall) is a knock: it slows it or throws it aside (its stagger, which
/// its feet step to catch) and costs it balance. With no balance left it topples: a real body tipping about its feet, then down for good.
/// The feet step in their groups' turn, each put down where its hip will be over it halfway through its next stand, for as long as it moves
/// or stands askew; the legs carry nothing themselves. As a fully physical pendulum all the time it was slow, unsteady and thrown into the
/// air by uneven ground.
/// <para>
/// So it walks. At a run a body carried on rails seemed to glide (user): there the legs of one on two of them, or on four in two groups, do
/// carry it (<see cref="Run"/>, <see cref="RunState"/>), from a step of its walk on and until it is slow enough to walk again.
/// </para>
/// <para>
/// One on two legs or three is carried over the ground under its hips and loses balance by its bad footings too. One on four or more
/// (<see cref="WalkerStance.Stands"/>) is carried over the plane its feet stand on, which its feet's single footings hardly move, puts them
/// down the slope under its weight and on the best ground near where they step (<see cref="Gait.Foothold"/>), and falls only by where its
/// weight is (<see cref="Tip"/>).
/// </para>
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// The sole's corners, in the sole's halves (x across, y along).
    /// </summary>
    internal static readonly Vector2[] Corners = [new(-1, -1), new(1, -1), new(-1, 1), new(1, 1)];
    const byte MiddleBit = 1 << 4;
    /// <summary>
    /// How far under the sole's plane the ground may lie for a point of it to rest (units: 10 cm).
    /// </summary>
    const float RestSlack = 1;
    /// <summary>
    /// How far over a swinging foot's bottom the ground may be before it is caught (units).
    /// </summary>
    const float CatchSlack = 0.5f;
    /// <summary>
    /// The share of its step a foot is caught by what stands in its way up to (later it lands on it).
    /// </summary>
    const float CatchUntil = 0.5f;
    /// <summary>
    /// The share of a step it lifts in before it goes forward, and the share it goes forward in.
    /// </summary>
    const float LiftShare = 0.1f, MoveShare = 0.8f;
    /// <summary>
    /// The same for a run that leaves the ground, whose foot has time: carried forward all the way through its step.
    /// </summary>
    const float LeapLift = 0.04f, LeapMove = 0.96f;
    /// <summary>
    /// The share of a step with no foot on the ground from which it is run fully as one that leaves it.
    /// </summary>
    const float LeapFull = 0.4f;
    /// <summary>
    /// How far a stepping foot trails behind where it left and reaches out past where it lands, to leave and touch the ground at rest on it
    /// (shares of the way it is carried from its hip in the step), and how much of the body's speed it is at rest for there.
    /// </summary>
    const float LeaveOut = 0.09f, LandOut = 0.25f, LandMatch = 0.85f;
    /// <summary>
    /// The highest of x (1 - x) (1 - x).
    /// </summary>
    const float TrailPeak = 4f / 27;
    /// <summary>
    /// How fast a foot comes back to its step's way (in what is left of the step), and the fastest it is lifted and let down over it (units per
    /// second).
    /// </summary>
    const float WayBack = 3, LiftRate = 250;
    /// <summary>
    /// The gliding step's lift over a step (its highest, 1, a quarter into it), the shortest a step is taken to last and the longest pause between
    /// two that is none (seconds).
    /// </summary>
    const float GlideArc = 256f / 27, ShortestSwing = 0.05f, NoPause = 1e-3f;
    /// <summary>
    /// The share of a step over which a foot's lift comes in.
    /// </summary>
    const float LiftEase = 0.15f;
    /// <summary>
    /// How far a step puts a foot in toward the body's middle from under its hip (a share of the hip's way out from it) and out from
    /// under it (a share of its stride).
    /// </summary>
    const float InnerShare = 0.5f, OuterShare = 0.6f;
    /// <summary>
    /// How far a step carries a foot across at most, in strides.
    /// </summary>
    const float SideTravel = 1.5f;
    /// <summary>
    /// How much more than its full length a standing leg stretches before its foot comes off the ground.
    /// </summary>
    const float Overstretch = 1.04f;
    /// <summary>
    /// How far stretched a runner's leg takes off, whatever the time (a share of its full length).
    /// </summary>
    const float Straight = 0.995f;
    /// <summary>
    /// The speed under which it stands whatever its capture point (units per second), how far off its place under the hip a foot stands before it steps again
    /// (a share of its stride) and how far turned from the body (radians).
    /// </summary>
    const float StillSpeed = 2, OffPlace = 0.5f, OffTurn = 0.15f;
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
    /// The most a step bounces the body: as far as it falls back in the step at this share of gravity.
    /// </summary>
    const float BounceG = 0.35f;
    /// <summary>
    /// What a foot pushing off and one landing do to the body, walking and running fully, the more the faster it goes: how far it bounces
    /// (a share of its leg's length), nods (radians) and rolls over the landing foot (radians), and how much of its speed it surges by.
    /// </summary>
    const float WalkBounce = 0.02f, RunBounce = 0.03f, WalkNod = 0.02f, RunNod = 0.03f, WalkRoll = 0.02f, RunRoll = 0.03f,
        WalkSurge = 0.05f, RunSurge = 0.06f;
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
    /// How far ahead it takes the ground for its height (seconds of its motion: it goes down a slope before its feet do), and how far a
    /// stepping leg is kept from its full length where it lands (a share of it: the leg reaches its aim with its knee still bent).
    /// </summary>
    const float LookAhead = 0.35f, Comfort = 0.96f;

    /// <summary>
    /// How far stretched a standing leg (a share of its length) steps out of its turn, on a walker of more than two groups.
    /// </summary>
    const float DueStretch = 0.96f;
    /// <summary>
    /// Running: how far it leans into the run (radians), how much higher a foot is lifted (a share of its leg's length), and how early
    /// in the step it is highest (the power its progress is raised to: the heel kicks up behind before the foot swings ahead). Kept small:
    /// running as a person sprints, its legs folded up behind and its body thrown about, a heavy machine looked frantic.
    /// </summary>
    const float RunLean = 0.1f, RunKick = 0.85f;
    /// <summary>
    /// A swinging foot's tilt running (radians): toes down as it leaves the ground, up before it lands, the share of the step it turns
    /// from one to the other at, and the share of those it tilts walking.
    /// </summary>
    const float ToeDown = 0.35f, ToeUp = 0.2f, ToeTurn = 0.55f, WalkToes = 0.35f;
    /// <summary>
    /// A standing foot pushing off (radians its heel lifts, walking and running fully): from how far behind its hip (a share of half its
    /// travel; under 0, ahead) it starts, and how far a pushing leg rolls the body and leans it forward over itself (radians per radian of
    /// push).
    /// </summary>
    const float WalkPush = 0.8f, RunPush = 0.6f, PushFrom = -0.1f, PushRoll = 0.06f, PushPitch = 0.06f;
    /// <summary>
    /// The most a step's time is counted (seconds): it only says how long since the last step started.
    /// </summary>
    const float LongestPhase = 10;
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
    /// How fast its stagger dies away (per second), and the least change of its velocity taken for a knock (units per second: under it, the
    /// physics' own give).
    /// </summary>
    const float StaggerFade = 2.5f, KnockNoise = 3;
    /// <summary>
    /// A twist physics gave the body: the least taken (radians per second), the share of it its own turn takes on, and the twist that
    /// costs all its balance.
    /// </summary>
    const float SpinNoise = 0.05f, SpinTake = 0.3f, SpinKnock = 3;
    /// <summary>
    /// How fast <see cref="WalkState.Pull"/> follows the change of its speed (per second).
    /// </summary>
    const float PullRate = 10;
    /// <summary>
    /// How fast its turn comes to the one asked (in turn rates per second).
    /// </summary>
    const float TurnPull = 3;
    /// <summary>
    /// The balance a footing costs: a trip on what a foot doesn't step over (at full speed; a share of it standing), a foot put down off
    /// the ground's plane by more than <see cref="RoughFree"/> of its leg (per leg length past it, at full speed; half standing) and a foot that
    /// finds no ground in its reach (per second).
    /// </summary>
    const float TripCost = 0.6f, TripStanding = 0.3f, RoughFree = 0.15f, RoughCost = 2.5f, HangCost = 0.6f;
    /// <summary>
    /// How fast it starts to topple (radians per second), and the seconds after which one that toppled and stopped short of its fall
    /// tilt (against a wall) is down anyway.
    /// </summary>
    const float ToppleSpin = 0.8f, ToppleSeconds = 3, FallRise = 20;
    /// <summary>
    /// A falling walker: how hard it is pushed on over the way it falls (radians per second, each second), and how thick its legs
    /// are as solid boxes (a share of its sole's lesser side).
    /// </summary>
    const float TipPush = 1.5f;
    /// <summary>
    /// What a foot that comes down and does not reach the ground costs its balance (all of it), and from how far into its
    /// step it finds that out.
    /// </summary>
    const float MissCost = 1.5f, MissFrom = 0.3f;

    /// <summary>
    /// Stepping down: the share of its leg's length a foot is aimed within, and in how many cuts its step is shortened toward its hip.
    /// </summary>
    const float DownReach = 0.95f;
    /// <summary>
    /// How much of the way a step's time lets the body down a slope it goes in that time (<see cref="Drive"/>): the rest is for the
    /// foot that stands behind and the one put down ahead.
    /// </summary>
    const float DownPace = 0.6f;
    /// <summary>
    /// Backing: the grade from which it is held slower, the grade at which it is held slowest and the share of its top speed that is.
    /// </summary>
    const float BackSteepFrom = 0.2f, BackSteepTo = 0.4f, BackSteepShare = 0.35f;
    /// <summary>
    /// Backing: how much higher it lifts its stepping foot.
    /// </summary>
    const float BackLift = 1.5f;
    const int DownPasses = 4;
    const int DownSamples = 4;
    /// <summary>
    /// How far apart two feet's soles are kept, as a share of their sizes (<see cref="Gait.Apart"/>).
    /// </summary>
    const float FootClear = WalkerDefinition.FootClear;
    /// <summary>
    /// A catch step: how soon the foot in the air comes down when the last standing leg runs out of length (seconds), and the share
    /// of its length past which that leg is torn off all the same.
    /// </summary>
    const float CatchSeconds = 0.1f, Torn = 1.2f;

    /// <summary>
    /// How much faster its steps go at most for a standing foot left behind, and how far past its room (a share of it) that is reached.
    /// </summary>
    const float MostHurry = 2, HurryOver = 0.3f;
    const int DownCuts = 4;
    /// <summary>
    /// A walker that collapses (<see cref="WalkerDefinition.Collapses"/>): how fast its feet drag its body's motion and turn to a
    /// stop (per second), the least it takes to be down (seconds) and the speed under which it is (units per second).
    /// </summary>
    const float CollapseDrag = 4, CollapseSeconds = 0.5f, CollapseStill = 3;
    /// <summary>
    /// A locked leg (a falling walker's that lost the ground, any of one that is down): how fast its sole turns to lie as it does
    /// (per second), how far over the ground its knee is kept (units), and the nearest its hip the ground folds its foot (a share
    /// of its leg's length).
    /// </summary>
    const float SoleTurn = 8, KneeClear = 3, Folded = 0.45f;
    /// <summary>
    /// How far under its hip a stepping leg's knee stays at least, as a share of its thigh.
    /// </summary>
    const float KneeUnder = 0.2f;
    /// <summary>
    /// How far it leans the way it was thrown with all its balance lost (radians; by the square of what it lost).
    /// </summary>
    const float ReelLean = 0.12f;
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
    /// The soles' points that rest on the ground, built afresh from a walker's own feet before each use (one per thread: the tests step
    /// worlds side by side).
    /// </summary>
    [ThreadStatic] static SupportPolygon? t_support;

    static SupportPolygon Support => t_support ??= new SupportPolygon();

    /// <summary>
    /// Builds <see cref="Support"/> of the points of <paramref name="walk"/>'s planted soles that rest on the ground, and given its
    /// <paramref name="body"/> of the soles in the air: each where that will have it as it comes down (counted where that is on the
    /// ground, a runner's feet were always far ahead of it).
    /// </summary>
    static void Soles(WalkerDefinition walker, WalkState walk, Frame? body = null)
    {
        var support = Support;
        support.Clear();
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var state = walk.Legs[i];
            var foot = state.Foot;
            if (!state.Planted)
            {
                if (body is not { } frame || walk.Aims[i] is not { } aim) continue;

                // Its stagger dies away until then.
                float left = MathF.Max(0, state.Lasts - state.Swung), fades = left - (1 - MathF.Exp(-StaggerFade * left)) / StaggerFade;
                foot = aim - Onward(walk, frame, left).Way + new Vector3(walk.Stagger.X, 0, walk.Stagger.Y) * fades;
            }

            var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, state.Yaw);
            for (int k = 0; k < 5; k++)
            {
                if (state.Planted && (state.Rests & (1 << k)) == 0) continue;

                var place = k < 4 ? Corners[k] * walker.Legs[i].Sole / 2 : Vector2.Zero;
                var rest = foot + Vector3.Transform(new Vector3(place.X, 0, place.Y), heading);
                support.Add(new Vector2(rest.X, rest.Z));
            }
        }

        support.Build();
    }

    /// <summary>
    /// How far the body goes in <paramref name="seconds"/> and how fast it goes then (level; and its own speed), that changing as it does now until
    /// it stands. Its stagger is counted on as it is, though it dies away: feet put down that much further out catch it better.
    /// </summary>
    static (Vector3 Way, Vector3 Velocity, float Speed) Onward(WalkState walk, in Frame frame, float seconds)
    {
        float changes = walk.Speed * walk.Pull > 0 ? seconds : walk.Pull != 0 ? MathF.Min(seconds, -walk.Speed / walk.Pull) : 0, more = walk.Pull * changes;
        var forward = Level(frame.Forward);
        var (along, level) = (new Vector3(forward.X, 0, forward.Y), frame.Velocity.Linear with { Y = 0 });
        return (level * seconds + along * (more * (seconds - changes / 2)), level + along * more, walk.Speed + more);
    }

    /// <summary>
    /// The body's pose and motion at the step's start.
    /// </summary>
    readonly struct Frame(VehicleDefinition d, RigidPose pose, BodyVelocity velocity)
    {
        public readonly RigidPose Pose = pose;
        public readonly BodyVelocity Velocity = velocity;
        public readonly Vector3 Up = Vector3.Transform(Vector3.UnitY, pose.Orientation), Forward = Vector3.Transform(Vector3.UnitZ, pose.Orientation);
        public readonly Vector3 Origin = pose.Position - Vector3.Transform(d.CentreOfMass, pose.Orientation);

        public Vector3 World(Vector3 local) => Origin + Vector3.Transform(local, Pose.Orientation);

        public Vector3 At(Vector3 point) => Velocity.Linear + Vector3.Cross(Velocity.Angular, point - Pose.Position);

        /// <summary>
        /// Its heading (as <see cref="Vehicle.Yaw"/>).
        /// </summary>
        public float Yaw => MathF.Atan2(Forward.X, Forward.Z);
    }

    /// <summary>
    /// A walker's legs as they stand when it is put somewhere upright: each foot at its place under its hip, hanging, so that its first step lets it down on whatever ground is there (put on uneven ground or over it, a foot planted at the stand height would stand in the air or in the ground).
    /// </summary>
    public static WalkState Standing(VehicleDefinition d, Vector3 position, Quaternion rotation)
    {
        var walker = d.Walker!;
        var state = new WalkState(walker.Legs.Count);
        float yaw = Yaw(rotation);
        for (int i = 0; i < walker.Legs.Count; i++)
        {
            var leg = walker.Legs[i];
            state.Legs[i] = new LegState
            {
                Foot = position + Vector3.Transform(Stood(walker, leg), Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)), Yaw = yaw + leg.Toes, Normal = Vector3.UnitY,
                Rests = 0b11111, Ground = GroundType.Dirt,
            };
        }

        // Ready to step at once: a walker put down moving catches itself.
        (state.Phase, state.Fallen) = (LongestPhase, Fallen(walker, rotation));
        if (state.Fallen) Limp(d, state, position, rotation);
        return state;
    }

    /// <summary>
    /// Where the sole of <paramref name="leg"/> stands on level ground (vehicle space): under its hip, out by its
    /// <see cref="LegDefinition.Splay"/>, its middle ahead of the ankle the way its toes point.
    /// </summary>
    internal static Vector3 Stood(WalkerDefinition walker, LegDefinition leg) => new(
        leg.Hip.X + leg.Splay.X + MathF.Sin(leg.Toes) * leg.SoleAhead, leg.Hip.Y - walker.HipHeight(leg),
        leg.Hip.Z + leg.Splay.Y + MathF.Cos(leg.Toes) * leg.SoleAhead);

    static float Yaw(Quaternion rotation)
    {
        var forward = Vector3.Transform(Vector3.UnitZ, rotation);
        return MathF.Atan2(forward.X, forward.Z);
    }

    /// <summary>
    /// Whether a walker turned by <paramref name="rotation"/> is past its fall tilt.
    /// </summary>
    public static bool Fallen(WalkerDefinition walker, Quaternion rotation) => Vector3.Transform(Vector3.UnitY, rotation).Y < MathF.Cos(walker.FallTilt);

    /// <summary>
    /// Whether a walker kicks: on four legs or more, one leg striking while the others keep it standing.
    /// </summary>
    public static bool Kicks(WalkerDefinition walker) => walker.Legs.Count >= 4;

    /// <summary>
    /// Asks <paramref name="v"/> to kick at <paramref name="at"/> (world x, z) in this tick: one leg strikes there and comes back to where it
    /// stood, if it stands still on all its feet, steady, and a leg reaches there with the others holding it up; else nothing happens.
    /// </summary>
    public static void Strike(Vehicle v, Vector2 at)
    {
        if (v.Walk is { Fallen: false, Toppling: false } walk && v.Definition.Walker is { } walker && Kicks(walker)) walk.StrikeAsk = at;
    }

    /// <summary>
    /// Whether a leg of <paramref name="v"/> standing as it stands now reaches <paramref name="at"/> (world x, z) to kick it.
    /// </summary>
    public static bool Reaches(Vehicle v, Vector2 at)
    {
        if (v.Definition.Walker is not { } walker || !Kicks(walker)) return false;

        foreach (var leg in walker.Legs)
        {
            var hip = v.Position + Vector3.Transform(leg.Hip, v.Rotation);
            if (Vector2.Distance(new Vector2(hip.X, hip.Z), at) <= walker.Reach(leg)) return true;
        }

        return false;
    }

    /// <summary>
    /// A kick: how long it lasts (seconds), its shares (drawn up, the blow, back down), how still it must stand to kick (units a second,
    /// radians a second; its balance lost), how high over the ground it strikes (units: a man's middle), how far up toward its hip the
    /// foot is drawn and lifted (shares of its leg's reach), and how far out of its leg's reach it strikes (a share).
    /// </summary>
    const float StrikeSeconds = 0.9f, StrikeWind = 0.45f, StrikeBlow = 0.15f, StrikeStill = 10, StrikeTurn = 0.2f, StrikeSteady = 0.3f,
        StrikeHeight = 8, StrikeDraw = 0.3f, StrikeRaise = 0.35f, StrikeOut = 0.95f;

    /// <summary>
    /// One step of <paramref name="dt"/> seconds of a walker: down, it lies; falling, it tips about its feet; standing, what was done to it
    /// since the last step is taken, its feet step and its body is carried on. <paramref name="power"/> is the drive's in watts.
    /// </summary>
    public static void Step(Vehicle v, VehiclePhysics physics, VehicleDynamics.Surfaces ground, DriveInput input, float power, float dt)
    {
        var d = v.Definition;
        var walker = d.Walker!;
        var body = physics.Simulation.Bodies[v.Body];
        if (v.Walk is not { } walk || walk.Legs.Length != walker.Legs.Count) v.Walk = walk = Standing(d, v.Position, v.Rotation);

        var frame = new Frame(d, body.Pose, body.Velocity);
        // Falling and down its legs are bodies hinged to its own (WalkerLimbs): drawn only, the body alone rolled on and lay with them in the air.
        // One that collapses keeps its legs as they stand, until it goes over after all (off an edge, thrown).
        bool jointed = (walk.Fallen || walk.Toppling) && !(walk.Rise > 0)
            && (!walker.Collapses || walk.Legs[0].Jointed || Fallen(walker, frame.Pose.Orientation));
        if (v.Limbs is { } had && (!jointed || had.For != walker || !walk.Legs[0].Jointed))
        {
            had.Remove(physics);
            v.Limbs = null;
            for (int i = 0; i < walk.Legs.Length; i++) walk.Legs[i].Jointed &= jointed && had.For == walker;
        }

        if (jointed) v.Limbs ??= WalkerLimbs.Make(v, physics, walk, body.Pose, body.Velocity);

        if (walk.Fallen && walk.Rise > 0)
        {
            Rising(v, walker, walk, physics, ground, body, dt);
            return;
        }

        if (walk.Fallen)
        {
            body.ApplyImpulse(VehicleDynamics.AirAndWater(d, v.Mass, frame.Velocity.Linear, frame.Origin) * dt, Vector3.Zero);
            if (!jointed) Loose(v, walker, walk, physics, frame, dt);
            return;
        }

        if (walk.Toppling)
        {
            Falling(v, walker, walk, physics, body, frame, dt);
            return;
        }

        var forward = Level(frame.Forward);
        if (v.Destroyed) Disturb(walk, 1, forward, Drain.Destroyed);
        walk.Balance = MathF.Max(0, walk.Balance - walker.Recovery * dt);
        Knocked(v, walker, walk, frame, forward);
        if (walk.Balance >= 1)
        {
            Topple(v, walker, walk, physics, body, frame, forward);
            return;
        }

        var under = Under(v, walker, physics, frame, forward);
        if (Running(v, walker, walk, physics, ground, body, frame, input, power, under, dt)) return;

        bool stands = WalkerStance.Stands(walker);
        if (stands) walk.Stance = WalkerStance.On(d, Turned(walk.Lies, forward));
        float speed = walk.Speed;
        Drive(v, walker, walk, input, power, under, dt);
        walk.Pull += ((walk.Speed - speed) / dt - walk.Pull) * (1 - MathF.Exp(-PullRate * dt));
        float turn = Turning(walker, walk, input, dt);
        Slip(v, walker, walk, dt);
        (walk.Surge, walk.KickSurge) = (walk.Surge * MathF.Exp(-SurgeFade * dt) + walk.KickSurge, 0);
        float going = walk.Speed + walk.Surge;
        var level = forward * going + walk.Stagger + walk.Slide;
        var carried = new Frame(d, frame.Pose, new BodyVelocity(new Vector3(level.X, 0, level.Y), Vector3.UnitY * turn));
        // Its feet step by its way without the surge, which comes and goes within a step: every push and landing shook the feet in the air.
        level -= forward * walk.Surge;
        var steady = new Frame(d, frame.Pose, new BodyVelocity(new Vector3(level.X, 0, level.Y), Vector3.UnitY * turn));

        Soles(walker, walk);
        float highest = new Gait(v, walker, walk, physics, ground, steady, input, under.Grade, dt).Step();
        float plane = stands ? Lie(walker, walk, carried, under, dt) : 0;
        Carry(v, walker, walk, body, carried, under, plane, highest, (walk.Speed - speed) / dt, dt);
        if (stands) Tip(walker, walk, carried, plane, dt);
        walk.Stagger *= MathF.Exp(-StaggerFade * dt);
    }

    /// <summary>
    /// Takes the motion out of <paramref name="walk"/> whose body was held and has none left: its steps go on from rest. Else it took the loss for a blow and fell.
    /// </summary>
    internal static void Rest(WalkState walk) =>
        (walk.Speed, walk.Surge, walk.Lift, walk.Turn, walk.Pull, walk.Stagger, walk.Slide, walk.Set, walk.Rocking, walk.Run) = (0, 0, 0, 0, 0, Vector2.Zero, Vector2.Zero, Vector3.Zero, Vector3.Zero, null);

    /// <summary>
    /// The level unit vector along <paramref name="v"/>'s horizontal part (x, z; its heading's forward where it has none).
    /// </summary>
    static Vector2 Level(Vector3 v) => new Vector2(v.X, v.Z) is var flat && flat.LengthSquared() > 1e-8f ? Vector2.Normalize(flat) : Vector2.UnitY;

    /// <summary>
    /// What cost a walker balance, for the trace: a knock on the body (a blow, a leg's push back off whoever it struck, a collision), a twist,
    /// a standing leg torn off its footing, a trip, a step into nothing, a foot put down high or low, a slide, its weight out of what its feet
    /// span, being destroyed.
    /// </summary>
    internal enum Drain { Knock, Spin, Torn, Trip, Miss, Rough, Slide, Tip, Destroyed, Count }

    /// <summary>
    /// Costs <paramref name="walk"/> <paramref name="amount"/> of its balance, thrown <paramref name="toward"/> (level), for <paramref name="why"/>.
    /// </summary>
    static void Disturb(WalkState walk, float amount, Vector2 toward, Drain why)
    {
        if (!(amount > 0)) return;

        walk.Balance += amount;
        walk.Drained[(int)why] += amount;
        if (toward.LengthSquared() > 1e-8f) walk.Toward = Vector2.Normalize(toward);
    }

    /// <summary>
    /// What was done to the body since the last step (its level velocity off the one set then): along its heading it slows or speeds it,
    /// the rest throws it aside; either way it costs balance by <see cref="WalkerDefinition.KnockSpeed"/>. A twist (its turn off its own)
    /// turns it a little and costs balance by <see cref="SpinKnock"/>: taken whole, a scrape of its body sent it round on the spot.
    /// </summary>
    static void Knocked(Vehicle v, WalkerDefinition walker, WalkState walk, in Frame frame, Vector2 forward)
    {
        float spin = frame.Velocity.Angular.Y - walk.Turn;
        if (MathF.Abs(spin) > SpinNoise)
        {
            walk.Turn += spin * SpinTake;
            Disturb(walk, MathF.Abs(spin) / SpinKnock, Vector2.Zero, Drain.Spin);
        }

        var knock = new Vector2(frame.Velocity.Linear.X - walk.Set.X, frame.Velocity.Linear.Z - walk.Set.Z);
        float size = knock.Length();
        if (size <= KnockNoise) return;

        // A knock stops it at most: what would turn it round staggers it instead.
        float top = MathF.Max(v.Definition.TopSpeed, 1), before = walk.Speed, after = before + Vector2.Dot(knock, forward);
        if (before * after < 0) after = 0;
        walk.Speed = Math.Clamp(after, -top, top);
        walk.Stagger += knock - forward * (walk.Speed - before);
        Disturb(walk, size / walker.KnockSpeed, knock, Drain.Knock);
    }

    /// <summary>
    /// The ground round the walker: the height its body stands at over it (its origin's, the mean of what each hip's place asks, there or
    /// where it will be in <see cref="LookAhead"/>, the lower) and its slope (level gradient: rise per unit along x and z), from what lies
    /// under its feet's places and half a stride ahead of them and behind (the plane through all of it: its rise from one point to another
    /// was any bump's there); how high that plane is under its middle and how far off it the ground lies (r.m.s.); and how steeply it goes
    /// down ahead; how low its centre of mass may be for its belly to clear what lies under it.
    /// </summary>
    readonly record struct Ground(float Height, Vector2 Grade, float Middle, float Rough, float Down, bool Wall, float Clear);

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
    /// The most the ground may rise over <paramref name="far"/> units from where a walker stands and still be stepped on.
    /// </summary>
    static float Climbable(VehicleDefinition d, float far) => MathF.Max(StepUp(d.Walker!), WallOver * Steepest(d) * far);

    /// <summary>
    /// The highest a walker steps up (units): from a leg stretched out to one folded as far as it stands on (<see cref="WalkerDefinition.Fold"/>).
    /// </summary>
    internal static float StepUp(WalkerDefinition walker) =>
        MathF.Max(walker.StepHeight, walker.Rise(walker.Legs[0], 1) - walker.Rise(walker.Legs[0], walker.Fold));

    static Ground Under(Vehicle v, WalkerDefinition walker, VehiclePhysics physics, in Frame frame, Vector2 forward)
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

        // A wall the way it goes (or is asked to), in the lanes of its middle and its outer feet, within where it stops: from here, and from any
        // point on the way to the next (ground that steepens is no wall from its foot, and it was on it before it knew). By hand only what is
        // sheer and higher than its legs lift it is one: its feet have nowhere to go there.
        bool wall = false, hand = v.Input.ByHand;
        float way = going != 0 ? MathF.Sign(going) : MathF.Sign(v.Input.Throttle), nose = v.Definition.Size.Z / 2, stops = nose + far + along;
        int looks = Math.Clamp((int)(stops / WallStep), LeastWallLooks, MostWallLooks);
        for (int lane = -1; lane <= 1 && way != 0 && !wall; lane++)
        {
            var from = c + side * (lane * across);
            float start = Top(from), last = start, gone = 0;
            for (int k = 1; k <= looks && !wall; k++)
            {
                float reach = nose + (stops - nose) * k / looks, top = Top(from + forward * (way * reach));
                wall = hand ? top - here > SheerOver * walker.Reach(walker.Legs[0]) && top - last > SheerFrom * (reach - gone)
                    : top > start + Climbable(v.Definition, reach) || top > last + Climbable(v.Definition, reach - gone);
                (last, gone) = (top, reach);
            }
        }

        return new Ground(height / walker.Legs.Count, grade, here + middle, rough, down, wall, Clear(v, physics, frame, forward));
    }

    /// <summary>
    /// Its own speed for this step. Its power pays first for the cost of walking (on the ground its feet stand on) and the grade it climbs;
    /// its resistance at speed (<see cref="TopSpeeds.Along"/>) takes its share, and what is left drives it, no harder than
    /// <see cref="WalkerDefinition.Acceleration"/> and no faster than its gait's <see cref="WalkerDefinition.Pace"/> (backwards than
    /// <see cref="TopSpeeds.Astern"/>). Power short of
    /// that slows it to the speed it holds. With no throttle it slows by the cost of walking alone (it stands on a slope), and by its brake.
    /// What its engine is asked for (<see cref="Vehicle.DriveWork"/>) is what its way took of that: held to its pace or before a wall it is
    /// less than its power, and none where the slope or its speed carries it.
    /// </summary>
    static void Drive(Vehicle v, WalkerDefinition walker, WalkState walk, DriveInput input, float power, Ground under, float dt)
    {
        var d = v.Definition;
        var response = d.Ground ?? Feet;
        float cost = 0;
        int standing = 0;
        foreach (var leg in walk.Legs)
            if (leg.Planted) (cost, standing) = (cost + response[leg.Ground].Rolling, standing + 1);

        float gravity = VehiclePhysics.Gravity;
        cost = (standing > 0 ? cost / standing : response[GroundType.Dirt].Rolling) * gravity;
        // Its gait's pace is the one real limit of its speed (and a muscle walker's own pace): its power against the cost of walking and
        // its resistance decides under it, so the figure shown is only where that balance lies with its design load.
        float speed = walk.Speed, top = d.Power.Source == PowerSource.Engine ? walker.Pace : MathF.Min(walker.Pace, d.TopSpeed);
        float drag = TopSpeeds.Along(d) * speed * speed / v.Mass;
        float throttle = Math.Clamp(input.Throttle, -1, 1), way = MathF.Sign(throttle), along = speed * way, pull = 0, climb = 0;
        if (way != 0)
        {
            pull = power * VehicleDynamics.UnitsPerWatt / (MathF.Max(MathF.Abs(speed), TopSpeeds.PullSpeed(d)) * v.Mass);
            var forward = new Vector2(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw));
            float grade = Vector2.Dot(under.Grade, forward) * way;
            climb = gravity * grade / MathF.Sqrt(1 + grade * grade);
            float gain = along < 0 ? MathF.Min(walker.Acceleration, pull) + cost + drag : pull - cost - drag - climb;
            if (gain > 0) gain = along >= (way < 0 ? TopSpeeds.Astern(d) : top) ? 0 : MathF.Abs(throttle) * MathF.Min(walker.Acceleration, gain);
            speed += way * gain * dt;
        }

        float slowing = ((way == 0 ? cost + drag : 0) + Math.Clamp(input.Brake, 0, 1) * d.Braking) * dt;
        speed = MathF.Abs(speed) <= slowing ? 0 : speed - MathF.Sign(speed) * slowing;
        // By hand nothing holds it back (user): whether it goes too fast for its legs is the player's to judge.
        if (!input.ByHand) speed = Minded(v, walker, walk, under, speed, top, dt);
        // Before a wall it stops as hard as it brakes and does not set off toward it.
        if (under.Wall) speed = MathF.Sign(walk.Speed) * MathF.Max(0, MathF.Abs(walk.Speed) - d.Braking * dt);
        speed = Math.Clamp(speed, -top, top);
        if (along > 0)
        {
            float pulled = Math.Clamp((speed - walk.Speed) * way / dt + cost + drag + climb, 0, pull);
            v.DriveWork += pulled * v.Mass * along / VehicleDynamics.UnitsPerWatt * dt;
        }

        walk.Speed = speed;
    }

    /// <summary>
    /// The fastest its walk's steps follow the ground down at <paramref name="speed"/>, up to <paramref name="top"/>: while a foot steps the
    /// body goes on down past the one that stands, no lower over it than its knee bends, and the ground where the step ends must still be
    /// within the leg's length. Let run, it outran its steps and fell.
    /// </summary>
    static float Steady(Vehicle v, WalkerDefinition walker, WalkState walk, in Ground under, float speed, float top)
    {
        float down = MathF.Max(under.Down, -Vector2.Dot(under.Grade, new Vector2(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw))) * MathF.Sign(speed));
        float room = walker.Reach(walker.Legs[0]) - walker.Rise(walker.Legs[0], walker.Fold);
        // By the time its steps take at the speed held (a run's are quick): by its walk's slow steps a gentle dip a long way
        // ahead held a runner to a third of its speed on any rolling ground.
        float held = top;
        for (int pass = 0; pass < DownPasses && down > 1e-3f; pass++)
            held = MathF.Min(top, DownPace * room / (down * Rhythm.At(walker, held, share: Share(walker, walk)).Held));

        return held;
    }

    /// <summary>
    /// The <paramref name="speed"/> its walk holds to for the ground ahead, up to <paramref name="top"/>, unless the player drives it by hand
    /// (<see cref="DriveInput.ByHand"/>).
    /// </summary>
    static float Minded(Vehicle v, WalkerDefinition walker, WalkState walk, in Ground under, float speed, float top, float dt)
    {
        float held = Steady(v, walker, walk, under, speed, top);
        // Backing it is held slower on steep ground, where it holds its footing less well than going ahead.
        if (speed < 0)
        {
            float steep = MathF.Max(MathF.Abs(Vector2.Dot(under.Grade, new Vector2(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw)))), under.Down);
            held = MathF.Min(held, top * float.Lerp(1, BackSteepShare, Math.Clamp((steep - BackSteepFrom) / (BackSteepTo - BackSteepFrom), 0, 1)));
        }

        return MathF.Abs(speed) > held ? MathF.Sign(speed) * MathF.Max(held, MathF.Min(MathF.Abs(speed), MathF.Abs(walk.Speed) - v.Definition.Braking * dt)) : speed;
    }

    /// <summary>
    /// The turn for this step (radians per second about up): the one asked of <see cref="WalkerDefinition.TurnRate"/>, come to from its own
    /// (<see cref="WalkState.Turn"/>) as fast as <see cref="TurnPull"/> lets it.
    /// </summary>
    static float Turning(WalkerDefinition walker, WalkState walk, DriveInput input, float dt)
    {
        // No faster than its feet keep up with at their quickest steps, each inside its room round the body.
        float rate = MathF.Min(walker.TurnRate, walker.TurnIn(walker.QuickStance));
        float now = walk.Turn, wanted = Math.Clamp(input.Steer, -1, 1) * rate, most = TurnPull * walker.TurnRate * dt;
        // Its steps are timed for the turn asked from the first of them on; while a slower step is still under way (started
        // before the turn was asked) it turns no faster than that step keeps up with: turned at once, the feet that stood
        // through it were left in the places of those that stepped.
        walk.Asked = MathF.Max(MathF.Abs(wanted), MathF.Abs(now));
        // Of the step the time the others stand: running, its flights before and after are no part of that.
        float slowest = 0, flights = walker.Groups * walker.Running(MathF.Abs(walk.Speed)) * walker.Air;
        foreach (var leg in walk.Legs)
            if (leg.Swings) slowest = MathF.Max(slowest, leg.Lasts - flights);
        if (slowest > 0) wanted = Math.Clamp(wanted, -walker.TurnIn(slowest), walker.TurnIn(slowest));

        return walk.Turn = now + Math.Clamp(wanted - now, -most, most);
    }

    /// <summary>
    /// The body's velocity for this step. Level as planned (with its surge), and swaying over its standing foot. Up or down sprung on its
    /// standing legs toward the height they carry it at (<see cref="Carried"/>) and kicked by its feet pushing off and landing, no higher
    /// than they and its stepping feet reach (<paramref name="highest"/>) and no deeper than <see cref="MostCrouch"/> under the ground;
    /// with both feet up running, it flies the flight its rhythm gives; with none standing otherwise (just put somewhere), over the ground.
    /// Sprung toward an attitude that follows the ground and leans with its stagger, its speeding up (<paramref name="pulled"/>, units per
    /// second each second), its turn, its run, its sway and into a slope along its heading, and rocked by its feet. Gravity and the
    /// angular damping the step will take are given back in advance: its fall in the air is reckoned here.
    /// </summary>
    static void Carry(Vehicle v, WalkerDefinition walker, WalkState walk, BodyReference body, in Frame frame, in Ground under, float plane, float highest,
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
    /// The body's way up and down in a run that leaves the ground, at <paramref name="phase"/> seconds into a step: how far it is over the
    /// height it lands and takes off at (units), its rise (units per second) and what changes that (units per second each second). In the air
    /// it goes as a thrown body does; on the legs it lands on it goes down and up again as on a spring, deepest in the middle of their stand,
    /// so that it leaves the ground as fast as it came down.
    /// </summary>
    internal readonly record struct Leap(float Height, float Rise, float Pull)
    {
        public static Leap At(in Rhythm rhythm, float phase)
        {
            float air = rhythm.Air;
            if (air <= 0) return default;

            const float Gravity = VehiclePhysics.Gravity;
            float off = Gravity * air / 2;
            if (phase < air) return new Leap(Gravity * phase * (air - phase) / 2, off - Gravity * phase, -Gravity);

            float quick = MathF.PI / rhythm.Stance;
            var (sin, cos) = MathF.SinCos(quick * MathF.Min(phase - air, rhythm.Stance));
            return new Leap(-off / quick * sin, -off * cos, off * quick * sin);
        }
    }

    /// <summary>
    /// How fast the body bounces on its legs (radians per second): about once a step.
    /// </summary>
    static float Bounce(in Rhythm rhythm) => MathF.Tau / Math.Clamp(rhythm.Swing + rhythm.Pause, QuickestBounce, SlowestBounce);

    /// <summary>
    /// The height a standing leg <paramref name="i"/> carries the body's origin at: walking, over its foot at its standing height, lower
    /// the further the foot is ahead or behind (<see cref="WalkDip"/>); running, lower and giving in the middle of the stance
    /// (<see cref="RunSquash"/>); and the highest it reaches (both the body's origin's heights).
    /// </summary>
    static (float Wanted, float Most) Carried(WalkerDefinition walker, int i, in LegState state, in Frame frame, Vector2 forward, in Rhythm rhythm)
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

    /// <summary>
    /// A walker's gait at its speed: how far it runs (0: it walks, 1: it runs fully, by its speed between
    /// <see cref="WalkerDefinition.RunFrom"/> and <see cref="WalkerDefinition.RunFull"/>), how long a foot is in the air in a step, the
    /// pause from one step's start to the next's past that (under 0: the next starts before it lands), and how long a foot stands. A foot
    /// stands as long as the body takes to go over it (<see cref="WalkerDefinition.KeepUp"/> of its travel), no longer than its walk's
    /// stance, and the next lands as it leaves; running, its body flies between the two (<see cref="WalkerDefinition.Air"/>, as far as it
    /// runs), in which the feet have time for a long stride.
    /// </summary>
    internal readonly record struct Rhythm(float Run, float Swing, float Pause, float Stance)
    {
        /// <summary>
        /// The time from one step's start to the next's, the part of it no foot is on the ground and the part one is.
        /// </summary>
        public float Step => Swing + Pause;
        public float Air => MathF.Max(0, Step - Stance);
        public float Held => Step - Air;

        /// <summary>
        /// How much it goes as one that leaps from step to step (0: a foot is always down, 1: fully).
        /// </summary>
        public float Leaps => Math.Clamp(Air / (LeapFull * Step), 0, 1);

        public static Rhythm Of(Vehicle v, WalkerDefinition walker, WalkState walk) => At(walker, MathF.Abs(walk.Speed), walk.Asked, Share(walker, walk));

        /// <summary>
        /// The gait of <paramref name="walker"/> at <paramref name="speed"/> and <paramref name="turn"/>, its steps <paramref name="share"/> of their length.
        /// </summary>
        public static Rhythm At(WalkerDefinition walker, float speed, float turn = 0, float share = 1)
        {
            int groups = walker.Groups, others = groups - 1;
            float run = walker.Running(speed);
            float walking = walker.Stance(walker.Swing, walker.Double);
            float stance = speed > 1 ? MathF.Min(walking, WalkerDefinition.KeepUp * share * walker.Travel(run) / speed) : walking;
            // Turning, no longer than leaves each foot inside its room round the body: its steps quicken with its turn (at
            // its walk's rhythm a turn on the spot left the feet of four legs in each other's places).
            if (turn > 1e-3f) stance = MathF.Min(stance, MathF.Max(walker.QuickStance, walker.TurnIn(1) / turn));
            if (walker.Runs) stance = MathF.Max(stance, walker.LeastStance);
            // Its walk's swing with what is left of the stance as pauses; shorter than that, one foot down as the other comes up,
            // and running, all in the air in between. A foot always stands as long as its body goes over it: held to a slow rhythm
            // and the rest of its speed made up in the air, it slid along over legs that did not keep up with the ground.
            float step = (stance >= others * walker.Swing ? walker.Swing + (stance - others * walker.Swing) / groups : stance / others) + run * walker.Air;
            float swing = groups * step - stance;
            return new Rhythm(run, swing, step - swing, stance);
        }
    }

    /// <summary>
    /// It starts to fall: tipped <see cref="WalkState.Toward"/> (its heading's forward where it was thrown no way) about its feet, those in
    /// the air near the ground (a step under way, just put somewhere) set down where they are to tip on.
    /// </summary>
    static void Topple(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, BodyReference body, in Frame frame, Vector2 forward)
    {
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            ref var leg = ref walk.Legs[i];
            if (leg.Planted || physics.Floor(leg.Foot.X, leg.Foot.Z, leg.Foot.Y, v.Id.Value) is not { } under || leg.Foot.Y - under.Y > walker.StepHeight) continue;

            (leg.Foot.Y, leg.Normal, leg.Planted, leg.Rests, leg.Push) = (under.Y, Vector3.UnitY, true, 0b11111, 0);
        }

        if (walk.Toward.LengthSquared() < 1e-8f) walk.Toward = forward;
        walk.Run = null;
        // A kick under way or asked ends with the fall: left set, its gait never stepped again once it got up.
        (walk.Toppling, walk.Phase, walk.Swinging, walk.Stagger, walk.Striking, walk.StrikeAsk, walk.Slide, walk.Aloft) = (true, 0, -1, Vector2.Zero, -1, null, Vector2.Zero, 0);
        body.Awake = true;
        // It falls from how it went, not from how its legs were moving its body just then: brought up at once onto a foot that
        // landed high (on another vehicle) and let go with that speed, it was thrown tens of metres into the air.
        var going = frame.Velocity.Linear with { Y = Math.Clamp(frame.Velocity.Linear.Y, -MostSink, FallRise) };
        body.Velocity = new BodyVelocity(going, frame.Velocity.Angular);
        // One that collapses keeps its feet where they stand and comes down between them.
        if (walker.Collapses)
        {
            for (int i = 0; i < walk.Legs.Length; i++) (walk.Legs[i].Swings, walk.Legs[i].Push) = (false, 0);
            return;
        }

        var toward = new Vector3(walk.Toward.X, 0, walk.Toward.Y);
        body.Velocity = new BodyVelocity(going, frame.Velocity.Angular + Vector3.Cross(Vector3.UnitY, toward) * ToppleSpin);
        body.Awake = true;
    }

    /// <summary>
    /// A falling walker: its legs bodies hinged to its own (<see cref="WalkerLimbs"/>), it comes down as physics has it, pushed on
    /// the way it falls (<see cref="TipPush"/>), until it is past its fall tilt, or has stood short of it for
    /// <see cref="ToppleSeconds"/>; then it is down. One that collapses comes down on its body between its feet.
    /// </summary>
    static void Falling(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, BodyReference body, in Frame frame, float dt)
    {
        var d = v.Definition;
        body.ApplyImpulse(VehicleDynamics.AirAndWater(d, v.Mass, frame.Velocity.Linear, frame.Origin) * dt, Vector3.Zero);
        walk.Phase += dt;
        float tilt = MathF.Acos(Math.Clamp(frame.Up.Y, -1, 1));
        if (walker.Collapses && tilt <= walker.FallTilt && !walk.Legs[0].Jointed)
        {
            // Its legs buckle: its body comes down on the ground between its feet, which drag it to a stop and hold it level.
            var velocity = body.Velocity;
            float held = MathF.Exp(-CollapseDrag * dt);
            body.Velocity = new BodyVelocity(velocity.Linear with { X = velocity.Linear.X * held, Z = velocity.Linear.Z * held }, velocity.Angular * held);
            if (walk.Phase > CollapseSeconds && velocity.Linear.LengthSquared() < CollapseStill * CollapseStill || walk.Phase > ToppleSeconds)
                (walk.Fallen, walk.Toppling) = (true, false);
            Loose(v, walker, walk, physics, frame, dt);
            return;
        }

        if (tilt > walker.FallTilt || walk.Phase > ToppleSeconds)
        {
            (walk.Fallen, walk.Toppling) = (true, false);
            return;
        }

        // Pushed on over the way it falls until it is down: on a wide stand it stood there stiff.
        var toward = new Vector3(walk.Toward.X, 0, walk.Toward.Y);
        body.Velocity.Angular += Vector3.Cross(Vector3.UnitY, toward) * (TipPush * dt);
    }

    /// <summary>
    /// The legs of a walker that collapses or lies collapsed, one physics step (one that goes over has hinged bodies for legs,
    /// <see cref="WalkerLimbs"/>). A foot that still stands holds its place while its leg reaches it, the knee giving as the hip
    /// comes down. One that lost the ground keeps the place it had from the body then (<see cref="LegState.Rest"/>); only the
    /// ground it meets folds the leg, no further than <see cref="Folded"/>, and its knee is kept out of the ground
    /// (<see cref="LegState.Bend"/>).
    /// </summary>
    static void Loose(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, in Frame frame, float dt)
    {
        var back = Quaternion.Conjugate(frame.Pose.Orientation);
        float yaw = frame.Yaw, turned = 1 - MathF.Exp(-SoleTurn * dt);
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            var hip = frame.World(leg.Hip);
            float reach = walker.Reach(leg), most = reach + leg.Ankle, least = MathF.Max(MathF.Abs(leg.Thigh - leg.Shin), Folded * reach) + leg.Ankle;
            state.Swings = false;
            if (state.Planted && (walk.Fallen || Vector3.Distance(hip, Ankle(leg, state)) > reach * Overstretch))
                (state.Planted, state.Rests, state.Push, state.Locked) = (false, 0, 0, false);

            if (!state.Planted)
            {
                if (!state.Locked) (state.Rest, state.Locked) = (Vector3.Transform(state.Foot - frame.Origin, back), true);

                var at = frame.World(state.Rest);
                bool lies = false;
                // Within its leg's length of the hip, on the ground; twice, for a foot the ground lifts nearer the hip than the leg folds.
                for (int pass = 0; pass < 2; pass++)
                {
                    var from = at - hip;
                    float far = from.Length();
                    if (far > most) at = hip + from * (most / far);
                    else if (far < least)
                    {
                        // Out along the ground, the way it lay from the hip (its knee's way where it lay under it).
                        var level = Flat(from);
                        if (level.LengthSquared() < 1e-4f) level = Flat(KneeWay(leg, frame.Pose.Orientation));
                        level = level.LengthSquared() > 1e-6f ? Vector3.Normalize(level) : new Vector3(frame.Forward.X, 0, frame.Forward.Z);
                        float drop = Math.Clamp(from.Y, -least, least);
                        at = hip + level * MathF.Sqrt(least * least - drop * drop) + Vector3.UnitY * drop;
                    }

                    if (physics.Floor(at.X, at.Z, MathF.Max(at.Y, hip.Y), v.Id.Value) is { } under && at.Y <= under.Y) (at.Y, lies) = (under.Y, true);
                }

                // On the ground its sole lies flat; in the air its ankle is locked as the rest.
                var normal = Vector3.Lerp(state.Normal, lies ? Vector3.UnitY : frame.Up, turned);
                (state.Foot, state.Normal) = (at, normal.LengthSquared() > 1e-6f ? Vector3.Normalize(normal) : frame.Up);
                (state.Yaw, state.Toes) = (state.Yaw + Turn(yaw + leg.Toes - state.Yaw) * turned, default);
            }

            state.Bend = Bend(v, leg, state, physics, hip, frame.Pose.Orientation);
        }

        walk.Swinging = -1;
    }

    /// <summary>
    /// The way the knee of <paramref name="leg"/> bends on a body turned by <paramref name="rotation"/> (world, before it is squared
    /// to the leg's line): the body's front or back, or its up for a knee that bends outward (in a splayed leg's plane that is up
    /// and out).
    /// </summary>
    internal static Vector3 KneeWay(LegDefinition leg, Quaternion rotation) => Vector3.Transform(leg.Knee switch
    {
        KneeBend.Outward => Vector3.UnitY,
        KneeBend.Backward => -Vector3.UnitZ,
        _ => Vector3.UnitZ,
    }, rotation);

    /// <summary>
    /// The way a locked leg's knee bends (world, unit): as it is built (<see cref="KneeWay"/>), turned up and out to its side as
    /// far as keeps the knee over the ground (a walker lying on its front, its knees would be in it).
    /// </summary>
    static Vector3 Bend(Vehicle v, LegDefinition leg, in LegState state, VehiclePhysics physics, Vector3 hip, Quaternion rotation)
    {
        var ankle = Ankle(leg, state);
        var reach = ankle - hip;
        float far = reach.Length();
        if (far < 1e-3f) return Vector3.Zero;

        var down = reach / far;
        far = Math.Clamp(far, MathF.Abs(leg.Thigh - leg.Shin), leg.Thigh + leg.Shin);
        Vector3 Square(Vector3 way) => way - down * Vector3.Dot(way, down);
        var right = Vector3.Transform(Vector3.UnitX, rotation);
        var wanted = Square(KneeWay(leg, rotation));
        if (wanted.LengthSquared() < 1e-6f) wanted = Square(right);
        wanted = Vector3.Normalize(wanted);
        float cos = Math.Clamp((leg.Thigh * leg.Thigh + far * far - leg.Shin * leg.Shin) / (2 * leg.Thigh * far), -1, 1);
        float along = leg.Thigh * cos, out_ = leg.Thigh * MathF.Sqrt(1 - cos * cos);
        var knee = hip + down * along + wanted * out_;
        float lack = (physics.Floor(knee.X, knee.Z, MathF.Max(knee.Y, hip.Y), v.Id.Value)?.Y ?? float.MinValue) + KneeClear - knee.Y;
        var up = Square(Vector3.UnitY);
        if (lack <= 0 || out_ < 1e-3f || up.LengthSquared() < 1e-6f) return wanted;

        up = Vector3.Normalize(up);
        float gain = out_ * (up.Y - wanted.Y);
        float share = gain > 1e-3f ? Math.Clamp(lack / gain, 0, 1) : 1;
        // Out to its own side on the way up: straight up through the leg's line, both knees would cross it at once.
        var side = Square(right * MathF.Sign(leg.Hip.X));
        var turned = Vector3.Lerp(wanted, up, share) + side * (share * (1 - share));
        return turned.LengthSquared() > 1e-6f ? Vector3.Normalize(turned) : up;
    }

    /// <summary>
    /// Where a foot of leg <paramref name="i"/> stands under its hip with the body's centre of mass at <paramref name="centre"/> heading
    /// <paramref name="yaw"/> (the height the centre's).
    /// </summary>
    static Vector3 Place(VehicleDefinition d, WalkerDefinition walker, int i, Vector3 centre, float yaw)
    {
        var leg = walker.Legs[i];
        var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        var mass = Vector3.Transform(d.CentreOfMass with { Y = 0 }, heading);
        return centre - mass + Vector3.Transform(Stood(walker, leg) with { Y = 0 }, heading);
    }

    /// <summary>
    /// A foot's ankle: over its sole's middle by the ankle's height along the sole's up, behind it by how far the sole reaches ahead.
    /// </summary>
    internal static Vector3 Ankle(LegDefinition leg, in LegState state)
    {
        var (foot, normal) = Sole(leg, state);
        var toes = state.Toes != Vector3.Zero ? state.Toes : Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, state.Yaw));
        return foot + normal * leg.Ankle - toes * leg.SoleAhead;
    }

    /// <summary>
    /// The same as it is drawn: behind the sole's middle along the sole, however that is turned.
    /// </summary>
    internal static Vector3 Drawn(LegDefinition leg, in LegState state)
    {
        var (foot, up) = Sole(leg, state);
        var ahead = new Vector3(MathF.Sin(state.Yaw), 0, MathF.Cos(state.Yaw));
        return foot + up * leg.Ankle - Vector3.Normalize(ahead - up * Vector3.Dot(ahead, up)) * leg.SoleAhead;
    }

    /// <summary>
    /// How fast an ankle turns a sole onto the ground it comes down on, and how fast a foot's heel comes up as its walk pushes off (radians per second, for legs of five metres; slower on
    /// longer ones, <see cref="RunGait.Slow"/>): laid down or tipped up at once, a foot seemed to twitch.
    /// </summary>
    const float AnkleSettles = 6, PushTurns = 6;

    static float Slow(WalkerDefinition walker) => MathF.Sqrt(RunGait.SizeOf(walker));

    /// <summary>
    /// A sole's up on its way from <paramref name="from"/> to <paramref name="to"/>, turned by <paramref name="most"/> radians at most.
    /// </summary>
    static Vector3 Tilted(Vector3 from, Vector3 to, float most)
    {
        if (from.LengthSquared() < 1e-6f || to.LengthSquared() < 1e-6f) return to;

        (from, to) = (Vector3.Normalize(from), Vector3.Normalize(to));
        float angle = MathF.Acos(Math.Clamp(Vector3.Dot(from, to), -1, 1));
        if (angle <= most || angle > 3) return to;

        var side = Vector3.Normalize(to - from * Vector3.Dot(to, from));
        return Vector3.Normalize(from * MathF.Cos(most) + side * MathF.Sin(most));
    }

    /// <summary>
    /// A sole that has come down goes on lying down on the ground it found under it, as far as its ankle tilts.
    /// </summary>
    static void Settle(WalkerDefinition walker, ref LegState state, float dt)
    {
        float slope = state.Slope.Length(), most = MathF.Tan(walker.AnkleTilt);
        var tilt = slope > most ? state.Slope * (most / slope) : state.Slope;
        state.Normal = Tilted(state.Normal, new Vector3(-tilt.X, 1, -tilt.Y), AnkleSettles / Slow(walker) * dt);
    }

    /// <summary>
    /// A foot's sole as it is: a standing one pushing off turned about its toes by its <see cref="LegState.Push"/>, its middle lifted.
    /// </summary>
    internal static (Vector3 Foot, Vector3 Normal) Sole(LegDefinition leg, in LegState state)
    {
        if (!state.Planted || !(state.Push > 0)) return (state.Foot, state.Normal);

        var normal = state.Normal.LengthSquared() > 1e-6f ? Vector3.Normalize(state.Normal) : Vector3.UnitY;
        var toes = new Vector3(MathF.Sin(state.Yaw), 0, MathF.Cos(state.Yaw));
        toes = Vector3.Normalize(toes - normal * Vector3.Dot(toes, normal));
        var tip = state.Foot + toes * (leg.Sole.Y / 2);
        float cos = MathF.Cos(state.Push), sin = MathF.Sin(state.Push);
        return (tip - (toes * cos - normal * sin) * (leg.Sole.Y / 2), normal * cos + toes * sin);
    }

    /// <summary>
    /// What the display draws of a leg's foot: its sole as it is (<see cref="Sole"/>), <paramref name="sunk"/> units into the ground's slope
    /// (<see cref="Sunk"/>).
    /// </summary>
    public static LegView View(LegDefinition leg, in LegState state, float sunk = 0)
    {
        var (foot, normal) = Sole(leg, state);
        if (sunk > 0) foot -= Vector3.Normalize(new Vector3(-state.Slope.X, 1, -state.Slope.Y)) * sunk;
        return new LegView(foot, state.Yaw, normal, state.Planted, state.Bend, state.Ground) { Toes = state.Toes };
    }

    /// <summary>
    /// The legs of a walker put down fallen: straight from its hips along its body, to be locked so (<see cref="WalkerLimbs"/>).
    /// </summary>
    static void Limp(VehicleDefinition d, WalkState walk, Vector3 origin, Quaternion rotation)
    {
        var walker = d.Walker!;
        float yaw = Yaw(rotation);
        var up = Vector3.Transform(Vector3.UnitY, rotation);
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var leg = walker.Legs[i];
            var hip = origin + Vector3.Transform(leg.Hip, rotation);
            walk.Legs[i] = walk.Legs[i] with
            {
                Foot = hip - up * (walker.Reach(leg) + leg.Ankle) + Vector3.Transform(Vector3.UnitZ * leg.SoleAhead, rotation),
                Yaw = yaw + leg.Toes, Normal = up, Planted = false, Rests = 0, Swings = false, Push = 0, Locked = false, Bend = Vector3.Zero,
                Toes = Vector3.Transform(new Vector3(MathF.Sin(leg.Toes), 0, MathF.Cos(leg.Toes)), rotation),
            };
        }

        walk.Swinging = -1;
    }

    static float Smooth(float t) => t * t * (3 - 2 * t);

    /// <summary>
    /// An angle brought within half a turn either way.
    /// </summary>
    static float Turn(float angle) => MathF.IEEERemainder(angle, MathF.Tau);

    static Vector3 Flat(Vector3 v) => v with { Y = 0 };
}
