using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuUtilities.Memory;
using Meitou.Simulation.Physics;

namespace VehicleFramework.Vehicles;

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
    public readonly SceneTiles Tiles;
    readonly CollidableProperty<VehicleTag> _tags;
    /// <summary>
    /// The vehicles that go through the trees (their ids' values).
    /// </summary>
    readonly HashSet<int> _through = [];

    public VehiclePhysics()
    {
        _tags = new CollidableProperty<VehicleTag>(Pool);
        Simulation = Simulation.Create(Pool, new VehicleContacts { Tags = _tags }, new VehicleIntegration(), new SolveDescription(VelocityIterations, Substeps));
        Simulation.Deterministic = true;
        Tiles = new SceneTiles(Simulation, Pool);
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
        _tags.Allocate(handle) = new VehicleTag { Owner = owner, Ghosts = ghosts, Through = Through(owner, definition) };
        return handle;
    }

    /// <summary>
    /// Whether vehicle <paramref name="owner"/> goes through the trees as <paramref name="definition"/> has it, kept for its looks; the first that does has
    /// them stand apart.
    /// </summary>
    bool Through(int owner, VehicleDefinition definition)
    {
        if (definition.TreeCollisions)
        {
            _through.Remove(owner);
            return false;
        }

        _through.Add(owner);
        Callbacks.Trees = Tiles.Part();
        return true;
    }

    ref VehicleContacts Callbacks => ref ((NarrowPhase<VehicleContacts>)Simulation.NarrowPhase).Callbacks;

    /// <summary>
    /// What vehicle <paramref name="owner"/>'s looks meet, past the vehicles of <paramref name="but"/>.
    /// </summary>
    SceneFilter For(int owner, IReadOnlySet<int>? but = null) => new(_tags, owner, _through.Contains(owner) ? Tiles.Trees : null, but);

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
        ref var tag = ref _tags[handle];
        (tag.Ghosts, tag.Lying, tag.Through) = (ghosts, lying, Through(tag.Owner, definition));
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
        _tags.Allocate(handle) = new VehicleTag { Owner = owner, Ghosts = int.MaxValue, Through = _through.Contains(owner) };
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
        var sweep = new RoomSweep { T = float.MaxValue, Filter = For(owner) };
        Simulation.Sweep(new Box(half.X * 2, half.Y * 2, half.Z * 2), pose, new BodyVelocity(way), length, Pool, ref sweep);
        return sweep.T <= length ? sweep.T : null;
    }

    /// <summary>
    /// Whether a box of half size <paramref name="half"/> at <paramref name="pose"/> is in something that stands on the ground, which itself doesn't count:
    /// a building, a plant, a rock or a vehicle, but vehicle <paramref name="owner"/> and those of <paramref name="but"/>.
    /// </summary>
    public bool Blocked(Vector3 half, RigidPose pose, int owner, IReadOnlySet<int> but)
    {
        var sweep = new BlockSweep { Filter = For(owner, but), Tiles = Tiles };
        Simulation.Sweep(new Box(half.X * 2, half.Y * 2, half.Z * 2), pose, new BodyVelocity(Vector3.UnitY), LookLength, Pool, ref sweep);
        return sweep.Hit;
    }

    /// <summary>
    /// How far a box is moved to find what it is in (units): the scene is only asked by sweeps.
    /// </summary>
    const float LookLength = 0.01f;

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
        var sweep = new WheelSweep { T = float.MaxValue, Filter = For(owner) };
        var cylinder = new Cylinder(radius, width);
        Simulation.Sweep(cylinder, new RigidPose(origin, axle), new BodyVelocity(direction), length, Pool, ref sweep);
        return sweep.T <= length ? sweep : null;
    }

    /// <summary>
    /// How far over <c>nearY</c> a look down starts, and how far under it it reaches (units).
    /// </summary>
    const float TopOver = 2000, TopUnder = 1500;

    /// <summary>
    /// What lies topmost at (<paramref name="x"/>, <paramref name="z"/>) for vehicle <paramref name="owner"/> (not its own bodies, nor those of the
    /// vehicles <paramref name="but"/>): the first thing a ray straight down from well over <paramref name="nearY"/> meets; null where nothing is in the
    /// scene (the ground there is not built yet).
    /// </summary>
    public TopHit? Top(float x, float z, float nearY, int owner, IReadOnlySet<int>? but = null)
    {
        var ray = new TopRay { Filter = For(owner, but), T = float.MaxValue };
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
    /// underside to look up at, and stays the topmost. The vehicles of <paramref name="but"/> are passed over as its own bodies are.
    /// </summary>
    public TopHit? Floor(float x, float z, float nearY, int owner, IReadOnlySet<int>? but = null)
    {
        if (Top(x, z, nearY, owner, but) is not { } top) return null;
        if (top.Y <= nearY) return top;

        var up = new TopRay { Filter = For(owner, but), T = float.MaxValue };
        Simulation.RayCast(new Vector3(x, nearY, z), Vector3.UnitY, top.Y - nearY, ref up);
        if (up.T == float.MaxValue) return top;

        var down = new TopRay { Filter = For(owner, but), T = float.MaxValue };
        Simulation.RayCast(new Vector3(x, nearY, z), -Vector3.UnitY, TopUnder, ref down);
        return down.T == float.MaxValue ? top : Met(down, nearY - down.T);
    }

    /// <summary>
    /// The first thing along <paramref name="way"/> (a unit vector) from <paramref name="from"/> for vehicle <paramref name="owner"/> (not its own
    /// bodies), within <paramref name="length"/>; null for nothing.
    /// </summary>
    public SceneHit? Raycast(Vector3 from, Vector3 way, float length, int owner)
    {
        var ray = new TopRay { Filter = For(owner), T = float.MaxValue };
        Simulation.RayCast(from, way, length, ref ray);
        if (ray.T == float.MaxValue) return null;

        bool still = ray.Hit.Mobility == CollidableMobility.Static;
        return new SceneHit(ray.T, from + way * ray.T, Vector3.Dot(ray.Normal, way) > 0 ? -ray.Normal : ray.Normal,
            new VehicleId(still ? 0 : _tags[ray.Hit.BodyHandle].Owner), still && Tiles.IsBuilding(ray.Hit.StaticHandle));
    }

    public void Step(float dt)
    {
        Callbacks.StepSeconds = dt;
        Simulation.Timestep(dt);
    }

    public void Dispose()
    {
        Simulation.Dispose();
        Pool.Clear();
    }
}
