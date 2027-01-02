using System.Numerics;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// The shapes made of a deck's levels (the test platform of <see cref="DeckLevelTests"/>) all keep to one floor: the rails at its drops and none at
/// a slope's top, the slabs that vehicles stand on and the steps that bodies lie on.
/// </summary>
public class DeckLevelDefinitionTests
{
    static readonly VehicleDefinition Platform = DeckLevelTests.PlatformDefinition;
    static readonly DeckDefinition Deck = Platform.Deck!;

    [Theory]
    [InlineData(0, 0, 5)]
    [InlineData(0, 100, 12 + 2 * 20 / 65f)]
    [InlineData(0, 145, 14)]
    [InlineData(0, -100, 12)]
    [InlineData(37, 50, 8.5f)]
    [InlineData(37, 20, 5)]
    public void TheFloorIsTheLevelsOverTheMainDeck(float x, float z, float floor) =>
        Assert.Equal(floor, Deck.FloorAt(new Vector2(x, z))!.Value, 0.001f);

    static bool Covers(BodyBox box, Vector3 point)
    {
        var d = Vector3.Abs(point - box.Centre) - box.Size / 2;
        return d.X <= 0.01f && d.Y <= 0.01f && d.Z <= 0.01f;
    }

    [Fact]
    public void ARailStandsWhereALevelDropsAndNoneAtTheTopOfASlope()
    {
        var fence = VehicleDeckNav.Fence(Platform).ToList();

        // The fore deck's edge over the main deck: a 7 drop, railed on the higher side up to over the fore deck.
        Assert.Contains(fence, b => Covers(b, new Vector3(0, 6, 80.1f)) && Covers(b, new Vector3(0, 13, 80.1f)));
        Assert.DoesNotContain(fence, b => Covers(b, new Vector3(0, 6, 79.9f)));
        // Where the slope meets the fore deck the floor goes on: nothing stands there.
        Assert.DoesNotContain(fence, b => Covers(b, new Vector3(37, 13, 80)));
        Assert.DoesNotContain(fence, b => Covers(b, new Vector3(37, 6, 20)));
    }

    [Fact]
    public void EachLevelsSlabHasItsTopAtTheFloor()
    {
        var slabs = VehicleDeckNav.LevelSlabs(Platform).ToList();
        Assert.Equal(Deck.Levels.Count, slabs.Count);
        for (int i = 0; i < slabs.Count; i++)
        {
            var (centre, size, turn) = slabs[i];
            var level = Deck.Levels[i];
            foreach (float along in (ReadOnlySpan<float>)[-0.5f, 0, 0.5f])
            {
                var top = centre + Vector3.Transform(new Vector3(0, size.Y / 2, along * size.Z), turn);
                Assert.Equal(level.HeightAt(top.Z), top.Y, 0.01f);
                Assert.Equal(along switch { < 0 => level.Min.Y, > 0 => level.Max.Y, _ => (level.Min.Y + level.Max.Y) / 2 }, top.Z, 0.01f);
            }

            var bottom = centre - Vector3.Transform(new Vector3(0, size.Y / 2, 0), turn);
            Assert.True(bottom.Y < Deck.Height, "a slab leaves a gap under it");
        }
    }

    [Fact]
    public void TheRagdollsStepsStayUnderTheFloor()
    {
        foreach (var step in VehicleDeckNav.LevelSteps(Platform))
        {
            float top = step.Centre.Y + step.Size.Y / 2, z0 = step.Centre.Z - step.Size.Z / 2, z1 = step.Centre.Z + step.Size.Z / 2;
            var x = step.Centre.X;
            float low = MathF.Min(Deck.FloorOr(new Vector2(x, z0 + 0.01f)), Deck.FloorOr(new Vector2(x, z1 - 0.01f)));
            float high = MathF.Max(Deck.FloorOr(new Vector2(x, z0 + 0.01f)), Deck.FloorOr(new Vector2(x, z1 - 0.01f)));
            Assert.InRange(top, low - 0.01f, high + 0.01f);
        }
    }
}
