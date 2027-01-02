using System.Text.Json.Nodes;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.WeaponScenes;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Stations through a save, also one from before them or of others, and the same on every run; a weapon's recoil is drawing only.
/// </summary>
public class WeaponSaveTests
{
    [Fact]
    public void ASaveKeepsTheStationsAnglesSwitchesNumbersShotsAndTargets()
    {
        byte[] save;
        float[] angles;
        float[] memory;
        int shots;
        using (var before = new Scene([PassengerGun with { Targeting = null }]))
        {
            before.Load(20);
            before.Switch("gun", 0, WeaponSwitch.AtWill, on: false);
            before.Attack(before.Gunner, before.Target);
            before.Sim.RunSeconds(3);
            var station = before.Station("gun");
            (angles, memory, shots) = ([.. station.Angles], [.. station.Weapons[0].Memory], station.Weapons[0].Shots);
            Assert.True(shots > 0);
            Assert.Contains(angles, a => a != 0);
            save = before.Sim.Save();
        }

        using var after = new Scene([PassengerGun with { Targeting = null }], save: save);
        var loaded = after.Station("gun");
        Assert.True(loaded.Weapons[0].Armed);
        Assert.False(loaded.Weapons[0].AtWill);
        Assert.Equal(angles, loaded.Angles);
        Assert.Equal(memory, loaded.Weapons[0].Memory);
        Assert.Equal(shots, loaded.Weapons[0].Shots);

        after.Sim.Run(1);

        Assert.Equal(after.Target, loaded.Ordered);
        Assert.Equal(after.Gunner, after.V.Riders[Passenger]);
    }

    /// <summary>
    /// A save from before there were weapons, or of a vehicle whose stations, weapons or weapons' numbers were others.
    /// </summary>
    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"gun":[0,2,0.1,0.2],"gone":[1,0]}""")]
    [InlineData("""{"gun":[1,2,0.1,0.2,3,5,1,2,3,4]}""")]
    [InlineData("""{"gun":[1,99,0.1]}""")]
    public void ASaveWithoutOrWithOtherStationsLoads(string weapons)
    {
        byte[] save;
        using (var before = new Scene([PassengerGun]))
        {
            before.Sim.RunSeconds(1);
            save = before.Sim.Save();
        }

        var file = JsonNode.Parse(save)!;
        var entry = file["Vehicles"]![0]!.AsObject();
        entry.Remove("Weapons");
        entry.Remove("WeaponTargets");
        if (weapons != "null") entry["Weapons"] = JsonNode.Parse(weapons);
        if (weapons == "{}") entry["WeaponTargets"] = JsonNode.Parse("""{"gun":[1],"gone":[1,2]}""");

        using var after = new Scene([PassengerGun], save: System.Text.Encoding.UTF8.GetBytes(file.ToJsonString()));
        after.Sim.RunSeconds(1);

        var station = after.Station("gun");
        Assert.Single(station.Weapons);
        Assert.Equal(GunWeapon.Of(Gun).Memory, station.Weapons[0].Memory.Length);
        Assert.True(station.Weapons[0] is { Armed: true, AtWill: true, Shots: 0 });
    }

    [Fact]
    public void TwoRunsWithSwitchesAndAGunnersOwnRoundsStayInStep()
    {
        ulong[] Run()
        {
            using var range = new Scene([BeltedGun with { Targeting = null }, FreePair], loads: Passenger);
            range.Arm(range.Gunner, 4);
            range.Load(40);
            var hashes = new List<ulong>();
            void Go()
            {
                range.Sim.RunSeconds(1);
                hashes.Add(range.Sim.Hash());
            }

            Go();
            range.Switch("arm", 0, WeaponSwitch.Armed, on: false);
            range.Switch("arm", 1, WeaponSwitch.AtWill, on: false);
            Go();
            range.Attack(range.Gunner, range.Target);
            Go();
            range.Switch("arm", 0, WeaponSwitch.Armed, on: true);
            Go();
            Assert.Equal(0, Count(Cold(range.Sim, range.Gunner).Inventory));
            Assert.True(Shots(range, "arm", 1) > 0);
            return [.. hashes];
        }

        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void AWorldWhoseGunsRecoilRunsAsOneWhoseGunsDoNot()
    {
        var recoil = new RecoilDefinition { Kick = 0.05f, Push = 2, Tip = 0.05f };
        ulong[] Run(RecoilDefinition? given)
        {
            var gun = Mount("gun", Pintled(Gun with { Interval = 0.05f }) with { Recoil = given }, WeaponOperator.Seat(Passenger));
            using var range = new Scene([gun]);
            range.Load(200);
            var hashes = new List<ulong>();
            for (int i = 0; i < 8; i++)
            {
                range.Sim.RunSeconds(0.5f);
                hashes.Add(range.Sim.Hash());
            }

            Assert.True(range.Station("gun").Weapons[0].Shots > 20);
            return [.. hashes];
        }

        Assert.Equal(Run(null), Run(recoil));
    }
}
