using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Paths;

/// <summary>
/// The combat AI's look along a heading (<see cref="GroundFeel.Probe"/>) goes by the vehicle's own climb limits, as its plans do: a slope the
/// maps leave open but the vehicle does not drive up closes the way up it, not the way across or down it.
/// </summary>
public class ProbeTests
{
    const float Land = SyntheticWorld.Land, Grade = 0.4f, Length = 400, Half = 10;

    [Fact]
    public void ASlopeSteeperThanTheVehicleClimbsClosesTheWayUpItOnly()
    {
        // Level to z 100, then rising 0.4 to the north (under the maps' 30 degrees).
        var map = new GroundMap(SyntheticWorld.Terrain((_, z) => Land + Grade * MathF.Max(0, z - 100) + 1000), null);
        var weak = Enumerable.Repeat(0.3f, GroundResponse.Count).ToArray();
        var strong = Enumerable.Repeat(0.5f, GroundResponse.Count).ToArray();

        float Free(Vector2 dir, float[]? climb)
        {
            int budget = 1000;
            return GroundFeel.Probe(map, Vector2.Zero, dir, Length, Half, ref budget, climb: climb).Free;
        }

        Assert.Equal(Length, Free(Vector2.UnitY, null));
        Assert.Equal(Length, Free(Vector2.UnitY, strong));
        float up = Free(Vector2.UnitY, weak);
        Assert.InRange(up, 50, 160);
        Assert.Equal(Length, Free(Vector2.UnitX, weak));
        Assert.Equal(Length, Free(-Vector2.UnitY, weak));
    }
}
