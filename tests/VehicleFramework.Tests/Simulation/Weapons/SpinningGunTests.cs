using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.WeaponScenes;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The gun at rates past the tick and with a spinning barrel (<see cref="GunDefinition.SpinUp"/>): every shot owed in a tick goes, each with its round;
/// it fires only once spun up, spins down once it has nothing to bear on, and keeps its spin through a save.
/// </summary>
public class SpinningGunTests
{
    /// <summary>
    /// The memory's number of a gun's spin.
    /// </summary>
    const int SpinNumber = 2;

    static readonly GunDefinition Gatling = Gun with { Interval = 0.01f, SpinUp = 1.5f, SpinDown = 2 };

    /// <summary>
    /// Steps <paramref name="range"/> until its station "gun" fires; the ticks that took.
    /// </summary>
    static int UntilFirst(Scene range, int most = 300)
    {
        for (int ticks = 1; ticks <= most; ticks++)
        {
            range.Sim.Run(1);
            if (range.Station("gun").Weapons[0].Shots > 0) return ticks;
        }

        throw new InvalidOperationException("the gun never fired");
    }

    [Fact]
    public void AGunFasterThanTheTickFiresEveryShotItOwesEachWithItsRound()
    {
        using var range = new Scene([Mount("gun", Pintled(Gun with { Interval = 0.01f }), WeaponOperator.Seat(Passenger))]);
        range.Load(1000);
        UntilFirst(range);
        int before = range.Station("gun").Weapons[0].Shots;

        range.Sim.Run(30);

        int shots = range.Station("gun").Weapons[0].Shots;
        Assert.InRange(shots - before, 98, 102);
        Assert.Equal(1000 - shots, VehicleAmmo.Count(range.V.AmmoStore, Gun.Ammo));
    }

    [Fact]
    public void ASpinningGunFiresItsSpinUpLaterThanOneThatDoesNotSpin()
    {
        int First(GunDefinition gun)
        {
            using var range = new Scene([Mount("gun", Pintled(gun), WeaponOperator.Seat(Passenger))]);
            range.Load(1000);
            return UntilFirst(range);
        }

        int late = First(Gatling) - First(Gatling with { SpinUp = 0, SpinDown = 0 });

        Assert.InRange(late, Gatling.SpinUp * 30 - 3, Gatling.SpinUp * 30 + 3);
    }

    [Fact]
    public void ASpinningGunSpinsDownOverItsTimeOnceItHasNothingToBearOn()
    {
        using var range = new Scene([Mount("gun", Pintled(Gatling), WeaponOperator.Seat(Passenger))]);
        range.Load(1000);
        UntilFirst(range);
        Assert.Equal(1, range.Station("gun").Weapons[0].Memory[SpinNumber]);

        range.Move(range.Target, 0, 5000);
        range.Sim.RunSeconds(Gatling.SpinDown / 2);
        float half = range.Station("gun").Weapons[0].Memory[SpinNumber];
        int shots = range.Station("gun").Weapons[0].Shots;
        range.Sim.RunSeconds(Gatling.SpinDown / 2 + 0.1f);

        Assert.InRange(half, 0.4f, 0.6f);
        Assert.Equal(0, range.Station("gun").Weapons[0].Memory[SpinNumber]);
        Assert.Equal(shots, range.Station("gun").Weapons[0].Shots);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGunLooksLikeFiringFromItsFirstShotToItsLastAndNotWhenJustInstalled(bool spins)
    {
        var weapon = Pintled(spins ? Gatling : Gun);
        using var range = new Scene([Mount("gun", weapon, WeaponOperator.Seat(Passenger))]);
        bool Firing() => weapon.Behaviour.Look(range.Station("gun").Weapons[0].Memory).Firing;

        Assert.False(weapon.Behaviour.Look(new float[weapon.Memory]).Firing);
        range.Sim.RunSeconds(1);
        Assert.False(Firing(), "it has no rounds");

        range.Load(1000);
        UntilFirst(range);
        for (int tick = 0; tick < 90; tick++, range.Sim.Run(1)) Assert.True(Firing(), $"{tick} ticks after its first shot");

        range.Move(range.Target, 0, 5000);
        range.Sim.RunSeconds(Gun.Interval + 0.5f);
        Assert.False(Firing(), "it has nothing to shoot at");
    }

    [Fact]
    public void ASaveKeepsASpinHalfUpAndTheLoadedGunOpensFireWhenTheSavedOneWould()
    {
        var station = Mount("gun", Pintled(Gatling), WeaponOperator.Seat(Passenger));
        byte[] save;
        float spin;
        int rest;
        using (var before = new Scene([station]))
        {
            before.Load(1000);
            before.Sim.RunSeconds(1);
            spin = before.Station("gun").Weapons[0].Memory[SpinNumber];
            Assert.InRange(spin, 0.1f, 0.9f);
            save = before.Sim.Save();
            rest = UntilFirst(before);
        }

        using var after = new Scene([station], save: save);
        Assert.Equal(spin, after.Station("gun").Weapons[0].Memory[SpinNumber]);
        Assert.Equal(rest, UntilFirst(after));
    }
}
