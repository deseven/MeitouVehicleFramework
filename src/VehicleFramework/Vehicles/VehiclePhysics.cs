using System.Numerics;
using System.Runtime.CompilerServices;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuPhysics.Trees;
using BepuUtilities;
using BepuUtilities.Memory;
using Meitou.Data.World;
using Meitou.Simulation.Physics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Whose a body of the vehicles' scene is and which of its children touch no statics.
/// </summary>
internal struct VehicleTag
{
    /// <summary>
    /// The vehicle the body belongs to (its id's value): its body or its ramp's plate.
    /// </summary>
    public int Owner;
    /// <summary>
    /// The first child of its compound that touches only other vehicles, not the statics (a skirt under a deck; int.MaxValue: none).
    /// </summary>
    public int Ghosts;
    /// <summary>
    /// The vehicle whose closed deck carries it (its id's value; 0: none, <see cref="VehicleLoads"/>): the two bodies do not touch.
    /// </summary>
    public int Carrier;
    /// <summary>
    /// Whether the body touched anything (a static, another vehicle's body or plate) since <see cref="VehiclePhysics.TakeTouch"/> last read it:
    /// a contact of the body itself, the wheels being no bodies (<see cref="VehicleCrashes"/>: only such a contact, or one <see cref="Met"/>, damages
    /// the vehicle).
    /// </summary>
    public bool Touched;
    /// <summary>
    /// The other vehicle it touched last (its id's value; 0: a static or none), whose motion the impact is measured against.
    /// </summary>
    public int TouchedVehicle;
    /// <summary>
    /// Where it closed in fastest on something it got to since then, also when the solver stopped it right there and it never touched.
    /// </summary>
    public Meeting Met;
    /// <summary>
    /// Whether its shape has its wheels too (<see cref="VehiclePhysics.Lay"/>).
    /// </summary>
    public bool Lying;
    /// <summary>
    /// Whether it falls or tumbles (a walker that goes down): what it lands flat on holds it by less than its whole friction (<see cref="VehicleContacts"/>).
    /// </summary>
    public bool Tumbles;
}

/// <summary>
/// A place where a body closed in on something: from the body's middle in its own space, how fast (units a second; 0: it met nothing), and the
/// other's vehicle (its id's value; 0: a static).
/// </summary>
internal readonly record struct Meeting(Vector3 At, float Speed, int Vehicle);

/// <summary>
/// What touched a body in a tick (<see cref="VehiclePhysics.TakeTouch"/>): whether anything did, the other vehicle it touched last (its id's value; 0:
/// a static or none), and where it closed in fastest on something.
/// </summary>
internal readonly record struct BodyTouch(bool Touched, int Vehicle, Meeting Met);

/// <summary>
/// The vehicles' contact rules: a vehicle body touches the statics and the other vehicles, with an ordinary friction (a wall-like contact a lower
/// one and springier); not its own ramp's plate,
/// nor the vehicle carrying it on its deck, and its skirt touches no statics.
/// Bepu gives a contact on one face the mean of its points' friction, not their sum (on several faces, as on most open ground, each point has its
/// own): a box flat on a floor was held by a quarter of it, slid up to four times as far and down a gentle slope for good. So its friction is given
/// times its points. Given only where three of them or more touch, it did not stop what slides: that rides on its front edge. A wall-like contact
/// and a body that tumbles (<see cref="VehicleTag.Tumbles"/>) are left with the mean.
/// What touches under water holds by less (<see cref="VehiclePhysics.WetFriction"/>): with all its friction a ship run aground hardly ever got off.
/// </summary>
internal struct VehicleContacts : INarrowPhaseCallbacks
{
    public CollidableProperty<VehicleTag> Tags;
    /// <summary>
    /// The length of the step under way (seconds).
    /// </summary>
    public float StepSeconds;
    Simulation _simulation;

    /// <summary>
    /// A contact whose normal's up part is under this (45 degrees from flat) is wall-like.
    /// </summary>
    const float WallNormalY = 0.7f;
    /// <summary>
    /// The contact spring's frequency (Hz).
    /// </summary>
    const float ContactFrequency = 30;

    public void Initialize(Simulation simulation)
    {
        Tags.Initialize(simulation);
        _simulation = simulation;
    }

    /// <summary>
    /// One of the two must move; two bodies of one vehicle never touch.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool AllowContactGeneration(int workerIndex, CollidableReference a, CollidableReference b, ref float speculativeMargin)
    {
        if (a.Mobility != CollidableMobility.Dynamic && b.Mobility != CollidableMobility.Dynamic) return false;
        if (a.Mobility == CollidableMobility.Static || b.Mobility == CollidableMobility.Static) return true;

        ref var ta = ref Tags[a.BodyHandle];
        ref var tb = ref Tags[b.BodyHandle];
        return ta.Owner != tb.Owner && ta.Carrier != tb.Owner && tb.Carrier != ta.Owner;
    }

    /// <summary>
    /// A body's children from its <see cref="VehicleTag.Ghosts"/> on do not touch a static.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool AllowContactGeneration(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB)
    {
        if (pair.A.Mobility == CollidableMobility.Static) return childIndexB < Tags[pair.B.BodyHandle].Ghosts;
        if (pair.B.Mobility == CollidableMobility.Static) return childIndexA < Tags[pair.A.BodyHandle].Ghosts;

        return true;
    }

    /// <summary>
    /// A contact gets <see cref="VehiclePhysics.Friction"/>, all of it however many points it has, and a stiff spring; a wall-like one its own.
    /// Under water the friction of both is less.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool ConfigureContactManifold<TManifold>(int workerIndex, CollidablePair pair, ref TManifold manifold,
        out PairMaterialProperties pairMaterial)
        where TManifold : unmanaged, IContactManifold<TManifold>
    {
        // A wall-like contact (its normal under 45 degrees from flat: a building, a rock's flank, another vehicle's side) is springy and slides,
        // so a body glances off and a head-on hit rebounds a little instead of stopping dead (Meitou: Bepu's restitution is a soft, under-damped
        // contact spring allowed to push out fast); the ground and what the body lies on keep the stiff, damped contact.
        bool wall = manifold.Count > 0 && MathF.Abs(Wall(ref manifold)) < WallNormalY;
        if (Touching(ref manifold)) Touch(pair);
        Meet(pair, ref manifold);
        float friction = wall ? VehiclePhysics.WallFriction
            : VehiclePhysics.Friction * (manifold.Convex && !Tumbles(pair.A) && !Tumbles(pair.B) ? manifold.Count : 1);
        friction *= float.Lerp(1, VehiclePhysics.WetFriction, UnderWater(pair, ref manifold));
        pairMaterial = wall
            ? new PairMaterialProperties(friction, VehiclePhysics.WallRecovery, new SpringSettings(ContactFrequency, VehiclePhysics.WallDamping))
            : new PairMaterialProperties(friction, VehiclePhysics.RecoverySpeed, new SpringSettings(ContactFrequency, 1));
        return true;
    }

    readonly bool Tumbles(CollidableReference one) => one.Mobility != CollidableMobility.Static && Tags[one.BodyHandle].Tumbles;

    /// <summary>
    /// The share of the manifold's points below the water's level (its waves left out). They are measured from the pair's A, which is never a static.
    /// </summary>
    readonly float UnderWater<TManifold>(CollidablePair pair, ref TManifold manifold) where TManifold : unmanaged, IContactManifold<TManifold>
    {
        float level = WorldWater.Height - _simulation.Bodies[pair.A.BodyHandle].Pose.Position.Y;
        int under = 0;
        for (int i = 0; i < manifold.Count; i++)
        {
            manifold.GetContact(i, out var offset, out _, out _, out _);
            if (offset.Y < level) under++;
        }

        return manifold.Count == 0 ? 0 : (float)under / manifold.Count;
    }

    /// <summary>
    /// Whether a contact of the manifold is a touch, not a speculative one ahead of it.
    /// </summary>
    static bool Touching<TManifold>(ref TManifold manifold) where TManifold : unmanaged, IContactManifold<TManifold>
    {
        for (int i = 0; i < manifold.Count; i++)
        {
            manifold.GetContact(i, out _, out _, out float depth, out _);
            if (depth >= 0) return true;
        }

        return false;
    }

    /// <summary>
    /// Marks the pair's moving bodies as touched, each with the other's vehicle (the scene steps on one thread: no race).
    /// </summary>
    readonly void Touch(CollidablePair pair)
    {
        int ownerA = pair.A.Mobility == CollidableMobility.Static ? 0 : Tags[pair.A.BodyHandle].Owner;
        int ownerB = pair.B.Mobility == CollidableMobility.Static ? 0 : Tags[pair.B.BodyHandle].Owner;
        if (pair.A.Mobility == CollidableMobility.Dynamic) (Tags[pair.A.BodyHandle].Touched, Tags[pair.A.BodyHandle].TouchedVehicle) = (true, ownerB);
        if (pair.B.Mobility == CollidableMobility.Dynamic) (Tags[pair.B.BodyHandle].Touched, Tags[pair.B.BodyHandle].TouchedVehicle) = (true, ownerA);
    }

    /// <summary>
    /// Notes on the pair's bodies where they close in on each other fastest: where a crash strikes. Contacts just ahead that this step gets to count
    /// too (the solver takes that speed before they touch: most cars stopped square at a wall never do), and a held body, which is let go only
    /// after the blow.
    /// </summary>
    readonly void Meet<TManifold>(CollidablePair pair, ref TManifold manifold) where TManifold : unmanaged, IContactManifold<TManifold>
    {
        // Measured from the pair's A, which is never a static; the normal points to it, and the contact lies on B, the depth from A's surface.
        var a = _simulation.Bodies[pair.A.BodyHandle];
        for (int i = 0; i < manifold.Count; i++)
        {
            manifold.GetContact(i, out var offset, out var normal, out float depth, out _);
            var at = a.Pose.Position + offset;
            var closing = a.Velocity.Linear + Vector3.Cross(a.Velocity.Angular, offset);
            int other = 0;
            bool still = pair.B.Mobility == CollidableMobility.Static;
            if (!still)
            {
                var b = _simulation.Bodies[pair.B.BodyHandle];
                other = Tags[pair.B.BodyHandle].Owner;
                closing -= b.Velocity.Linear + Vector3.Cross(b.Velocity.Angular, at - b.Pose.Position);
            }

            float speed = -Vector3.Dot(closing, normal);
            if (depth + speed * StepSeconds < 0) continue;   // not reached in this step

            if (!still) Meet(ref Tags[pair.B.BodyHandle], _simulation.Bodies[pair.B.BodyHandle].Pose, at, speed, Tags[pair.A.BodyHandle].Owner);
            Meet(ref Tags[pair.A.BodyHandle], a.Pose, at - normal * depth, speed, other);
        }
    }

    public static void Meet(ref VehicleTag tag, in RigidPose pose, Vector3 at, float speed, int other)
    {
        if (speed > tag.Met.Speed) tag.Met = new Meeting(Vector3.Transform(at - pose.Position, Quaternion.Conjugate(pose.Orientation)), speed, other);
    }

    /// <summary>
    /// The up part of the manifold's first contact normal.
    /// </summary>
    static float Wall<TManifold>(ref TManifold manifold) where TManifold : unmanaged, IContactManifold<TManifold>
    {
        manifold.GetContact(0, out _, out var normal, out _, out _);
        return normal.Y;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool ConfigureContactManifold(int workerIndex, CollidablePair pair, int childIndexA, int childIndexB,
        ref ConvexContactManifold manifold) => true;

    public readonly void Dispose() { }
}

/// <summary>
/// Gravity on the vehicle bodies, with a little damping.
/// </summary>
internal struct VehicleIntegration : IPoseIntegratorCallbacks
{
    Vector3Wide _gravityDt;
    Vector<float> _angular;

    public readonly AngularIntegrationMode AngularIntegrationMode => AngularIntegrationMode.Nonconserving;
    public readonly bool AllowSubstepsForUnconstrainedBodies => false;
    public readonly bool IntegrateVelocityForKinematics => false;

    public readonly void Initialize(Simulation simulation) { }

    public void PrepareForIntegration(float dt)
    {
        _gravityDt = Vector3Wide.Broadcast(new Vector3(0, -VehiclePhysics.Gravity * dt, 0));
        _angular = new Vector<float>(1 / (1 + VehiclePhysics.AngularDamping * dt));
    }

    public readonly void IntegrateVelocity(Vector<int> bodyIndices, Vector3Wide position, QuaternionWide orientation, BodyInertiaWide localInertia,
        Vector<int> integrationMask, int workerIndex, Vector<float> dt, ref BodyVelocityWide velocity)
    {
        velocity.Linear += _gravityDt;
        velocity.Angular *= _angular;
    }
}

/// <summary>
/// A wheel's cylinder swept down the body (<see cref="VehiclePhysics.Sweep"/>) against the statics (the terrain tiles and the buildings) and the
/// other vehicles' bodies and ramps (a deck it drives onto): the nearest hit, its point and normal. What the sphere is already in at its start is
/// passed over (a deck's fence beside the wheel: taken for the ground there it threw the vehicle into the air); the sweep goes on to the ground.
/// </summary>
internal struct WheelSweep : ISweepHitHandler
{
    public CollidableProperty<VehicleTag> Tags;
    /// <summary>
    /// The vehicle the wheel is on (its bodies are not its ground).
    /// </summary>
    public int Own;
    /// <summary>
    /// The nearest hit's distance along the sweep (float.MaxValue: none).
    /// </summary>
    public float T;
    public Vector3 Point, Normal;
    public StaticHandle Static;
    public BodyHandle Body;
    /// <summary>
    /// Whether the nearest hit is on a body (another vehicle), not a static.
    /// </summary>
    public bool OnBody;

    /// <summary>
    /// The statics, and the bodies of the other vehicles.
    /// </summary>
    public readonly bool AllowTest(CollidableReference collidable) =>
        collidable.Mobility == CollidableMobility.Static || Tags[collidable.BodyHandle].Owner != Own;

    /// <summary>
    /// Every child of a static; a body's but those that touch no statics (a skirt).
    /// </summary>
    public readonly bool AllowTest(CollidableReference collidable, int childIndex) =>
        collidable.Mobility == CollidableMobility.Static || childIndex < Tags[collidable.BodyHandle].Ghosts;

    public void OnHit(ref float maximumT, float t, in Vector3 hitLocation, in Vector3 hitNormal, CollidableReference collidable)
    {
        if (t >= T) return;

        (T, Point, Normal) = (t, hitLocation, hitNormal);
        maximumT = t;
        OnBody = collidable.Mobility != CollidableMobility.Static;
        if (OnBody) Body = collidable.BodyHandle;
        else Static = collidable.StaticHandle;
    }

    /// <summary>
    /// Something the wheel is already in at its start: passed over.
    /// </summary>
    public readonly void OnHitAtZeroT(ref float maximumT, CollidableReference collidable)
    {
    }
}

/// <summary>
/// A shape swept against the bodies of one vehicle (<see cref="VehiclePhysics.Meets"/>): the nearest hit, at 0 for one it is in already.
/// </summary>
internal struct BodySweep : ISweepHitHandler
{
    public CollidableProperty<VehicleTag> Tags;
    public int Only;
    /// <summary>
    /// Its one body that counts (null: all of them, its ramps' plates too).
    /// </summary>
    public BodyHandle? Body;
    public float T;
    public Vector3 Point, Normal;

    public readonly bool AllowTest(CollidableReference collidable) =>
        collidable.Mobility != CollidableMobility.Static && Tags[collidable.BodyHandle].Owner == Only && (Body is not { } body || collidable.BodyHandle.Value == body.Value);

    public readonly bool AllowTest(CollidableReference collidable, int childIndex) => true;

    public void OnHit(ref float maximumT, float t, in Vector3 hitLocation, in Vector3 hitNormal, CollidableReference collidable)
    {
        if (t >= T) return;

        (T, Point, Normal) = (t, hitLocation, hitNormal);
        maximumT = t;
    }

    public void OnHitAtZeroT(ref float maximumT, CollidableReference collidable)
    {
        (T, Point, Normal) = (0, default, default);
        maximumT = 0;
    }
}

/// <summary>
/// A box swept against the statics and the other vehicles' bodies (<see cref="VehiclePhysics.Room"/>): the nearest hit, 0 for one it is in already.
/// </summary>
internal struct RoomSweep : ISweepHitHandler
{
    public CollidableProperty<VehicleTag> Tags;
    public int Own;
    public float T;

    public readonly bool AllowTest(CollidableReference collidable) =>
        collidable.Mobility == CollidableMobility.Static || Tags[collidable.BodyHandle].Owner != Own;

    public readonly bool AllowTest(CollidableReference collidable, int childIndex) => true;

    public void OnHit(ref float maximumT, float t, in Vector3 hitLocation, in Vector3 hitNormal, CollidableReference collidable)
    {
        if (t >= T) return;

        T = t;
        maximumT = t;
    }

    public void OnHitAtZeroT(ref float maximumT, CollidableReference collidable)
    {
        T = 0;
        maximumT = 0;
    }
}

/// <summary>
/// What a ray straight down meets first (<see cref="VehiclePhysics.Top"/>): its height, and whether it is another vehicle's body
/// (<see cref="Vehicle"/> its id's value) or a static, a building's or the foliage's (<see cref="Building"/>) or the ground's.
/// </summary>
internal readonly record struct TopHit(float Y, int Vehicle, bool Building)
{
    /// <summary>
    /// The up of its surface there.
    /// </summary>
    public Vector3 Up { get; init; }
}

/// <summary>
/// A ray against the statics and the other vehicles' solid bodies (not a skirt): the nearest hit.
/// </summary>
internal struct TopRay : IRayHitHandler
{
    public CollidableProperty<VehicleTag> Tags;
    public int Own;
    public float T;
    public Vector3 Normal;
    public CollidableReference Hit;

    public readonly bool AllowTest(CollidableReference collidable) =>
        collidable.Mobility == CollidableMobility.Static || Tags[collidable.BodyHandle].Owner != Own;

    public readonly bool AllowTest(CollidableReference collidable, int childIndex) =>
        collidable.Mobility == CollidableMobility.Static || childIndex < Tags[collidable.BodyHandle].Ghosts;

    public void OnRayHit(in RayData ray, ref float maximumT, float t, in Vector3 normal, CollidableReference collidable, int childIndex)
    {
        if (t >= T) return;

        (T, Normal, Hit) = (t, normal, collidable);
        maximumT = t;
    }
}

/// <summary>
/// The physics scene of the vehicles: a deterministic Bepu simulation of its own, stepped in game time (the ragdolls'
/// scene steps in real time, so the two cannot share one), the vehicle bodies, and static ground and building tiles round them.
/// Which tiles stand anywhere in it changes a wheel's sweep by some hundred-thousandths (the broadphase's order): the same in every
/// run of one world, but two worlds compared bit for bit must have built the same tiles.
/// </summary>
internal sealed class VehiclePhysics : IDisposable
{
    /// <summary>
    /// Gravity in units/s² down (9.81 m/s²; 10 units a metre) and the spin's damping per second.
    /// </summary>
    public const float Gravity = 98.1f, AngularDamping = 0.5f;
    /// <summary>
    /// The body's friction on what it lies on and scrapes over, and the largest speed a contact pushes apart with (2 m/s).
    /// </summary>
    public const float Friction = 0.6f, RecoverySpeed = 20;
    /// <summary>
    /// The share of its friction a contact keeps under water (user): a hull lies on the bed with 0.36 then, about what salvors reckon with on sand.
    /// </summary>
    public const float WetFriction = 0.6f;
    /// <summary>
    /// A wall-like contact's friction, the speed it may push apart at (6 m/s) and its spring's damping ratio (under 1: it gives some back).
    /// </summary>
    public const float WallFriction = 0.3f, WallRecovery = 60, WallDamping = 0.3f;
    /// <summary>
    /// The speculative margin of a body: a whole tick of a fast vehicle (24 m/s at 30 Hz is 8 units).
    /// </summary>
    public const float SpeculativeMargin = 8;
    /// <summary>
    /// The slant a ground vehicle's main box's bottom ends are cut at (radians from flat: 30 degrees).
    /// </summary>
    public const float Chamfer = MathF.PI / 6;
    /// <summary>
    /// The solver's velocity iterations per substep and substeps per step.
    /// </summary>
    const int VelocityIterations = 4, Substeps = 2;
    /// <summary>
    /// A ramp plate is made again when its size is this much (squared units: 0.5 units) off.
    /// </summary>
    const float PlateResizeSquared = 0.25f;

    public readonly BufferPool Pool = new();
    public readonly Simulation Simulation;
    public readonly StaticTiles Tiles;
    readonly CollidableProperty<VehicleTag> _tags;

    public VehiclePhysics()
    {
        _tags = new CollidableProperty<VehicleTag>(Pool);
        Simulation = Simulation.Create(Pool, new VehicleContacts { Tags = _tags }, new VehicleIntegration(), new SolveDescription(VelocityIterations, Substeps));
        Simulation.Deterministic = true;
        // The foliage's collision too (rocks, trees): characters stand on the rocks the navmesh has, and wheels rolled through them.
        Tiles = new StaticTiles(Simulation, Pool) { IncludeFoliage = true };
    }

    /// <summary>
    /// A body's inertia for <paramref name="definition"/>: its main box's (or the box its mass is spread over,
    /// <see cref="VehicleDefinition.MassSize"/>), of its mass (<paramref name="mass"/>: with a load; none, the definition's); a hull's by the
    /// radii of gyration ships have (<see cref="HullInertia.Of"/>).
    /// </summary>
    public static BodyInertia InertiaOf(VehicleDefinition definition, float? mass = null)
    {
        var size = definition.MassSize ?? definition.Size;
        if (definition.Medium == VehicleMedium.Water) return HullInertia.Of(size, mass ?? definition.Mass);

        return new Box(size.X, size.Y, size.Z).ComputeInertia(mass ?? definition.Mass);
    }

    /// <summary>
    /// Adds a body for <paramref name="definition"/> with its origin at <paramref name="origin"/> turned by <paramref name="rotation"/>, of vehicle
    /// <paramref name="owner"/>: its box (a ground vehicle's with its bottom ends cut away, <see cref="Chamfered"/>) placed so that the body's own
    /// point (Bepu's, the centre of mass) is the definition's centre of mass, its
    /// other boxes, a deck's fence, pocket floors and levels' slabs and, touching only other vehicles, its skirt (<see cref="VehicleDeckNav"/>); it never sleeps.
    /// </summary>
    public BodyHandle AddBody(VehicleDefinition definition, Vector3 origin, Quaternion rotation, int owner)
    {
        var shape = Shape(definition, out int ghosts);
        var pose = new RigidPose(origin + Vector3.Transform(definition.CentreOfMass, rotation), rotation);
        var inertia = InertiaOf(definition);
        var description = BodyDescription.CreateDynamic(pose, inertia, new CollidableDescription(shape, SpeculativeMargin),
            new BodyActivityDescription(-1));

        var handle = Simulation.Bodies.Add(description);
        _tags.Allocate(handle) = new VehicleTag { Owner = owner, Ghosts = ghosts };
        return handle;
    }

    /// <summary>
    /// Gives the body <paramref name="handle"/> the shape of <paramref name="definition"/> (other components changed its
    /// boxes or its centre of mass), its origin staying at <paramref name="origin"/>; its mass is the caller's to set.
    /// </summary>
    public void Reshape(BodyHandle handle, VehicleDefinition definition, Vector3 origin)
    {
        Swap(handle, definition, false);
        var body = Simulation.Bodies[handle];
        body.Pose.Position = origin + Vector3.Transform(definition.CentreOfMass, body.Pose.Orientation);
    }

    void Swap(BodyHandle handle, VehicleDefinition definition, bool lying)
    {
        var body = Simulation.Bodies[handle];
        var old = body.Collidable.Shape;
        body.SetShape(Shape(definition, out int ghosts, lying));
        Simulation.Shapes.RecursivelyRemoveAndDispose(old, Pool);
        (_tags[handle].Ghosts, _tags[handle].Lying) = (ghosts, lying);
    }

    /// <summary>
    /// Has the body of <paramref name="v"/> lie with its wheels solid, or stand on their springs again
    /// (<paramref name="lying"/>; nothing when it does already). A balanced vehicle that is down has no springs to stand on: on its box
    /// alone a third of those that fell at speed came to rest upright on it, their wheels half in the ground.
    /// </summary>
    public void Lay(Vehicle v, bool lying)
    {
        if (_tags[v.Body].Lying != lying) Swap(v.Body, v.Definition, lying);
    }

    /// <summary>
    /// The thickness of a lying vehicle's wheels (units): thin, so that it doesn't come to stand on their treads.
    /// </summary>
    const float RimWidth = 0.2f;

    /// <summary>
    /// Adds a body of vehicle <paramref name="owner"/> besides its own (a fallen walker's leg bones): it touches the statics and the
    /// other vehicles, not its vehicle's other bodies, and never sleeps.
    /// </summary>
    public BodyHandle AddPart(int owner, TypedIndex shape, RigidPose pose, BodyVelocity velocity, BodyInertia inertia)
    {
        var handle = Simulation.Bodies.Add(BodyDescription.CreateDynamic(pose, velocity, inertia, new CollidableDescription(shape, SpeculativeMargin),
            new BodyActivityDescription(-1)));
        _tags.Allocate(handle) = new VehicleTag { Owner = owner, Ghosts = int.MaxValue };
        return handle;
    }

    /// <summary>
    /// The compound shape of a body for <paramref name="definition"/> (see <see cref="AddBody"/>), and the first of its children that
    /// touches only other vehicles (int.MaxValue: none); <paramref name="lying"/>, with its wheels where they hang on their springs.
    /// </summary>
    TypedIndex Shape(VehicleDefinition definition, out int ghosts, bool lying = false)
    {
        var solid = definition.Boxes.Prepend(new BodyBox(Vector3.Zero, definition.Size)).Concat(VehicleDeckNav.Fence(definition))
            .Concat(VehicleDeckNav.PocketFloors(definition)).Select(b => (b.Centre, b.Size, Rotation: Quaternion.Identity)).ToList();
        solid.AddRange(VehicleDeckNav.LevelSlabs(definition));
        int rims = lying ? definition.Wheels.Count : 0, boxes = solid.Count;
        ghosts = boxes + rims;
        solid.AddRange(VehicleDeckNav.Skirt(definition).Select(b => (b.Centre, b.Size, Quaternion.Identity)));

        int count = solid.Count + rims;
        Pool.Take<CompoundChild>(count, out var children);
        bool ground = definition.Medium == VehicleMedium.Ground;
        if (ground) children[0] = Chamfered(definition);
        for (int i = ground ? 1 : 0; i < solid.Count; i++)
        {
            var (centre, size, rotation) = solid[i];
            children[i < boxes ? i : i + rims] = new CompoundChild
            {
                LocalPose = new RigidPose(centre - definition.CentreOfMass, rotation),
                ShapeIndex = Simulation.Shapes.Add(new Box(size.X, size.Y, size.Z)),
            };
        }

        for (int i = 0; i < rims; i++)
        {
            var wheel = definition.Wheels[i];
            children[boxes + i] = new CompoundChild
            {
                LocalPose = new RigidPose(wheel.Mount - new Vector3(0, wheel.Travel, 0) - definition.CentreOfMass, VehicleDynamics.AxleTurn),
                ShapeIndex = Simulation.Shapes.Add(new Cylinder(wheel.Radius, RimWidth)),
            };
        }

        var shape = Simulation.Shapes.Add(new Compound(children.Slice(count)));
        if (count == ghosts) ghosts = int.MaxValue;
        return shape;
    }

    /// <summary>
    /// How far the bottom ends of a ground vehicle's main box are cut away (units).
    /// </summary>
    internal static float Cut(VehicleDefinition definition) => MathF.Min(definition.Size.Z / 4, definition.Size.Y / MathF.Tan(Chamfer));

    /// <summary>
    /// A ground vehicle's main box with its bottom front and rear edges cut away at <see cref="Chamfer"/> (as a vehicle's approach and departure
    /// angles): a nose or tail meeting the ground at a slant slides on a sloped face instead of digging a corner in, whose box face then met
    /// the terrain as a wall and stopped the body dead. The cut takes at most a quarter of the length off each end.
    /// </summary>
    CompoundChild Chamfered(VehicleDefinition definition)
    {
        var half = definition.Size / 2;
        float cut = Cut(definition);
        Span<Vector3> corners = stackalloc Vector3[8];
        int k = 0;
        foreach (float x in (ReadOnlySpan<float>)[-half.X, half.X])
        {
            foreach (float z in (ReadOnlySpan<float>)[-1, 1])
            {
                corners[k++] = new Vector3(x, half.Y, z * half.Z);
                corners[k++] = new Vector3(x, -half.Y, z * (half.Z - cut));
            }
        }

        var hull = new ConvexHull(corners, Pool, out var centre);
        return new CompoundChild { LocalPose = new RigidPose(centre - definition.CentreOfMass), ShapeIndex = Simulation.Shapes.Add(hull) };
    }

    /// <summary>
    /// Puts vehicle <paramref name="owner"/>'s ramp plate (a kinematic box of <paramref name="size"/>, touching the other vehicles and its wheels'
    /// rays) at <paramref name="pose"/> moving at <paramref name="velocity"/>: made the first time (<paramref name="plate"/> null), made again for
    /// another size (more than 0.5 units off).
    /// </summary>
    public void SetPlate(ref (BodyHandle Body, Vector3 Size)? plate, int owner, Vector3 size, RigidPose pose, BodyVelocity velocity)
    {
        if (plate is { } had && Vector3.DistanceSquared(had.Size, size) > PlateResizeSquared)
        {
            RemoveBody(had.Body);
            plate = null;
        }

        if (plate is null)
        {
            var shape = Simulation.Shapes.Add(new Box(size.X, size.Y, size.Z));
            var handle = Simulation.Bodies.Add(BodyDescription.CreateKinematic(pose, new CollidableDescription(shape, SpeculativeMargin),
                new BodyActivityDescription(-1)));
            _tags.Allocate(handle) = new VehicleTag { Owner = owner, Ghosts = int.MaxValue };
            plate = (handle, size);
        }

        var body = Simulation.Bodies[plate.Value.Body];
        body.Pose = pose;
        body.Velocity = velocity;
    }

    /// <summary>
    /// What touched <paramref name="body"/> since the last call; cleared for the next.
    /// </summary>
    public BodyTouch TakeTouch(BodyHandle body)
    {
        ref var tag = ref _tags[body];
        var touch = new BodyTouch(tag.Touched, tag.TouchedVehicle, tag.Met);
        (tag.Touched, tag.TouchedVehicle, tag.Met) = (false, 0, default);
        return touch;
    }

    public int OwnerOf(BodyHandle body) => _tags[body].Owner;

    /// <summary>
    /// Marks <paramref name="body"/> as touched by vehicle <paramref name="vehicle"/> at <paramref name="at"/> (world), <paramref name="speed"/>
    /// fast: a contact that is none of the scene's (a walker's standing leg, <see cref="WalkerLegs"/>).
    /// </summary>
    public void Touch(BodyHandle body, int vehicle, Vector3 at, float speed)
    {
        ref var tag = ref _tags[body];
        (tag.Touched, tag.TouchedVehicle) = (true, vehicle);
        VehicleContacts.Meet(ref tag, Simulation.Bodies[body].Pose, at, speed, vehicle);
    }

    /// <summary>
    /// Where a box of half size <paramref name="half"/> at <paramref name="pose"/>, moved along <paramref name="way"/> (a unit vector)
    /// within <paramref name="length"/>, first meets a body of vehicle <paramref name="other"/>: how far, the point and the normal
    /// there (how far 0 and no normal for one it is in already); null when it meets none.
    /// </summary>
    public (float Far, Vector3 Point, Vector3 Normal)? Meets(Vector3 half, RigidPose pose, Vector3 way, float length, int other)
    {
        var sweep = new BodySweep { T = float.MaxValue, Tags = _tags, Only = other };
        Simulation.Sweep(new Box(half.X * 2, half.Y * 2, half.Z * 2), pose, new BodyVelocity(way), length, Pool, ref sweep);
        return sweep.T <= length ? (sweep.T, sweep.Point, sweep.Normal) : null;
    }

    /// <summary>
    /// How fast at most (units a second, straight at its surface) <paramref name="v"/>'s body, going on as <paramref name="motion"/> has it, runs
    /// into the held <paramref name="other"/>'s body within <paramref name="seconds"/>; 0 when it doesn't. A ramp's plate is none: it is driven up.
    /// </summary>
    public float Closing(Vehicle v, in BodyVelocity motion, Vehicle other, float seconds)
    {
        float most = Closing(v, motion, Vector3.Zero, v.Definition.Size, other, seconds);
        foreach (var box in v.Definition.Boxes) most = MathF.Max(most, Closing(v, motion, box.Centre, box.Size, other, seconds));
        return most;
    }

    float Closing(Vehicle v, in BodyVelocity motion, Vector3 local, Vector3 size, Vehicle other, float seconds)
    {
        var centre = Simulation.Bodies[v.Body].Pose.Position;
        var at = v.Position + Vector3.Transform(local, v.Rotation);
        var way = motion.Linear + Vector3.Cross(motion.Angular, at - centre);
        float speed = way.Length();
        if (speed < 1e-3f) return 0;

        // Over the length, not the time: the sweep's least step is sized for lengths, and in a tick's fraction of a second it stepped over the hit.
        var sweep = new BodySweep { T = float.MaxValue, Tags = _tags, Only = other.Id.Value, Body = other.Body };
        Simulation.Sweep(new Box(size.X, size.Y, size.Z), new RigidPose(at, v.Rotation), new BodyVelocity(way / speed, motion.Angular / speed), speed * seconds, Pool,
            ref sweep);
        if (sweep.T > speed * seconds) return 0;

        // The box in it already (it is rougher than the body: a bow's corners): toward it.
        if (sweep.Normal == Vector3.Zero)
        {
            var toward = (other.Position - v.Position) with { Y = 0 };
            return toward == Vector3.Zero ? 0 : MathF.Max(0, Vector3.Dot(motion.Linear, Vector3.Normalize(toward)));
        }

        return MathF.Abs(Vector3.Dot(motion.Linear + Vector3.Cross(motion.Angular, sweep.Point - centre), sweep.Normal));
    }

    /// <summary>
    /// How far a box of half size <paramref name="half"/> at <paramref name="pose"/> moves along <paramref name="way"/> (a unit vector), within
    /// <paramref name="length"/>, before it meets a static or a body of a vehicle other than <paramref name="owner"/> (0: in one already);
    /// null when it meets nothing.
    /// </summary>
    public float? Room(Vector3 half, RigidPose pose, Vector3 way, float length, int owner)
    {
        var sweep = new RoomSweep { T = float.MaxValue, Tags = _tags, Own = owner };
        Simulation.Sweep(new Box(half.X * 2, half.Y * 2, half.Z * 2), pose, new BodyVelocity(way), length, Pool, ref sweep);
        return sweep.T <= length ? sweep.T : null;
    }

    /// <summary>
    /// Sets the vehicle carrying <paramref name="body"/> on its deck (its id's value; 0: none).
    /// </summary>
    public void SetCarrier(BodyHandle body, int carrier) => _tags[body].Carrier = carrier;

    /// <summary>
    /// Sets whether <paramref name="body"/> tumbles (<see cref="VehicleTag.Tumbles"/>).
    /// </summary>
    public void SetTumbles(BodyHandle body, bool tumbles) => _tags[body].Tumbles = tumbles;

    public void RemoveBody(BodyHandle body)
    {
        var shape = Simulation.Bodies[body].Collidable.Shape;
        Simulation.Bodies.Remove(body);
        Simulation.Shapes.RecursivelyRemoveAndDispose(shape, Pool);
    }

    /// <summary>
    /// The nearest hit of a wheel, a cylinder of <paramref name="radius"/> and <paramref name="width"/> turned by <paramref name="axle"/> (its local
    /// Y the axle), swept from <paramref name="origin"/> along <paramref name="direction"/> (a unit vector) within <paramref name="length"/> on a
    /// static or a body of a vehicle other than <paramref name="owner"/>, or null.
    /// </summary>
    public WheelSweep? Sweep(Vector3 origin, Quaternion axle, Vector3 direction, float length, float radius, float width, int owner)
    {
        var sweep = new WheelSweep { T = float.MaxValue, Tags = _tags, Own = owner };
        var cylinder = new Cylinder(radius, width);
        Simulation.Sweep(cylinder, new RigidPose(origin, axle), new BodyVelocity(direction), length, Pool, ref sweep);
        return sweep.T <= length ? sweep : null;
    }

    /// <summary>
    /// How far over <c>nearY</c> a look down starts, and how far under it it reaches (units).
    /// </summary>
    const float TopOver = 2000, TopUnder = 1500;

    /// <summary>
    /// What lies topmost at (<paramref name="x"/>, <paramref name="z"/>) for vehicle <paramref name="owner"/> (not its own bodies): the
    /// first thing a ray straight down from well over <paramref name="nearY"/> meets; null where nothing is in the scene (the ground
    /// there is not built yet).
    /// </summary>
    public TopHit? Top(float x, float z, float nearY, int owner)
    {
        var ray = new TopRay { Tags = _tags, Own = owner, T = float.MaxValue };
        Simulation.RayCast(new Vector3(x, nearY + TopOver, z), -Vector3.UnitY, TopOver + TopUnder, ref ray);
        if (ray.T == float.MaxValue) return null;

        return Met(ray, nearY + TopOver - ray.T);
    }

    TopHit Met(in TopRay ray, float y)
    {
        bool ground = ray.Hit.Mobility == CollidableMobility.Static;
        return new TopHit(y, ground ? 0 : _tags[ray.Hit.BodyHandle].Owner, ground && Tiles.IsBuilding(ray.Hit.StaticHandle)) { Up = ray.Normal.Y < 0 ? -ray.Normal : ray.Normal };
    }

    /// <summary>
    /// What vehicle <paramref name="owner"/> stands on at (<paramref name="x"/>, <paramref name="z"/>), being about
    /// <paramref name="nearY"/> high: the topmost thing, or under a roof (an overhang, an arch: something over
    /// <paramref name="nearY"/> with its underside over it too) what lies under that. Ground that simply stands higher has no
    /// underside to look up at, and stays the topmost.
    /// </summary>
    public TopHit? Floor(float x, float z, float nearY, int owner)
    {
        if (Top(x, z, nearY, owner) is not { } top) return null;
        if (top.Y <= nearY) return top;

        var up = new TopRay { Tags = _tags, Own = owner, T = float.MaxValue };
        Simulation.RayCast(new Vector3(x, nearY, z), Vector3.UnitY, top.Y - nearY, ref up);
        if (up.T == float.MaxValue) return top;

        var down = new TopRay { Tags = _tags, Own = owner, T = float.MaxValue };
        Simulation.RayCast(new Vector3(x, nearY, z), -Vector3.UnitY, TopUnder, ref down);
        return down.T == float.MaxValue ? top : Met(down, nearY - down.T);
    }

    /// <summary>
    /// The first thing along <paramref name="way"/> (a unit vector) from <paramref name="from"/> for vehicle <paramref name="owner"/> (not its own
    /// bodies), within <paramref name="length"/>; null for nothing.
    /// </summary>
    public SceneHit? Raycast(Vector3 from, Vector3 way, float length, int owner)
    {
        var ray = new TopRay { Tags = _tags, Own = owner, T = float.MaxValue };
        Simulation.RayCast(from, way, length, ref ray);
        if (ray.T == float.MaxValue) return null;

        bool still = ray.Hit.Mobility == CollidableMobility.Static;
        return new SceneHit(ray.T, from + way * ray.T, Vector3.Dot(ray.Normal, way) > 0 ? -ray.Normal : ray.Normal,
            new VehicleId(still ? 0 : _tags[ray.Hit.BodyHandle].Owner), still && Tiles.IsBuilding(ray.Hit.StaticHandle));
    }

    public void Step(float dt)
    {
        ((NarrowPhase<VehicleContacts>)Simulation.NarrowPhase).Callbacks.StepSeconds = dt;
        Simulation.Timestep(dt);
    }

    public void Dispose()
    {
        Simulation.Dispose();
        Pool.Clear();
    }
}
