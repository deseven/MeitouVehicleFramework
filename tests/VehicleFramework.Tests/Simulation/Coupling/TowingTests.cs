using System.Numerics;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestTrailers;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A train under way: what holds it together, how far its drawbars turn, how it brakes, and how the towed ones roll.
/// </summary>
public class TowingTests
{
    /// <summary>
    /// How deep the corners of either body are in the other, seen from above (units; negative: clear of it).
    /// </summary>
    static float Overlap(Vehicle a, Vehicle b)
    {
        return MathF.Max(Corners(a, b), Corners(b, a));

        static float Corners(Vehicle of, Vehicle box) => new[] { (1, 1), (1, -1), (-1, 1), (-1, -1) }.Max(c =>
        {
            var (half, other) = (of.Definition.Size / 2, box.Definition.Size / 2);
            var at = BodySpace.Local(box, BodySpace.InWorld(of, new Vector3(c.Item1 * half.X, 0, c.Item2 * half.Z)));
            return MathF.Min(other.X - MathF.Abs(at.X), other.Z - MathF.Abs(at.Z));
        });
    }

    [Theory]
    [InlineData(15, 1)]
    [InlineData(-10, 1)]
    [InlineData(-30, 0.1f)]
    public void HoweverItIsDrivenItHoldsTogetherAndTheBodiesStayApartUnhurt(float kmh, float steer)
    {
        foreach (var (head, behind) in new[] { (Lorry, new[] { Wagon, Wagon, Trailer }), (Lorry, [Towable, Towable]), (Strong, [Trailer]) })
        {
            using var sim = World();
            var (first, all, _) = Train(sim, head, behind);
            Go(sim, first, 20, kmh, steer, () =>
            {
                foreach (var v in all)
                {
                    Assert.True(v.Towed, "it came off");
                    Assert.True(Gap(v) < 0.5f, $"{v.Definition.Id} is off its hitch by {Gap(v)}");
                    Assert.True(Overlap(v.Coupling!.Ahead, v) < 0, $"{v.Definition.Id}, folded by {Fold(v) * 57.3f:0}, is {Overlap(v.Coupling.Ahead, v)} deep in the one ahead");
                }
            });
            Assert.True(MathF.Abs(first.Speed) > 3, "it stands");
            Assert.True(first.Damage == 0 && all.All(v => v.Damage == 0));
        }
    }

    [Fact]
    public void ItRunsStraightAgainBehindALorryThatSwerved()
    {
        using var sim = World();
        var (lorry, all, _) = Train(sim, Lorry, Wagon, Wagon, Trailer);
        Go(sim, lorry, 30, 70, 0);
        Assert.True(lorry.Speed * 0.36f > 50);
        float most = 0;
        foreach (float steer in new[] { 0.15f, -0.15f, -0.15f, 0.15f }) Go(sim, lorry, 1, 70, steer, () => most = all.Max(v => MathF.Max(most, MathF.Abs(Fold(v)))));
        Assert.True(most is > 0.05f and < 0.5f, $"folded by {most}");
        Go(sim, lorry, 8, 70, 0);
        Assert.All(all, v => Assert.True(MathF.Abs(Fold(v)) < 0.01f, $"still folded by {Fold(v)}"));
    }

    /// <summary>
    /// The towed ones have brakes that work with the lorry's: without them it took twice as long to stop.
    /// </summary>
    [Fact]
    public void ATrainStopsInTheWayItsLorryDoesAlone()
    {
        float alone = Way(), laden = Way(Wagon, Wagon, Wagon);
        Assert.True(laden < 1.2f * alone, $"{laden} instead of {alone}");

        static float Way(params string[] behind)
        {
            using var sim = World();
            var (lorry, all, _) = Train(sim, Lorry, behind);
            for (int t = 0; t < 1800 && lorry.Speed < 40 / 0.36f; t++) Drive(sim, lorry, 1, 0);
            var at = lorry.Position;
            for (int t = 0; t < 600 && lorry.Speed > 0.5f; t++) Drive(sim, lorry, 0, 0, brake: 1);
            Assert.All(all, v => Assert.True(MathF.Abs(Fold(v)) < 0.05f && v.Damage == 0));
            return Vector3.Distance(at, lorry.Position);
        }
    }

    /// <summary>
    /// An axle that a drawbar steers rolls where that points, and so do a towed car's front wheels: neither scrubs over the ground in a bend.
    /// </summary>
    [Theory]
    [InlineData(Wagon)]
    [InlineData(Towable)]
    public void TheSteeredWheelsOfATowedOneRollWhereItIsPulled(string towed)
    {
        using var sim = World();
        var (lorry, all, _) = Train(sim, Lorry, towed);
        Go(sim, lorry, 15, 12, 0.7f);
        var v = all[0];
        Assert.True(MathF.Abs(Fold(v)) > 0.2f);

        int front = Enumerable.Range(0, v.Wheels.Length).First(i => v.Definition.Wheels[i].Steers);
        var body = sim.Vehicles.Scene!.Simulation.Bodies[v.Body];
        var mount = Vector3.Transform(v.Definition.MountOf(v.Definition.Wheels[front], v.Wheels[front].Steer) - v.Definition.CentreOfMass, v.Rotation);
        var going = body.Velocity.Linear + Vector3.Cross(body.Velocity.Angular, mount);
        var (sin, cos) = MathF.SinCos(v.Yaw + v.Wheels[front].Steer);
        float along = going.X * sin + going.Z * cos, aside = going.X * cos - going.Z * sin;
        Assert.True(MathF.Abs(aside) < 0.12f * along, $"slides {aside} aside at {along}");
    }

    [Fact]
    public void WhatItTowsTakesOffItsTopSpeed()
    {
        using var sim = World();
        var (lorry, all, _) = Train(sim, Lorry, Wagon, Wagon);
        Drive(sim, lorry, 0, 0);
        float two = lorry.Attainable;
        sim.InTick(world => sim.Vehicles.Couplings.Uncouple(world, all[1]));
        Drive(sim, lorry, 0, 0);
        float one = lorry.Attainable;
        sim.InTick(world => sim.Vehicles.Couplings.Uncouple(world, all[0]));
        Drive(sim, lorry, 0, 0);
        Assert.True(two < 0.95f * one && one < 0.95f * lorry.Attainable, $"{two}, {one}, {lorry.Attainable}");

        // And it is what such a train makes.
        using var other = World();
        var (again, _, _) = Train(other, Lorry, Wagon, Wagon);
        for (int t = 0; t < 100 * 30; t++) Drive(other, again, 1, 0);
        Assert.Equal(two, again.Speed, 0.03f * two);
    }

    /// <summary>
    /// A hillside one climbs the other is pulled over: their noses go up and down one after the other, each with its wheels on the ground.
    /// </summary>
    [Theory]
    [InlineData(Wagon)]
    [InlineData(Trailer)]
    [InlineData(Towable)]
    public void OverHillsTheTowedOneStaysOnItsWheels(string towed)
    {
        using var sim = World(shape: (x, z) => 20 * MathF.Sin(z / 90));
        var (lorry, all, _) = Train(sim, Lorry, towed);
        var v = all[0];
        int off = 0, ticks = 0;
        Go(sim, lorry, 20, 25, 0, () =>
        {
            ticks++;
            if (Enumerable.Range(0, v.Wheels.Length).Any(i => v.Definition.Wheels[i].Folds == 0 && !v.Wheels[i].Grounded)) off++;
            Assert.True(Gap(v) < 0.1f);
        });
        Assert.True(Vector3.Distance(lorry.Position, Vector3.Zero with { Y = SimWorld.Ground }) > 600);
        Assert.True(off < 0.1f * ticks, $"a wheel was in the air in {off} of {ticks} ticks");
        Assert.Equal(0, v.Damage);
    }
}
