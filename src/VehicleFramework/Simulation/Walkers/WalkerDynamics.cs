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
/// <para>
/// In parts: this one has the order of a step and what is done to it; <c>Ground</c>, <c>Drive</c>, <c>Carry</c> and <c>Balance</c> the ground, the speed, the
/// body and what it falls by; <c>Gait</c>, <c>Swing</c>, <c>Footholds</c>, <c>Landing</c> and <c>Kick</c> the feet, with <c>Rhythm</c> and <c>Feet</c> under them;
/// <c>Run</c>, <c>RunBody</c> and <c>RunLegs</c> the run; <c>Falling</c>, <c>Rolling</c> and <c>Rising</c> the way down and up again.
/// </para>
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// The most a step's time is counted (seconds): it only says how long since the last step started.
    /// </summary>
    const float LongestPhase = 10;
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
                Rests = AllRests, Ground = GroundType.Dirt,
            };
        }

        // Ready to step at once: a walker put down moving catches itself.
        (state.Phase, state.Fallen) = (LongestPhase, Fallen(walker, rotation));
        if (state.Fallen) Limp(d, state, position, rotation);
        return state;
    }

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

        var frame = new BodyFrame(d, body.Pose, body.Velocity);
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
        var carried = new BodyFrame(d, frame.Pose, new BodyVelocity(new Vector3(level.X, 0, level.Y), Vector3.UnitY * turn));
        // Its feet step by its way without the surge, which comes and goes within a step: every push and landing shook the feet in the air.
        level -= forward * walk.Surge;
        var steady = new BodyFrame(d, frame.Pose, new BodyVelocity(new Vector3(level.X, 0, level.Y), Vector3.UnitY * turn));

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
    static void Knocked(Vehicle v, WalkerDefinition walker, WalkState walk, in BodyFrame frame, Vector2 forward)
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
    /// How far the body goes in <paramref name="seconds"/> and how fast it goes then (level; and its own speed), that changing as it does now until
    /// it stands. Its stagger is counted on as it is, though it dies away: feet put down that much further out catch it better.
    /// </summary>
    static (Vector3 Way, Vector3 Velocity, float Speed) Onward(WalkState walk, in BodyFrame frame, float seconds)
    {
        float changes = walk.Speed * walk.Pull > 0 ? seconds : walk.Pull != 0 ? MathF.Min(seconds, -walk.Speed / walk.Pull) : 0, more = walk.Pull * changes;
        var forward = Level(frame.Forward);
        var (along, level) = (new Vector3(forward.X, 0, forward.Y), frame.Velocity.Linear with { Y = 0 });
        return (level * seconds + along * (more * (seconds - changes / 2)), level + along * more, walk.Speed + more);
    }

    /// <summary>
    /// The level unit vector along <paramref name="v"/>'s horizontal part (x, z; its heading's forward where it has none).
    /// </summary>
    static Vector2 Level(Vector3 v) => new Vector2(v.X, v.Z) is var flat && flat.LengthSquared() > 1e-8f ? Vector2.Normalize(flat) : Vector2.UnitY;

    static float Yaw(Quaternion rotation)
    {
        var forward = Vector3.Transform(Vector3.UnitZ, rotation);
        return MathF.Atan2(forward.X, forward.Z);
    }

    /// <summary>
    /// An angle brought within half a turn either way.
    /// </summary>
    static float Turn(float angle) => MathF.IEEERemainder(angle, MathF.Tau);

    static Vector3 Flat(Vector3 v) => v with { Y = 0 };

    static float Smooth(float t) => t * t * (3 - 2 * t);
}
