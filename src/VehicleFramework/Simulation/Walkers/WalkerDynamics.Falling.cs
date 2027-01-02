using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A walker that has lost its balance: it topples, falls and lies, and its legs with it where they are no bodies (<see cref="WalkerLimbs"/>).
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// How fast it starts to topple (radians per second), the seconds after which one that toppled and stopped short of its fall
    /// tilt (against a wall) is down anyway, and the fastest it still rises as it is let go (units per second).
    /// </summary>
    const float ToppleSpin = 0.8f, ToppleSeconds = 3, FallRise = 20;
    /// <summary>
    /// How hard a falling walker is pushed on over the way it falls (radians per second, each second).
    /// </summary>
    const float TipPush = 1.5f;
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
    /// Whether a walker turned by <paramref name="rotation"/> is past its fall tilt.
    /// </summary>
    public static bool Fallen(WalkerDefinition walker, Quaternion rotation) => Vector3.Transform(Vector3.UnitY, rotation).Y < MathF.Cos(walker.FallTilt);

    /// <summary>
    /// It starts to fall: tipped <see cref="WalkState.Toward"/> (its heading's forward where it was thrown no way) about its feet, those in
    /// the air near the ground (a step under way, just put somewhere) set down where they are to tip on.
    /// </summary>
    static void Topple(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, BodyReference body, in BodyFrame frame, Vector2 forward)
    {
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            ref var leg = ref walk.Legs[i];
            if (leg.Planted || physics.Floor(leg.Foot.X, leg.Foot.Z, leg.Foot.Y, v.Id.Value) is not { } under || leg.Foot.Y - under.Y > walker.StepHeight) continue;

            (leg.Foot.Y, leg.Normal, leg.Planted, leg.Rests, leg.Push) = (under.Y, Vector3.UnitY, true, AllRests, 0);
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
    static void Falling(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, BodyReference body, in BodyFrame frame, float dt)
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
    static void Loose(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, in BodyFrame frame, float dt)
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
}
