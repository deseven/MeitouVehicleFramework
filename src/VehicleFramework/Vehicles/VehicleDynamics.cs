using System.Numerics;
using BepuPhysics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The forces of a vehicle's wheels, one physics step at a time: each wheel casts a ray down the body from its mount;
/// where it meets the ground (or another vehicle, which takes the push back and whose motion the tyre's is measured against) a spring and a damper
/// push the body up at the contact, and the tyre pushes along the ground: the drive (the power over
/// the speed), the rolling resistance and the brake along the wheel, and the grip across it, all within the ground's grip times the wheel's load:
/// each capped at that, then the two shrunk together onto the friction circle when they ask for more, so a sliding wheel still brakes and drives
/// (the grip across served first starved them: on any slope or turn a wheel slid a little and lost its brakes, the vehicles slid as on ice).
/// </summary>
internal static class VehicleDynamics
{
    /// <summary>
    /// How many times the spring's stiffness the bump stop has past the wheel's travel.
    /// </summary>
    const float BumpStiffness = 8;
    /// <summary>
    /// The quarter turn that lays a cylinder's axis (its Y) along the vehicle's x, a wheel's axle.
    /// </summary>
    internal static readonly Quaternion AxleTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
    /// <summary>
    /// The most the bump stop pushes, in g on the wheel's share of the mass.
    /// </summary>
    const float BumpStopMost = 3;
    /// <summary>
    /// The share of a wheel's sideways slip its tyre takes out in one step (engine choice: all of it, shared over the wheels, overshoots and shakes).
    /// </summary>
    const float SideShare = 0.5f;
    /// <summary>
    /// How much faster than the ground a driven wheel turns while its drive is more than its grip holds (units per second at the tread; drawn
    /// and burnt for only, the tyre's push is the grip's).
    /// </summary>
    const float SpinSlip = 25;
    /// <summary>
    /// Watts in the world's units (kg units² / s³: a watt is 100 of them at 10 units a metre).
    /// </summary>
    internal const float UnitsPerWatt = 100;
    /// <summary>
    /// How far below the water level a vehicle's origin is drowned: it is held by the water's drag (units).
    /// </summary>
    const float DrownDepth = 4;
    /// <summary>
    /// The fastest a steering wheel turns (radians per second).
    /// </summary>
    const float SteerRate = 2;

    /// <summary>
    /// The grip of every tyre with the max grip cheat (<see cref="VehicleCheat.MaxGrip"/>): a racing slick's on dry tarmac, past which more
    /// would only roll the vehicle over sooner than slide it.
    /// </summary>
    internal const float MaxGrip = 1.8f;
    /// <summary>
    /// How fast a free wheel's roll follows its drive (per second), how hard its brake stops it (per second at full brake) and how fast it slows
    /// coasting (per second).
    /// </summary>
    const float FreeFollow = 1.5f, FreeBrake = 6, FreeCoast = 0.3f;

    /// <summary>
    /// One step of <paramref name="dt"/> seconds of the wheels' and the air's forces on a moving vehicle, then the wheels' turn and roll.
    /// <paramref name="power"/> is the drive's in watts (<see cref="Vehicle.Watts"/>); <paramref name="maxGrip"/> is the cheat's
    /// (<see cref="VehicleCheat.MaxGrip"/>).
    /// </summary>
    public static void Step(Vehicle v, VehiclePhysics physics, Surfaces ground, DriveInput input, float power, float dt, bool maxGrip = false)
    {
        var definition = v.Definition;
        var body = physics.Simulation.Bodies[v.Body];
        var frame = new Frame(definition, body.Pose, body.Velocity);
        float shares = 0, driven = 0, motors = 0;
        foreach (var wheel in definition.Wheels)
            (shares, driven, motors) = (shares + wheel.Share, driven + (wheel is { Driven: true, Watts: 0 } ? wheel.Share : 0), motors + wheel.Watts);
        // The share of its rated power there is now: a motor at a wheel gives as much of its own, to that wheel alone.
        float there = motors > 0 && definition.Power.Watts > 0 ? power / definition.Power.Watts : 0;
        float shared = motors > 0 ? MathF.Max(0, power - motors * there) : power;
        // The drive, for a driven wheel of share 1: each gets it by its share of the weight among them.
        float watts = shared * UnitsPerWatt / MathF.Max(driven, float.Epsilon);
        var tyre = new Tyre(definition, v.Mass, input, watts, dt)
        {
            MaxGrip = maxGrip, YawForce = YawForce(definition, body, frame, input, dt), Shares = shares, Motors = there * UnitsPerWatt,
        };

        v.Under = 0;
        bool leans = definition.Balance is not null;
        // A wreck has lost its wheels: it lies on its body. So does a balanced vehicle that is down, on its side.
        bool lying = v.Destroyed || v.Down;
        for (int i = 0; lying && i < v.Wheels.Length; i++)
            (v.Wheels[i].Compression, v.Wheels[i].Grounded, v.Wheels[i].Spinning, v.Wheels[i].SpinRate, v.Wheels[i].Forces) = (0, false, false, 0, default);

        var lockAt = VehicleBalance.Lock(v, Vector3.Dot(frame.Velocity.Linear, frame.Forward), leans ? VehicleBalance.Lean(frame.Pose.Orientation) : 0);
        bool ridden = leans && !lying && !v.Driver.IsNone;
        float trail = 0;
        var touching = Vector3.Zero;
        int touches = 0;
        bool carried = false;
        float worked = 0;
        Span<WheelContact?> contacts = stackalloc WheelContact?[v.Wheels.Length];
        // The wheels that don't steer first: a fork's trail turns by how they slide.
        for (int k = 0; !lying && k < 2 * v.Wheels.Length; k++)
        {
            int i = k % v.Wheels.Length;
            bool steering = k >= v.Wheels.Length;
            if (steering && i == 0 && ridden) trail = Trail(definition, frame, contacts);
            if (definition.Wheels[i].Steers != steering) continue;

            ref var state = ref v.Wheels[i];
            Steer(ref state, definition.Wheels[i], definition.MaxSteer, lockAt, input.Steer, trail, dt);
            contacts[i] = Contact(physics, ground, frame, v, definition.Wheels[i], ref state, definition.Wheels[i].Share / shares, dt);
            if (contacts[i] is null) FreeSpin(ref state, definition, definition.Wheels[i], input, dt);
        }

        if (leans) tyre = tyre with { Give = SideGive.Of(v, frame, body.LocalInertia, contacts) };
        if (ridden) tyre = tyre with { BrakeMost = VehicleBalance.Braking(definition, VehicleBalance.Lean(frame.Pose.Orientation), tyre.LeastGrip(contacts)) };
        for (int i = 0; !lying && i < v.Wheels.Length; i++)
        {
            if (contacts[i] is not { } contact) continue;

            var push = frame.Up * contact.Load + tyre.Push(frame, contact, definition.Wheels[i], ref v.Wheels[i], out float drives);
            worked += drives;
            body.ApplyImpulse(push * dt, contact.Point - frame.Pose.Position);
            PushBack(physics, contact, push * dt);
            (touching, touches, carried) = (touching + contact.Point, touches + 1, carried | contact.Load > 0);
            if (contact.Under is { } under) v.Under = physics.OwnerOf(under);
        }

        v.DriveWork += MathF.Min(worked / UnitsPerWatt, power) * dt;
        body.ApplyImpulse(AirAndWater(definition, v.Mass, frame.Velocity.Linear, frame.Origin) * dt, Vector3.Zero);
        if (touches > 0) body.ApplyImpulse(Resisted(definition, v.Mass, frame.Velocity.Linear, frame.Forward, dt) * dt, touching / touches - frame.Pose.Position);
        VehicleBalance.Step(v, body, input.Steer, carried, dt);
    }

    /// <summary>
    /// What resists a ground vehicle's way at speed beyond the air's drag (<see cref="TopSpeeds.Along"/> over <see cref="VehicleDefinition.Drag"/>,
    /// times the square of its speed along its length, against it; never more than stops it in the step): with its rolling, what its power
    /// meets, so its speed is set by that balance and its figure is where the balance lies on level dirt with its design load. It is taken
    /// where its wheels touch, and only while they do: it is mostly its running gear's (at its centre of mass it pitched a body driven
    /// against it nose up as hard acceleration does, at any steady speed). None for any other medium or a walker (its legs pay for their own
    /// way, <see cref="WalkerDynamics"/>).
    /// </summary>
    static Vector3 Resisted(VehicleDefinition d, float mass, Vector3 velocity, Vector3 forward, float dt)
    {
        if (d.Medium != VehicleMedium.Ground || d.Walker is not null) return Vector3.Zero;

        float extra = TopSpeeds.Along(d) - d.Drag, along = Vector3.Dot(velocity, forward);
        if (!(extra > 0)) return Vector3.Zero;

        float force = MathF.Min(extra * along * along, MathF.Abs(along) * mass / dt);
        return forward * (-MathF.Sign(along) * force);
    }

    /// <summary>
    /// The share of the turn rate a skid-steered vehicle lacks that its sides' drive makes up in one step (as <see cref="SideShare"/>).
    /// </summary>
    const float YawShare = 0.5f;

    /// <summary>
    /// What each driven wheel of a skid-steered vehicle adds to its drive to turn the body (<see cref="SkidSteering"/>; positive turns it
    /// toward its +x: the wheels on its -x side push ahead by it, the others back): the force that would bring the body's turn rate
    /// <see cref="YawShare"/> of the way to the one the steering asks for in this step, were nothing to resist. None while the driver
    /// asks for neither a turn nor the drive, or for a vehicle steered by its wheels.
    /// </summary>
    static float YawForce(VehicleDefinition definition, BodyReference body, in Frame frame, DriveInput input, float dt)
    {
        if (definition.Skid is not { } skid || input.Steer == 0 && input.Throttle == 0) return 0;

        float inverse = body.LocalInertia.InverseInertiaTensor.YY, arms = 0;
        foreach (var wheel in definition.Wheels)
            if (wheel.Driven) arms += MathF.Abs(wheel.Mount.X - definition.CentreOfMass.X);
        if (!(inverse > 0) || !(arms > 0)) return 0;

        float lacking = Math.Clamp(input.Steer, -1, 1) * skid.TurnRate - Vector3.Dot(frame.Velocity.Angular, frame.Up);
        return YawShare * lacking / (inverse * dt * arms);
    }

    /// <summary>
    /// The wheel's push on another vehicle it stands on, the other way (a ramp's plate or a held body, kinematic, takes none).
    /// </summary>
    static void PushBack(VehiclePhysics physics, WheelContact contact, Vector3 impulse)
    {
        if (contact.Under is not { } under) return;

        var other = physics.Simulation.Bodies[under];
        if (!other.Kinematic) other.ApplyImpulse(-impulse, contact.Point - other.Pose.Position);
    }

    /// <summary>
    /// A wheel hanging free (drawn only, it pushes nothing): a driven one's roll follows the throttle toward the top speed's, the brake stops it and
    /// one neither driven nor braked coasts slowly down from the roll it had.
    /// </summary>
    static void FreeSpin(ref WheelState state, VehicleDefinition definition, WheelDefinition wheel, DriveInput input, float dt)
    {
        if (input.Brake > 0) state.SpinRate *= MathF.Max(0, 1 - FreeBrake * input.Brake * dt);
        else if (wheel.Driven && input.Throttle != 0)
            state.SpinRate += (input.Throttle * definition.TopSpeed / wheel.Radius - state.SpinRate) * MathF.Min(1, FreeFollow * dt);
        else state.SpinRate *= MathF.Exp(-FreeCoast * dt);

        state.Spin = (state.Spin + state.SpinRate * dt) % MathF.Tau;
    }

    /// <summary>
    /// The body's pose and motion at the step's start, and the directions and origin of its space.
    /// </summary>
    readonly struct Frame(VehicleDefinition definition, RigidPose pose, BodyVelocity velocity)
    {
        /// <summary>
        /// The body's pose (Bepu's: its point is the centre of mass).
        /// </summary>
        public readonly RigidPose Pose = pose;
        public readonly BodyVelocity Velocity = velocity;
        public readonly Vector3 Up = Vector3.Transform(Vector3.UnitY, pose.Orientation), Forward = Vector3.Transform(Vector3.UnitZ, pose.Orientation);
        public readonly Vector3 Origin = pose.Position - Vector3.Transform(definition.CentreOfMass, pose.Orientation);

        public Vector3 World(Vector3 local) => Origin + Vector3.Transform(local, Pose.Orientation);

        public Vector3 Local(Vector3 world) => Vector3.Transform(world - Origin, Quaternion.Conjugate(Pose.Orientation));

        public Vector3 At(Vector3 point) => Velocity.Linear + Vector3.Cross(Velocity.Angular, point - Pose.Position);
    }

    /// <summary>
    /// Where a wheel touches: the point, the ground's normal (facing the body's side), the spring's push, the ground's type, how fast the ground
    /// moves there and the other vehicle's body it is (null: a static).
    /// </summary>
    readonly record struct WheelContact(Vector3 Point, Vector3 Normal, float Load, GroundType Ground, Vector3 Moving, BodyHandle? Under);

    /// <summary>
    /// How a body balanced on its wheels gives to what its tyres push across: pushed all to one side it mostly rolls over them (its weight
    /// stands high over the line they touch on), pushed against each other they turn it. <paramref name="Slip"/> is the wheels' slide
    /// across in the middle, and each tyre takes out <paramref name="Slide"/> of that and <paramref name="Turn"/> of its own difference
    /// from it. Taken for the whole mass's, their hold overshot the slip about three times over in every step: the tyres shook from side
    /// to side on all their grip, with none left to brake or steer on, and a motorcycle on rough ground fell every kilometre.
    /// </summary>
    readonly record struct SideGive(float Slip, float Slide, float Turn)
    {
        /// <summary>
        /// A body its wheels hold upright: each tyre takes its own slip.
        /// </summary>
        public static readonly SideGive None = new(0, 1, 1);

        /// <summary>
        /// The slip a tyre sliding <paramref name="sideways"/> across takes for its hold.
        /// </summary>
        public float Held(float sideways) => Slip * Slide + (sideways - Slip) * Turn;

        /// <summary>
        /// The give of <paramref name="v"/>'s body on the <paramref name="contacts"/> its wheels have now.
        /// </summary>
        public static SideGive Of(Vehicle v, in Frame frame, in BodyInertia inertia, ReadOnlySpan<WheelContact?> contacts)
        {
            float parts = 0, slip = 0, middle = 0, spread = 0, arm = 0;
            for (int i = 0; i < contacts.Length; i++)
            {
                if (contacts[i] is not { } contact) continue;

                float part = v.Definition.Wheels[i].Share;
                var along = Vector3.Transform(frame.Forward, Quaternion.CreateFromAxisAngle(frame.Up, v.Wheels[i].Steer));
                var across = Vector3.Normalize(Vector3.Cross(contact.Normal, along));
                var at = frame.Local(contact.Point) - v.Definition.CentreOfMass;
                parts += part;
                slip += part * Vector3.Dot(frame.At(contact.Point) - contact.Moving, across);
                (middle, spread, arm) = (middle + part * at.Z, spread + part * at.Z * at.Z, arm - part * at.Y);
            }

            if (parts <= 0) return None;

            (slip, middle, spread, arm) = (slip / parts, middle / parts, spread / parts, arm / parts);
            spread -= middle * middle;
            float roll = v.Mass * inertia.InverseInertiaTensor.ZZ, yaw = v.Mass * inertia.InverseInertiaTensor.YY;
            return new(slip, 1 / (1 + arm * arm * roll + middle * middle * yaw), 1 / MathF.Max(1, spread * yaw));
        }
    }

    /// <summary>
    /// A steering wheel turns toward <paramref name="steer"/> of the largest turn, kept within <paramref name="lockAt"/>
    /// (<see cref="VehicleBalance.Lock"/>), and by its fork's <paramref name="trail"/> beside that (radians), at no more than two radians
    /// a second; the others stay straight.
    /// </summary>
    static void Steer(ref WheelState state, WheelDefinition wheel, float maxSteer, (float Least, float Most) lockAt, float steer, float trail, float dt)
    {
        float wanted = wheel.Steers ? Math.Clamp(Math.Clamp(steer, -1, 1) * maxSteer, lockAt.Least, lockAt.Most) : 0;
        if (wheel.Steers && trail != 0) wanted = Math.Clamp(wanted + trail, -maxSteer, maxSteer);
        float step = SteerRate * dt;
        state.Steer += Math.Clamp(wanted - state.Steer, -step, step);
    }

    /// <summary>
    /// <see cref="VehicleBalance.Trail"/> now, by how the wheels that don't steer slide over what they touch (0: none does).
    /// </summary>
    static float Trail(VehicleDefinition definition, in Frame frame, ReadOnlySpan<WheelContact?> contacts)
    {
        var flat = frame.Forward with { Y = 0 };
        if (!(flat.LengthSquared() > 0)) return 0;

        var forward = Vector3.Normalize(flat);
        var velocity = Vector3.Zero;
        int rear = 0;
        for (int i = 0; i < contacts.Length; i++)
            if (!definition.Wheels[i].Steers && contacts[i] is { } contact) (velocity, rear) = (velocity + frame.At(contact.Point) - contact.Moving, rear + 1);

        if (rear == 0) return 0;

        velocity /= rear;
        return VehicleBalance.Trail(Vector3.Dot(velocity, forward), Vector3.Dot(velocity, Vector3.Cross(Vector3.UnitY, forward)));
    }

    /// <summary>
    /// The wheel's contact: its shape (a cylinder of its radius on its axle) swept down the body from a radius above its mount through its travel
    /// (<see cref="VehiclePhysics.Sweep"/>: a bump ahead or over the mount is met, which a ray from the mount missed and the hull then struck);
    /// null (the wheel hangs free) when it meets nothing; else the contact, with the spring's, the damper's and past the travel the bump stop's
    /// load, the ground's type there, and the wheel's new compression (past its travel while it rides a bump). <paramref name="part"/> is
    /// the wheel's part of the weight (<see cref="WheelDefinition.Share"/> over the wheels' sum).
    /// </summary>
    static WheelContact? Contact(VehiclePhysics physics, Surfaces ground, in Frame frame, Vehicle v, WheelDefinition wheel, ref WheelState state,
        float part, float dt)
    {
        var definition = v.Definition;
        var mount = frame.World(wheel.Mount);
        float lift = wheel.Radius;
        var axle = frame.Pose.Orientation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, state.Steer) * AxleTurn;
        // As wide as its tread, not as it is tall: a sweep that wide caught a deck's fence beside it and rolled the vehicle over.
        float width = wheel.TreadWidth;
        if (physics.Sweep(mount + frame.Up * lift, axle, -frame.Up, lift + wheel.Travel, wheel.Radius, width, v.Id.Value) is not { } hit)
        {
            (state.Compression, state.Grounded, state.Spinning, state.Forces) = (0, false, false, default);
            return null;
        }

        // Past its travel (the ground over the mount: a bump) the wheel rises into its arch on the bump stop.
        float compression = wheel.Travel + lift - hit.T;
        // The damper's speed within what a damper moves (MaxRate): a jump of the ground under the tyre in one step (a rock's edge met, a wheel
        // landing from the air) is no compression speed; read as one, it kicked a 40 t barge with 57 g on one wheel.
        float rate = state.Grounded ? Math.Clamp((compression - state.Compression) / dt, -MaxRate, MaxRate) : 0;
        // Kneeling for its ramp, the spring pushes as if that much less pressed: the body sinks by it.
        float kneel = VehicleRamps.Kneeled(definition, v.Ramps);
        float spring = Spring(definition, wheel, part, MathF.Min(compression, wheel.Travel) - kneel, rate);
        float load = MathF.Max(0, spring + BumpStop(definition, wheel, part, compression, rate));
        (state.Compression, state.Grounded) = (compression, true);

        var normal = Vector3.Normalize(Vector3.Dot(hit.Normal, frame.Up) < 0 ? -hit.Normal : hit.Normal);
        var point = HitPoint(hit.Point, mount + frame.Up * (lift - hit.T), normal, wheel.Radius, width);
        // A leaning wheel touches at its middle, as a tyre round in section does: the swept cylinder's edge, half a tread off to the
        // low side, held a leaning body up by its width.
        if (definition.Balance is not null)
        {
            var across = Vector3.Transform(Vector3.UnitY, axle);
            point -= across * Vector3.Dot(point - mount, across);
        }
        if (!hit.OnBody)
            return new WheelContact(point, normal, load, ground.At(point, physics.Tiles.IsBuilding(hit.Static), 1 - normal.Y), Vector3.Zero, null);

        // On another vehicle (its deck, its ramp): metal, moving as that body does there.
        var other = physics.Simulation.Bodies[hit.Body];
        var moving = other.Velocity.Linear + Vector3.Cross(other.Velocity.Angular, point - other.Pose.Position);
        return new WheelContact(point, normal, load, GroundType.Metal, moving, hit.Body);
    }

    /// <summary>
    /// What the wheels ask about the ground: the host's ground types and the world's navmesh (whether a floor is indoors).
    /// </summary>
    public readonly struct Surfaces(IGroundTypes types, IWalkability walkability)
    {
        /// <summary>
        /// How far round a wheel's contact an interior's navmesh face counts it as indoors.
        /// </summary>
        const float InsideReach = 4;

        /// <summary>
        /// The ground's type under a wheel: water below the water level, else the building floor's (indoors its interior material) or the
        /// terrain's where it is <paramref name="steepness"/> steep; dirt while the terrain's maps load or for a floor of unknown material.
        /// </summary>
        public GroundType At(Vector3 point, bool building, float steepness)
        {
            if (point.Y < WorldWater.Height) return GroundType.Water;
            if (!building) return types.Terrain(point.X, point.Z, steepness) ?? GroundType.Dirt;

            return types.Building(point, walkability.InteriorNear(point, InsideReach) is not null) ?? GroundType.Dirt;
        }
    }

    /// <summary>
    /// The fastest the spring compresses or extends as its damper feels it (units per second; 3 m/s, about the most a damper moves).
    /// </summary>
    const float MaxRate = 30;

    /// <summary>
    /// Where a wheel's sweep touched: the point the sweep reports, or, when that lies beyond what the cylinder (its middle at
    /// <paramref name="centre"/> where it stopped) reaches, its nearest point toward the hit. The physics' sweep of a cylinder met a wall
    /// at its start and gave a point 10^12 units away; the wheel's load put there spun the body at billions of radians a second.
    /// </summary>
    internal static Vector3 HitPoint(Vector3 reported, Vector3 centre, Vector3 normal, float radius, float width)
    {
        float reach = radius + width;
        return Vector3.DistanceSquared(reported, centre) <= reach * reach ? reported : centre - normal * radius;
    }

    /// <summary>
    /// The bump stop's force past the wheel's travel (Meitou's): <see cref="BumpStiffness"/> times the spring's stiffness on the overshoot, damped
    /// critically, so a bump the wheel rides over lifts the body instead of letting its hull strike the ground; at most <see cref="BumpStopMost"/>
    /// g on the wheel's share of the design mass (unbounded, a deep overlap threw the vehicle).
    /// </summary>
    static float BumpStop(VehicleDefinition definition, WheelDefinition wheel, float part, float compression, float rate)
    {
        float over = compression - wheel.Travel;
        if (over <= 0) return 0;

        float share = definition.DesignMass * part;
        float omega = MathF.Tau * wheel.Frequency;
        float force = share * omega * omega * BumpStiffness * over + 2 * MathF.Sqrt(BumpStiffness) * omega * share * MathF.Max(0, rate);
        return MathF.Min(force, BumpStopMost * share * VehiclePhysics.Gravity);
    }

    /// <summary>
    /// The spring and damper's force for a compression and its rate: the wheel's natural frequency and damping ratio with the vehicle's design
    /// mass (<see cref="VehicleDefinition.DesignMass"/>) shared over its wheels (<paramref name="part"/>: this one's part), the spring's free length such that it carries that share at
    /// <see cref="WheelDefinition.Rest"/> of its travel (it pushes already fully out when the rest is lower than its own sag). Sized for the
    /// design mass, not the load: a heavier load sags it toward its bump stop, a lighter one rides higher.
    /// </summary>
    static float Spring(VehicleDefinition definition, WheelDefinition wheel, float part, float compression, float rate)
    {
        float share = definition.DesignMass * part;
        float omega = MathF.Tau * wheel.Frequency;
        float free = wheel.Rest * wheel.Travel - VehiclePhysics.Gravity / (omega * omega);
        return share * omega * omega * (compression - free) + 2 * wheel.Damping * omega * share * rate;
    }

    /// <summary>
    /// What one step asks of every tyre: the driver's input, the drive power each driven wheel gets (world units), the vehicle's mass and
    /// its brakes.
    /// </summary>
    readonly struct Tyre(VehicleDefinition definition, float mass, DriveInput input, float watts, float dt)
    {
        readonly float pullSpeed = TopSpeeds.PullSpeed(definition), limit = TopSpeeds.DriveLimit(definition), back = TopSpeeds.Astern(definition);

        /// <summary>
        /// The sum of the wheels' shares of the weight (<see cref="WheelDefinition.Share"/>).
        /// </summary>
        public float Shares { get; init; }

        /// <summary>
        /// The mass <paramref name="wheel"/> carries (its part of the vehicle's with its load).
        /// </summary>
        float Carried(WheelDefinition wheel) => mass * wheel.Share / Shares;

        /// <summary>
        /// The mass the wheel's brake is made for: its force is the same whatever the load, so a laden vehicle stops later.
        /// </summary>
        float Braked(WheelDefinition wheel) => definition.DesignMass * wheel.Share / Shares;
        readonly GroundResponse _ground = definition.Ground ?? GroundResponse.Default;

        /// <summary>
        /// Every tyre grips as <see cref="VehicleDynamics.MaxGrip"/> on any ground (the cheat).
        /// </summary>
        public bool MaxGrip { get; init; }
        /// <summary>
        /// How the body gives to its tyres' push across (<see cref="SideGive"/>).
        /// </summary>
        public SideGive Give { get; init; } = SideGive.None;
        /// <summary>
        /// The power there is now for a watt of a wheel's own motor (<see cref="WheelDefinition.Watts"/>; world units).
        /// </summary>
        public float Motors { get; init; }
        /// <summary>
        /// The most of the brakes that goes on (0 .. 1): a balanced vehicle's rider's (<see cref="VehicleBalance.Braking"/>).
        /// </summary>
        public float BrakeMost { get; init; } = 1;
        /// <summary>
        /// A skid-steered vehicle's turning force a driven wheel (<see cref="VehicleDynamics.YawForce"/>).
        /// </summary>
        public float YawForce { get; init; }
        /// <summary>
        /// Where along the body the wheels stand in the middle (their mounts' mean z): what a skid-steered vehicle turns about.
        /// </summary>
        readonly float _middle = definition.Wheels.Count > 0 ? definition.Wheels.Average(w => w.Mount.Z) : 0;

        /// <summary>
        /// The share of its load <paramref name="wheel"/>'s tyre holds at <paramref name="contact"/>.
        /// </summary>
        float Grip(WheelContact contact, WheelDefinition wheel) => MaxGrip ? VehicleDynamics.MaxGrip : _ground[contact.Ground].Grip * wheel.Grip;

        /// <summary>
        /// The least of it under any of the wheels that touch (0: none does).
        /// </summary>
        public float LeastGrip(ReadOnlySpan<WheelContact?> contacts)
        {
            float least = float.MaxValue;
            for (int i = 0; i < contacts.Length; i++)
                if (contacts[i] is { } contact) least = MathF.Min(least, Grip(contact, definition.Wheels[i]));

            return least < float.MaxValue ? least : 0;
        }

        /// <summary>
        /// The tyre's push along the ground: grip across the wheel, and drive, rolling resistance and brake along it, each within the grip, both
        /// shrunk together onto the friction circle when they ask for more. The drive, and the brake of a steering wheel or of any wheel of a
        /// balanced vehicle, take only the grip the cornering leaves (traction control, and an anti-lock): power or braking asking more than
        /// the grip otherwise took half of it from the turn, a fast vehicle ploughed on straight, and a motorcycle's rear wheel stepped out
        /// from under it. The wheel rolls on with the ground's speed under it, faster while it
        /// spins. What it gives is beside the spring's push along the body (<see cref="WheelContact.Load"/>). <paramref name="power"/> is what
        /// the drive's pull takes of the engine (world units; <see cref="Vehicle.DriveWork"/>): the pull the tyre passes on times the
        /// tread's speed, which a spinning wheel's is over the ground's but never past its gearing's. None where the wheel turns against
        /// its drive (a side braked to turn, one rolling back down a slope).
        /// </summary>
        public Vector3 Push(in Frame frame, WheelContact contact, WheelDefinition wheel, ref WheelState state, out float power)
        {
            var turned = Vector3.Transform(frame.Forward, Quaternion.CreateFromAxisAngle(frame.Up, state.Steer));
            var along = Vector3.Normalize(turned - contact.Normal * Vector3.Dot(turned, contact.Normal));
            var across = Vector3.Normalize(Vector3.Cross(contact.Normal, along));
            var velocity = frame.At(contact.Point) - contact.Moving;
            float forward = Vector3.Dot(velocity, along), sideways = Vector3.Dot(velocity, across);

            var grip = _ground[contact.Ground];
            float limit = Grip(contact, wheel) * contact.Load;
            float share = Carried(wheel);
            // A leaning wheel's spring pushes along the leaning body: its part across the ground is the tyre's camber thrust, which
            // grows with the load as a real one's does (so a bump under a leaned wheel does not roll it over) and is the tyre's to
            // hold: it counts in the grip with the rest, and past the grip the tyre gives way (on ice the lean alone turns nothing).
            float camber = definition.Balance is null ? 0 : contact.Load * Vector3.Dot(frame.Up, across);
            float crosswise = Math.Clamp(-Give.Held(sideways) * share / dt * SideShare, -limit - camber, limit - camber) + camber;
            if (definition.Skid is { } skid)
            {
                // The body's own slide across is held with all the grip; what its turn drags the wheel across by, with the scrub's share.
                var middle = frame.World(new Vector3(0, frame.Local(contact.Point).Y, _middle));
                float slide = Vector3.Dot(frame.At(middle) - contact.Moving, across), hold = share / dt * SideShare, scrub = skid.Scrub * limit;
                crosswise = Math.Clamp(Math.Clamp(-slide * hold, -limit, limit) + Math.Clamp(-(sideways - slide) * hold, -scrub, scrub), -limit, limit);
            }

            float spare = MathF.Sqrt(MathF.Max(0, limit * limit - crosswise * crosswise));
            float drive = Drive(wheel, forward);
            float brake = Brake(wheel, forward, along);
            if (wheel.Steers || definition.Balance is not null) brake = Math.Clamp(brake, -spare, spare);

            float pull = Math.Clamp(drive, -spare, spare);
            float lengthwise = Math.Clamp(pull - Opposing(forward, grip.Rolling * contact.Load, share) + brake, -limit, limit);
            float asked = MathF.Sqrt(crosswise * crosswise + lengthwise * lengthwise);
            if (asked > limit)
            {
                float shrink = limit / asked;
                (crosswise, lengthwise) = (crosswise * shrink, lengthwise * shrink);
            }

            crosswise -= camber;

            // The wheel rolls with the ground under it, faster where the drive asks for more than the tyre could hold at all (spinning, drawn
            // and burnt for only), by up to SpinSlip as the excess reaches the grip. Measured against the push along it, the rolling
            // resistance had every driven wheel spin at any speed.
            float excess = MathF.Abs(drive) - limit;
            state.Spinning = excess > 0;
            state.Ground = contact.Ground;
            state.Forces = new WheelForces(contact.Load, limit, drive, lengthwise, crosswise, forward, sideways);
            float slip = state.Spinning ? MathF.Sign(drive) * SpinSlip * MathF.Min(1, excess / MathF.Max(limit, 1)) : 0;
            state.SpinRate = (forward + slip) / wheel.Radius;
            power = MathF.Max(0, pull * Math.Clamp(forward + slip, -this.limit, this.limit));
            state.Spin = (state.Spin + state.SpinRate * dt) % MathF.Tau;

            // The spring pushes along the body, but the ground holds the wheel only along its normal and its grip: the part of the spring's
            // push along the wheel's way is the ground's to take, not the body's. Left in, a body pitched up by its own drive was held back by
            // its weight times its pitch, and fell a few per cent short of the speed its power makes.
            float strut = Vector3.Dot(frame.Up, along) * contact.Load;
            return along * (lengthwise - strut) + across * crosswise;
        }

        /// <summary>
        /// A driven wheel's pull: its share of the power (its own motor's) over the speed, in the throttle's direction (none past its drive's limit that way,
        /// <see cref="TopSpeeds.DriveLimit"/>: the top gear's redline, a puller's pace; never the figure shown; or <see cref="TopSpeeds.Astern"/>),
        /// and a skid-steered one's share of the turn.
        /// </summary>
        float Drive(WheelDefinition wheel, float forward)
        {
            if (!wheel.Driven) return 0;

            // Under the gearing's pull speed the pull is first gear's, the power over it (TopSpeeds.PullSpeed).
            float most = (wheel.Watts > 0 ? wheel.Watts * Motors : watts * wheel.Share) / MathF.Max(MathF.Abs(forward), pullSpeed);
            float drive = input.Throttle == 0 || forward * MathF.Sign(input.Throttle) > (input.Throttle < 0 ? back : limit) ? 0 : input.Throttle * most;
            if (YawForce == 0) return drive;

            // A skid-steered side: its drive with the turn's share, within the engine's power the way it rolls (none past its limit) and
            // within that or its brake against it (the inner side of a turn at speed is braked).
            float turning = wheel.Mount.X < definition.CentreOfMass.X ? YawForce : -YawForce, asked = drive + turning;
            // The side that pushes the turn gets the power the other side gives up (both sides' shares at most: all of the engine's). A wheel's
            // own motor has no more than its own.
            if (turning * asked > 0 && !(wheel.Watts > 0)) most *= 2;
            if (asked * forward < 0) most = MathF.Max(most, definition.Braking * Braked(wheel));
            else if (MathF.Abs(forward) > limit) most = 0;

            return Math.Clamp(asked, -most, most);
        }

        /// <summary>
        /// The brake's force along the wheel: what would hold it still this step, its speed along taken out and the slope's pull on its share of the
        /// weight held, within the brake's force (as static friction holds; one only against the motion let a stopped vehicle creep down a slope,
        /// gravity putting back each step what the brake took out).
        /// </summary>
        float Brake(WheelDefinition wheel, float forward, Vector3 along)
        {
            float most = MathF.Min(input.Brake, BrakeMost) * definition.Braking * Braked(wheel);
            if (most <= 0) return 0;

            float share = Carried(wheel);
            float hold = -forward * share / dt + share * VehiclePhysics.Gravity * along.Y;
            return Math.Clamp(hold, -most, most);
        }

        /// <summary>
        /// A force of at most <paramref name="force"/> against the motion of a wheel carrying <paramref name="share"/>, never more than
        /// stops it in the step.
        /// </summary>
        float Opposing(float forward, float force, float share) => MathF.Sign(forward) * MathF.Min(force, MathF.Abs(forward) * share / dt);
    }

    /// <summary>
    /// The air's drag on the body, and the water's when it is drowned.
    /// </summary>
    internal static Vector3 AirAndWater(VehicleDefinition definition, float mass, Vector3 velocity, Vector3 origin)
    {
        float drag = origin.Y < WorldWater.Height - DrownDepth ? mass : definition.Drag * velocity.Length();
        return -velocity * drag;
    }
}
