using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A walker's rhythm at each speed up to its pace (<see cref="WalkerDynamics.Rhythm"/>), whatever a mod gives of its gait.
/// </summary>
public class WalkerGaitTests
{
    /// <summary>
    /// A foot is always down until it runs, all are up no longer than its flight's share of a step, no foot stands longer than its leg reaches, and
    /// its steps only quicken, with no jump from one gait to another anywhere.
    /// </summary>
    [Theory]
    [InlineData(40, 0.3f)]
    [InlineData(50, 0f)]
    [InlineData(120, 0.5f)]
    public void ItsStepsOnlyQuickenSmoothlyAndItsFeetAreUpOnlyRunning(float length, float flight)
    {
        var leg = new LegDefinition(new Vector3(10, -10, 0)) { Thigh = length / 2, Shin = length / 2, Ankle = length / 10 };
        var walker = new WalkerDefinition { Legs = [leg with { Group = 0 }, leg with { Hip = new Vector3(-10, -10, 0), Group = 1 }], Flight = flight };
        Assert.Null(walker.Problem());
        bool flew = false;
        var last = WalkerDynamics.Rhythm.At(walker, 0);
        for (float speed = 0; speed <= walker.Pace; speed += walker.Pace / 400)
        {
            var rhythm = WalkerDynamics.Rhythm.At(walker, speed);
            Assert.True(rhythm.Swing > 0 && rhythm.Stance > 0, $"at {speed}: {rhythm}");
            if (rhythm.Pause < -1e-4f)
            {
                flew = true;
                Assert.True(rhythm.Run > 0, $"at {speed} it walks with all its feet up");
                Assert.True(-rhythm.Pause <= flight * rhythm.Step + 1e-3f, $"at {speed} all its feet are up for {-rhythm.Pause} s of {rhythm.Step}");
            }

            Assert.True(speed * rhythm.Stance <= walker.Travel(rhythm.Run) + 1e-2f, $"at {speed} it goes {speed * rhythm.Stance} over a foot");
            Assert.True(rhythm.Step <= last.Step + 1e-4f, $"at {speed} its steps slowed from {last.Step} to {rhythm.Step}");
            Assert.True(last.Step - rhythm.Step < 0.05f * last.Step && MathF.Abs(rhythm.Swing - last.Swing) < 0.05f * last.Swing, $"at {speed} its rhythm jumped from {last} to {rhythm}");
            last = rhythm;
        }

        Assert.Equal(flight > 0, flew);
    }
}
