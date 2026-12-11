using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// A walker's gait as its definition gives it: what it takes by its size when a mod leaves it out.
/// </summary>
public class WalkerGaitTests
{
    static WalkerDefinition Legs(float length) => new()
    {
        Legs =
        [
            new LegDefinition(new Vector3(10, -10, 0)) { Thigh = length / 2, Shin = length / 2, Ankle = length / 10, Group = 0 },
            new LegDefinition(new Vector3(-10, -10, 0)) { Thigh = length / 2, Shin = length / 2, Ankle = length / 10, Group = 1 },
        ],
    };

    [Theory]
    [InlineData(10)]
    [InlineData(40)]
    [InlineData(120)]
    public void LongerLegsStepSlowerAndRunFasterAsTheSquareRootOfTheirLength(float length)
    {
        WalkerDefinition small = Legs(length), big = Legs(4 * length);
        Assert.Null(small.Problem());
        Assert.True(small.RunStart < small.RunEnd);
        // Four times as long: twice the time and speed.
        Assert.InRange(big.Swing / small.Swing, 1.99f, 2.01f);
        Assert.InRange(big.Quickest / small.Quickest, 1.99f, 2.01f);
        Assert.InRange(big.RunStart / small.RunStart, 1.99f, 2.01f);
        Assert.InRange(big.RunEnd / small.RunEnd, 1.99f, 2.01f);
    }

    [Fact]
    public void ItsOwnTimesAndSpeedsWin()
    {
        var walker = Legs(40) with { StepSeconds = 0.3f, DoubleSeconds = 0.05f, RunSeconds = 0.4f, RunFrom = 20, RunFull = 30 };
        Assert.Equal((0.3f, 0.05f, 0.4f, 20f, 30f), (walker.Swing, walker.Double, walker.Quickest, walker.RunStart, walker.RunEnd));
        Assert.False((walker with { RunFrom = float.PositiveInfinity }).Runs);
    }

    [Fact]
    public void ARunningFootLandsCloserAheadThanItLeavesBehind()
    {
        var walker = Legs(40);
        var leg = walker.Legs[0];
        Assert.Equal(walker.Ahead(leg, 0), walker.Behind(leg, 0));
        Assert.True(walker.Ahead(leg, 1) < walker.Behind(leg, 1));
        Assert.True(walker.Landing(walker.Legs[0], 1) < walker.Landing(walker.Legs[0], 0));
        Assert.True(walker.Travel(1) > walker.Travel(0), "running, it goes lower and its stride is longer");
    }

    /// <summary>
    /// Its rhythm at each speed up to its pace, in small steps of speed.
    /// </summary>
    static IEnumerable<(float Speed, WalkerDynamics.Rhythm Rhythm)> Rhythms(WalkerDefinition walker)
    {
        for (float speed = 0; speed <= walker.Pace; speed += walker.Pace / 400) yield return (speed, WalkerDynamics.Rhythm.At(walker, speed));
    }

    [Theory]
    [InlineData(40, 0.3f)]
    [InlineData(50, 0f)]
    [InlineData(120, 0.5f)]
    public void AFootIsAlwaysDownUntilItRunsAndItsFeetAreNeverUpLongerThanItsFlight(float length, float flight)
    {
        var walker = Legs(length) with { Flight = flight };
        Assert.Null(walker.Problem());
        bool flew = false;
        foreach (var (speed, rhythm) in Rhythms(walker))
        {
            Assert.True(rhythm.Swing > 0 && rhythm.Stance > 0, $"at {speed}: {rhythm}");
            Assert.True(rhythm.Step >= walker.Quickest - 1e-4f, $"at {speed} its steps follow in {rhythm.Step} s, quicker than {walker.Quickest}");
            // All feet up only running, and no longer than its flight's share of a step.
            if (rhythm.Pause < -1e-4f)
            {
                flew = true;
                Assert.True(rhythm.Run > 0, $"at {speed} it walks with all its feet up");
                Assert.True(-rhythm.Pause <= flight * rhythm.Step + 1e-3f, $"at {speed} all its feet are up for {-rhythm.Pause} s of {rhythm.Step}");
            }

            // Its body goes no further over a standing foot than its legs reach.
            Assert.True(speed * rhythm.Stance <= walker.Travel(rhythm.Run) + 1e-2f, $"at {speed} it goes {speed * rhythm.Stance} over a foot");
        }

        Assert.Equal(flight > 0, flew);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(120)]
    public void ItsRhythmChangesSmoothlyWithItsSpeedAndItsStepsOnlyQuicken(float length)
    {
        var walker = Legs(length);
        WalkerDynamics.Rhythm? before = null;
        foreach (var (speed, rhythm) in Rhythms(walker))
        {
            if (before is { } last)
            {
                Assert.True(rhythm.Step <= last.Step + 1e-4f, $"at {speed} its steps slowed from {last.Step} to {rhythm.Step}");
                Assert.True(rhythm.Stance <= last.Stance + 1e-4f, $"at {speed} its feet stood longer");
                // No jump from one gait to another anywhere.
                Assert.True(last.Step - rhythm.Step < 0.05f * last.Step && MathF.Abs(rhythm.Swing - last.Swing) < 0.05f * last.Swing,
                    $"at {speed} its rhythm jumped from {last} to {rhythm}");
            }

            before = rhythm;
        }
    }
}
