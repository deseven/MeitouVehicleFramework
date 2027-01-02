using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A shell's flight as properties (<see cref="ShellDefinition.Velocity"/>, <see cref="VehicleShells.Fly"/>): launched at a point it lands there,
/// on flat ground and on a slope, at every range a short artillery shot has, in a few seconds; one its elevation cannot get there is not
/// launched; one that never meets the ground bursts when its time is over.
/// </summary>
public class ShellFlightTests
{
    const float Tick = 1f / 30, Tolerance = 2;

    static readonly ShellDefinition Rocket = new("test-rocket");

    /// <summary>
    /// Flies a shell from <paramref name="from"/> at <paramref name="to"/> over <paramref name="ground"/> until it bursts: where, and after how long.
    /// </summary>
    static (Vector3 At, float Seconds) Land(ShellDefinition definition, Vector3 from, Vector3 to, Func<float, float, float> ground)
    {
        var shell = new Shell(1, definition) { Position = from, Velocity = definition.Velocity(from, to)!.Value };
        for (int i = 0; i < 10_000; i++)
            if (VehicleShells.Fly(shell, Tick, ground) is { } at) return (at, shell.Age);

        throw new InvalidOperationException("the shell never landed");
    }

    [Theory]
    [InlineData(300, 0)]
    [InlineData(1500, 0)]
    [InlineData(1000, -0.15f)]
    [InlineData(1000, 0.3f)]
    public void AShellLandsOnItsPointInAFewSeconds(float range, float slope)
    {
        float Ground(float x, float z) => slope * z;
        var from = new Vector3(0, 30, 0);
        float x = range * 0.6f, z = range * 0.8f;
        var to = new Vector3(x, Ground(x, z), z);

        var (at, seconds) = Land(Rocket, from, to, Ground);

        Assert.InRange(Vector3.Distance(at, to), 0, Tolerance);
        Assert.InRange(seconds, 1.5f, 6);
    }

    [Fact]
    public void APointTheElevationCannotReachOrRightAboveIsNotLaunchedAt()
    {
        Assert.Null(Rocket.Velocity(Vector3.Zero, new Vector3(0, 0, 0.0001f)));
        Assert.Null(Rocket.Velocity(Vector3.Zero, new Vector3(0, 2000, 1000)));
    }

    [Fact]
    public void OneThatNeverMeetsTheGroundBurstsWhenItsTimeIsOver()
    {
        var shell = new Shell(1, Rocket with { Lifetime = 2 }) { Position = Vector3.Zero, Velocity = new Vector3(0, 0, 100) };
        int ticks = 0;
        while (VehicleShells.Fly(shell, Tick, (_, _) => float.NegativeInfinity) is null) ticks++;

        Assert.InRange(ticks * Tick, 1.9f, 2.05f);
    }
}
