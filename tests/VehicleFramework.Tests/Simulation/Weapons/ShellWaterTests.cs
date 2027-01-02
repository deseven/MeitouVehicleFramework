using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Shells coming down on waves (<see cref="ShellWater"/>, the tests' own waves through <see cref="IHullWaves"/>): a shell bursts on the water
/// where it stands, on a crest short of its point and in a trough past it, where a hull's water or its own patch covers the point, and on the
/// level elsewhere; on a swell at the surface wherever it falls; with nothing to read exactly as on flat water; the ground (a beach under a
/// crest's height too) and a burst in the air as without waves.
/// </summary>
public class ShellWaterTests
{
    static readonly ShellDefinition Rocket = new("test-rocket");
    static readonly Vector3 From = new(-600, WorldWater.Height + 60, 0);
    /// <summary>
    /// Where the beach starts (x, units) and how high it lies over the water's level.
    /// </summary>
    const float Shore = 2000, Beach = 10;

    /// <summary>
    /// Deep open sea west of <see cref="Shore"/>, a low beach east of it.
    /// </summary>
    static float Coast(float x, float z) => (x < Shore ? WorldWater.Height - 300 : WorldWater.Height + Beach) - SimWorld.Ground;

    /// <summary>
    /// Water standing <paramref name="lift"/> over its level: under a hull at the origin within <paramref name="hullReach"/> of it (as its patch),
    /// and everywhere for a shell when it has its <paramref name="own"/> patch.
    /// </summary>
    sealed class Raised(float lift, float hullReach = float.PositiveInfinity, bool own = false) : IHullWaves
    {
        public (float Height, float Rate)? At(VehicleId hull, float x, float z, double ticks) =>
            new Vector2(x, z).Length() <= hullReach ? (WorldWater.Height + lift, 0) : null;

        public bool Covers(VehicleId hull, double ticks) => hullReach >= 0;

        public float? ForShell(int shell, float x, float z, double ticks) => own ? WorldWater.Height + lift : null;
    }

    static SimWorld Sea(IHullWaves? waves, bool hull = true)
    {
        var sim = new SimWorld(shape: Coast, waves: waves);
        if (hull) sim.Spawn(TestVehicles.Boat);
        return sim;
    }

    /// <summary>
    /// A shell launched from <see cref="From"/> at <paramref name="to"/>, flown until it bursts.
    /// </summary>
    static BurstView Fire(SimWorld sim, Vector3 to, ShellDefinition? shell = null)
    {
        int before = sim.Vehicles.Shells.Bursts().Select(b => b.Id).DefaultIfEmpty(0).Max();
        sim.InTick(world => Assert.True(sim.Vehicles.Shells.Launch(world, shell ?? Rocket, From, to, CharacterId.None)));
        for (int i = 0; i < 600; i++)
        {
            if (sim.Vehicles.Shells.Bursts().FirstOrDefault(b => b.Id > before) is { } burst) return burst;

            sim.Run(1);
        }

        throw new InvalidOperationException("the shell never burst");
    }

    static Vector3 OnLevel(float x, float z) => new(x, WorldWater.Height, z);

    [Theory]
    [InlineData(30)]
    [InlineData(-30)]
    public void AShellBurstsOnACrestShortOfItsPointAndInATroughPastIt(float lift)
    {
        using var sim = Sea(new Raised(lift, hullReach: 400));
        var to = OnLevel(150, 40);

        var burst = Fire(sim, to);

        Assert.True(burst.Water);
        Assert.Equal(WorldWater.Height + lift, burst.Point.Y, 0.05f);
        Assert.True(lift > 0 ? burst.Point.X < to.X - 10 : burst.Point.X > to.X + 10, $"burst at x {burst.Point.X} for a point at {to.X}");
    }

    [Fact]
    public void ItsOwnPatchCoversWhereNoHullsWaterDoes()
    {
        const float lift = -30;
        using var sim = Sea(new Raised(lift, hullReach: 0, own: true), hull: false);

        var burst = Fire(sim, OnLevel(900, -200));

        Assert.True(burst.Water);
        Assert.Equal(WorldWater.Height + lift, burst.Point.Y, 0.05f);
    }

    [Fact]
    public void BeyondEveryHullsWaterAndWithNoneOfItsOwnItBurstsOnTheLevel()
    {
        using var sim = Sea(new Raised(30, hullReach: 400));

        var burst = Fire(sim, OnLevel(1200, 0));

        Assert.True(burst.Water);
        Assert.Equal(WorldWater.Height, burst.Point.Y, 0.05f);
    }

    [Fact]
    public void OnASwellItBurstsAtTheSurfaceWhereverItFalls()
    {
        var sea = new HullRide.Waves((25, 300, 0.4f), (10, 120, -1.1f));
        using var sim = Sea(sea);
        float off = 0;

        foreach (var to in new[] { OnLevel(100, 0), OnLevel(160, 90), OnLevel(-80, -150), OnLevel(40, 200), OnLevel(220, -60) })
        {
            var burst = Fire(sim, to);
            var p = burst.Point;
            // Somewhere within its last tick.
            float a = sea.Height(p.X, p.Z, burst.Tick), b = sea.Height(p.X, p.Z, burst.Tick + 1);
            Assert.InRange(p.Y, MathF.Min(a, b) - 0.05f, MathF.Max(a, b) + 0.05f);
            off = MathF.Max(off, MathF.Abs(p.Y - WorldWater.Height));
        }

        Assert.True(off > 5, $"every burst within {off} of the level");
    }

    [Fact]
    public void WithNothingToReadItIsExactlyAsOnFlatWater()
    {
        (Vector3[] Points, ulong Hash) Run(IHullWaves? waves)
        {
            using var sim = Sea(waves);
            Vector3[] points = [.. new[] { OnLevel(150, 40), OnLevel(900, -200), OnLevel(2500, 0) }.Select(to => Fire(sim, to).Point)];
            return (points, sim.Hash());
        }

        var flat = Run(null);
        var none = Run(new Raised(30, hullReach: -1));

        Assert.Equal(flat.Points, none.Points);
        Assert.Equal(flat.Hash, none.Hash);
    }

    [Fact]
    public void TheGroundAndTheAirAreAsWithoutWaves()
    {
        var brief = Rocket with { Lifetime = 1 };
        (BurstView Beach, BurstView Air) Run(IHullWaves? waves)
        {
            using var sim = Sea(waves);
            return (Fire(sim, new Vector3(2500, WorldWater.Height + Beach, 0)), Fire(sim, OnLevel(1500, 0), brief));
        }

        var flat = Run(null);
        var waved = Run(new Raised(30, own: true));

        Assert.Equal(flat.Beach.Point, waved.Beach.Point);
        Assert.Equal(WorldWater.Height + Beach, waved.Beach.Point.Y, 0.05f);
        Assert.False(waved.Beach.Water);
        Assert.Equal(flat.Air.Point, waved.Air.Point);
        Assert.False(waved.Air.Water);
    }
}
