using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A ground vehicle that walks on legs instead of rolling on wheels (<see cref="VehicleDefinition.Walker"/>). Standing, its body is carried
/// on rails: it goes as fast as asked within its power and pace, at the height its legs carry it over the ground, leaning with the ground and
/// with what it does, while its feet step by themselves under it. What happens to it (a hit, a crash, a blast, walking into something) makes
/// it stagger: it is thrown aside and leans, and its feet step to catch it. Each such knock costs it balance, which comes back with time;
/// with none left it falls as a body about its feet, its legs giving way, and past <see cref="FallTilt"/> it lies with its legs loose until
/// it gets up or is recovered.
/// <para>
/// On two legs or three it balances over its feet: each bad footing costs it balance too (a trip on what it doesn't step over, a foot put
/// down high or low, a step into nothing, a slide). On four or more it stands by itself: its feet look for good ground round where they
/// step, and whatever they meet, it falls only when its weight comes out from between them. On ground steeper than its feet hold on
/// (<see cref="AnkleTilt"/>, their grip, <see cref="Dig"/>) either kind slides.
/// </para>
/// </summary>
public sealed record WalkerDefinition
{
    /// <summary>
    /// The legs, at least two. The legs of one <see cref="LegDefinition.Group"/> step together, the groups in turn.
    /// </summary>
    public IReadOnlyList<LegDefinition> Legs { get; init; } = [];
    /// <summary>
    /// How far its legs are stretched standing: the hip's height over the ankle as a share of the leg's full length (the rest is the
    /// stride's reach).
    /// </summary>
    public float Stand { get; init; } = 0.88f;
    /// <summary>
    /// How high a foot is lifted in its step (units): what it steps over and onto.
    /// </summary>
    public float StepHeight { get; init; } = 6;
    /// <summary>
    /// How a foot comes down at the end of its step, 0 to 1: 0 glides in, lifted early and carried on low as its knee straightens, 1
    /// stomps, coming straight down from high up.
    /// </summary>
    public float Stomp { get; init; } = 0.5f;
    /// <summary>
    /// How long a foot is in the air in one step, and how long all feet stand between two steps (seconds). Null: as long as for any walker
    /// of its size (<see cref="Natural"/>).
    /// </summary>
    public float? StepSeconds { get; init; }
    public float? DoubleSeconds { get; init; }
    /// <summary>
    /// The speeds it starts to run at and runs fully at (units per second; an infinite <see cref="RunFrom"/>: it never runs). Whatever its
    /// gait, a foot stands as long as it takes the body to pass over it, shorter the faster it goes, and its steps quicken with that.
    /// One on two legs, or on four in two groups, goes from its quickened steps over into a run its legs carry it in, a third faster than
    /// <see cref="RunFrom"/> (<see cref="Strides"/>). Any other quickens its steps further: its body goes lower, which lengthens its stride,
    /// leans into the run and flies between its steps (<see cref="Flight"/>).
    /// Null: where any walker of its size starts to run, and well past the fastest a walk can go (<see cref="RunFroude"/>).
    /// </summary>
    public float? RunFrom { get; init; }
    public float? RunFull { get; init; }
    /// <summary>
    /// The quickest its steps follow one another (seconds from one step's start to the next's). Null: as quick as for any walker of
    /// its size. Its steps quicken with its speed down to that, which is the fastest its gait carries it (<see cref="Pace"/>).
    /// </summary>
    public float? RunSeconds { get; init; }
    /// <summary>
    /// The share of its quickest step all its feet are in the air running fully (0 to under 1). 0: a foot is always down, its steps the
    /// quicker for it; the more, the longer and higher it leaps from step to step. Slower it flies as long a time (as far as it runs) and
    /// stands longer. It changes how it runs, not how fast: <see cref="Paced"/> comes after it. One whose legs carry it
    /// (<see cref="Strides"/>) is off the ground for a moment only, however much it is given (<see cref="RunGait"/>): in long leaps it seemed
    /// to float (user).
    /// </summary>
    public float Flight { get; init; } = 0.2f;
    /// <summary>
    /// How much higher a running foot is lifted in its step, as a share of its leg's length: a heavy machine's stays low, a runner
    /// on springs folds its leg up under it. One whose legs carry it (<see cref="Strides"/>) lifts them as its run has it.
    /// </summary>
    public float RunLift { get; init; } = 0.1f;
    /// <summary>
    /// A walker's feet on each ground when its vehicle's <see cref="VehicleDefinition.Ground"/> says nothing else: for a mod to make
    /// its own from (feet with more hold take steeper slopes).
    /// </summary>
    public static GroundResponse Feet => WalkerDynamics.Feet;

    /// <summary>
    /// How long it takes to stand up after a fall from lying on its belly, its legs drawn in first (seconds): with its driver aboard, lying still on ground its
    /// feet hold on well, it does so by itself. From any other side it rolls onto its belly in between, where it has the room, which comes on top: some two
    /// seconds a side for one 3.5 m wide, longer the bigger it is. 0: it never gets up, and lies until it is recovered.
    /// </summary>
    public float RiseSeconds { get; init; } = 4;
    /// <summary>
    /// The sound of a foot coming down, made for a sample rate: the mod's own in place of the built-in thud (null: that one).
    /// </summary>
    public Func<int, Audio.IOneShot>? StepVoice { get; init; }

    /// <summary>
    /// What it is given or has by its size: walkers of every size move alike scaled by their legs' length against gravity
    /// (<see cref="Natural"/>, seconds; speeds by the Froude number, speed squared over gravity times hip height).
    /// </summary>
    internal float Swing => StepSeconds ?? WalkSwing * Natural;
    internal float Double => DoubleSeconds ?? WalkDouble * Natural;
    internal float Quickest => RunSeconds ?? QuickStep * Natural;
    internal float RunStart => RunFrom ?? MathF.Sqrt(RunFroude * VehiclePhysics.Gravity * Hips);
    internal float RunEnd => RunFull ?? MathF.Sqrt(FullFroude * VehiclePhysics.Gravity * Hips);

    /// <summary>
    /// The time its legs swing in by their length (seconds): the square root of its hips' height over gravity.
    /// </summary>
    internal float Natural => MathF.Sqrt(Hips / VehiclePhysics.Gravity);

    float Hips => Legs.Count == 0 ? 1 : Legs.Average(HipHeight);

    /// <summary>
    /// A walking step's swing, the pause between two of them and the quickest a step follows another running, in
    /// <see cref="Natural"/> times (a person's: about 0.4, 0.1 and 0.2 s); the Froude numbers its run starts at (where people and
    /// animals start to run) and is full at (twice the fastest a walk can go, where the body would leave the ground over its standing
    /// leg: its run comes in over a wide range of speeds, not at once).
    /// </summary>
    const float WalkSwing = 1.3f, WalkDouble = 0.3f, QuickStep = 0.3f, RunFroude = 0.5f, FullFroude = 2;
    /// <summary>
    /// The fastest it turns (radians per second), where its feet hold it.
    /// </summary>
    public float TurnRate { get; init; } = 0.8f;
    /// <summary>
    /// The tilt past which it is down (radians off upright).
    /// </summary>
    public float FallTilt { get; init; } = 40 * MathF.PI / 180;
    /// <summary>
    /// The steepest ground a sole rests on flat (radians): on steeper ground it stands on its edge.
    /// </summary>
    public float AnkleTilt { get; init; } = 30 * MathF.PI / 180;
    /// <summary>
    /// How much steeper ground its feet hold on by digging into it than their grip and their ankles alone do (rise over run): all of it on dirt,
    /// grass and dried mud, half on sand, ash and a stream's bed, which give way, nothing on concrete, wood and metal. Claws dig in best. 0: they
    /// stand on every ground as on a floor. Feet of every kind dig in, and only so far: past it they plough down the slope (user).
    /// </summary>
    public float Dig { get; init; } = 0.2f;
    /// <summary>
    /// The most it speeds up by (units per second each second), if its power gives that much.
    /// </summary>
    public float Acceleration { get; init; } = 40;
    /// <summary>
    /// The fastest the combat AI backs it, a share of its top speed: its gait runs backward as it runs ahead.
    /// </summary>
    public float BackShare { get; init; } = 0.66f;
    /// <summary>
    /// The shortest its legs fold with a foot on the ground (a share of their length: how far its knees bend). Its body goes no
    /// lower over a standing foot, so ground further down than that and its legs' length is out of a stepping foot's reach: it
    /// steps into nothing and falls.
    /// </summary>
    public float Fold { get; init; } = 0.55f;

    /// <summary>
    /// Whether, its balance gone, it collapses instead of going over: its legs buckle and its body comes down on the ground between
    /// its feet. For one that stands low and wide (legs splayed round it), which would only go over by rolling onto its back.
    /// Tilted past <see cref="FallTilt"/> after all (off an edge), it falls as any other.
    /// </summary>
    public bool Collapses { get; init; }

    /// <summary>
    /// How far it leans into its pull, its turns and its run (1: as one balancing on two legs does; less for one that stands on
    /// legs fore and aft, which hold its body level).
    /// </summary>
    public float Lean { get; init; } = 1;
    /// <summary>
    /// The sudden change of its speed (units per second) that alone throws it off its balance: a hit that much changes it by knocks it
    /// down, a smaller one takes its share of its balance.
    /// </summary>
    public float KnockSpeed { get; init; } = 60;
    /// <summary>
    /// How much of its balance comes back each second.
    /// </summary>
    public float Recovery { get; init; } = 0.5f;

    /// <summary>
    /// A leg's full length (hip to ankle) and the hip's height over its sole standing (units).
    /// </summary>
    internal float Reach(LegDefinition leg) => leg.Thigh + leg.Shin;

    internal float HipHeight(LegDefinition leg) => Rise(leg, Stand) + leg.Ankle;

    /// <summary>
    /// How high the hip of <paramref name="leg"/> is over its ankle with the leg stretched to <paramref name="stand"/> of its length
    /// and its foot at its place (<see cref="LegDefinition.Splay"/>).
    /// </summary>
    internal float Rise(LegDefinition leg, float stand) =>
        MathF.Sqrt(MathF.Max(0, stand * stand * Reach(leg) * Reach(leg) - leg.Splay.LengthSquared()));

    /// <summary>
    /// How far ahead or behind its place a foot of <paramref name="leg"/> may stand (units): the stretch its stand leaves the leg,
    /// a splayed one's less what its place ahead or behind the hip already takes of it.
    /// </summary>
    internal float Stride(LegDefinition leg) => Stride(leg, Stand);

    internal float Stride(LegDefinition leg, float stand)
    {
        float reach = Reach(leg), rise = Rise(leg, stand);
        return MathF.Max(0, MathF.Sqrt(MathF.Max(0, reach * reach - rise * rise - leg.Splay.X * leg.Splay.X)) - MathF.Abs(leg.Splay.Y));
    }

    /// <summary>
    /// How much lower its body goes running fully (a share of its legs' length: the lower, the longer its stride), how far a running
    /// foot is put ahead of its hip and left behind it at most (shares of its stride: it lands with its knee bent and pushes off far
    /// behind; put as far ahead as a walking one, its leg landed straight out), and the share of its <see cref="Travel"/> its body
    /// goes over a standing foot.
    /// </summary>
    internal const float RunCrouch = 0.06f, RunAhead = 0.7f, RunBehind = 0.95f, KeepUp = 0.9f;

    /// <summary>
    /// How far its body goes over a standing foot at most (units), as far as it runs (<paramref name="run"/>, 0 to 1): from as far ahead
    /// as a step puts it to as far behind, the legs' stride longer as the body goes lower.
    /// </summary>
    internal float Travel(float run) => Legs.Min(l => Ahead(l, run) + Behind(l, run));

    /// <summary>
    /// How far a step puts a foot of <paramref name="leg"/> ahead of its hip at most, and how far behind it a foot leaves the ground
    /// (units), as far as it runs.
    /// </summary>
    internal float Ahead(LegDefinition leg, float run) =>
        MathF.Min(Stride(leg, Stand - RunCrouch * run) * float.Lerp(StrideShare, RunAhead, run), Room(leg).Along);

    internal float Behind(LegDefinition leg, float run) =>
        MathF.Min(Stride(leg, Stand - RunCrouch * run) * float.Lerp(StrideShare, RunBehind, run), Room(leg).Along);

    /// <summary>
    /// How far apart two soles' middles are kept, in their sizes (the mean of the two along the way between them).
    /// </summary>
    internal const float FootClear = 1.2f;

    /// <summary>
    /// The room the other legs leave the foot of <paramref name="leg"/> round its place: how far ahead or behind it may stand
    /// (units) before it comes to the feet of a leg of another group that stands before or behind it in its line, each given half
    /// the way between their places (legs of one group step together and keep their distance, whatever their stride); and how far
    /// round the body's middle it may stand off its place either way (radians) before it comes to the foot next to it round the
    /// body, each given half the angle between them. Kept inside these, no foot comes to another's place: feet aimed by their own
    /// hips alone stood into each other at a long stride and turning on the spot.
    /// </summary>
    internal (float Along, float Round) Room(LegDefinition leg)
    {
        var rooms = s_rooms.GetValue(Legs, _ =>
        {
            var made = new (float, float)[Legs.Count];
            for (int i = 0; i < Legs.Count; i++) made[i] = RoomOf(i);
            return made;
        });
        for (int i = 0; i < Legs.Count; i++)
            if (ReferenceEquals(Legs[i], leg) || Legs[i] == leg) return rooms[i];
        return (float.MaxValue, MathF.PI);
    }

    /// <summary>
    /// The rooms of each list of legs, worked out once (not a field: a record's fields are part of what it equals).
    /// </summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<LegDefinition>, (float Along, float Round)[]> s_rooms = [];

    (float Along, float Round) RoomOf(int i)
    {
        var leg = Legs[i];
        var place = Stood(leg);
        float along = float.MaxValue, round = MathF.PI;
        for (int k = 0; k < Legs.Count; k++)
        {
            if (k == i) continue;

            var other = Legs[k];
            var theirs = Stood(other);
            float wide = FootClear * (leg.Sole.X + other.Sole.X) / 2, far = FootClear * (leg.Sole.Y + other.Sole.Y) / 2;
            if (other.Group != leg.Group && MathF.Abs(theirs.X - place.X) < wide && theirs.Y != place.Y)
                along = MathF.Min(along, AlongShare * MathF.Max(0, (MathF.Abs(theirs.Y - place.Y) - far) / 2));

            float radius = MathF.Min(place.Length(), theirs.Length());
            if (radius < 1) continue;

            // Their soles' size along the way from one place to the other.
            var way = Vector2.Normalize(theirs - place);
            float clear = MathF.Abs(way.X) * wide + MathF.Abs(way.Y) * far;
            float between = MathF.Abs(MathF.IEEERemainder(MathF.Atan2(theirs.X, theirs.Y) - MathF.Atan2(place.X, place.Y), MathF.Tau));
            round = MathF.Min(round, MathF.Max(0, (between - clear / radius) / 2));
        }

        return (along, round);
    }

    /// <summary>
    /// The share of the room along its line a foot's steps use: a foot reaches out past its landing and trails behind its leaving.
    /// </summary>
    const float AlongShare = 0.8f;
    /// <summary>
    /// How near the body's middle line a foot stands on it (units).
    /// </summary>
    const float Middle = 0.5f;

    /// <summary>
    /// Where the foot of <paramref name="leg"/> stands from the body's middle, level (x across, y ahead).
    /// </summary>
    static Vector2 Stood(LegDefinition leg) => new(leg.Hip.X + leg.Splay.X, leg.Hip.Z + leg.Splay.Y);

    /// <summary>
    /// Which side of the body <paramref name="leg"/> holds up, by where its foot stands: -1 or 1, 0 for one on the middle line (a tail, a
    /// fifth leg).
    /// </summary>
    internal static int Side(LegDefinition leg) => MathF.Abs(Stood(leg).X) > Middle ? MathF.Sign(Stood(leg).X) : 0;

    /// <summary>
    /// The fastest it turns with a foot standing <paramref name="stance"/> seconds (radians per second): no foot is left further
    /// round the body than its room (<see cref="Room"/>), from as far ahead of its place as behind it.
    /// </summary>
    internal float TurnIn(float stance) => TurnKeep * 2 * Legs.Min(l => Room(l).Round) / MathF.Max(stance, 1e-3f);

    /// <summary>
    /// The share of its room round the body a turning foot uses: its steps come a little late (one waits for the other to land).
    /// </summary>
    internal const float TurnKeep = 0.7f;

    /// <summary>
    /// The shortest a foot stands turning on the spot (seconds): its quickest steps, a foot always down.
    /// </summary>
    internal float QuickStance => Runs ? LeastStance : (Groups - 1) * Quickest;

    /// <summary>
    /// The share of its travel a foot of <paramref name="leg"/> is put down ahead of its hip, as far as it runs: half walking, less
    /// running, by what the leg has room for either way (one held short behind by the next leg's foot lands as far ahead).
    /// </summary>
    internal float Landing(LegDefinition leg, float run)
    {
        float share = float.Lerp(0.5f, RunAhead / (RunAhead + RunBehind), run), travel = Ahead(leg, run) + Behind(leg, run);
        return travel > 1e-3f ? MathF.Max(share, 1 - Room(leg).Along / travel) : share;
    }

    /// <summary>
    /// The share of <see cref="Stride"/> a walking step puts a foot ahead of its hip at most.
    /// </summary>
    internal const float StrideShare = 0.8f;

    /// <summary>
    /// The fastest its gait carries it (units per second): its body goes over a standing foot (<see cref="Travel"/>) in its shortest stance,
    /// running if it runs (<see cref="LeastStance"/>), else walking (a step of the others and the pauses).
    /// </summary>
    public float Pace
    {
        get
        {
            if (Legs.Count == 0) return 0;
            if (!Runs) return Travel(0) / Stance(Swing, Double);

            // As fast as its stride at that speed covers in its shortest stance: one whose steps hold it under its run's speed
            // (many groups) has only its walk's stride to go on.
            float slow = KeepUp * Travel(0) / LeastStance, fast = KeepUp * Travel(1) / LeastStance;
            for (int i = 0; i < 24; i++)
            {
                float speed = (slow + fast) / 2;
                if (KeepUp * Travel(Running(speed)) / LeastStance >= speed) slow = speed;
                else fast = speed;
            }

            return slow;
        }
    }

    /// <summary>
    /// This walker with its quickest step (<see cref="RunSeconds"/>) set so that its gait carries it as fast as
    /// <paramref name="pace"/> (units per second) and no faster: a cap on its top speed, as a gearbox's on wheels.
    /// </summary>
    public WalkerDefinition Paced(float pace) =>
        this with { RunSeconds = KeepUp * Travel(Running(pace)) / (MathF.Max(Groups - 1 - Flight, 0.1f) * MathF.Max(pace, 1)) };

    /// <summary>
    /// How far it runs at <paramref name="speed"/> (units per second; 0: it walks, 1: it runs fully).
    /// </summary>
    internal float Running(float speed)
    {
        if (!Runs) return 0;
        float t = Math.Clamp((speed - RunStart) / (RunEnd - RunStart), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>
    /// The shortest a running foot stands (seconds): its quickest steps, less the share of them all its feet are in the air.
    /// </summary>
    internal float LeastStance => (Groups - 1 - Flight) * Quickest;

    /// <summary>
    /// What its flight adds to each of its running steps (seconds): <see cref="Flight"/>'s share of its quickest.
    /// </summary>
    internal float Air => Groups > 1 ? Flight * Quickest / (Groups - 1) : 0;

    internal bool Runs => float.IsFinite(RunStart);

    /// <summary>
    /// Whether its legs carry its body in a run (<see cref="WalkerDynamics.Run"/>): legs alike under their hips, two of them or four in two pairs, whose knees bend fore and aft. Any
    /// other that runs quickens its walk and leaps from step to step (<see cref="Flight"/>).
    /// </summary>
    internal bool Strides => Runs && Groups == 2 && Legs.Count is (2 or 4) && Legs.Count(l => l.Group == 0) * 2 == Legs.Count
        && Legs.All(l => l.Knee != KneeBend.Outward && l.Splay == Vector2.Zero && MathF.Abs(Reach(l) - Reach(Legs[0])) + MathF.Abs(l.Hip.Y - Legs[0].Hip.Y) < 0.05f * Reach(l));

    /// <summary>
    /// Whether its feet stand fore and aft of each other by more than half a leg's length: its body then lies along a slope.
    /// </summary>
    internal bool ForeAndAft => Legs.Max(l => l.Hip.Z + l.Splay.Y) - Legs.Min(l => l.Hip.Z + l.Splay.Y) > Legs.Min(Reach) / 2;

    /// <summary>
    /// How long a foot stands, with steps of <paramref name="seconds"/> and pauses of <paramref name="pause"/> between them (under 0: in the
    /// air together): through the steps of the other groups and a pause before and after each.
    /// </summary>
    internal float Stance(float seconds, float pause) => (Groups - 1) * seconds + Groups * pause;


    /// <summary>
    /// The groups its legs step in (their count: the largest group's number and one).
    /// </summary>
    internal int Groups => Legs.Count == 0 ? 0 : Legs.Max(l => l.Group) + 1;

    internal string? Problem()
    {
        if (Legs.Count < 2) return "A walker needs at least two legs.";
        if (Legs.Any(l => !(l.Thigh > 0 && l.Shin > 0 && l.Ankle >= 0 && l.Sole.X > 0 && l.Sole.Y > 0 && l.Group >= 0)))
            return "A leg needs a positive thigh, shin and sole, an ankle of 0 or more and a group of 0 or more.";
        if (Legs.Any(l => !(l.Splay.Length() < 0.9f * (Stand - RunCrouch) * Reach(l) && float.IsFinite(l.Toes))))
            return "A leg's foot must stand nearer its hip than its leg reaches crouched: less splay, a longer leg or a higher stand.";
        if (Enumerable.Range(0, Groups).Any(g => Legs.All(l => l.Group != g))) return "A walker's leg groups must be numbered from 0 without gaps.";
        if (Groups < 2) return "A walker's legs need two groups at least: some stand while the others step.";
        if (!(Stand is > 0.5f and < 1 && StepHeight > 0 && Swing > 0 && Double >= 0 && RunStart > 0 && RunEnd > RunStart && Quickest > 0 && Flight is >= 0 and < 1 && RunLift >= 0 && RiseSeconds >= 0 && Lean >= 0 && Fold > 0 && Fold < Stand - RunCrouch && Stomp is >= 0 and <= 1 && TurnRate > 0 && FallTilt is > 0 and < MathF.PI / 2
              && AnkleTilt is > 0 and < MathF.PI / 2 && Dig >= 0 && Acceleration > 0 && KnockSpeed > 0 && Recovery >= 0))
            return "A walker needs a stand from 0.5 to 1, a positive step height, step time, run speeds from low to high, a run step time, a flight from 0 to under 1, a stomp from 0 to 1, turn rate, acceleration and knock speed, a recovery and a dig of 0 or more, and a fall tilt and ankle tilt under a quarter turn.";

        if (!(BackShare is > 0 and <= 1)) return "A walker's backing share must be over 0 and no more than 1.";

        return null;
    }
}

/// <summary>
/// Which way a leg's knee bends: forward as a person's, backward as a bird's, or up and out from the body as a spider's (for a leg
/// that stands splayed, <see cref="LegDefinition.Splay"/>).
/// </summary>
public enum KneeBend
{
    Forward,
    Backward,
    Outward,
}

/// <summary>
/// One leg of a walker: a thigh from its hip to its knee, a shin from there to its ankle and a foot under it.
/// </summary>
/// <param name="Hip">Where it hangs from the body (vehicle space).</param>
public sealed record LegDefinition(Vector3 Hip)
{
    /// <summary>
    /// The thigh's and the shin's lengths (units).
    /// </summary>
    public float Thigh { get; init; } = 20;
    public float Shin { get; init; } = 20;
    /// <summary>
    /// How high the ankle stands over the sole (units).
    /// </summary>
    public float Ankle { get; init; } = 3;
    /// <summary>
    /// The sole's width (X) and length (Y) (units): what the foot stands on.
    /// </summary>
    public Vector2 Sole { get; init; } = new(8, 12);
    /// <summary>
    /// How far the sole's middle is ahead of the ankle (units).
    /// </summary>
    public float SoleAhead { get; init; } = 1;
    /// <summary>
    /// Which legs step together (0, 1, ...): a biped's legs are 0 and 1, four legs trot in two diagonal pairs and crawl in four groups. Leave room
    /// between the feet of legs in line in different groups: they shorten each other's steps.
    /// </summary>
    public int Group { get; init; }
    /// <summary>
    /// Which way its knee bends.
    /// </summary>
    public KneeBend Knee { get; init; }
    /// <summary>
    /// Where its foot stands from under its hip (vehicle space: X across, Y ahead; units): none for a leg that stands under its
    /// body, out to its side and ahead or behind for one that stands splayed round it, as a spider's.
    /// </summary>
    public Vector2 Splay { get; init; }
    /// <summary>
    /// Which way its toes point from the body's heading (radians, to the body's right over 0): a splayed leg's foot points out.
    /// </summary>
    public float Toes { get; init; }
    /// <summary>
    /// The meshes of the thigh (origin at the hip), the shin (origin at the knee), both hanging down their local -y with their front
    /// toward +z, and the foot (origin at the ankle, standing on its sole with its toes toward +z). Null: not drawn. The bones'
    /// fronts are drawn toward the body's front whether the knee bends forward or backward, and toward the knee's side (up and out)
    /// of a leg whose knee bends outward.
    /// </summary>
    public string? ThighMesh { get; init; }
    public string? ShinMesh { get; init; }
    public string? FootMesh { get; init; }
}
