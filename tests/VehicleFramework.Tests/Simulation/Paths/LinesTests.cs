using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// The combat AI's straight lines are read on a window filled as a near search's (<see cref="GroundPaths.Lines"/>): what a search would not
/// drive, a line does not cross.
/// </summary>
public class LinesTests
{
    const float Land = SyntheticWorld.Land, HalfWidth = 10, Length = 500;

    static GroundMap MapOf(Func<float, float, float> height) => new(SyntheticWorld.Terrain(height), null);

    static float Free(GroundPaths.Window w, Vector2 dir) => w.Free(Vector2.Zero, dir, Length).Free;

    [Fact]
    public void ACliffClosesTheLineOverItNotTheLineAlongIt()
    {
        // A 10 m face 200 units north, running east-west.
        var map = MapOf((_, z) => z < 200 ? Land : Land + 100);
        var w = GroundPaths.Lines(map, Vector2.Zero, HalfWidth, null, null, []);

        Assert.InRange(Free(w, Vector2.UnitY), 100, 200);
        Assert.Equal(Length, Free(w, Vector2.UnitX));
        Assert.Equal(Length, Free(w, -Vector2.UnitY));
    }

    [Fact]
    public void ASlopeOverTheVehiclesClimbClosesTheWayUpIt()
    {
        var map = MapOf((_, z) => Land + 0.4f * MathF.Max(0, z - 100));
        var weak = Enumerable.Repeat(0.3f, GroundResponse.Count).ToArray();
        var strong = Enumerable.Repeat(0.5f, GroundResponse.Count).ToArray();

        Assert.Equal(Length, Free(GroundPaths.Lines(map, Vector2.Zero, HalfWidth, strong, null, []), Vector2.UnitY));
        var w = GroundPaths.Lines(map, Vector2.Zero, HalfWidth, weak, null, []);
        Assert.InRange(Free(w, Vector2.UnitY), 50, 160);
        Assert.Equal(Length, Free(w, Vector2.UnitX));
    }

    [Fact]
    public void AnotherBodyClosesTheLineThroughIt()
    {
        var map = MapOf((_, _) => Land);
        var w = GroundPaths.Lines(map, Vector2.Zero, HalfWidth, null, null, [new GroundPaths.Block(new Vector2(0, 250), 40)]);

        Assert.InRange(Free(w, Vector2.UnitY), 150, 210);
        Assert.Equal(Length, Free(w, Vector2.UnitX));
    }
}
