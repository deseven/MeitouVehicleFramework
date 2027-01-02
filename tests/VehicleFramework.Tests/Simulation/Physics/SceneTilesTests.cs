using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.Trees;
using Meitou.Simulation.Physics;
using Meitou.Simulation.Ragdolls;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The tiles of the vehicles' scene under faces much wider than they are, as a big rock's: such a face stands in the scene once, and wherever it
/// reaches, before anything there counts as ready and for as long as anything there is used. All of it the same where a vehicle goes through the trees
/// (<see cref="SceneTiles.Part"/>), which then stand apart.
/// </summary>
public class SceneTilesTests
{
    const float Tile = StaticTiles.TileSize, Half = 750, High = 40;

    /// <summary>
    /// Two faces 150 m wide, level over flat ground, told of as the engine does it: not yet the first times it is asked (it still reads the zone),
    /// then whole, once for each of its own cells they reach over. They are none the game itself gives a collision: a tree's, for the scene.
    /// </summary>
    sealed class Rock : IRagdollEnvironment
    {
        static readonly Vector3 s_a = new(-Half, High, -Half), s_b = new(Half, High, -Half), s_c = new(Half, High, Half), s_d = new(-Half, High, Half);
        int _unread = 50;

        public float GroundHeight(float x, float z, float nearY) => 0;

        public bool Buildings(Vector3 min, Vector3 max, List<Vector3> triangles) => true;

        public bool Foliage(Vector3 min, Vector3 max, List<Vector3> triangles)
        {
            if (_unread-- > 0) return false;

            for (float x = min.X; x < max.X; x += Tile)
                for (float z = min.Z; z < max.Z; z += Tile)
                    if (x < Half && x + Tile > -Half && z < Half && z + Tile > -Half) triangles.AddRange([s_a, s_b, s_c, s_a, s_c, s_d]);

            return true;
        }
    }

    /// <summary>
    /// All a ray goes through.
    /// </summary>
    struct All : IRayHitHandler
    {
        public List<float> At;

        public readonly bool AllowTest(CollidableReference collidable) => true;

        public readonly bool AllowTest(CollidableReference collidable, int childIndex) => true;

        public readonly void OnRayHit(in RayData ray, ref float maximumT, float t, in Vector3 normal, CollidableReference collidable, int childIndex) => At.Add(t);
    }

    /// <summary>
    /// The heights of what lies under (<paramref name="x"/>, <paramref name="z"/>), the highest first.
    /// </summary>
    static List<float> Under(VehiclePhysics physics, float x, float z)
    {
        const float From = 200;
        var all = new All { At = [] };
        physics.Simulation.RayCast(new Vector3(x, From, z), -Vector3.UnitY, 2 * From, ref all);
        return [.. all.At.Order().Select(t => MathF.Round(From - t, 2))];
    }

    /// <summary>
    /// Covers the scene round <paramref name="at"/> as a vehicle does, a few tiles a tick, until it is ready; how many ticks it took.
    /// </summary>
    static int Ready(VehiclePhysics physics, IRagdollEnvironment world, Vector3 at, float reach)
    {
        int calls = 0;
        for (; !physics.Tiles.Covered(at, reach); calls++)
        {
            Assert.True(calls < 1000, "it never gets ready");
            int budget = 8;
            physics.Tiles.Cover(at, reach, world, 0, ref budget);
        }

        return calls;
    }

    static VehiclePhysics Scene(bool apart)
    {
        var physics = new VehiclePhysics();
        if (apart) physics.Tiles.Part();
        return physics;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFaceWiderThanATileIsMetOnceWhereverItReaches(bool apart)
    {
        using var physics = Scene(apart);
        var rock = new Rock();
        foreach (var (x, z) in new[] { (700f, 610f), (-690f, -705f), (-20f, 330f), (45f, 10f) })
        {
            Ready(physics, rock, new Vector3(x, 0, z), 60);
            foreach (float off in new[] { -41f, 3f, 37f }) Assert.Equal([High, 0], Under(physics, x + off, z + off / 2));
        }

        Ready(physics, rock, new Vector3(Half + 200, 0, 0), 60);
        Assert.Equal([0], Under(physics, Half + 200, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItStaysAsLongAsWhatItReachesOverIsUsedAndNoLonger(bool apart)
    {
        using var physics = Scene(apart);
        var (rock, at) = (new Rock(), new Vector3(700, 0, 610));
        for (long tick = 0; tick <= 3 * StaticTiles.TileLife; tick += 10)
        {
            int budget = 8;
            physics.Tiles.Cover(at, 60, rock, tick, ref budget);
            physics.Tiles.Sweep(tick);
        }

        Assert.Equal([High, 0], Under(physics, at.X, at.Z));
        for (long tick = 3 * StaticTiles.TileLife; tick <= 5 * StaticTiles.TileLife; tick += 10) physics.Tiles.Sweep(tick);
        Assert.Equal((0, 0), (physics.Tiles.Count, physics.Simulation.Statics.Count));
        Ready(physics, rock, at, 60);
        Assert.Equal([High, 0], Under(physics, at.X, at.Z));
    }

    /// <summary>
    /// A rock of the game's own with a tree on it, on every tile, and one of them cut down later.
    /// </summary>
    sealed class Wood : IRagdollEnvironment
    {
        public const float Rock = 20;
        public int Generation { get; set; }
        public bool Felled { get; set; }

        public float GroundHeight(float x, float z, float nearY) => 0;

        public bool Buildings(Vector3 min, Vector3 max, List<Vector3> triangles) => true;

        public bool Foliage(Vector3 min, Vector3 max, List<Vector3> triangles)
        {
            triangles.AddRange(Level(min, Rock));
            if (!Felled) triangles.AddRange(Level(min, High));
            return true;
        }

        public bool VisitFoliage<TVisitor>(Vector3 min, Vector3 max, ref TVisitor visitor) where TVisitor : struct, ITriangleVisitor
        {
            visitor.Visit(Level(min, Rock));
            return true;
        }

        static Vector3[] Level(Vector3 at, float y) =>
            [at with { Y = y }, new(at.X + Tile, y, at.Z), new(at.X + Tile, y, at.Z + Tile), at with { Y = y }, new(at.X + Tile, y, at.Z + Tile), new(at.X, y, at.Z + Tile)];
    }

    /// <summary>
    /// The trees stand apart only once the first vehicle comes that goes through them, and the scene is there already.
    /// </summary>
    [Fact]
    public void AVehicleThatGoesThroughTreesMeetsAllButThemAndTheOthersMeetAll()
    {
        const int Other = 1, Through = 2;
        using var physics = new VehiclePhysics();
        var (wood, at) = (new Wood(), new Vector3(16, 0, 16));
        BodyHandle Dropped(VehicleDefinition d, int owner, float x) => physics.AddBody(d, new Vector3(x, 60, 0), Quaternion.Identity, owner);
        BodyHandle Bone(int owner, float x) =>
            physics.AddPart(owner, physics.Simulation.Shapes.Add(new Box(4, 4, 4)), new RigidPose(new Vector3(x, 60, 0)), default, new Box(4, 4, 4).ComputeInertia(50));
        float Y(BodyHandle body) => physics.Simulation.Bodies[body].Pose.Position.Y;
        var others = new[] { Dropped(TestVehicles.CarDefinition, Other, -45), Bone(Other, -25) };
        Ready(physics, wood, at, 60);
        Assert.Equal(High, physics.Top(at.X, at.Z, 0, Other)!.Value.Y, 0.01f);

        var through = new[] { Dropped(TestVehicles.CarDefinition with { TreeCollisions = false }, Through, 25), Bone(Through, 45) };
        int budget = 8;
        physics.Tiles.Cover(at, 60, wood, 0, ref budget);
        Assert.False(physics.Tiles.Covered(at, 60), "its trees count as set apart at once");
        Ready(physics, wood, at, 60);
        Assert.Equal([High, Wood.Rock, 0], Under(physics, at.X + 3, at.Z));
        var (all, rest) = (physics.Top(at.X, at.Z, 0, Other)!.Value, physics.Top(at.X, at.Z, 0, Through)!.Value);
        Assert.Equal((High, true, Wood.Rock, true), (MathF.Round(all.Y, 2), all.Building, MathF.Round(rest.Y, 2), rest.Building));

        // Their bodies, and the bones of a fallen walker's legs.
        for (int tick = 0; tick < 90; tick++) physics.Step(1 / 30f);
        Assert.All(others, body => Assert.InRange(Y(body), High, High + 6));
        Assert.All(through, body => Assert.InRange(Y(body), Wood.Rock, Wood.Rock + 6));

        (wood.Felled, wood.Generation) = (true, 1);
        budget = int.MaxValue;
        physics.Tiles.Cover(at, 60, wood, 0, ref budget);
        Assert.Equal([Wood.Rock, 0], Under(physics, at.X + 3, at.Z));
    }

    /// <summary>
    /// The trees cost a tick's budget as they do in the tiles' own meshes: what is built at once stutters.
    /// </summary>
    [Fact]
    public void SetApartTheyTakeAsManyTicksToBeBuilt()
    {
        int Ticks(bool apart)
        {
            using var physics = Scene(apart);
            var world = new TerrainEnvironment(new FlatGround(0));
            for (int k = 0; k < 100; k++) world.Grow([new(32 * (k % 10) + 10, 0, 32 * (k / 10) + 10), new(32 * (k % 10) + 14, 0, 32 * (k / 10) + 10), new(32 * (k % 10) + 10, 50, 32 * (k / 10) + 14)]);
            return Ready(physics, world, new Vector3(160, 0, 160), 140);
        }

        Assert.InRange(Ticks(false), 50, 200);
        Assert.Equal(Ticks(false), Ticks(true));
    }
}
