using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.Constraints;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The legs of a walker that falls or is down, as bodies of the physics scene: each leg a thigh and a shin with its sole, hinged
/// to the body at the hip and to each other at the knee. Both hinges turn only in the leg's plane, a little either way from where
/// they were as the fall started (<see cref="LegState.Lock"/>) and never past straight, and hold against turning with a brake's
/// grip: the machine comes down as physics has it, its legs giving where they hit, neither swinging loose nor going through the
/// body (its own bodies don't touch each other, the limits keep them apart). Their state is the legs' (<see cref="LegState"/>),
/// so they are made again from a save as they were.
/// </summary>
internal sealed class WalkerLimbs(WalkerDefinition walker, int legs)
{
    /// <summary>
    /// How far a hip and a knee turn either way from where they locked (radians), and the least and most a knee is bent. Kept tight: swinging
    /// free, the legs were rubbery and went through the body; locked stiff, the machine was a statue that came to stand on an edge.
    /// </summary>
    const float HipGive = 0.3f, KneeGive = 0.4f, KneeLeast = 0.06f, KneeMost = 2.3f;
    /// <summary>
    /// The legs' mass as a share of the machine's (added to it while they are bodies), a bone's thickness as a share of its sole's
    /// narrow side, and a joint's grip as a share of the machine's weight on its thigh's length.
    /// </summary>
    internal const float MassShare = 0.3f;
    const float Thick = 0.6f, Grip = 0.12f;

    static readonly SpringSettings Joint = new(30, 1);

    /// <summary>
    /// The walker they were made for: another (its legs changed) makes them again.
    /// </summary>
    public readonly WalkerDefinition For = walker;
    readonly (BodyHandle Upper, BodyHandle Lower)[] _bodies = new (BodyHandle, BodyHandle)[legs];
    readonly (Vector3 At, Vector3 Up, Vector3 Toes)[] _soles = new (Vector3, Vector3, Vector3)[legs];
    readonly List<ConstraintHandle> _joints = [];

    /// <summary>
    /// Makes the legs of <paramref name="v"/>, a walker whose body is at <paramref name="pose"/> moving at <paramref name="motion"/>:
    /// as its legs' state has them, a leg not yet jointed locked as it is drawn now and moving with the body.
    /// </summary>
    public static WalkerLimbs Make(Vehicle v, VehiclePhysics physics, WalkState walk, RigidPose pose, BodyVelocity motion)
    {
        var d = v.Definition;
        var walker = d.Walker!;
        var limbs = new WalkerLimbs(walker, walk.Legs.Length);
        var origin = pose.Position - Vector3.Transform(d.CentreOfMass, pose.Orientation);
        var back = Quaternion.Conjugate(pose.Orientation);
        float mass = MassShare * v.Mass / walk.Legs.Length;
        var simulation = physics.Simulation;
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var leg = walker.Legs[i];
            ref var state = ref walk.Legs[i];
            var hip = origin + Vector3.Transform(leg.Hip, pose.Orientation);
            bool fresh = !state.Jointed;
            if (fresh) Lock(leg, ref state, hip, pose, motion);

            // The sole is fixed to the shin as it was.
            var (up, toes) = Sole(state);
            var shin = Quaternion.Conjugate(state.Lower.Orientation);
            limbs._soles[i] = (Vector3.Transform(state.Foot - state.Lower.Position, shin), Vector3.Transform(up, shin), Vector3.Transform(toes, shin));

            float thick = Thickness(leg), tall = Tall(leg);
            float upperMass = mass * leg.Thigh / (leg.Thigh + leg.Shin), lowerMass = mass - upperMass;
            var thigh = new Box(thick, leg.Thigh, thick);
            var bone = new Box(thick, leg.Shin, thick);
            physics.Pool.Take<CompoundChild>(2, out var children);
            children[0] = new CompoundChild { LocalPose = RigidPose.Identity, ShapeIndex = simulation.Shapes.Add(bone) };
            children[1] = new CompoundChild
            {
                LocalPose = new RigidPose(Vector3.Transform(state.Foot + up * (tall / 2) - state.Lower.Position, shin),
                    Quaternion.Normalize(shin * Turn(Vector3.Cross(up, toes), up, toes))),
                ShapeIndex = simulation.Shapes.Add(new Box(leg.Sole.X, tall, leg.Sole.Y)),
            };
            var upper = physics.AddPart(v.Id.Value, simulation.Shapes.Add(thigh), state.Upper, state.UpperMotion, thigh.ComputeInertia(upperMass));
            var lower = physics.AddPart(v.Id.Value, simulation.Shapes.Add(new Compound(children)), state.Lower, state.LowerMotion, bone.ComputeInertia(lowerMass));
            limbs._bodies[i] = (upper, lower);

            // The hip: about the thigh's own x, the leg's plane's normal, as the body has it now.
            var axis = Vector3.Normalize(Vector3.Transform(Vector3.Transform(Vector3.UnitX, state.Upper.Orientation), back));
            var from = Square(MathF.Abs(axis.Y) < 0.9f ? -Vector3.UnitY : Vector3.UnitZ, axis);
            var socket = Turn(from, Vector3.Cross(axis, from), axis);
            var down = Turn(-Vector3.UnitY, -Vector3.UnitZ, Vector3.UnitX);
            float grip = Grip * v.Mass * VehiclePhysics.Gravity * leg.Thigh;
            if (fresh)
            {
                var thighDown = Vector3.Transform(Vector3.Transform(-Vector3.UnitY, state.Upper.Orientation), back);
                var shinDown = Vector3.Transform(Vector3.Transform(-Vector3.UnitY, state.Lower.Orientation), Quaternion.Conjugate(state.Upper.Orientation));
                state.Lock = new Vector2(MathF.Atan2(Vector3.Dot(thighDown, Vector3.Cross(axis, from)), Vector3.Dot(thighDown, from)),
                    MathF.Atan2(Vector3.Dot(shinDown, -Vector3.UnitZ), Vector3.Dot(shinDown, -Vector3.UnitY)));
            }

            limbs.Hinge(simulation, v.Body, upper, leg.Hip - d.CentreOfMass, axis, new Vector3(0, leg.Thigh / 2, 0), socket, down,
                state.Lock.X - HipGive, state.Lock.X + HipGive, grip);
            limbs.Hinge(simulation, upper, lower, new Vector3(0, -leg.Thigh / 2, 0), Vector3.UnitX, new Vector3(0, leg.Shin / 2, 0), down, down,
                MathF.Min(state.Lock.Y, MathF.Max(state.Lock.Y - KneeGive, KneeLeast)), MathF.Max(state.Lock.Y, MathF.Min(state.Lock.Y + KneeGive, KneeMost)), grip);
        }

        return limbs;
    }

    /// <summary>
    /// A hinge of body <paramref name="b"/> on <paramref name="a"/> about <paramref name="axis"/> (a's; b's is its x), turning
    /// between <paramref name="low"/> and <paramref name="high"/> as <paramref name="basisB"/> lies in <paramref name="basisA"/>
    /// (x the zero, z the axis), braked with <paramref name="grip"/>.
    /// </summary>
    void Hinge(Simulation simulation, BodyHandle a, BodyHandle b, Vector3 offsetA, Vector3 axis, Vector3 offsetB, Quaternion basisA, Quaternion basisB,
        float low, float high, float grip)
    {
        _joints.Add(simulation.Solver.Add(a, b, new Hinge
        {
            LocalOffsetA = offsetA, LocalHingeAxisA = axis, LocalOffsetB = offsetB, LocalHingeAxisB = Vector3.UnitX, SpringSettings = Joint,
        }));
        _joints.Add(simulation.Solver.Add(a, b, new TwistLimit { LocalBasisA = basisA, LocalBasisB = basisB, MinimumAngle = low, MaximumAngle = high, SpringSettings = Joint }));
        _joints.Add(simulation.Solver.Add(a, b, new AngularAxisMotor { LocalAxisA = axis, TargetVelocity = 0, Settings = new MotorSettings(grip, 1e-6f) }));
    }

    /// <summary>
    /// A leg's bones as it is drawn now, its hip at <paramref name="hip"/> on a body turned by <paramref name="rotation"/>: its thigh
    /// and its shin (their middles and turns), its sole's middle and up, and the way its knee bends.
    /// </summary>
    internal static (RigidPose Upper, RigidPose Lower, Vector3 Foot, Vector3 Normal, Vector3 Way) Bones(LegDefinition leg, in LegState state, Vector3 hip,
        Quaternion rotation)
    {
        var (foot, normal) = WalkerDynamics.Sole(leg, state);
        var ankle = WalkerDynamics.Ankle(leg, state);
        var reach = ankle - hip;
        float far = reach.Length();
        var down = far > 1e-3f ? reach / far : -Vector3.Transform(Vector3.UnitY, rotation);
        far = Math.Clamp(far, MathF.Abs(leg.Thigh - leg.Shin) + 0.1f, leg.Thigh + leg.Shin - 0.1f);
        foot += hip + down * far - ankle;
        ankle = hip + down * far;

        var way = Square(state.Bend.LengthSquared() > 1e-6f ? state.Bend : WalkerDynamics.KneeWay(leg, rotation), down);
        if (way == Vector3.Zero) way = Square(Vector3.Transform(Vector3.UnitX, rotation), down);
        if (way == Vector3.Zero) way = Square(Vector3.Transform(Vector3.UnitZ, rotation), down);
        float cos = Math.Clamp((leg.Thigh * leg.Thigh + far * far - leg.Shin * leg.Shin) / (2 * leg.Thigh * far), -1, 1);
        var knee = hip + down * (leg.Thigh * cos) + way * (leg.Thigh * MathF.Sqrt(1 - cos * cos));
        var across = Vector3.Normalize(Vector3.Cross(way, down));
        return (new RigidPose((hip + knee) / 2, Bone(hip, knee, across)), new RigidPose((knee + ankle) / 2, Bone(knee, ankle, across)), foot, normal, way);

        static Quaternion Bone(Vector3 from, Vector3 to, Vector3 x)
        {
            var y = Vector3.Normalize(from - to);
            return Turn(x, y, Vector3.Cross(x, y));
        }
    }

    /// <summary>
    /// A bone's thickness and a sole's height as the legs' bodies have them.
    /// </summary>
    internal static float Thickness(LegDefinition leg) => Thick * MathF.Min(leg.Sole.X, leg.Sole.Y);
    internal static float Tall(LegDefinition leg) => MathF.Max(leg.Ankle, 1);

    /// <summary>
    /// The up of a sole as <paramref name="state"/> has it and the way its toes point (unit, square to it).
    /// </summary>
    internal static (Vector3 Up, Vector3 Toes) Sole(in LegState state)
    {
        var up = state.Normal.LengthSquared() > 1e-6f ? Vector3.Normalize(state.Normal) : Vector3.UnitY;
        var toes = Square(state.Toes != Vector3.Zero ? state.Toes : new Vector3(MathF.Sin(state.Yaw), 0, MathF.Cos(state.Yaw)), up);
        return (up, toes != Vector3.Zero ? toes : Vector3.Normalize(Vector3.Cross(up, Vector3.UnitX)));
    }

    /// <summary>
    /// A sole's box: its middle and turn, standing at <paramref name="foot"/> with its up <paramref name="normal"/>, headed <paramref name="yaw"/>.
    /// </summary>
    internal static RigidPose SoleBox(LegDefinition leg, Vector3 foot, Vector3 normal, float yaw)
    {
        var up = normal.LengthSquared() > 1e-6f ? Vector3.Normalize(normal) : Vector3.UnitY;
        var heading = new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
        var toes = heading - up * Vector3.Dot(heading, up);
        toes = toes.LengthSquared() > 1e-6f ? Vector3.Normalize(toes) : Vector3.Normalize(Vector3.Cross(up, Vector3.UnitX));
        return new RigidPose(foot + up * (Tall(leg) / 2), Turn(Vector3.Cross(up, toes), up, toes));
    }

    /// <summary>
    /// Locks a leg as it is drawn now: its thigh and shin where its hip and its foot have them, moving with the body.
    /// </summary>
    static void Lock(LegDefinition leg, ref LegState state, Vector3 hip, RigidPose pose, BodyVelocity motion)
    {
        (state.Upper, state.Lower, var foot, var normal, var way) = Bones(leg, state, hip, pose.Orientation);
        state.UpperMotion = At(state.Upper.Position);
        state.LowerMotion = At(state.Lower.Position);
        (state.Foot, state.Normal, state.Bend) = (foot, normal, way);
        (state.Jointed, state.Planted, state.Swings, state.Rests, state.Push, state.Locked) = (true, false, false, 0, 0, false);

        BodyVelocity At(Vector3 point) => new(motion.Linear + Vector3.Cross(motion.Angular, point - pose.Position), motion.Angular);
    }

    /// <summary>
    /// Takes the legs' bodies into their state after a physics step: where they are and how they move, and what is drawn of them
    /// (the foot, its sole and the knee's way).
    /// </summary>
    public void Follow(Vehicle v, VehiclePhysics physics, WalkState walk)
    {
        var body = physics.Simulation.Bodies[v.Body];
        var origin = body.Pose.Position - Vector3.Transform(v.Definition.CentreOfMass, body.Pose.Orientation);
        for (int i = 0; i < _bodies.Length && i < walk.Legs.Length; i++)
        {
            var leg = For.Legs[i];
            ref var state = ref walk.Legs[i];
            var upper = physics.Simulation.Bodies[_bodies[i].Upper];
            var lower = physics.Simulation.Bodies[_bodies[i].Lower];
            (state.Upper, state.UpperMotion, state.Lower, state.LowerMotion) = (upper.Pose, upper.Velocity, lower.Pose, lower.Velocity);

            var turn = state.Lower.Orientation;
            var (at, up, toes) = _soles[i];
            (up, toes) = (Vector3.Transform(up, turn), Vector3.Transform(toes, turn));
            state.Foot = state.Lower.Position + Vector3.Transform(at, turn);
            (state.Normal, state.Toes, state.Yaw) = (up, toes, Heading(up, toes) ?? state.Yaw);

            var hip = origin + Vector3.Transform(leg.Hip, body.Pose.Orientation);
            var knee = state.Lower.Position + Vector3.Transform(new Vector3(0, leg.Shin / 2, 0), turn);
            var ankle = state.Lower.Position - Vector3.Transform(new Vector3(0, leg.Shin / 2, 0), turn);
            var reach = ankle - hip;
            var way = reach.LengthSquared() > 1e-6f ? Square(knee - hip, Vector3.Normalize(reach)) : Vector3.Zero;
            if (way != Vector3.Zero) state.Bend = way;
        }
    }

    /// <summary>
    /// The level heading (<see cref="LegState.Yaw"/>) the display makes a sole's <paramref name="toes"/> of again on its <paramref name="up"/>; null: none.
    /// </summary>
    internal static float? Heading(Vector3 up, Vector3 toes)
    {
        float lean = MathF.Abs(up.Y) > 1e-3f ? up.Y : MathF.CopySign(1e-3f, up.Y);
        var heading = toes - up * (toes.Y / lean);
        return heading.X * heading.X + heading.Z * heading.Z > 1e-8f ? MathF.Atan2(heading.X, heading.Z) : null;
    }

    /// <summary>
    /// Whether <paramref name="is"/> holds for any of the legs' bodies.
    /// </summary>
    public bool Any(VehiclePhysics physics, Func<BodyReference, bool> @is)
    {
        foreach (var (upper, lower) in _bodies)
            if (@is(physics.Simulation.Bodies[upper]) || @is(physics.Simulation.Bodies[lower])) return true;

        return false;
    }

    /// <summary>
    /// Takes the legs' bodies out of the scene; their state stays.
    /// </summary>
    public void Remove(VehiclePhysics physics)
    {
        foreach (var joint in _joints) physics.Simulation.Solver.Remove(joint);
        _joints.Clear();
        foreach (var (upper, lower) in _bodies)
        {
            physics.RemoveBody(upper);
            physics.RemoveBody(lower);
        }
    }

    /// <summary>
    /// The part of <paramref name="way"/> at right angles to <paramref name="along"/> (unit), as a unit vector; zero where it has none.
    /// </summary>
    internal static Vector3 Square(Vector3 way, Vector3 along)
    {
        way -= along * Vector3.Dot(way, along);
        return way.LengthSquared() > 1e-8f ? Vector3.Normalize(way) : Vector3.Zero;
    }

    /// <summary>
    /// The turn that takes the local axes to <paramref name="x"/>, <paramref name="y"/> and <paramref name="z"/> (unit, at right angles).
    /// </summary>
    internal static Quaternion Turn(Vector3 x, Vector3 y, Vector3 z) =>
        Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));

    /// <summary>
    /// The turn <paramref name="share"/> of the way from <paramref name="from"/> to <paramref name="to"/> (unit vectors); about <paramref name="over"/>
    /// where they are opposite.
    /// </summary>
    internal static Quaternion Swung(Vector3 from, Vector3 to, float share, Vector3 over)
    {
        var axis = Vector3.Cross(from, to);
        float sin = axis.Length(), cos = Vector3.Dot(from, to);
        if (sin > 1e-4f) return Quaternion.CreateFromAxisAngle(axis / sin, MathF.Atan2(sin, cos) * share);

        return cos > 0 || over.LengthSquared() < 1e-6f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(over), MathF.PI * share);
    }
}
