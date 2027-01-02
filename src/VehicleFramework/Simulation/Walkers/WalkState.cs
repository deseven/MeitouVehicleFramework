using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One leg of a walker between steps (<see cref="WalkerDynamics"/>).
/// </summary>
internal struct LegState
{
    /// <summary>
    /// The sole's middle (world): where it stands, or where it is in the air.
    /// </summary>
    public Vector3 Foot;
    /// <summary>
    /// The sole's heading (world, as <see cref="Vehicle.Yaw"/>).
    /// </summary>
    public float Yaw;
    /// <summary>
    /// The sole's up (world): the ground's under a planted foot, as far as its ankle tilts.
    /// </summary>
    public Vector3 Normal;
    /// <summary>
    /// The way the toes of a walker that is down point (world, unit; zero: along <see cref="Yaw"/>): no heading says it of a sole that stands on its
    /// heel or its toes, as one does that lies on its back or its face.
    /// </summary>
    public Vector3 Toes;
    /// <summary>
    /// Whether it stands on the ground and carries the body.
    /// </summary>
    public bool Planted;
    /// <summary>
    /// Which points of a planted sole rest on the ground (bits 0 to 3 its corners, <see cref="WalkerDynamics.Corners"/>; bit 4 its middle).
    /// </summary>
    public byte Rests;
    /// <summary>
    /// The ground it stands on.
    /// </summary>
    public GroundType Ground;
    /// <summary>
    /// Where its step started and the heading it had there.
    /// </summary>
    public Vector3 From;
    public float FromYaw;
    /// <summary>
    /// Whether it is in a step, the seconds since the step started, and how long the step takes (set as it starts: a change of speed
    /// under way doesn't move the foot along its step).
    /// </summary>
    public bool Swings;
    public float Swung, Lasts;
    /// <summary>
    /// How far its heel is lifted off the ground, the sole turned about its toes (radians): a standing foot pushes off as it goes behind
    /// its hip. A stepping foot keeps the one it left the ground with.
    /// </summary>
    public float Push;
    /// <summary>
    /// The way its knee bends (world, unit; zero: as its leg is built): a running walker's (<see cref="LegJoints.Knee"/>) and that of one
    /// that falls, is down or gets up. Its leg is drawn by it, and stands in others' way so.
    /// </summary>
    public Vector3 Bend;
    /// <summary>
    /// The legs of a walker that collapsed (<see cref="WalkerDynamics.Loose"/>): whether its joints are locked and where its
    /// foot was from the body then (vehicle space).
    /// </summary>
    public bool Locked;
    public Vector3 Rest;
    /// <summary>
    /// The legs of a walker that falls or is down as bodies (<see cref="WalkerLimbs"/>): whether it is one, where its thigh and its
    /// shin are and how they move, and how its hip and its knee were turned as they locked (radians).
    /// </summary>
    public bool Jointed;
    public BepuPhysics.RigidPose Upper, Lower;
    public BepuPhysics.BodyVelocity UpperMotion, LowerMotion;
    public Vector2 Lock;
    /// <summary>
    /// Whether its step met another vehicle that did not give way (<see cref="WalkerLegs"/>): it comes down where it is at its next step.
    /// </summary>
    public bool Blocked;
    /// <summary>
    /// The foothold its step goes to instead of its own aim (<see cref="WalkerDynamics.Gait"/>), and whether it has one.
    /// </summary>
    public Vector3 Mark;
    public bool Marked;
    /// <summary>
    /// The slope of the ground under a planted foot (world, level gradient: rise per unit along x and z), however far its ankle tilts.
    /// </summary>
    public Vector2 Slope;
}

/// <summary>
/// What a walker that gets up is at (<see cref="WalkerDynamics.Rise"/>).
/// </summary>
internal enum RiseStage
{
    /// <summary>
    /// It draws its legs in and rolls onto its belly.
    /// </summary>
    Rolls,
    /// <summary>
    /// On its belly it stands up from the squat its drawn-in legs have it in.
    /// </summary>
    Stands,
    /// <summary>
    /// One that collapsed (<see cref="WalkerDefinition.Collapses"/>) and lies between its feet: it sets them under it and stands up.
    /// </summary>
    Gathers,
}

/// <summary>
/// A walker's legs and gait between steps.
/// </summary>
internal sealed class WalkState(int legs)
{
    public LegState[] Legs { get; } = new LegState[legs];
    /// <summary>
    /// Whether it is down: its legs gave up, it lies until it has got up or is recovered.
    /// </summary>
    public bool Fallen;
    /// <summary>
    /// Its run on legs that carry it (<see cref="WalkerDynamics.Run"/>), from a little before it begins until its walk goes on; null: it walks.
    /// </summary>
    public RunState? Run;
    /// <summary>
    /// The group of legs that stepped last (-1: none since it was put down).
    /// </summary>
    public int Swinging = -1;
    /// <summary>
    /// The seconds since the last step started (no more than a few).
    /// </summary>
    public float Phase;
    /// <summary>
    /// The group that steps next.
    /// </summary>
    public int Next;
    /// <summary>
    /// Its own speed along its heading (units per second; backward under 0).
    /// </summary>
    public float Speed;
    /// <summary>
    /// How fast that speed changes, evened out over a moment (units per second each second): its feet land where its body will be.
    /// </summary>
    public float Pull;
    /// <summary>
    /// Its own turn (radians per second about up): what it set its body to, whatever physics did to it since.
    /// </summary>
    public float Turn;
    /// <summary>
    /// The turn its steps are timed for (radians per second, not under 0): the one asked of it or the one it has, the faster. Set
    /// every step, never kept.
    /// </summary>
    public float Asked;
    /// <summary>
    /// Getting up (<see cref="WalkerDynamics.Rise"/>): what it is at, and the seconds it has been at that (0: it is not getting up). Where its
    /// origin and its turn are while it rolls, and where they were as it began to stand up; then also where it will stand and its heading there.
    /// </summary>
    public RiseStage Stage;
    public float Rise;
    public Vector3 RiseFrom, RiseTo;
    public Quaternion RiseTurn = Quaternion.Identity;
    public float RiseYaw;
    /// <summary>
    /// Rolling onto its belly: about which axis (<see cref="WalkerDynamics.RollAxes"/>, counted from 1; 0: it need not), how fast (radians per second) and
    /// the seconds it has lain at rest on a side of the way.
    /// </summary>
    public int RollWay;
    public float RollSpin, RollStill;
    /// <summary>
    /// The seconds it has lain still, down; and whether it could get up from how and where it lies, or has not lain still long enough to tell (worked out
    /// before every tick).
    /// </summary>
    public float Lain;
    public bool Rises;
    /// <summary>
    /// The body riding on its legs: a surge of its speed along its heading from its feet pushing and landing (units per second, dying
    /// away), and how fast its legs tip it (radians per second, level axes), springing toward its attitude.
    /// </summary>
    public float Surge;
    /// <summary>
    /// How fast the spring of its legs moves it up (units per second): its own, not the rise it was given, which a limit (what its feet
    /// reach) may cut. Taking the cut rise on, it plunged far past a limit that came down suddenly.
    /// </summary>
    public float Lift;
    public Vector3 Rocking;
    /// <summary>
    /// What the steps of this physics step did to the body (its rise, units per second; its tip, radians per second): taken by the body in
    /// the same step, never kept.
    /// </summary>
    public float KickUp;
    public Vector3 KickSpin;
    /// <summary>
    /// What they did to its surge (units per second): taken only as its next walking step begins. So one that starts to run or falls as a foot
    /// lands still has it when it walks again. Neither saved nor hashed.
    /// </summary>
    public float KickSurge;
    /// <summary>
    /// The part of the body's velocity its gait gave it on its own (its rise, sway and surge; units per second), not what it is going
    /// at: a jolt of it is no crash. Set every step, never kept.
    /// </summary>
    public Vector3 Own;
    /// <summary>
    /// How fast it is thrown aside by what hit it (world, level; units per second), dying away.
    /// </summary>
    public Vector2 Stagger;
    /// <summary>
    /// The velocity its legs gave its body at the last step (world): what differs from it at the next was done to it.
    /// </summary>
    public Vector3 Set;
    /// <summary>
    /// How much of its balance it has lost (0: steady; 1: it falls).
    /// </summary>
    public float Balance;
    /// <summary>
    /// The balance lost since the trace last read it, by what cost it (<see cref="WalkerDynamics.Drain"/>): diagnostics only, neither saved
    /// nor hashed.
    /// </summary>
    public readonly float[] Drained = new float[(int)WalkerDynamics.Drain.Count];
    /// <summary>
    /// Which way it was last thrown (world, level; unit or zero): the way it falls.
    /// </summary>
    public Vector2 Toward;
    /// <summary>
    /// Whether it is falling over about its feet (not yet down).
    /// </summary>
    public bool Toppling;
    /// <summary>
    /// A kick (<see cref="WalkerDynamics.Kicks"/>): the leg striking (-1: none; it swings as a step does, from where it stood and back there)
    /// and the point it strikes at (world). The point a kick is asked at (<see cref="WalkerDynamics.Strike"/>): taken or dropped in the
    /// tick it is asked, never kept.
    /// </summary>
    public int Striking = -1;
    public Vector3 StrikeAt;
    public Vector2? StrikeAsk;

    /// <summary>
    /// The slope a walker that stands by itself (<see cref="WalkerStance"/>) lies along (world, level gradient: rise per unit along x and z).
    /// </summary>
    public Vector2 Lies;
    /// <summary>
    /// How fast it slides down ground its feet don't hold on (world, level; units per second).
    /// </summary>
    public Vector2 Slide;
    /// <summary>
    /// The seconds no foot of it has been on the ground nor on its way there.
    /// </summary>
    public float Aloft;
    /// <summary>
    /// How it stands on that slope, and where each foot in the air comes down (null: planted, or hanging). Set every step, never kept.
    /// </summary>
    public WalkerStance.Posture Stance;
    public readonly Vector3?[] Aims = new Vector3?[legs];

    /// <summary>
    /// Whether it stands still on all its feet (or lies): nothing of its gait, a slide or a fall under way.
    /// </summary>
    public bool Settled => Fallen || !Toppling && Run is not { On: true } && Stagger.LengthSquared() < 1 && Slide == Vector2.Zero && Legs.All(l => l.Planted);
}
