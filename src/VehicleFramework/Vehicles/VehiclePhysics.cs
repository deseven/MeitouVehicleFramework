using System.Numerics;
using System.Runtime.CompilerServices;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuPhysics.Trees;
using BepuUtilities;
using BepuUtilities.Memory;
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
    /// a contact of the body itself, the wheels being no bodies (<see cref="VehicleCrashes"/>: only such a contact damages the vehicle).
    /// </summary>
    public bool Touched;
    /// <summary>
    /// The other vehicle it touched last (its id's value; 0: a static or none), whose motion the impact is measured against.
    /// </summary>
    public int TouchedVehicle;
}

/// <summary>
/// The vehicles' contact rules: a vehicle body touches the statics and the other vehicles, with an ordinary friction (a wall-like contact a lower
/// one and springier); not its own ramp's plate,
/// nor the vehicle carrying it on its deck, and its skirt touches no statics.
/// </summary>
internal struct VehicleContacts : INarrowPhaseCallbacks
{
    public CollidableProperty<VehicleTag> Tags;

    /// <summary>
    /// A contact whose normal's up part is under this (45 degrees from flat) is wall-like.
    /// </summary>
    const float WallNormalY = 0.7f;
    /// <summary>
    /// The contact spring's frequency (Hz).
    /// </summary>
    const float ContactFrequency = 30;

    public readonly void Initialize(Simulation simulation) => Tags.Initialize(simulation);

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
    /// Every contact gets <see cref="VehiclePhysics.Friction"/> and a stiff spring.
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
        pairMaterial = wall
            ? new PairMaterialProperties(VehiclePhysics.WallFriction, VehiclePhysics.WallRecovery, new SpringSettings(ContactFrequency, VehiclePhysics.WallDamping))
            : new PairMaterialProperties(VehiclePhysics.Friction, VehiclePhysics.RecoverySpeed, new SpringSettings(ContactFrequency, 1));
        return true;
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
    public float T;
    public Vector3 Point, Normal;

    public readonly bool AllowTest(CollidableReference collidable) =>
        collidable.Mobility != CollidableMobility.Static && Tags[collidable.BodyHandle].Owner == Only;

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
/// What a ray straight down meets first (<see cref="VehiclePhysics.Top"/>): its height, and whether it is another vehicle's body
/// (<see cref="Vehicle"/> its id's value) or a static, a building's or the foliage's (<see cref="Building"/>) or the ground's.
/// </summary>
internal readonly record struct TopHit(float Y, int Vehicle, bool Building);

/// <summary>
/// A ray against the statics and the other vehicles' solid bodies (not a skirt): the nearest hit.
/// </summary>
internal struct TopRay : IRayHitHandler
{
    public CollidableProperty<VehicleTag> Tags;
    public int Own;
    public float T;
    public CollidableReference Hit;

    public readonly bool AllowTest(CollidableReference collidable) =>
        collidable.Mobility == CollidableMobility.Static || Tags[collidable.BodyHandle].Owner != Own;

    public readonly bool AllowTest(CollidableReference collidable, int childIndex) =>
        collidable.Mobility == CollidableMobility.Static || childIndex < Tags[collidable.BodyHandle].Ghosts;

    public void OnRayHit(in RayData ray, ref float maximumT, float t, in Vector3 normal, CollidableReference collidable, int childIndex)
    {
        if (t >= T) return;

        (T, Hit) = (t, collidable);
        maximumT = t;
    }
}

/// <summary>
/// The physics scene of the vehicles: a deterministic Bepu simulation of its own, stepped in game time (the ragdolls'
/// scene steps in real time, so the two cannot share one), the vehicle bodies, and static ground and building tiles round them.
/// </summary>
internal sealed class VehiclePhysics : IDisposable
{
    /// <summary>
    /// Gravity in units/s² down (9.81 m/s²; 10 units a metre) and the spin's damping per second.
    /// </summary>
    public const float Gravity = 98.1f, AngularDamping = 0.5f;
    /// <summary>
    /// The body's friction against walls and the ground it scrapes, and the largest speed a contact pushes apart with (2 m/s).
    /// </summary>
    public const float Friction = 0.6f, RecoverySpeed = 20;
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
    /// <see cref="VehicleDefinition.MassSize"/>), of its mass (<paramref name="mass"/>: with a load; none, the definition's).
    /// </summary>
    public static BodyInertia InertiaOf(VehicleDefinition definition, float? mass = null)
    {
        var size = definition.MassSize ?? definition.Size;
        return new Box(size.X, size.Y, size.Z).ComputeInertia(mass ?? definition.Mass);
    }

    /// <summary>
    /// Adds a body for <paramref name="definition"/> with its origin at <paramref name="origin"/> turned by <paramref name="rotation"/>, of vehicle
    /// <paramref name="owner"/>: its box (a ground vehicle's with its bottom ends cut away, <see cref="Chamfered"/>) placed so that the body's own
    /// point (Bepu's, the centre of mass) is the definition's centre of mass, its
    /// other boxes, a deck's fence and pocket floors and, touching only other vehicles, its skirt (<see cref="VehicleDeckNav"/>); it never sleeps.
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
        var body = Simulation.Bodies[handle];
        var old = body.Collidable.Shape;
        body.SetShape(Shape(definition, out int ghosts));
        Simulation.Shapes.RecursivelyRemoveAndDispose(old, Pool);
        body.Pose.Position = origin + Vector3.Transform(definition.CentreOfMass, body.Pose.Orientation);
        _tags[handle].Ghosts = ghosts;
    }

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
    /// touches only other vehicles (int.MaxValue: none).
    /// </summary>
    TypedIndex Shape(VehicleDefinition definition, out int ghosts)
    {
        var solid = definition.Boxes.Prepend(new BodyBox(Vector3.Zero, definition.Size)).Concat(VehicleDeckNav.Fence(definition))
            .Concat(VehicleDeckNav.PocketFloors(definition)).ToList();
        ghosts = solid.Count;
        solid.AddRange(VehicleDeckNav.Skirt(definition));

        Pool.Take<CompoundChild>(solid.Count, out var children);
        bool ground = definition.Medium == VehicleMedium.Ground;
        if (ground) children[0] = Chamfered(definition);
        for (int i = ground ? 1 : 0; i < solid.Count; i++)
        {
            var size = solid[i].Size;
            children[i] = new CompoundChild
            {
                LocalPose = new RigidPose(solid[i].Centre - definition.CentreOfMass),
                ShapeIndex = Simulation.Shapes.Add(new Box(size.X, size.Y, size.Z)),
            };
        }

        var shape = Simulation.Shapes.Add(new Compound(children.Slice(solid.Count)));
        if (solid.Count == ghosts) ghosts = int.MaxValue;
        return shape;
    }

    /// <summary>
    /// A ground vehicle's main box with its bottom front and rear edges cut away at <see cref="Chamfer"/> (as a vehicle's approach and departure
    /// angles): a nose or tail meeting the ground at a slant slides on a sloped face instead of digging a corner in, whose box face then met
    /// the terrain as a wall and stopped the body dead. The cut takes at most a quarter of the length off each end.
    /// </summary>
    CompoundChild Chamfered(VehicleDefinition definition)
    {
        var half = definition.Size / 2;
        float cut = MathF.Min(half.Z / 2, definition.Size.Y / MathF.Tan(Chamfer));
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
    /// Whether <paramref name="body"/> touched anything since the last call, and the other vehicle it touched last (0: a static or none);
    /// cleared for the next.
    /// </summary>
    public (bool Touched, int Vehicle) TakeTouch(BodyHandle body)
    {
        ref var tag = ref _tags[body];
        var touch = (tag.Touched, tag.TouchedVehicle);
        (tag.Touched, tag.TouchedVehicle) = (false, 0);
        return touch;
    }

    public int OwnerOf(BodyHandle body) => _tags[body].Owner;

    /// <summary>
    /// Marks <paramref name="body"/> as touched by vehicle <paramref name="vehicle"/>: a contact that is none of the scene's (a walker's
    /// standing leg, <see cref="WalkerLegs"/>).
    /// </summary>
    public void Touch(BodyHandle body, int vehicle) => (_tags[body].Touched, _tags[body].TouchedVehicle) = (true, vehicle);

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
    /// Sets the vehicle carrying <paramref name="body"/> on its deck (its id's value; 0: none).
    /// </summary>
    public void SetCarrier(BodyHandle body, int carrier) => _tags[body].Carrier = carrier;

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

        float y = nearY + TopOver - ray.T;
        return ray.Hit.Mobility == CollidableMobility.Static
            ? new TopHit(y, 0, Tiles.IsBuilding(ray.Hit.StaticHandle))
            : new TopHit(y, _tags[ray.Hit.BodyHandle].Owner, false);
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
        if (down.T == float.MaxValue) return top;

        return down.Hit.Mobility == CollidableMobility.Static
            ? new TopHit(nearY - down.T, 0, Tiles.IsBuilding(down.Hit.StaticHandle))
            : new TopHit(nearY - down.T, _tags[down.Hit.BodyHandle].Owner, false);
    }

    /// <summary>
    /// How far along <paramref name="way"/> (a unit vector) from <paramref name="from"/> the first thing stands for vehicle
    /// <paramref name="owner"/> (not its own bodies), within <paramref name="length"/>, and the vehicle it is (0: none); null
    /// for nothing.
    /// </summary>
    public (float Far, int Vehicle)? Reach(Vector3 from, Vector3 way, float length, int owner)
    {
        var ray = new TopRay { Tags = _tags, Own = owner, T = float.MaxValue };
        Simulation.RayCast(from, way, length, ref ray);
        if (ray.T == float.MaxValue) return null;

        return (ray.T, ray.Hit.Mobility == CollidableMobility.Static ? 0 : _tags[ray.Hit.BodyHandle].Owner);
    }

    public void Step(float dt) => Simulation.Timestep(dt);

    public void Dispose()
    {
        Simulation.Dispose();
        Pool.Clear();
    }
}
