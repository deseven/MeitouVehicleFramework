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
        var frame = new BodyFrame(definition, body.Pose, body.Velocity);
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
            if (definition.Wheels[i].Folds > 0 && v.Towed)
            {
                (state.Compression, state.Grounded, state.Spinning, state.SpinRate, state.Forces) = (0, false, false, 0, default);
                continue;
            }

            Steer(ref state, definition.Wheels[i], definition.MaxSteer, lockAt, input.Steer, trail, dt);
            contacts[i] = Contact(physics, ground, frame, v, definition.Wheels[i], ref state, definition.Wheels[i].Share / shares, dt);
            if (contacts[i] is null) FreeSpin(ref state, definition, definition.Wheels[i], input, dt);
        }

        if (leans) tyre = tyre with { Give = SideGive.Of(v, frame, body.LocalInertia, contacts) };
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
    /// The share of the turn rate a skid-steered vehicle lacks that its sides' drive makes up in one step (as a tyre does of its slip, <c>SideShare</c>).
    /// </summary>
    const float YawShare = 0.5f;

    /// <summary>
    /// What each driven wheel of a skid-steered vehicle adds to its drive to turn the body (<see cref="SkidSteering"/>; positive turns it
    /// toward its +x: the wheels on its -x side push ahead by it, the others back): the force that would bring the body's turn rate
    /// <see cref="YawShare"/> of the way to the one the steering asks for in this step, were nothing to resist. None while the driver
    /// asks for neither a turn nor the drive, or for a vehicle steered by its wheels.
    /// </summary>
    static float YawForce(VehicleDefinition definition, BodyReference body, in BodyFrame frame, DriveInput input, float dt)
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
    static float Trail(VehicleDefinition definition, in BodyFrame frame, ReadOnlySpan<WheelContact?> contacts)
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
    static WheelContact? Contact(VehiclePhysics physics, Surfaces ground, in BodyFrame frame, Vehicle v, WheelDefinition wheel, ref WheelState state,
        float part, float dt)
    {
        var definition = v.Definition;
        var mount = frame.World(definition.MountOf(wheel, state.Steer));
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
    /// The air's drag on the body, and the water's when it is drowned.
    /// </summary>
    internal static Vector3 AirAndWater(VehicleDefinition definition, float mass, Vector3 velocity, Vector3 origin)
    {
        float drag = origin.Y < WorldWater.Height - DrownDepth ? mass : definition.Drag * velocity.Length();
        return -velocity * drag;
    }
}
