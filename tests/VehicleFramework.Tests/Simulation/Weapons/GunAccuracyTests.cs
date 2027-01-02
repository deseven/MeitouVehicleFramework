using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The gun's accuracy as properties (<see cref="GunDefinition.Unsteady"/>, <see cref="GunDefinition.Off"/>): the operator's unsteadiness falls with
/// its Turrets level from the gun's deviation to none at 100, and the shots fill the cone of the spread and the unsteadiness evenly and never leave it.
/// </summary>
public class GunAccuracyTests
{
    static readonly GunDefinition Gun = new() { Spread = 0.5f, Deviation = 4 };

    [Fact]
    public void UnsteadinessFallsWithTurretsToNoneAt100()
    {
        Assert.Equal(Gun.Deviation, Gun.Unsteady(0));
        Assert.Equal(0, Gun.Unsteady(100));
        Assert.Equal(0, Gun.Unsteady(130));
        for (int level = 1; level <= 100; level++) Assert.True(Gun.Unsteady(level) < Gun.Unsteady(level - 1));
    }

    [Fact]
    public void ShotsStayInsideTheConeAndFillItsDiscEvenly()
    {
        const int Rolls = 10_000;
        foreach (float level in new[] { 0f, 30, 70, 100 })
        {
            float cone = Gun.Spread + Gun.Unsteady(level);
            int inner = 0;
            for (int i = 0; i < Rolls; i++)
            {
                float off = Gun.Off(level, (i + 0.5f) / Rolls);
                Assert.InRange(off, 0, cone);
                if (off <= cone / 2) inner++;
            }

            // Even over the disc: a quarter of its area lies within half its radius.
            Assert.InRange(inner / (float)Rolls, 0.24f, 0.26f);
        }
    }
}
