using System.Numerics;
using BepuPhysics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A walker's legs and body (<see cref="WalkerDefinition"/>), one physics step at a time. Standing, the body is carried: each step its
/// velocity is set to what the walker does (its speed along its heading, its turn, the height its legs stand at over the ground under its
/// hips, an attitude that follows that ground and leans with its stagger, its speeding up and its turns), and the physics only answers
/// what it meets. What the physics did to that velocity by the next step (a crash, a blast, a wall) is a knock: it slows it or throws it
/// aside (its stagger, which its feet step to catch) and costs it balance, as its bad footings do. With no balance left it topples: a real
/// body tipping about its feet, then down for good. The feet step in their groups' turn, each put down where its hip will be over it
/// halfway through its next stand, for as long as it moves or stands askew; the legs carry nothing themselves. As a fully physical
/// pendulum all the time it was slow, unsteady and thrown into the air by uneven ground.
/// </summary>
internal static class WalkerDynamics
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
    /// How far a stepping foot trails behind where it left and reaches out past where it lands to be at rest on the ground there, at
    /// most (shares of the way it is carried from its hip in the step), and the most of the body's speed it lands at rest for.
    /// </summary>
    const float LeaveTrail = 0.6f, LandReach = 2, LandMatch = 0.85f;
    /// <summary>
    /// The gliding step's lift over a step (its highest, 1, a quarter into it), and the shortest a step is taken to last (seconds).
    /// </summary>
    const float GlideArc = 256f / 27, ShortestSwing = 0.05f;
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
    /// The body rides its legs as a mass on springs, bouncing once or so a step: the springs' damping (a share of critical; the attitude's
    /// own), the shortest and longest a bounce takes (seconds, its legs' rhythm between) and how fast a surge dies away (per second).
    /// </summary>
    const float BounceDamping = 0.35f, RockDamping = 0.45f, QuickestBounce = 0.3f, SlowestBounce = 1, SurgeFade = 6;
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
    /// is ahead or behind at most; running, it gives under the body in the middle of its stance as a spring.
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
    /// How fast its turn comes to the one asked (in turn rates per second).
    /// </summary>
    const float TurnPull = 3;
    /// <summary>
    /// The balance a footing costs: a trip on what a foot doesn't step over (at full speed; a share of it standing), a foot put down off
    /// the ground's plane by more than <see cref="RoughFree"/> of its leg (per leg length past it, at full speed; half standing), a sole on
    /// ground steeper than its ankle takes (per ankle tilt past it) and a foot that finds no ground in its reach (per second).
    /// </summary>
    const float TripCost = 0.6f, TripStanding = 0.3f, RoughFree = 0.15f, RoughCost = 2.5f, SteepCost = 1.5f, HangCost = 0.6f;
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
    /// The share of a leg's bad footing that costs a walker on four legs or more its balance while one other leg is in trouble too.
    /// </summary>
    const float TwoLegs = 0.5f;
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
    /// Builds <see cref="Support"/> of the points of <paramref name="walk"/>'s planted soles that rest on the ground.
    /// </summary>
    static void Soles(WalkerDefinition walker, WalkState walk)
    {
        var support = Support;
        support.Clear();
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var state = walk.Legs[i];
            if (!state.Planted) continue;

            var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, state.Yaw);
            for (int k = 0; k < 5; k++)
            {
                if ((state.Rests & (1 << k)) == 0) continue;

                var place = k < 4 ? Corners[k] * walker.Legs[i].Sole / 2 : Vector2.Zero;
                var rest = state.Foot + Vector3.Transform(new Vector3(place.X, 0, place.Y), heading);
                support.Add(new Vector2(rest.X, rest.Z));
            }
        }

        support.Build();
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
    /// The shares of getting up: until <see cref="RiseTurned"/> the body is turned upright and brought over its feet, as low as
    /// its knees bend, while its feet are set under it a group at a time (from <see cref="RiseFeetFrom"/> on); then it stands up.
    /// <see cref="RiseBump"/> of its body's height is how far it is lifted over the straight way while it turns, so that it does
    /// not go through the ground, and <see cref="RiseLift"/> step heights how high a foot is lifted on its way.
    /// </summary>
    const float RiseTurned = 0.55f, RiseFeetFrom = 0.1f, RiseBump = 0.2f, RiseLift = 2;

    /// <summary>
    /// A fallen walker starts to get up, to stand with its origin at <paramref name="origin"/> heading <paramref name="yaw"/>: its
    /// legs are no bodies any more, each foot starts from where it lies.
    /// </summary>
    public static void Rise(Vehicle v, VehiclePhysics physics, Vector3 origin, float yaw)
    {
        if (v.Walk is not { Fallen: true } walk) return;

        v.Limbs?.Remove(physics);
        v.Limbs = null;
        var body = physics.Simulation.Bodies[v.Body];
        var frame = new Frame(v.Definition, body.Pose, body.Velocity);
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            ref var leg = ref walk.Legs[i];
            (leg.From, leg.FromYaw, leg.Planted, leg.Swings, leg.Jointed, leg.Locked, leg.Push, leg.Rests, leg.Blocked) = (leg.Foot, leg.Yaw, false, false, false, false, 0, 0, false);
        }

        (walk.Rise, walk.RiseFrom, walk.RiseTurn, walk.RiseTo, walk.RiseYaw) = (1e-4f, frame.Origin, frame.Pose.Orientation, origin, yaw);
        (walk.Toppling, walk.Balance, walk.Stagger, walk.Speed, walk.Turn, walk.Striking, walk.StrikeAsk) = (false, 0, Vector2.Zero, 0, 0, -1, null);
    }

    /// <summary>
    /// One step of getting up: the body is carried along its way (not by physics: it is set there), the feet to their places.
    /// At the end it stands as one put there, on the feet it set down.
    /// </summary>
    static void Rising(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, BodyReference body, float dt)
    {
        var d = v.Definition;
        walk.Rise += dt;
        float s = MathF.Min(1, walk.Rise / MathF.Max(walker.RiseSeconds, 0.1f));
        float turned = Smooth(Math.Clamp(s / RiseTurned, 0, 1)), up = Smooth(Math.Clamp((s - RiseTurned) / (1 - RiseTurned), 0, 1));
        var upright = Quaternion.CreateFromAxisAngle(Vector3.UnitY, walk.RiseYaw);
        float drop = walker.Legs.Min(l => walker.Rise(l, walker.Stand) - walker.Rise(l, walker.Fold));
        var crouch = walk.RiseTo - Vector3.UnitY * drop;
        var at = Vector3.Lerp(walk.RiseFrom, crouch, turned) + Vector3.UnitY * (RiseBump * d.Size.Y * MathF.Sin(MathF.PI * turned));
        at = Vector3.Lerp(at, walk.RiseTo, up);
        var turn = Quaternion.Normalize(Quaternion.Slerp(walk.RiseTurn, upright, turned));
        body.Pose = new RigidPose(at + Vector3.Transform(d.CentreOfMass, turn), turn);
        body.Velocity = default;
        body.Awake = true;

        var centre = walk.RiseTo + Vector3.Transform(d.CentreOfMass, upright);
        int groups = Math.Max(1, walker.Groups);
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            if (state.Planted) continue;

            float window = (RiseTurned - RiseFeetFrom) / groups, from = RiseFeetFrom + window * Math.Clamp(leg.Group, 0, groups - 1);
            float p = Math.Clamp((s - from) / window, 0, 1);
            if (p <= 0) continue;

            var place = Place(d, walker, i, centre, walk.RiseYaw);
            place.Y = physics.Floor(place.X, place.Z, walk.RiseTo.Y, v.Id.Value)?.Y ?? walk.RiseTo.Y - VehicleFitting.Stance(d);
            float heading = walk.RiseYaw + leg.Toes;
            if (p < 1)
            {
                float along = Smooth(p);
                state.Foot = Vector3.Lerp(state.From, place, along) + Vector3.UnitY * (RiseLift * walker.StepHeight * MathF.Sin(MathF.PI * p));
                state.Yaw = state.FromYaw + Turn(heading - state.FromYaw) * along;
                state.Normal = Vector3.Normalize(Vector3.Lerp(state.Normal, Vector3.UnitY, along));
                continue;
            }

            (state.Foot, state.Yaw, state.Normal, state.Planted, state.Rests, state.Bend) = (place, heading, Vector3.UnitY, true, 0b11111, default);
        }

        if (s < 1) return;

        (walk.Fallen, walk.Rise, walk.Lain, walk.Rises, walk.Phase, walk.Swinging, walk.Set, walk.Lift, walk.Surge, walk.Rocking) =
            (false, 0, 0, false, LongestPhase, -1, Vector3.Zero, 0, 0, Vector3.Zero);
        v.Crash.Clear();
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
            Rising(v, walker, walk, physics, body, dt);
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
        float speed = walk.Speed;
        Drive(v, walker, walk, input, power, under, dt);
        float turn = Turning(walker, walk, input, dt);
        (walk.Surge, walk.KickSurge) = (walk.Surge * MathF.Exp(-SurgeFade * dt) + walk.KickSurge, 0);
        float going = walk.Speed + walk.Surge;
        var planned = new Vector3(forward.X * going + walk.Stagger.X, 0, forward.Y * going + walk.Stagger.Y);
        var carried = new Frame(d, frame.Pose, new BodyVelocity(planned, Vector3.UnitY * turn));

        Soles(walker, walk);
        float highest = new Gait(v, walker, walk, physics, ground, carried, input, under.Grade, dt).Step();
        Carry(v, walker, walk, body, carried, under, highest, (walk.Speed - speed) / dt, dt);
        walk.Stagger *= MathF.Exp(-StaggerFade * dt);
    }

    /// <summary>
    /// The level unit vector along <paramref name="v"/>'s horizontal part (x, z; its heading's forward where it has none).
    /// </summary>
    static Vector2 Level(Vector3 v) => new Vector2(v.X, v.Z) is var flat && flat.LengthSquared() > 1e-8f ? Vector2.Normalize(flat) : Vector2.UnitY;

    /// <summary>
    /// What cost a walker balance, for the trace: a knock on the body (a blow, a leg's push back off whoever it struck, a collision), a twist,
    /// a standing leg torn off its footing, bad footing, being destroyed.
    /// </summary>
    internal enum Drain { Knock, Spin, Torn, Footing, Destroyed, Count }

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
    /// under its hips' places and ahead, behind and to its sides; and how steeply it goes down ahead.
    /// </summary>
    readonly record struct Ground(float Height, Vector2 Grade, float Down, bool Wall = false);

    /// <summary>
    /// How much steeper than its ankles tilt the ground may rise from where it stands to where a foot is put (a step's rise at
    /// the least) before it is a wall: no foot is put on it, its body is not lifted for it, and it stops short of it. Taken for
    /// ground, a cliff's top had its legs reach up the wall and it fell.
    /// </summary>
    const float WallOver = 1.5f;
    const int WallSamples = 4;

    /// <summary>
    /// The most the ground may rise over <paramref name="far"/> units from where a walker stands and still be stepped on.
    /// </summary>
    static float Climbable(WalkerDefinition walker, float far) => MathF.Max(walker.StepHeight, WallOver * MathF.Tan(walker.AnkleTilt) * far);

    static Ground Under(Vehicle v, WalkerDefinition walker, VehiclePhysics physics, in Frame frame, Vector2 forward)
    {
        var centre = frame.Pose.Position;
        float fallback = frame.Origin.Y - VehicleFitting.Stance(v.Definition);
        float Top(Vector2 p) => physics.Floor(p.X, p.Y, centre.Y, v.Id.Value)?.Y ?? fallback;
        var c = new Vector2(centre.X, centre.Z);
        float here = Top(c);
        // What rises as a wall from where it stands counts no higher than ground it could step on.
        float At(Vector2 p) => MathF.Min(Top(p), here + Climbable(walker, Vector2.Distance(p, c)));

        float yaw = MathF.Atan2(forward.X, forward.Y), height = 0, along = 0, across = 0;
        for (int i = 0; i < walker.Legs.Count; i++)
        {
            var leg = walker.Legs[i];
            var place = Place(v.Definition, walker, i, centre, yaw);
            var ahead = place + frame.Velocity.Linear * LookAhead;
            float lowest = MathF.Min(At(new Vector2(place.X, place.Z)), At(new Vector2(ahead.X, ahead.Z)));
            height += lowest + walker.HipHeight(leg) - leg.Hip.Y;
            along = MathF.Max(along, walker.Stride(leg) / 2);
            across = MathF.Max(across, MathF.Abs(leg.Hip.X));
        }

        var side = new Vector2(forward.Y, -forward.X);
        along = MathF.Max(along, 1);
        across = MathF.Max(across, 1);
        float rise = (At(c + forward * along) - At(c - forward * along)) / (2 * along);
        float tilt = (At(c + side * across) - At(c - side * across)) / (2 * across);
        // How steeply the ground goes down the way it goes, at its steepest within as far ahead as it takes to slow down (0: not down).
        float going = Vector2.Dot(new Vector2(frame.Velocity.Linear.X, frame.Velocity.Linear.Z), forward);
        float far = along + going * going / (2 * v.Definition.Braking);
        float down = 0;
        for (int k = 1; k <= DownSamples; k++)
        {
            float reach = far * k / DownSamples;
            down = MathF.Max(down, (here - At(c + forward * (MathF.Sign(going) * reach))) / reach);
        }

        // A wall the way it goes (or is asked to), in the lanes of its middle and its outer feet, within where it stops.
        bool wall = false;
        float way = going != 0 ? MathF.Sign(going) : MathF.Sign(v.Input.Throttle), nose = v.Definition.Size.Z / 2;
        for (int k = 1; k <= WallSamples && way != 0 && !wall; k++)
        {
            float reach = nose + (far - along + 2 * along) * k / WallSamples;
            for (int lane = -1; lane <= 1 && !wall; lane++)
            {
                var from = c + side * (lane * across);
                wall = Top(from + forward * (way * reach)) > Top(from) + Climbable(walker, reach);
            }
        }

        return new Ground(height / walker.Legs.Count, forward * rise + side * tilt, down, wall);
    }

    /// <summary>
    /// Its own speed for this step. Its power pays first for the cost of walking (on the ground its feet stand on) and the grade it climbs;
    /// its resistance at speed (<see cref="TopSpeeds.Along"/>) takes its share, and what is left drives it, no harder than
    /// <see cref="WalkerDefinition.Acceleration"/> and no faster than its gait's <see cref="WalkerDefinition.Pace"/>. Power short of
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
            if (gain > 0) gain = along >= top ? 0 : MathF.Abs(throttle) * MathF.Min(walker.Acceleration, gain);
            speed += way * gain * dt;
        }

        float slowing = ((way == 0 ? cost + drag : 0) + Math.Clamp(input.Brake, 0, 1) * d.Braking) * dt;
        speed = MathF.Abs(speed) <= slowing ? 0 : speed - MathF.Sign(speed) * slowing;
        // Down a slope it holds back: while a foot steps the body goes on down past the one that stands, no lower over it than
        // its knee bends, and the ground where the step ends must still be within the leg's length. Let run, it outran its
        // steps and fell.
        float down = MathF.Max(under.Down, -Vector2.Dot(under.Grade, new Vector2(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw))) * MathF.Sign(speed));
        float room = walker.Reach(walker.Legs[0]) - walker.Rise(walker.Legs[0], walker.Fold);
        // By the time its steps take at the speed held (a run's are quick): by its walk's slow steps a gentle dip a long way
        // ahead held a runner to a third of its speed on any rolling ground.
        float held = top;
        for (int pass = 0; pass < DownPasses && down > 1e-3f; pass++)
            held = MathF.Min(top, DownPace * room / (down * Rhythm.At(walker, held).Step));
        // Backing it is held slower on steep ground, where it holds its footing less well than going ahead.
        if (speed < 0)
        {
            float steep = MathF.Max(MathF.Abs(Vector2.Dot(under.Grade, new Vector2(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw)))), under.Down);
            held = MathF.Min(held, top * float.Lerp(1, BackSteepShare, Math.Clamp((steep - BackSteepFrom) / (BackSteepTo - BackSteepFrom), 0, 1)));
        }

        if (MathF.Abs(speed) > held) speed = MathF.Sign(speed) * MathF.Max(held, MathF.Min(MathF.Abs(speed), MathF.Abs(walk.Speed) - d.Braking * dt));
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
        float slowest = 0;
        foreach (var leg in walk.Legs)
            if (leg.Swings) slowest = MathF.Max(slowest, leg.Lasts);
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
    static void Carry(Vehicle v, WalkerDefinition walker, WalkState walk, BodyReference body, in Frame frame, Ground under, float highest,
        float pulled, float dt)
    {
        var d = v.Definition;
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
        if (flying) rise = VehiclePhysics.Gravity * (MathF.Max(0, -rhythm.Pause) / 2 - walk.Phase);
        else if (!standing) rise = Math.Clamp((height + offset - y) * HeightRate, -MostSink, MostRise);
        else
        {
            var level = new Vector2(frame.Velocity.Linear.X, frame.Velocity.Linear.Z);
            float now = walk.Lift, follows = Vector2.Dot(under.Grade, level);
            float sprung = now + (omega * omega * (height + offset - y) + 2 * BounceDamping * omega * (follows - now)) * dt + walk.KickUp;
            float top = MathF.Max(MathF.Min(reached, ceiling), folded), bottom = MathF.Min(deepest, top);
            rise = Math.Clamp(sprung, (bottom + offset - y) / dt, (top + offset - y) / dt);
            // Held by a limit, the spring keeps its own speed but no more than toward it: it neither plunges on past it nor winds up.
            walk.Lift = Math.Clamp(sprung, MathF.Min(rise, 0), MathF.Max(rise, 0));
        }

        rise = Math.Clamp(rise, -MostBounce, MostBounce);
        if (flying || !standing) walk.Lift = rise;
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
        var up = Vector3.Normalize(Vector3.UnitY - along * (rising * (long_ ? 1 : PitchShare)) - across * (tilting * RollShare) + lean);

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
        // A foot pushing off lifts the body walking; running, its leg gives instead (the body bounced at every step).
        var ankle = Vector3.Lerp(Ankle(limb, state), Ankle(limb, state with { Push = 0 }), rhythm.Run);
        var hip = frame.World(limb.Hip);
        float reach = walker.Reach(limb), level = new Vector2(hip.X - ankle.X, hip.Z - ankle.Z).Length();
        float most = MathF.Sqrt(MathF.Max(0, reach * reach - level * level));
        float half = MathF.Max(1, walker.Travel(rhythm.Run) / 2);
        // From where the foot stands of itself (a splayed one's place is not under its hip: taken from the hip, its legs fore and aft
        // each asked another height and the body dropped as one of them stepped).
        var place = frame.World(limb.Hip + new Vector3(limb.Splay.X, 0, limb.Splay.Y));
        float u = Vector2.Dot(new Vector2(place.X - ankle.X, place.Z - ankle.Z), forward) / half, near = MathF.Min(u * u, 1);
        float walking = walker.Rise(limb, walker.Stand) * (1 - WalkDip * near);
        float running = walker.Rise(limb, walker.Stand - WalkerDefinition.RunCrouch) * (1 - RunSquash * (1 - near));
        return (ankle.Y + float.Lerp(walking, running, rhythm.Run) - limb.Hip.Y, ankle.Y + most - limb.Hip.Y);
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
    /// stance, and its steps follow one another as quickly as keeps a foot always down. Only where that would be quicker than its
    /// quickest steps (<see cref="WalkerDefinition.Quickest"/>) its feet are in the air together for the rest of a step.
    /// </summary>
    internal readonly record struct Rhythm(float Run, float Swing, float Pause, float Stance)
    {
        /// <summary>
        /// The time from one step's start to the next's.
        /// </summary>
        public float Step => Swing + Pause;

        public static Rhythm Of(Vehicle v, WalkerDefinition walker, WalkState walk) => At(walker, MathF.Abs(walk.Speed), walk.Asked);

        public static Rhythm At(WalkerDefinition walker, float speed, float turn = 0)
        {
            int groups = walker.Groups, others = groups - 1;
            float run = walker.Running(speed);
            float walking = walker.Stance(walker.Swing, walker.Double);
            float stance = speed > 1 ? MathF.Min(walking, WalkerDefinition.KeepUp * walker.Travel(run) / speed) : walking;
            // Turning, no longer than leaves each foot inside its room round the body: its steps quicken with its turn (at
            // its walk's rhythm a turn on the spot left the feet of four legs in each other's places).
            if (turn > 1e-3f) stance = MathF.Min(stance, MathF.Max(walker.QuickStance, walker.TurnIn(1) / turn));
            if (walker.Runs) stance = MathF.Max(stance, walker.LeastStance);
            // Its walk's swing with what is left of the stance as pauses; shorter than that, one foot down as the other comes up,
            // and running, all in the air between steps for its flight's share of one. Its steps follow as quickly as its speed
            // takes its body over its feet: held to a slow rhythm and the rest of its speed made up in the air, it slid along
            // over legs that did not keep up with the ground.
            float step = stance >= others * walker.Swing ? walker.Swing + (stance - others * walker.Swing) / groups : stance / (others - walker.Flight * run);
            if (walker.Runs) step = MathF.Max(step, walker.Quickest);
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
        // A kick under way or asked ends with the fall: left set, its gait never stepped again once it got up.
        (walk.Toppling, walk.Phase, walk.Swinging, walk.Stagger, walk.Striking, walk.StrikeAsk) = (true, 0, -1, Vector2.Zero, -1, null);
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
                state.Yaw += Turn(yaw + leg.Toes - state.Yaw) * turned;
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
        return foot + normal * leg.Ankle - Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, state.Yaw)) * leg.SoleAhead;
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
    /// What the display draws of a leg's foot: its sole as it is (<see cref="Sole"/>).
    /// </summary>
    public static LegView View(LegDefinition leg, in LegState state)
    {
        var (foot, normal) = Sole(leg, state);
        return new LegView(foot, state.Yaw, normal, state.Planted, state.Bend, state.Ground);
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
            };
        }

        walk.Swinging = -1;
    }

    /// <summary>
    /// The feet's stepping in one physics step: the feet in the air carried on toward where they land, the feet that hang let down, and a
    /// new step started when the last one's time and pause are over and the walker moves, turns or stands askew. Running, the next step
    /// starts before the last one lands.
    /// </summary>
    readonly struct Gait(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground,
        in Frame frame, DriveInput input, Vector2 grade, float dt)
    {
        readonly Frame _frame = frame;
        readonly Rhythm _rhythm = Rhythm.Of(v, walker, walk);

        /// <summary>
        /// How fast it goes as a share of its top speed (0 to 1).
        /// </summary>
        float Going => Math.Clamp(MathF.Abs(walk.Speed) / MathF.Max(v.Definition.TopSpeed, 1), 0, 1);

        Vector2 Way => Level(_frame.Velocity.Linear.LengthSquared() > 1 ? _frame.Velocity.Linear : _frame.Forward);


        /// <summary>
        /// Steps the feet; returns the highest the body's origin may stand for its stepping feet to reach where they land (no limit: the
        /// largest float).
        /// </summary>
        public float Step()
        {
            var (seconds, pause) = (_rhythm.Swing, _rhythm.Pause);
            var ask = walk.StrikeAsk;
            walk.StrikeAsk = null;
            walk.Troubled = 0;
            float clock = dt * Hurry();
            walk.Phase = MathF.Min(walk.Phase + clock, LongestPhase);
            Unplant();
            Push();
            for (int i = 0; i < walk.Legs.Length; i++)
                if (!walk.Legs[i].Planted && !walk.Legs[i].Swings) Hang(i);

            bool stepping = false;
            float highest = float.MaxValue;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                ref var state = ref walk.Legs[i];
                if (!state.Swings) continue;

                state.Swung += clock;
                float progress = MathF.Min(state.Swung / MathF.Max(state.Lasts, ShortestSwing), 1);
                if (i == walk.Striking)
                {
                    if (!state.Planted) Striking(i, progress);
                    if (state.Planted || progress >= 1) (state.Swings, walk.Striking) = (false, -1);
                    continue;
                }

                if (!state.Planted) highest = MathF.Min(highest, Swing(i, progress));
                if (state.Planted || progress >= 1) state.Swings = false;
                stepping |= state.Swings;
            }

            // No step while a leg kicks: the others hold it up.
            if (ask is { } target && walk.Striking < 0 && !stepping) Strike(target);
            if (walk.Striking >= 0) return highest;

            // On more than two groups a foot left so far behind that its leg is nearly straight steps out of its turn at once: waiting for it, it held the body down as it went on (speeding up, its turn comes too late).
            int due = -1;
            if (walker.Groups > 2)
            {
                float most = DueStretch;
                for (int i = 0; i < walk.Legs.Length; i++)
                {
                    if (!walk.Legs[i].Planted) continue;

                    float stretch = Vector3.Distance(Hip(i), Ankle(walker.Legs[i], walk.Legs[i])) / walker.Reach(walker.Legs[i]);
                    if (stretch > most) (most, due) = (stretch, walker.Legs[i].Group);
                }

                // Two of the others stay down for it.
                int stand = 0;
                for (int i = 0; i < walk.Legs.Length; i++)
                    if (walk.Legs[i].Planted && walker.Legs[i].Group != due) stand++;
                if (stand < 2) due = -1;
            }

            if (due < 0 && (walk.Phase < seconds + pause || stepping && pause >= 0 || !Wants())) return highest;

            int group = due >= 0 ? due : walk.Next;
            // Never all feet up but running: a group steps only while another one stands, or steps itself.
            bool others = false, busy = false;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                var state = walk.Legs[i];
                if (walker.Legs[i].Group != group) others |= state.Planted || state.Swings;
                else busy |= state.Swings;
            }

            if (!others || busy) return highest;

            // On more than two groups two feet of the others stay down for any step: stepping in turn however few stood (a step
            // out of its turn just before), it was left on one foot.
            if (walker.Groups > 2)
            {
                int stand = 0;
                for (int i = 0; i < walk.Legs.Length; i++)
                    if (walk.Legs[i].Planted && walker.Legs[i].Group != group) stand++;
                if (stand < 2) return highest;
            }

            for (int i = 0; i < walk.Legs.Length; i++)
            {
                if (walker.Legs[i].Group != group) continue;

                ref var leg = ref walk.Legs[i];
                var (foot, normal) = Sole(walker.Legs[i], leg);
                (leg.Foot, leg.Normal) = (foot, normal);
                (leg.From, leg.FromYaw, leg.Planted, leg.Rests, leg.Swings, leg.Swung, leg.Lasts) = (foot, leg.Yaw, false, 0, true, 0, seconds);
            }

            (walk.Swinging, walk.Phase, walk.Next) = (group, 0, (group + 1) % walker.Groups);
            Kick(group, 1);
            return highest;
        }

        /// <summary>
        /// Starts a kick at <paramref name="target"/> (world x, z) with the leg whose hip is nearest it, if it stands still and steady on all
        /// its feet, that leg reaches it, and its body stays over the others' feet without it.
        /// </summary>
        void Strike(Vector2 target)
        {
            if (!Kicks(walker) || MathF.Abs(walk.Speed) > StrikeStill || MathF.Abs(walk.Turn) > StrikeTurn || walk.Balance > StrikeSteady) return;
            foreach (var l in walk.Legs)
                if (!l.Planted || l.Swings) return;

            int best = -1;
            float nearest = float.MaxValue;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                var hip = Hip(i);
                float far = Vector2.Distance(new Vector2(hip.X, hip.Z), target);
                if (far < nearest && far <= walker.Reach(walker.Legs[i])) (best, nearest) = (i, far);
            }

            if (best < 0) return;

            ref var state = ref walk.Legs[best];
            state.Planted = false;
            Soles(walker, walk);
            var centre = _frame.Pose.Position;
            if (Support.Count < 3 || Support.Outside(new Vector2(centre.X, centre.Z)) > 0)
            {
                state.Planted = true;
                Soles(walker, walk);
                return;
            }

            var top = Hip(best);
            var at = new Vector3(target.X, 0, target.Y);
            at.Y = (GroundAt(at, top.Y)?.Y ?? state.Foot.Y) + StrikeHeight;
            float reach = StrikeOut * walker.Reach(walker.Legs[best]), far2 = Vector3.Distance(at, top);
            if (far2 > reach) at = top + (at - top) * (reach / far2);

            (state.From, state.FromYaw, state.Rests, state.Swings, state.Swung, state.Lasts, state.Push) = (state.Foot, state.Yaw, 0, true, 0, StrikeSeconds, 0);
            (walk.Striking, walk.StrikeAt) = (best, at);
        }

        /// <summary>
        /// A kicking foot at <paramref name="progress"/> of its kick: drawn up toward its hip, struck out at its point, and brought back down
        /// where it stood, where it lands at the end; never into the ground nor out of its leg's reach.
        /// </summary>
        void Striking(int i, float progress)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            var hip = Hip(i);
            float reach = walker.Reach(leg);
            var raised = state.From + (hip - state.From) * StrikeDraw + _frame.Up * (StrikeRaise * reach);
            Vector3 at;
            if (progress < StrikeWind) at = Vector3.Lerp(state.From, raised, Smooth(progress / StrikeWind));
            else if (progress < StrikeWind + StrikeBlow) at = Vector3.Lerp(raised, walk.StrikeAt, (progress - StrikeWind) / StrikeBlow);
            else
            {
                float back = Smooth((progress - StrikeWind - StrikeBlow) / (1 - StrikeWind - StrikeBlow));
                at = Vector3.Lerp(walk.StrikeAt, state.From, back) + _frame.Up * (StrikeRaise * reach * MathF.Sin(MathF.PI * back) / 2);
            }

            float far = Vector3.Distance(at, hip);
            if (far > StrikeOut * reach) at = hip + (at - hip) * (StrikeOut * reach / far);
            if (progress < 1 && GroundAt(at, hip.Y) is { } under && under.Y > at.Y) at.Y = under.Y;
            (state.Foot, state.Yaw, state.Normal) = (at, state.FromYaw, _frame.Up);
            if (progress >= 1) Land(i, state.From, state.FromYaw);
        }

        /// <summary>
        /// How much faster than time its steps go: quicker (up to <see cref="MostHurry"/>) while a standing foot is further behind
        /// its place than its step leaves it (<see cref="WalkerDefinition.Behind"/>). Its steps are timed as they start: sped up
        /// under them, it left its standing feet far behind, in the places the next legs' feet step to.
        /// </summary>
        float Hurry()
        {
            if (MathF.Abs(walk.Speed) < 1) return 1;

            var way = Way * MathF.Sign(walk.Speed);
            float yaw = _frame.Yaw, over = 0;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                if (!walk.Legs[i].Planted) continue;

                var behind = Flat(Place(i, yaw) - walk.Legs[i].Foot);
                float room = MathF.Max(1, WalkerDefinition.KeepUp * walker.Behind(walker.Legs[i], _rhythm.Run));
                over = MathF.Max(over, (Vector2.Dot(new Vector2(behind.X, behind.Z), way) - room) / (HurryOver * room));
            }

            return 1 + (MostHurry - 1) * Math.Clamp(over, 0, 1);
        }

        /// <summary>
        /// What legs of <paramref name="group"/> pushing off (<paramref name="way"/> 1) or landing (-1) do to the body: up and nose up and
        /// on, or down, nose down, rolled over their side and held back; the more the faster it goes and runs (<see cref="WalkBounce"/>).
        /// </summary>
        void Kick(int group, float way)
        {
            float speed = MathF.Abs(walk.Speed), fastest = MathF.Max(v.Definition.TopSpeed, 1);
            float strength = Math.Clamp(speed / fastest, 0, 1), run = _rhythm.Run, omega = Bounce(_rhythm);
            if (strength <= 0) return;

            float hips = 0, reach = 0;
            int legs = 0;
            for (int i = 0; i < walker.Legs.Count; i++)
                if (walker.Legs[i].Group == group) (hips, reach, legs) = (hips + walker.Legs[i].Hip.X, MathF.Max(reach, walker.Reach(walker.Legs[i])), legs + 1);

            // By the share of its weight the group carries (half: all of it), and its attitude by how far it leans at all: one foot of
            // four stepping nodded and bounced the body as one of two does, four times a cycle.
            strength *= MathF.Min(1, 2f * legs / walker.Legs.Count);
            float spin = walker.Lean;

            var forward = Level(_frame.Forward);
            var along = new Vector3(forward.X, 0, forward.Y) * MathF.Sign(walk.Speed);
            var side = Vector3.Transform(Vector3.UnitX, _frame.Pose.Orientation) with { Y = 0 };
            side = side.LengthSquared() > 1e-8f ? Vector3.Normalize(side) * MathF.Sign(hips) : Vector3.Zero;
            float Share(float walking, float running) => strength * float.Lerp(walking, running, run);

            // No further than gravity brings it back down within a step: quick steps bounce it less.
            walk.KickUp += way * MathF.Min(Share(WalkBounce, RunBounce) * reach, BounceG * VehiclePhysics.Gravity / (omega * omega)) * omega;
            walk.KickSurge += way * Share(WalkSurge, RunSurge) * speed * MathF.Sign(walk.Speed);
            walk.KickSpin -= Vector3.Cross(Vector3.UnitY, along) * (way * Share(WalkNod, RunNod) * omega * spin);
            if (way < 0) walk.KickSpin += Vector3.Cross(Vector3.UnitY, side) * (Share(WalkRoll, RunRoll) * omega * spin);
        }

        /// <summary>
        /// A standing leg stretched past its length (left behind, or the body lifted off it) loses its foot's hold and hangs, while other
        /// feet stand; the last one tears off its footing, and it falls.
        /// </summary>
        void Unplant()
        {
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                ref var state = ref walk.Legs[i];
                var leg = walker.Legs[i];
                if (!state.Planted || Vector3.Distance(Hip(i), Ankle(leg, state)) <= walker.Reach(leg) * Overstretch) continue;

                bool others = false;
                for (int k = 0; k < walk.Legs.Length; k++) others |= k != i && walk.Legs[k].Planted;
                if (others) state.Planted = false;
                else
                {
                    // The last one. Left behind by a body that sped up under a step timed for a slower pace, the foot in the air
                    // hurries down to catch it; with none coming, or stretched beyond that (the body cannot go down to it: its
                    // knees bend no further, or it has gone on over an edge), it is torn off its footing and falls.
                    bool caught = false;
                    for (int k = 0; k < walk.Legs.Length && Vector3.Distance(Hip(i), Ankle(leg, state)) <= walker.Reach(leg) * Torn; k++)
                    {
                        ref var other = ref walk.Legs[k];
                        if (!other.Swings) continue;

                        other.Lasts = MathF.Min(other.Lasts, other.Swung + CatchSeconds);
                        caught = true;
                    }

                    if (!caught) Disturb(walk, MissCost, Way, Drain.Torn);
                }
            }
        }

        Vector3 Hip(int i) => _frame.World(walker.Legs[i].Hip);

        /// <summary>
        /// Each standing foot's heel lifted as far as its foot is behind its hip past <see cref="PushFrom"/> of half its travel, the more
        /// the faster it goes and runs: it pushes off toward its next step.
        /// </summary>
        void Push()
        {
            var forward = Way;
            float half = MathF.Max(1, walker.Travel(_rhythm.Run) / 2), going = Math.Clamp(MathF.Abs(walk.Speed) / 20, 0, 1);
            float most = going * float.Lerp(WalkPush, RunPush, _rhythm.Run) * MathF.Sign(walk.Speed);
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                ref var state = ref walk.Legs[i];
                if (!state.Planted) continue;

                var behind = Hip(i) - state.Foot;
                float u = Vector2.Dot(new Vector2(behind.X, behind.Z), forward) / half;
                // Onto its toes: a foot that points out to its side has none ahead to roll onto.
                state.Push = MathF.Max(0, most * MathF.Max(0, MathF.Cos(walker.Legs[i].Toes)) * Smooth(Math.Clamp((u - PushFrom) / (1 - PushFrom), 0, 1)));
            }
        }

        /// <summary>
        /// Whether it should step: it is asked to move or turn, it moves, or a foot stands off its place or turned from the body.
        /// </summary>
        bool Wants()
        {
            if (input.Throttle != 0 || input.Steer != 0) return true;
            // Standing, it steps when it can't come to rest over its feet: its capture point (where the pendulum stops) is off them.
            var velocity = _frame.Velocity.Linear with { Y = 0 };
            if (velocity.Length() > StillSpeed)
            {
                var centre = _frame.Pose.Position;
                float tall = MathF.Max(1, centre.Y - walk.Legs.Where(l => l.Planted).Select(l => l.Foot.Y).DefaultIfEmpty(centre.Y).Min());
                var capture = centre + velocity * MathF.Sqrt(tall / VehiclePhysics.Gravity);
                if (Support.Count == 0 || Support.Outside(new Vector2(capture.X, capture.Z)) > 0) return true;
            }

            float yaw = _frame.Yaw;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                var leg = walker.Legs[i];
                var place = Place(i, yaw);
                if (Flat(walk.Legs[i].Foot - place).Length() > OffPlace * walker.Stride(leg)) return true;
                if (MathF.Abs(Turn(walk.Legs[i].Yaw - yaw - leg.Toes)) > OffTurn) return true;
            }

            return false;
        }

        /// <summary>
        /// Where a foot of leg <paramref name="i"/> stands, heading <paramref name="yaw"/>: under its hip, put down behind it on a slope
        /// up ahead and ahead of it on one down (<see cref="HillShift"/>), so that the body stands out over its feet toward the hill.
        /// </summary>
        Vector3 Place(int i, float yaw)
        {
            var place = WalkerDynamics.Place(v.Definition, walker, i, _frame.Pose.Position, yaw);
            var ahead = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
            float rising = Math.Clamp(Vector2.Dot(grade, ahead), -MostHill, MostHill);
            float back = rising * HillShift * walker.HipHeight(walker.Legs[i]);
            return place - new Vector3(ahead.X, 0, ahead.Y) * back;
        }

        /// <summary>
        /// A swinging foot at <paramref name="progress"/> of its step: its aim (where its hip will be halfway through its next stand)
        /// moved until late in the step, lifted and carried there. What stands in its way higher than it lifts catches it early in the step,
        /// and it comes down where it was; later it lands on it.
        /// </summary>
        float Swing(int i, float progress)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            if (state.Blocked)
            {
                // Another vehicle stood in its way: it comes down where it is, on that or beside it, and the machine trips over it.
                state.Blocked = false;
                Trouble(i, TripCost * float.Lerp(TripStanding, 1, Going), Way);
                Land(i, state.Foot with { Y = GroundAt(state.Foot, state.Foot.Y + walker.StepHeight)?.Y ?? state.Foot.Y }, state.Yaw);
                return float.MaxValue;
            }

            var aim = Aim(i);
            float along = Smooth(Math.Clamp((progress - LiftShare) / MoveShare, 0, 1));
            float run = _rhythm.Run, high = walker.StepHeight + walker.RunLift * run * walker.Reach(leg);
            // Gliding in, it is highest a quarter into the step and carried on low; stomping, highest in the middle (earlier running).
            float glide = GlideArc * MathF.Pow(1 - progress, 3) * progress;
            float stomp = MathF.Sin(MathF.PI * MathF.Pow(progress, float.Lerp(1, RunKick, run)));
            // Eased off the ground: lifted at once, it jumped up in the first moment of its step.
            float arc = float.Lerp(glide, stomp, walker.Stomp);
            // Backing, it lifts its foot higher and highest in the middle of the step: carried low, its heel caught the ground on its
            // way and tripped it on every slope from 23 degrees (gliding ahead, its toes went on over it).
            if (walk.Speed < 0) (arc, high) = (MathF.Max(arc, stomp), high * BackLift);
            float lift = high * arc * Smooth(MathF.Min(1, progress / LiftEase));

            // Where the hip will be when it lands, and how high over the aim that leaves it with the knee still bent.
            var level = _frame.Velocity.Linear with { Y = 0 };
            // The hip where the aim takes it to be (turning with it), not straight on: off its aim, it pulled the body down suddenly.
            var hip = Hip(i) + aim.Under - Place(i, _frame.Yaw);
            float off = Flat(hip - aim.At).Length(), comfort = Comfort * walker.Reach(leg);
            float highest = aim.At.Y + leg.Ankle + MathF.Sqrt(MathF.Max(0, comfort * comfort - off * off)) - leg.Hip.Y;
            // The body comes down to that evenly over the rest of the step: held to it from the step's start, going down a slope
            // it sat down as each step began and stood up again on the foot it landed.
            float body = _frame.Origin.Y, rest = state.Lasts - state.Swung;
            if (body > highest && rest > dt) highest += (body - highest) * (rest - dt) / rest;
            // From where it left to its aim, both as they lie from its hip (carried on with the body): from where they lie on the ground,
            // a fast runner's foot trailed past its reach and then went far ahead of its hip, at its aim before its hip came near. Still
            // on the ground as it leaves and lands: it trails a little early in the step and reaches out and is drawn back late; carried
            // on with the body to the end, it stopped dead as it touched down. Only as far as its leg has room for (LeaveTrail,
            // LandReach): at rest whatever its speed, a fast one's foot trailed and reached out past its leg's length.
            var way = Flat(aim.At - level * state.Lasts - state.From);
            float matched = level.Length() * state.Lasts, least = MathF.Max(way.Length(), 1e-3f);
            float leaving = MathF.Min(1, LeaveTrail * least / MathF.Max(matched, 1e-3f)), landing = MathF.Min(LandMatch, LandReach * least / MathF.Max(matched, 1e-3f));
            float trail = progress * (1 - progress) * (1 - progress) * leaving - progress * progress * (1 - progress) * landing;
            var at = Vector3.Lerp(state.From + level * state.Swung, aim.At - level * (state.Lasts * (1 - progress)), along)
                - level * (state.Lasts * trail);
            at.Y = float.Lerp(state.From.Y, aim.At.Y, along);
            at.Y += Tucked(i, at, lift);
            float yaw = state.FromYaw + Turn(aim.Yaw - state.FromYaw) * along;

            float under = GroundAt(at, at.Y + walker.StepHeight)?.Y ?? float.MinValue;
            if (under > at.Y + CatchSlack)
            {
                // Caught: early in the step it trips and comes down where it was; late, it lands on what it met.
                if (progress < CatchUntil) Trouble(i, TripCost * float.Lerp(TripStanding, 1, Going), Way);
                var stop = progress < CatchUntil ? state.Foot : at;
                Land(i, stop with { Y = under }, progress < CatchUntil ? state.Yaw : yaw);
                return highest;
            }

            (state.Foot, state.Yaw, state.Normal) = (at, yaw, Pitched(_frame.Up, yaw, progress, run, state.Push));
            // Coming down over ground further under its hip than its leg is long, however low its standing legs let the body
            // down by then (judged by where the hip is now, every step down a slope was a miss), it steps into nothing and goes
            // over the way it went, now: carried on to the end of its step, it left the foot that stood far behind first.
            if (progress >= MissFrom && Lowest(i) - aim.At.Y - leg.Ankle > walker.Reach(leg) * Overstretch)
            {
                state.Swings = false;
                Trouble(i, MissCost, Way);
            }
            else if (progress >= 1) Land(i, aim.At, aim.Yaw);
            return highest;
        }

        /// <summary>
        /// A swinging foot's sole's up at <paramref name="progress"/> of its step: its toes go down as it leaves the ground (from the
        /// <paramref name="push"/> it left with), then up before it lands, and flat as it lands; the more so the more it runs (<see cref="ToeDown"/>, <see cref="ToeUp"/>).
        /// </summary>
        static Vector3 Pitched(Vector3 up, float yaw, float progress, float run, float push)
        {
            float scale = float.Lerp(WalkToes, 1, run);
            float angle = progress < ToeTurn
                ? MathF.Max(push * (1 - progress / ToeTurn), scale * ToeDown * MathF.Sin(MathF.PI * progress / ToeTurn))
                : -scale * ToeUp * MathF.Sin(MathF.PI * (progress - ToeTurn) / (1 - ToeTurn));
            var toes = new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
            toes = Vector3.Normalize(toes - up * Vector3.Dot(toes, up));
            return Vector3.Normalize(up * MathF.Cos(angle) + toes * MathF.Sin(angle));
        }

        /// <summary>
        /// How much of <paramref name="lift"/> a stepping foot at <paramref name="at"/> (not yet lifted) takes: no more than leaves
        /// its knee under its hip (<see cref="KneeUnder"/>). A leg folded short by a high step under a low body, its knee
        /// came up beside the body and into it (a knee that bends backward, behind it).
        /// </summary>
        float Tucked(int i, Vector3 at, float lift)
        {
            var leg = walker.Legs[i];
            if (leg.Knee == KneeBend.Outward || !(lift > 0)) return lift;

            var hip = Hip(i);
            var way = KneeWay(leg, _frame.Pose.Orientation);
            float under = hip.Y - KneeUnder * leg.Thigh;
            if (Knee(lift) <= under) return lift;

            float low = 0, high = lift;
            for (int pass = 0; pass < 5; pass++)
            {
                float mid = (low + high) / 2;
                if (Knee(mid) <= under) low = mid;
                else high = mid;
            }

            return low;

            float Knee(float raised)
            {
                var reach = at + new Vector3(0, raised + leg.Ankle, 0) - hip;
                float far = Math.Clamp(reach.Length(), MathF.Abs(leg.Thigh - leg.Shin) + 0.1f, leg.Thigh + leg.Shin - 0.1f);
                var down = Vector3.Normalize(reach);
                var bend = way - down * Vector3.Dot(way, down);
                if (bend.LengthSquared() < 1e-6f) return hip.Y;

                float cos = Math.Clamp((leg.Thigh * leg.Thigh + far * far - leg.Shin * leg.Shin) / (2 * leg.Thigh * far), -1, 1);
                return (hip + down * (leg.Thigh * cos) + Vector3.Normalize(bend) * (leg.Thigh * MathF.Sqrt(1 - cos * cos))).Y;
            }
        }

        /// <summary>
        /// Where a swinging foot lands and its heading there: its place under the hip as it will be its landing share into the foot's next
        /// stand (<see cref="WalkerDefinition.Landing"/>: halfway walking, less running; the body's motion and turn carried on until then),
        /// no further from the hip's place at landing than its stride lets it.
        /// </summary>
        (Vector3 At, float Yaw, Vector3 Under) Aim(int i)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            float seconds = state.Lasts, stand = _rhythm.Stance;
            // What is truly left: a step ends within a physics step past its time, and taken as none left then, its aim leapt ahead.
            float left = seconds - state.Swung;
            float turn = Vector3.Dot(_frame.Velocity.Angular, Vector3.UnitY);
            var velocity = _frame.Velocity.Linear with { Y = 0 };
            float yaw = _frame.Yaw;
            var landing = Place(i, yaw + turn * left) + velocity * left;
            // Ahead by the way it goes in its share of a stand (half walking, less running: it lands near under the hip and pushes off
            // far behind); braking, and always across, by as far as puts it over the foot when it gets
            // there (the pendulum's capture point), so it stops there instead of swaying on.
            float catching = MathF.Sqrt(MathF.Max(1, _frame.Pose.Position.Y - state.From.Y) / VehiclePhysics.Gravity);
            var forward = new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
            var right = Vector3.Cross(Vector3.UnitY, forward);
            float reach = float.Lerp(stand * walker.Landing(leg, _rhythm.Run), catching, Math.Clamp(input.Brake, 0, 1));
            var ahead = Flat(Place(i, yaw + turn * (left + stand / 2)) - Place(i, yaw + turn * left))
                + forward * (Vector3.Dot(velocity, forward) * reach) + right * (Vector3.Dot(velocity, right) * catching);
            float most = walker.Ahead(leg, _rhythm.Run);
            if (ahead.Length() > most) ahead = Vector3.Normalize(ahead) * most;
            // Across, a foot steps out no further than half its stride and in no further than its share of the way to the middle: the
            // legs don't cross.
            float side = MathF.Sign(leg.Hip.X), across = Vector3.Dot(ahead, right) * side;
            float limited = Math.Clamp(across, -InnerShare * MathF.Abs(leg.Hip.X), OuterShare * walker.Stride(leg));
            ahead += right * ((limited - across) * side);

            // A step carries the foot along no further than twice from as far behind its hip to as far ahead as a step puts it and on by
            // what its pace covers in the step (cut to just that, a fast runner's every landing fell short and its feet drifted behind
            // it), and across no further than its stride and half again.
            var at = landing + ahead;
            var travel = Flat(at - state.From);
            float onward = Vector3.Dot(travel, forward), sideways = Vector3.Dot(travel, right);
            float longest = 2 * (most + walker.Behind(leg, _rhythm.Run)) + MathF.Max(walker.Pace, velocity.Length()) * seconds, widest = SideTravel * walker.Stride(leg);
            at = state.From + forward * Math.Clamp(onward, -longest, longest) + right * Math.Clamp(sideways, -widest, widest);
            at = Apart(i, at, forward, right);
            at.Y = GroundAt(at, state.From.Y + walker.StepHeight + walker.Reach(leg))?.Y ?? state.From.Y;
            // Never up a wall: where the ground at its aim stands higher over where the foot left than it could climb, the step
            // ends short of it, at worst where it began.
            for (int cut = 1; cut <= DownCuts && at.Y > state.From.Y + Climbable(walker, Flat(at - state.From).Length()); cut++)
            {
                at = Vector3.Lerp(at, state.From, cut / (float)DownCuts);
                at.Y = cut == DownCuts ? state.From.Y : GroundAt(at, state.From.Y + walker.StepHeight + walker.Reach(leg))?.Y ?? state.From.Y;
            }

            // Down a slope it steps shorter: no further ahead than its leg reaches the ground from as low as its standing legs let
            // the hip down. At its full stride every step down a steep slope came down out of reach, and it fell.
            float low = Lowest(i) - leg.Ankle, within = walker.Reach(leg) * DownReach;
            // From the hip itself as it will be: the foot's place under it lies off it on a slope.
            var over = Hip(i) + velocity * left;
            for (int cut = 1; cut <= DownCuts && Fits(at) is false; cut++)
            {
                var nearer = Vector3.Lerp(at, over, cut / (float)DownCuts);
                nearer.Y = GroundAt(nearer, state.From.Y + walker.StepHeight + walker.Reach(leg))?.Y ?? state.From.Y;
                if (Fits(nearer) || cut == DownCuts && nearer.Y > at.Y) at = nearer;
            }

            return (at, yaw + leg.Toes + turn * (left + stand / 2), landing);

            bool Fits(Vector3 spot) => spot.Y >= low || Flat(spot - over).LengthSquared() + (low - spot.Y) * (low - spot.Y) <= within * within;
        }

        /// <summary>
        /// Where leg <paramref name="i"/> puts its foot instead of <paramref name="at"/> to keep it off the feet of the legs before
        /// and behind it: where its sole would come within their sizes of one of them as that stands now, it lands beside it, out
        /// to its own side. Aimed by its own hip alone, a long stride put a hind foot into the fore leg of its side. Put down
        /// short of the other foot instead, it stood too far behind its hip and its leg ran out of length.
        /// </summary>
        Vector3 Apart(int i, Vector3 at, Vector3 forward, Vector3 right)
        {
            var leg = walker.Legs[i];
            for (int k = 0; k < walk.Legs.Length; k++)
            {
                var other = walker.Legs[k];
                if (k == i || !walk.Legs[k].Planted || leg.Hip.Z + leg.Splay.Y == other.Hip.Z + other.Splay.Y) continue;
                // One that steps next and leaves before this one lands is out of its way by then: avoided as it stands, the
                // foot went out to its side on every running step and jumped back the moment the other left.
                if (other.Group == walk.Next && _rhythm.Swing + _rhythm.Pause <= walk.Legs[i].Lasts) continue;

                var off = Flat(at - walk.Legs[k].Foot);
                float across = Vector3.Dot(off, right), along = Vector3.Dot(off, forward);
                float wide = FootClear * (leg.Sole.X + other.Sole.X) / 2, far = FootClear * (leg.Sole.Y + other.Sole.Y) / 2;
                if (MathF.Abs(across) >= wide || MathF.Abs(along) >= far) continue;

                float side = MathF.Sign(leg.Hip.X + leg.Splay.X - other.Hip.X - other.Splay.X);
                // Feet in one line: in toward the hip for a splayed leg (out, it ran out of length), out for one under its hip.
                if (side == 0) side = leg.Splay.X != 0 ? -MathF.Sign(leg.Splay.X) : MathF.Sign(leg.Hip.X);
                at += right * (wide * side - across);
            }

            return at;
        }

        /// <summary>
        /// The lowest the hip of leg <paramref name="i"/> gets while the standing legs hold: as low as their knees bend
        /// (<see cref="WalkerDefinition.Fold"/>), no higher than it is.
        /// </summary>
        float Lowest(int i)
        {
            float low = float.MinValue, origin = _frame.Origin.Y;
            for (int k = 0; k < walk.Legs.Length; k++)
                if (walk.Legs[k].Planted) low = MathF.Max(low, Ankle(walker.Legs[k], walk.Legs[k]).Y + walker.Rise(walker.Legs[k], walker.Fold) - (Hip(k).Y - origin));
            return low == float.MinValue ? Hip(i).Y : MathF.Min(Hip(i).Y, low + Hip(i).Y - origin);
        }

        /// <summary>
        /// A foot that hangs (it lost the ground: stretched past its length, or put down out of its reach) is carried to its place under
        /// the hip as fast as a step carries it, lifted clear of the ground and no lower than the leg reaches, and stands there once the
        /// ground is within its reach.
        /// </summary>
        void Hang(int i)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            var hip = Hip(i);
            var way = Flat(Place(i, _frame.Yaw) - state.Foot);
            float fastest = 2 * walker.Stride(leg) / _rhythm.Swing * dt, far = way.Length();
            var at = far > fastest ? state.Foot + way * (fastest / far) : state.Foot + way;
            float lowest = hip.Y - walker.Reach(leg) - leg.Ankle;
            var top = GroundAt(at, hip.Y);
            bool there = far <= fastest;
            at.Y = there || top is not { } under ? lowest : MathF.Max(lowest, under.Y + walker.StepHeight);
            (state.Foot, state.Yaw, state.Normal) = (at, _frame.Yaw + leg.Toes, _frame.Up);
            if (there && top is { } ground && ground.Y >= lowest) Land(i, at with { Y = ground.Y }, _frame.Yaw + leg.Toes);
            // At its place with no ground in its reach: it stands on what it has left.
            else if (there) Trouble(i, HangCost * dt, Way);
        }

        /// <summary>
        /// Puts a foot down at <paramref name="at"/> heading <paramref name="yaw"/>: its sole laid on the ground under its corners and
        /// middle as flat as its ankle tilts (on the highest of them), the points that rest on the ground found, and its ground's type.
        /// It stands only where its leg reaches; else it hangs.
        /// </summary>
        void Land(int i, Vector3 at, float yaw)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
            var half = leg.Sole / 2;
            Span<float> heights = stackalloc float[5];
            Span<Vector2> places = stackalloc Vector2[5];
            bool building = false;
            for (int k = 0; k < 5; k++)
            {
                places[k] = k < 4 ? Corners[k] * half : Vector2.Zero;
                var point = at + Vector3.Transform(new Vector3(places[k].X, 0, places[k].Y), heading);
                var top = GroundAt(point, at.Y + walker.StepHeight);
                heights[k] = top?.Y ?? at.Y;
                if (k == 4) building = top is { Building: true };
            }

            // The plane through the five, least squares (the corners lie symmetric round the middle).
            float mean = 0, sx = 0, sz = 0;
            for (int k = 0; k < 5; k++) (mean, sx, sz) = (mean + heights[k] / 5, sx + places[k].X * heights[k], sz + places[k].Y * heights[k]);
            float bx = sx / (4 * half.X * half.X), bz = sz / (4 * half.Y * half.Y);
            float steepness = 1 - Vector3.Normalize(new Vector3(-bx, 1, -bz)).Y;
            float slope = MathF.Sqrt(bx * bx + bz * bz), most = MathF.Tan(walker.AnkleTilt);
            var downhill = Vector3.Transform(new Vector3(-bx, 0, -bz), heading);
            float steeper = MathF.Atan(slope) - walker.AnkleTilt;
            if (slope > most) (bx, bz) = (bx * most / slope, bz * most / slope);

            float rise = float.MinValue;
            for (int k = 0; k < 5; k++) rise = MathF.Max(rise, heights[k] - (mean + bx * places[k].X + bz * places[k].Y));
            mean += rise;
            byte rests = 0;
            for (int k = 0; k < 5; k++)
                if (heights[k] >= mean + bx * places[k].X + bz * places[k].Y - RestSlack) rests |= (byte)(1 << k);

            var normal = Vector3.Transform(Vector3.Normalize(new Vector3(-bx, 1, -bz)), heading);
            (state.Foot, state.Yaw, state.Normal, state.Rests) = (at with { Y = mean }, yaw, normal, rests);
            state.Ground = ground.At(state.Foot, building, steepness);
            state.Push = 0;
            state.Planted = Vector3.Distance(Hip(i), Ankle(leg, state)) <= walker.Reach(leg) * Overstretch;
            // Coming down out of its leg's reach (the ground fell away further than its knees let the body down): it steps into
            // nothing and goes over the way it went.
            if (!state.Planted && state.Swings && state.Foot.Y < Hip(i).Y) Trouble(i, MissCost, Way);
            if (state.Planted) Footing(i, steeper, new Vector2(downhill.X, downhill.Z));
            if (state.Planted && state.Swings) Kick(leg.Group, -1);
        }

        /// <summary>
        /// What a foot just put down costs the balance: standing on ground steeper than its ankle takes, and put down off the ground's plane
        /// through the other standing feet (a step up or down, a rock), the more so the faster it goes.
        /// </summary>
        void Footing(int i, float steeper, Vector2 downhill)
        {
            var foot = walk.Legs[i].Foot;
            if (steeper > 0) Trouble(i, SteepCost * steeper / walker.AnkleTilt, downhill);

            float off = 0;
            for (int k = 0; k < walk.Legs.Length; k++)
            {
                if (k == i || !walk.Legs[k].Planted) continue;

                var other = walk.Legs[k].Foot;
                off = MathF.Max(off, MathF.Abs(foot.Y - other.Y - Vector2.Dot(grade, new Vector2(foot.X - other.X, foot.Z - other.Z))));
            }

            float rough = off / walker.Reach(walker.Legs[i]) - RoughFree;
            if (rough > 0) Trouble(i, RoughCost * rough * float.Lerp(0.5f, 1, Going), Way);
        }

        /// <summary>
        /// What the bad footing of leg <paramref name="i"/> (a trip, a step into nothing, a steep or rough landing, a foot that
        /// hangs) costs the balance. On four legs one leg's costs nothing, whatever it is; with a second one in trouble
        /// (this step, or hanging) it costs <see cref="TwoLegs"/> of it; with a third it falls. On more legs one more for each
        /// further pair: on six, three landing badly at once is a tripod's every step on rough ground, and it fell on that. That a
        /// single leg costs nothing is decided by the user; a blow always costs.
        /// </summary>
        void Trouble(int i, float amount, Vector2 toward)
        {
            if (walk.Legs.Length < 4)
            {
                Disturb(walk, amount, toward, Drain.Footing);
                return;
            }

            walk.Troubled |= 1 << i;
            int others = 0;
            for (int k = 0; k < walk.Legs.Length; k++)
                if (k != i && ((walk.Troubled >> k & 1) != 0 || !walk.Legs[k].Planted && !walk.Legs[k].Swings)) others++;
            // A side with no foot on the ground and none on its way down holds nothing up: decided by the user, whatever the count. A leg on the
            // middle line is on neither side.
            int side = WalkerDefinition.Side(walker.Legs[i]);
            bool held = side == 0;
            for (int k = 0; k < walk.Legs.Length && !held; k++)
                held = WalkerDefinition.Side(walker.Legs[k]) == side && (walk.Legs[k].Planted || walk.Legs[k].Swings);
            if (!held)
            {
                Disturb(walk, 1, toward, Drain.Footing);
                return;
            }

            // As many legs as step together but one may be in trouble for nothing (one of four, two of six).
            int free = walk.Legs.Length / 2 - 1;
            if (others >= free) Disturb(walk, others == free ? amount * TwoLegs : 1, toward, Drain.Footing);
        }

        TopHit? GroundAt(Vector3 point, float over) => physics.Floor(point.X, point.Z, over, v.Id.Value);
    }

    static float Smooth(float t) => t * t * (3 - 2 * t);

    /// <summary>
    /// An angle brought within half a turn either way.
    /// </summary>
    static float Turn(float angle) => MathF.IEEERemainder(angle, MathF.Tau);

    static Vector3 Flat(Vector3 v) => v with { Y = 0 };
}
