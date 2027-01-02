using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// What of a drawn plant or stone stops a vehicle (<see cref="TrunkShape"/>), and that the engine still has what puts it in the scene
/// (<see cref="FoliageCollision"/>).
/// </summary>
public class TrunkShapeTests
{
    const float Tall = 100, Trunk = 5;

    /// <summary>
    /// A closed twelve-sided post from <paramref name="foot"/> to <paramref name="top"/>, <paramref name="radius"/> thick to every side.
    /// </summary>
    static IEnumerable<Vector3> Post(Vector3 foot, Vector3 top, float radius)
    {
        const int Sides = 12;
        Vector3 At(Vector3 middle, int k) => middle + radius * new Vector3(MathF.Cos(MathF.Tau * k / Sides), 0, MathF.Sin(MathF.Tau * k / Sides));
        for (int k = 0; k < Sides; k++)
        {
            int n = (k + 1) % Sides;
            foreach (var p in (Vector3[])[At(foot, k), At(top, k), At(top, n), At(foot, k), At(top, n), At(foot, n), foot, At(foot, k), At(foot, n), top, At(top, n), At(top, k)])
                yield return p;
        }
    }

    static IEnumerable<Vector3> Leaf(Vector3 at) =>
        [at, at + new Vector3(12, 8, 0), at + new Vector3(12, 0, 9), at, at + new Vector3(0, 8, 12), at + new Vector3(-12, 0, 9)];

    /// <summary>
    /// How far the shape reaches from the line up its trunk (leaning <paramref name="lean"/> a unit), at most.
    /// </summary>
    static float Reach(IEnumerable<Vector3> shape, float lean = 0) =>
        shape.Where(p => p.Y >= 0).Max(p => new Vector2(p.X - lean * p.Y, p.Z).Length());

    /// <summary>
    /// A shape's few triangles are what makes it cheap enough for every plant and stone of a zone.
    /// </summary>
    static Vector3[] Built(IEnumerable<Vector3> mesh)
    {
        var shape = TrunkShape.Build([.. mesh]);
        Assert.InRange(shape.Length, 3, 3 * TrunkShape.Most);
        Assert.Equal(0, shape.Length % 3);
        return shape;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.3f)]
    public void OfATreeOnlyTheTrunkIsLeft(float lean)
    {
        Vector3 On(float y) => new(lean * y, y, 0);
        var mesh = Post(On(0), On(Tall), Trunk).ToList();
        for (int i = 1; i < 10; i++)
        {
            float y = i * Tall / 10;
            mesh.AddRange(Post(On(y), On(y) + new Vector3(i % 2 == 0 ? 40 : -40, 15, 5), 0.5f));
            mesh.AddRange(Leaf(On(y) + new Vector3(30, 5, 0)));
        }

        var trunk = Built(mesh);
        Assert.InRange(Reach(trunk, lean), 0.8f * Trunk, 1.5f * Trunk);
        Assert.True(trunk.Max(p => p.Y) > 0.9f * Tall && trunk.Min(p => p.Y) < 0);
    }

    /// <summary>
    /// A stub at the foot of a bush or a tree would let vehicles over.
    /// </summary>
    [Fact]
    public void ATrunkThatForksLowOrHasAGapStillStandsHigh()
    {
        var forked = Built(Post(Vector3.Zero, new(0, 15, 0), Trunk).Concat(Post(new(0, 12, 0), new(60, Tall, 0), 4)).Concat(Post(new(0, 12, 0), new(-60, Tall, 0), 4)));
        var broken = Built(Post(Vector3.Zero, new(0, 20, 0), Trunk).Concat(Post(new(0, 24, 0), new(0, Tall, 0), Trunk)));

        Assert.All([forked, broken], shape => Assert.True(shape.Max(p => p.Y) >= Tall / 2));
        Assert.InRange(Reach(broken), 0.8f * Trunk, 1.5f * Trunk);
    }

    /// <summary>
    /// Such a mesh is raised where it is placed.
    /// </summary>
    [Fact]
    public void OfAMeshUnderItsOriginTheTrunkIsLeftToo()
    {
        var plant = Built(Post(new(0, -95, 0), Vector3.Zero, 1).Concat(Post(new(10, -2, 0), new(10, 3, 0), 30)));

        Assert.InRange(plant.Max(p => new Vector2(p.X, p.Z).Length()), 0.8f, 2);
        Assert.True(plant.Max(p => p.Y) > -50 && plant.Min(p => p.Y) <= -95);
    }

    [Fact]
    public void TwoCrookedTrunksKeepToTheFewTriangles()
    {
        static IEnumerable<Vector3> Crooked(float x) => Post(new(x, 0, 0), new(x + 25, 50, 0), Trunk).Concat(Post(new(x + 25, 50, 0), new(x, Tall, 0), Trunk));

        var both = Built(Crooked(-60).Concat(Crooked(60)));
        Assert.True(both.Min(p => p.X) < -50 && both.Max(p => p.X) > 50);
    }

    [Fact]
    public void AStoneIsAColumnAsWideAsItIs()
    {
        var stone = Built(Post(new(0, -5, 0), new(4, 25, 0), 30));

        Assert.InRange(Reach(stone), 25, 36);
        Assert.InRange(stone.Max(p => p.Y), 20, 25);
        Assert.True(stone.Min(p => p.Y) <= 0);

        // Low ones lie about in thousands: a box.
        var low = TrunkShape.Build([.. Post(new(0, -5, 0), new(4, 25, 0), 30)], lowStone: 40);
        Assert.InRange(low.Length, 3, 3 * 10);
        Assert.InRange(Reach(low), 25, 45);
    }

    [Fact]
    public void AClumpOfStemsIsOneColumn()
    {
        var clump = Built(Enumerable.Range(0, 6).SelectMany(i => Post(new(20 * MathF.Cos(i), 0, 20 * MathF.Sin(i)), new(20 * MathF.Cos(i), Tall, 20 * MathF.Sin(i)), 1)));

        Assert.InRange(Reach(clump), 15, 25);
    }

    [Fact]
    public void LeavesAloneAreANarrowBoxInTheirMiddle()
    {
        Vector3[] leaves = [.. Leaf(Vector3.Zero), .. Leaf(new(5, 10, 5)), .. Leaf(new(-5, 20, 0))];
        float Width(IEnumerable<Vector3> points) => points.Max(p => p.X) - points.Min(p => p.X);

        var box = Built(leaves);
        Assert.InRange(Width(box), 0.1f * Width(leaves), 0.5f * Width(leaves));
        Assert.Equal((leaves.Min(p => p.Y), leaves.Max(p => p.Y)), (box.Min(p => p.Y), box.Max(p => p.Y)));
    }

    [Fact]
    public void ABrokenMeshIsNothing()
    {
        Assert.Empty(TrunkShape.Build([]));
        Assert.Empty(TrunkShape.Build([Vector3.Zero, Vector3.UnitX, Vector3.UnitZ]));
        Assert.Empty(TrunkShape.Build([new(float.NaN, 0, 0), new(0, float.NaN, 0), new(0, 0, float.NaN)]));
    }

    [Fact]
    public void TheEngineHasWhatThePatchReaches() => Assert.NotNull(FoliageCollision.Reach());
}
