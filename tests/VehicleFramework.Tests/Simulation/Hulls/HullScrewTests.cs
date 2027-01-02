using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A hull's screw (<see cref="HullScrew"/>) as properties.
/// </summary>
public class HullScrewTests
{
    static readonly float[] Powers = [100, 2_000, 20_000, 200_000, 2_000_000];
    static readonly float[] Diameters = [2.5f, 6, 12, 20];

    [Fact]
    public void AScrewsPushNeverPassesItsPowerOverTheSpeedAndGrowsWithItsPowerAndItsDisc()
    {
        for (int d = 0; d < Diameters.Length; d++)
            for (int p = 0; p < Powers.Length; p++)
            {
                for (float speed = 5; speed <= 400; speed += 5)
                {
                    float push = HullScrew.Thrust(Diameters[d], Powers[p], speed);
                    Assert.InRange(push, 1e-3f, HullScrew.Efficiency * Powers[p] * 100 / speed * 1.0001f);
                }

                float rest = HullScrew.Thrust(Diameters[d], Powers[p], 0);
                if (d > 0) Assert.True(rest > HullScrew.Thrust(Diameters[d - 1], Powers[p], 0));
                if (p > 0) Assert.True(rest >= HullScrew.Thrust(Diameters[d], Powers[p - 1], 0));
            }
    }

    /// <summary>
    /// A screw of a fixed pitch pulls from rest as any of its disc, pushes less the nearer it comes to the speed it is pitched for and none
    /// there or past it; a higher pitch keeps more of its push at speed.
    /// </summary>
    [Fact]
    public void APitchedScrewLosesItsPushTowardItsPitchSpeed()
    {
        const float diameter = 10, watts = 100_000, pitch = 100;
        Assert.Equal(HullScrew.Thrust(diameter, watts, 0), HullScrew.Thrust(diameter, watts, 0, pitch: pitch));
        float last = float.MaxValue;
        for (float speed = 10; speed < pitch; speed += 10)
        {
            float pitched = HullScrew.Thrust(diameter, watts, speed, pitch: pitch);
            Assert.True(pitched < HullScrew.Thrust(diameter, watts, speed) && pitched < last, $"at {speed}");
            Assert.True(HullScrew.Thrust(diameter, watts, speed, pitch: 2 * pitch) > pitched, $"at {speed}");
            last = pitched;
        }

        Assert.Equal(0, HullScrew.Thrust(diameter, watts, pitch, pitch: pitch));
        Assert.Equal(0, HullScrew.Thrust(diameter, watts, 2 * pitch, pitch: pitch));
    }
}
