using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.WeaponScenes;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Shells and buildings (<see cref="BuildingCover"/>): a shell whose path crosses a building bursts on it, one that clears it lands on its point; a burst
/// does not reach a character with a wall or a roof between; a crowd under a roof is no crowd
/// (<see cref="StationTick.Crowd(Vector3, Vector3, float, float, int)"/>); the same bursts on every run.
/// </summary>
public class ShellBuildingTests
{
    /// <summary>
    /// Puts up a building of the test world from (<paramref name="x0"/>, <paramref name="z0"/>) to (<paramref name="x1"/>, <paramref name="z1"/>),
    /// <paramref name="height"/> units tall on the ground.
    /// </summary>
    static void Build(Scene range, float x0, float z0, float x1, float z1, float height) =>
        range.Sim.Environment.Build(new Vector3(x0, SimWorld.Ground, z0), new Vector3(x1, SimWorld.Ground + height, z1));

    /// <summary>
    /// Launches one shell from (0, 30 over the ground, 0) at <paramref name="point"/> on the ground and flies it until it bursts: where.
    /// </summary>
    static Vector3 Shoot(Scene range, Vector3 point)
    {
        var to = point with { Y = SimWorld.Ground };
        range.Sim.InTick(world => Assert.True(range.Sim.Vehicles.Shells.Launch(world, Rocket, new Vector3(0, SimWorld.Ground + 30, 0), to, CharacterId.None)));
        for (int i = 0; i < 600 && range.Sim.Vehicles.Shells.Count > 0; i++) range.Sim.Run(1);

        Assert.Equal(0, range.Sim.Vehicles.Shells.Count);
        return range.Sim.Vehicles.Shells.Bursts()[^1].Point;
    }

    [Fact]
    public void AShellOverABuildingBurstsOnItsRoofAndOneThatClearsItLandsOnItsPoint()
    {
        using var range = new Scene([RocketStation], z: 3000);
        Build(range, 470, 470, 530, 530, 15);

        var roofed = Shoot(range, new Vector3(500, 0, 500));
        var open = new Vector3(600, SimWorld.Ground, 500);
        var clear = Shoot(range, open);

        Assert.InRange(roofed.Y, SimWorld.Ground + 15, SimWorld.Ground + 16);
        Assert.InRange(Vector2.Distance(new Vector2(roofed.X, roofed.Z), new Vector2(500, 500)), 0, 20);
        Assert.InRange(Vector3.Distance(clear, open), 0, 2);
    }

    [Fact]
    public void AShellAimedBehindAWallBurstsOnItsFace()
    {
        using var range = new Scene([RocketStation], z: 3000);
        Build(range, 400, 495, 600, 505, 60);

        var burst = Shoot(range, new Vector3(500, 0, 520));

        Assert.InRange(burst.Z, 490, 495);
        Assert.InRange(burst.Y, SimWorld.Ground + 1, SimWorld.Ground + 60);
    }

    /// <summary>
    /// A burst at <paramref name="burst"/> among the characters standing at <paramref name="spots"/> (hostiles): the share each took (0: none).
    /// </summary>
    static float[] Shares(Scene range, Vector3 burst, params Vector2[] spots)
    {
        var people = spots.Select(p => range.Hostile(p.X, p.Y)).ToArray();
        List<(int Slot, float Share)> struck = [];
        range.Sim.InTick(world => struck = range.Sim.Vehicles.Burst(world, Rocket.Blast, burst, -1, 1));

        return [.. people.Select(id =>
        {
            Assert.True(range.Sim.World.Characters.TryResolveNext(id, out int slot));
            return struck.Find(s => s.Slot == slot).Share;
        })];
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWallBetweenShieldsFromABurstWhileTheOpenAtTheSameDistanceIsHurt(bool wall)
    {
        using var range = new Scene([RocketStation], z: 3000);
        if (wall) Build(range, 508, 470, 511, 530, 30);

        float d = Rocket.Blast.Reach / 2;
        var shares = Shares(range, new Vector3(500, SimWorld.Ground, 500), new Vector2(500 + d, 500), new Vector2(500 - d, 500));

        Assert.True(shares[1] > 0);
        Assert.Equal(wall ? 0 : shares[1], shares[0]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABurstOnARoofSparesWhoeverIsUnderIt(bool roof)
    {
        using var range = new Scene([RocketStation], z: 3000);
        const float Height = 25;
        if (roof) Build(range, 480, 480, 520, 520, Height);

        var shares = Shares(range, new Vector3(500, SimWorld.Ground + Height + 1, 500), new Vector2(505, 500));

        Assert.Equal(roof, shares[0] == 0);
    }

    [Fact]
    public void ACrowdUnderARoofIsNoCrowd()
    {
        using var range = new Scene([RocketStation], z: 800);
        Crowd(range, 800);
        Build(range, -60, 760, 60, 840, 30);
        range.Load(10);

        range.Sim.RunSeconds(5);

        Assert.Equal(Salvoes.Tubes, Rockets(range).Memory[TestSalvo.Loaded]);
        Assert.Equal(0, Rockets(range).Shots);
    }

    [Fact]
    public void TwoRunsWithShellsStrikingAWallStayInStep()
    {
        (ulong[] Hashes, int OnWall) Run()
        {
            using var range = new Scene([RocketStation], z: 1200);
            Crowd(range, 1200);
            Build(range, -150, 1150, 150, 1156, 30);
            range.Load(10);
            var hashes = new List<ulong>();
            var seen = new HashSet<int>();
            for (int i = 0; i < 300; i++)
            {
                range.Sim.Run(1);
                foreach (var b in range.Sim.Vehicles.Shells.Bursts())
                    if (b.Point.Y > SimWorld.Ground + 1) seen.Add(b.Id);
                if (i % 15 == 0) hashes.Add(range.Sim.Hash());
            }

            return ([.. hashes], seen.Count);
        }

        var (first, onWall) = Run();
        Assert.True(onWall > 0, "no shell struck the wall");
        Assert.Equal(first, Run().Hashes);
    }
}
