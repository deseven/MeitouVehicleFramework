using System.Numerics;
using System.Text.Json.Nodes;
using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.WeaponScenes;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Shells in the world and what the framework gives a weapon that launches them (<see cref="VehicleShells"/>, <see cref="StationTick.Crowd(Vector3, float, float)"/>),
/// through the tests' own salvo weapon (<see cref="TestSalvo"/>): whom it is given for a crowd, what a burst does to whoever is near, shells through a save.
/// </summary>
public class ShellTests
{
    [Fact]
    public void EveryShellOfASalvoLeavesFromAMouthAndOnAPathOfItsOwn()
    {
        Vector3[] mouths = [.. Enumerable.Range(0, 10).Select(i => new Vector3(i * 2 - 9, 0, 0))];
        using var range = new Scene([Salvo(Salvoes with { Tubes = 10, Mouths = mouths }, Nearest.Instance)], z: 800);
        Crowd(range, 800);
        range.Load(20);
        var launches = new Dictionary<int, (float From, Vector3 Velocity)>();
        for (int i = 0; i < 600 && launches.Count < 10; i++)
        {
            range.Sim.Run(1);
            foreach (var s in range.Sim.Vehicles.Shells.Flying) launches.TryAdd(s.Id, (s.Position.X - s.Velocity.X * s.Age, s.Velocity));
        }

        Assert.Equal(10, launches.Values.Select(l => l.Velocity).Distinct().Count());
        float[] from = [.. launches.Values.Select(l => l.From).Order()];
        for (int k = 1; k < from.Length; k++) Assert.Equal(2, from[k] - from[k - 1], 0.5f);
    }

    [Fact]
    public void AFriendInTheBurstKeepsTheSalvoBack()
    {
        using var range = new Scene([RocketStation], z: 800);
        Crowd(range, 800);
        range.Sim.AddCharacter(0, 840, player: true);
        range.Load(10);

        range.Sim.RunSeconds(5);

        Assert.Equal(Salvoes.Tubes, Rockets(range).Memory[TestSalvo.Loaded]);
        Assert.Equal(0, Rockets(range).Shots);
    }

    /// <summary>
    /// A gun and a weapon that claims only crowds, worked by one operator: a lone hostile is the gun's, a crowd both's, and one out of the gun's
    /// reach still the other's.
    /// </summary>
    [Theory]
    [InlineData(Ahead, false, true, false)]
    [InlineData(700, true, true, true)]
    [InlineData(1200, true, false, true)]
    public void AGunAndAWeaponForCrowdsShareATargetWithoutStarvingEachOther(float z, bool crowd, bool gun, bool rockets)
    {
        using var range = new Scene([Salvo(Salvoes, null), GameGun], z: z);
        if (crowd) Crowd(range, z);
        range.Load(20);

        range.Sim.RunSeconds(4);

        Assert.Equal((gun, rockets), (Shots(range, "gun") > 0, Rockets(range).Shots > 0));
        if (gun && rockets) Assert.Equal(range.Station("gun").Target, range.Station("rockets").Target);
    }

    /// <summary>
    /// A scene with a salvo of shells in the air.
    /// </summary>
    static Scene InFlight()
    {
        var range = new Scene([RocketStation], z: 1200);
        Crowd(range, 1200);
        range.Load(10);
        for (int i = 0; i < 300 && range.Sim.Vehicles.Shells.Count < 2; i++) range.Sim.Run(1);

        Assert.True(range.Sim.Vehicles.Shells.Count >= 2);
        return range;
    }

    [Fact]
    public void ShellsInFlightGoThroughASaveAndFlyOnAsBefore()
    {
        byte[] save;
        Vector3[] later;
        using (var before = InFlight())
        {
            save = before.Sim.Save();
            before.Sim.Run(20);
            later = [.. before.Sim.Vehicles.Shells.Flying.Select(s => s.Position)];
        }

        using var after = new Scene([RocketStation], z: 1200, save: save);
        Crowd(after, 1200);
        after.Sim.Run(20);

        Assert.NotEmpty(later);
        Assert.Equal(later, after.Sim.Vehicles.Shells.Flying.Take(later.Length).Select(s => s.Position));
    }

    [Fact]
    public void AShellNoWeaponNamesAnyMoreIsDroppedOnLoad()
    {
        byte[] save;
        int flying;
        using (var before = InFlight())
        {
            flying = before.Sim.Vehicles.Shells.Count;
            save = before.Sim.Save();
        }

        var file = JsonNode.Parse(save)!;
        file["Shells"]![0]!["Definition"] = "gone-rocket";

        using var after = new Scene([RocketStation], z: 1200, save: System.Text.Encoding.UTF8.GetBytes(file.ToJsonString()));
        Assert.Equal(flying - 1, after.Sim.Vehicles.Shells.Count);
    }

    [Fact]
    public void ABurstHurtsEveryoneWithinItsReachLessFurtherOutAndNobodyBeyond()
    {
        using var range = new Scene([RocketStation], z: 3000);
        var point = new Vector3(500, 0, 500);
        float reach = Rocket.Blast.Reach;
        float[] distances = [reach * Rocket.Blast.Core, reach * 0.5f, reach * 0.75f, reach * 0.95f, reach * 1.2f];
        // Two of the player's own: a burst spares no side.
        var people = distances.Select((d, i) => range.Sim.AddCharacter(point.X + d, point.Z, player: i % 2 == 0)).ToArray();
        List<(int Slot, float Share)> struck = [];

        range.Sim.InTick(world => struck = range.Sim.Vehicles.Burst(world, Rocket.Blast, point with { Y = range.Sim.Walk.GroundHeight(point.X, point.Z) }, -1, 1));

        float[] shares = [.. people.Select(id =>
        {
            Assert.True(range.Sim.World.Characters.TryResolveNext(id, out int slot));
            return struck.Find(s => s.Slot == slot).Share;
        })];
        for (int k = 1; k < 4; k++) Assert.True(shares[k] < shares[k - 1], $"{shares[k]} at {distances[k]} is not under {shares[k - 1]}");
        Assert.True(shares[3] > 0);
        Assert.Equal(0, shares[4]);
    }

    [Fact]
    public void ABystanderIsThrownAwayFromTheBurstAndUpTheHarderTheNearer()
    {
        using var range = new Scene([RocketStation], z: 3000);
        var blasts = new VehicleBlasts(null, RngPurpose.Spawn);
        var blast = Rocket.Blast;
        var point = new Vector3(500, SimWorld.Ground, 500);
        float[] distances = [blast.Reach * 0.2f, blast.Reach * 0.5f, blast.Reach * 0.9f];

        var throws = distances.Select(d =>
        {
            var at = point + new Vector3(d * 0.6f, 0, -d * 0.8f);
            var speed = blasts.Thrown(range.Sim.World, 7, at, point, blast, blast.Share(d));
            Assert.True(Vector3.Dot(speed with { Y = 0 }, (at - point) with { Y = 0 }) > 0 && speed.Y > 0);
            return speed.Length();
        }).ToArray();

        Assert.True(throws[0] > throws[1] && throws[1] > throws[2]);
    }
}
