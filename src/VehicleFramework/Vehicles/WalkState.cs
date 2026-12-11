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
    /// The legs of a walker that collapsed (<see cref="WalkerDynamics.Loose"/>): whether its joints are locked, where its
    /// foot was from the body then (vehicle space) and the way its knee bends (world, unit; zero: as its leg is built).
    /// </summary>
    public bool Locked;
    public Vector3 Rest, Bend;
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
}

/// <summary>
/// A walker's legs and gait between steps.
/// </summary>
internal sealed class WalkState(int legs)
{
    public LegState[] Legs { get; } = new LegState[legs];
    /// <summary>
    /// Whether it is down: its legs gave up, it lies until it is recovered.
    /// </summary>
    public bool Fallen;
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
    /// Its own turn (radians per second about up): what it set its body to, whatever physics did to it since.
    /// </summary>
    public float Turn;
    /// <summary>
    /// The turn its steps are timed for (radians per second, not under 0): the one asked of it or the one it has, the faster. Set
    /// every step, never kept.
    /// </summary>
    public float Asked;
    /// <summary>
    /// The legs whose footing went wrong this step (a bit each). Set every step, never kept.
    /// </summary>
    public int Troubled;
    /// <summary>
    /// Getting up (<see cref="WalkerDynamics.Rise"/>): the seconds it has been at it (0: it is not), where its origin and its turn
    /// were as it started, and where it will stand and its heading there.
    /// </summary>
    public float Rise;
    public Vector3 RiseFrom, RiseTo;
    public Quaternion RiseTurn = Quaternion.Identity;
    public float RiseYaw;
    /// <summary>
    /// The seconds it has lain still, down; and whether it could get up from how and where it lies (worked out before every tick).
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
    /// What the steps of this physics step did to the body (its rise, units per second; its tip, radians per second; its surge): taken
    /// by the body in the same step, never kept.
    /// </summary>
    public float KickUp, KickSurge;
    public Vector3 KickSpin;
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
    /// Which way it was last thrown (world, level; unit or zero): the way it falls.
    /// </summary>
    public Vector2 Toward;
    /// <summary>
    /// Whether it is falling over about its feet (not yet down).
    /// </summary>
    public bool Toppling;

    /// <summary>
    /// Whether it stands still on all its feet (or lies): nothing of its gait or a fall under way.
    /// </summary>
    public bool Settled => Fallen || !Toppling && Stagger.LengthSquared() < 1 && Legs.All(l => l.Planted);
}
