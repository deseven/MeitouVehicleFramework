using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.Trees;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What of the scene a vehicle's looks meet: the statics, without the trees for one that goes through them (<paramref name="through"/>; null: it meets them
/// all), and the bodies of the other vehicles, without those of <paramref name="but"/> (their ids' values; null: all of them).
/// </summary>
internal readonly struct SceneFilter(CollidableProperty<VehicleTag> tags, int own, SceneTrees? through, IReadOnlySet<int>? but = null)
{
    public bool Meets(CollidableReference one) => one.Mobility == CollidableMobility.Static
        ? through?.Has(one.StaticHandle) != true
        : tags[one.BodyHandle].Owner is var owner && owner != own && but?.Contains(owner) != true;

    /// <summary>
    /// Every child of a static; a body's but those that touch no statics (a skirt).
    /// </summary>
    public bool Solid(CollidableReference one, int child) => one.Mobility == CollidableMobility.Static || child < tags[one.BodyHandle].Ghosts;
}

/// <summary>
/// A wheel's cylinder swept down the body (<see cref="VehiclePhysics.Sweep"/>) against the statics (the terrain tiles and the buildings) and the
/// other vehicles' bodies and ramps (a deck it drives onto): the nearest hit, its point and normal. What the sphere is already in at its start is
/// passed over (a deck's fence beside the wheel: taken for the ground there it threw the vehicle into the air); the sweep goes on to the ground.
/// </summary>
internal struct WheelSweep : ISweepHitHandler
{
    public SceneFilter Filter;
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

    public readonly bool AllowTest(CollidableReference collidable) => Filter.Meets(collidable);

    public readonly bool AllowTest(CollidableReference collidable, int childIndex) => Filter.Solid(collidable, childIndex);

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
    public SceneFilter Filter;
    public float T;

    public readonly bool AllowTest(CollidableReference collidable) => Filter.Meets(collidable);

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
/// Whether a box is in anything that stands on the ground (<see cref="VehiclePhysics.Blocked"/>): something built or grown, or a vehicle's solid body.
/// </summary>
internal struct BlockSweep : ISweepHitHandler
{
    public SceneFilter Filter;
    public SceneTiles Tiles;
    public bool Hit;

    public readonly bool AllowTest(CollidableReference collidable) =>
        (collidable.Mobility != CollidableMobility.Static || Tiles.IsBuilding(collidable.StaticHandle)) && Filter.Meets(collidable);

    public readonly bool AllowTest(CollidableReference collidable, int childIndex) => Filter.Solid(collidable, childIndex);

    public void OnHit(ref float maximumT, float t, in Vector3 hitLocation, in Vector3 hitNormal, CollidableReference collidable) => OnHitAtZeroT(ref maximumT, collidable);

    public void OnHitAtZeroT(ref float maximumT, CollidableReference collidable)
    {
        Hit = true;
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
    public SceneFilter Filter;
    public float T;
    public Vector3 Normal;
    public CollidableReference Hit;

    public readonly bool AllowTest(CollidableReference collidable) => Filter.Meets(collidable);

    public readonly bool AllowTest(CollidableReference collidable, int childIndex) => Filter.Solid(collidable, childIndex);

    public void OnRayHit(in RayData ray, ref float maximumT, float t, in Vector3 normal, CollidableReference collidable, int childIndex)
    {
        if (t >= T) return;

        (T, Normal, Hit) = (t, normal, collidable);
        maximumT = t;
    }
}
