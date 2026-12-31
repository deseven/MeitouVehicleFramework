using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What a crash costs a vehicle (<see cref="VehicleCrashes"/>): a hard stop at something always does, however the physics' steps fall on it, and
/// a jolt through its wheels alone never does.
/// </summary>
public class CrashTests
{
    /// <summary>
    /// Thrown square at a wall from a little farther each time: the same crash, so about the same damage.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car)]
    [InlineData(TestVehicles.Crawler)]
    public void AHardStopAtAWallAlwaysCosts(string kind)
    {
        var damages = new List<float>();
        for (int k = 0; k < 12; k++)
        {
            using var sim = new SimWorld();
            var v = sim.Get(sim.Spawn(kind));
            sim.Environment.Build(new Vector3(-200, SimWorld.Ground, 60 + k * 0.7f), new Vector3(200, SimWorld.Ground + 60, 110));
            sim.RunSeconds(1);
            Throw(sim, v, new Vector3(0, 0, 150));
            sim.RunSeconds(1);
            damages.Add(v.Damage);
        }

        Assert.True(damages.Min() > 0 && damages.Max() < 1.5f * damages.Min(), $"it cost {string.Join(", ", damages.Select(d => d.ToString("0")))}");
    }

    /// <summary>
    /// One car runs into another that stands or comes the other way: both pay.
    /// </summary>
    [Theory]
    [InlineData(200, 0)]
    [InlineData(120, 120)]
    public void TwoThatCrashBothPay(float speed, float against)
    {
        for (int k = 0; k < 12; k++)
        {
            using var sim = new SimWorld();
            var (one, other) = (sim.Get(sim.Spawn(TestVehicles.Car)), sim.Get(sim.Spawn(TestVehicles.Car, 0, 90 + k * 0.7f, MathF.PI)));
            sim.RunSeconds(1);
            Throw(sim, one, new Vector3(0, 0, speed));
            Throw(sim, other, new Vector3(0, 0, -against));
            sim.RunSeconds(1.5f);
            Assert.True(one.Damage > 0 && other.Damage > 0, $"from {90 + k * 0.7f}: it cost {one.Damage} and {other.Damage}");
        }
    }

    /// <summary>
    /// Parked, it is held fast for the physics: it still gives way to a crash as one that stands loose does, and both pay as much (as a rule: one
    /// that tumbles may land on something once more).
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(MathF.PI / 2)]
    public void AParkedOneGivesWayToACrashAndPays(float turned)
    {
        var (parked, loose) = (Crashes(4), Crashes(1));
        Assert.All(parked, c => Assert.True(c.Held && c.Pushed > 5 && c.Costs > 0 && c.Pays > 0, $"held {c.Held}, pushed {c.Pushed}, it cost {c.Costs} and {c.Pays}"));
        Assert.All(loose, c => Assert.False(c.Held));
        Assert.Equal(1, Median(parked, c => c.Costs) / Median(loose, c => c.Costs), 0.15f);
        Assert.Equal(1, Median(parked, c => c.Pays) / Median(loose, c => c.Pays), 0.15f);

        static float Median(List<(bool, float, float, float)> crashes, Func<(bool Held, float Costs, float Pays, float Pushed), float> of) =>
            crashes.Select(of).Order().ElementAt(crashes.Count / 2);

        List<(bool Held, float Costs, float Pays, float Pushed)> Crashes(float stands)
        {
            var crashes = new List<(bool, float, float, float)>();
            for (int k = 0; k < 15; k++)
            {
                using var sim = new SimWorld();
                var (one, other) = (sim.Get(sim.Spawn(TestVehicles.Car)), sim.Get(sim.Spawn(TestVehicles.Car, 0, 90 + k * 0.7f, turned)));
                sim.RunSeconds(stands);
                var (held, at) = (other.Held, other.Position);
                Throw(sim, one, new Vector3(0, 0, 200));
                sim.RunSeconds(1.5f);
                crashes.Add((held, one.Damage, other.Damage, Vector3.Distance(at, other.Position)));
            }

            return crashes;
        }
    }

    /// <summary>
    /// Parked bumper to bumper, the one behind the struck one is no wall to it either.
    /// </summary>
    [Fact]
    public void AParkedRowGivesWayTogether()
    {
        using var sim = new SimWorld();
        var one = sim.Get(sim.Spawn(TestVehicles.Car));
        var row = new[] { 90f, 114.3f, 138.6f }.Select(z => sim.Get(sim.Spawn(TestVehicles.Car, 0, z))).ToList();
        sim.RunSeconds(4);
        Assert.All(row, v => Assert.True(v.Held));
        var at = row.Select(v => v.Position).ToList();
        Throw(sim, one, new Vector3(0, 0, 200));
        sim.RunSeconds(1.5f);
        Assert.All(row.Zip(at), v => Assert.True(Vector3.Distance(v.First.Position, v.Second) > 1, $"the one at {v.Second.Z} moved {Vector3.Distance(v.First.Position, v.Second)}"));
    }

    [Fact]
    public void AParkedWalkerIsNoGhostToACrash()
    {
        using var sim = new SimWorld();
        var (one, walker) = (sim.Get(sim.Spawn(TestVehicles.Car)), sim.Get(sim.Spawn(TestVehicles.Walker, 0, 120)));
        sim.RunSeconds(6);
        Assert.True(walker.Held);
        // At one of its legs.
        Throw(sim, one, new Vector3(0, 0, 200), walker.Walk!.Legs[0].Foot.X);
        bool met = false;
        for (int i = 0; i < 45; i++)
        {
            sim.Run(1);
            met |= !walker.Held && one.TouchingVehicle == walker.Id.Value;
        }

        Assert.True(met, $"held {walker.Held}, the car at {one.Position}");
    }

    [Fact]
    public void AParkedOneStaysPutWhenNudged()
    {
        using var sim = new SimWorld();
        var (one, other) = (sim.Get(sim.Spawn(TestVehicles.Car)), sim.Get(sim.Spawn(TestVehicles.Car, 0, 27)));
        sim.RunSeconds(4);
        var at = other.Position;
        Throw(sim, one, new Vector3(0, 0, 25));
        bool touched = false;
        for (int i = 0; i < 60; i++)
        {
            sim.Run(1);
            touched |= one.TouchingVehicle == other.Id.Value;
        }

        Assert.True(touched && other.Held && other.Position == at && other.Damage == 0 && one.Damage == 0, $"touched {touched}, held {other.Held}, moved {Vector3.Distance(at, other.Position)}");
    }

    [Fact]
    public void AHardLandingOnTheWheelsCostsNothing()
    {
        foreach (float high in new[] { 16f, 20, 24 })
        {
            using var sim = new SimWorld();
            var v = sim.Get(sim.Spawn(TestVehicles.Car));
            sim.RunSeconds(1);
            sim.Send(tick => new PlaceVehicle(v.Id, v.Position + new Vector3(0, high, 0), v.Rotation) { Tick = tick });
            float jolt = 0;
            for (int i = 0; i < 60; i++)
            {
                sim.Run(1);
                jolt = MathF.Max(jolt, v.Crash.Last);
            }

            Assert.True(jolt > v.Definition.Crashes.MinG && v.Damage == 0, $"from {high} up: {jolt} g cost {v.Damage}");
        }
    }

    static void Throw(SimWorld sim, Vehicle v, Vector3 velocity, float x = 0) =>
        sim.Send(tick => new PlaceVehicle(v.Id, v.Position with { X = v.Position.X + x }, v.Rotation) { Velocity = velocity, Tick = tick });
}
