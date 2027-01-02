using System.Numerics;
using System.Runtime.CompilerServices;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuUtilities;
using Meitou.Data.World;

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
    /// <summary>
    /// Whether it goes through the trees (<see cref="VehicleDefinition.TreeCollisions"/>).
    /// </summary>
    public bool Through;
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
    /// <summary>
    /// The trees, once a vehicle goes through them (<see cref="SceneTiles.Part"/>).
    /// </summary>
    public SceneTrees? Trees;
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
        if (a.Mobility == CollidableMobility.Static) return Stops(a.StaticHandle, b.BodyHandle);
        if (b.Mobility == CollidableMobility.Static) return Stops(b.StaticHandle, a.BodyHandle);

        ref var ta = ref Tags[a.BodyHandle];
        ref var tb = ref Tags[b.BodyHandle];
        return ta.Owner != tb.Owner && ta.Carrier != tb.Owner && tb.Carrier != ta.Owner;
    }

    readonly bool Stops(StaticHandle still, BodyHandle body) => Trees is null || !Tags[body].Through || !Trees.Has(still);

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
