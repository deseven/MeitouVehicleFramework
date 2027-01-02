using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.Trees;

namespace VehicleFramework.Vehicles;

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
