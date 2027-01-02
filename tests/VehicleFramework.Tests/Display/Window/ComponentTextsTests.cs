using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A component's tooltip: the vehicles it fits in whole names and at most three rows, and its figures in the units and by the clock the player goes by.
/// </summary>
public class ComponentTextsTests
{
    [Fact]
    public void ManyVehiclesWrapWholeAndStopAtThreeRows()
    {
        string[] names = [.. Enumerable.Range(0, 12).Select(i => $"Vehicle{i:00}")];
        var some = ComponentTexts.Rows("Fits:", names[..6]);
        Assert.True(some.Count > 1);
        Assert.Equal("Fits: " + string.Join(", ", names[..6]), string.Join(" ", some));

        var all = ComponentTexts.Rows("Fits:", [.. names, .. names.Select(n => n + "b")]);
        Assert.Equal(3, all.Count);
        Assert.EndsWith("…", all[^1]);
        Assert.All(all, row => Assert.True(row.Length <= 80));
    }

    /// <summary>
    /// A wait is told in the game's hours: 20 kWh with up to 60 kW take a third of an hour of the speeds, 11 of the clock's.
    /// </summary>
    [Fact]
    public void ABatteryTellsHowLongItTakesToChargeByTheGamesClock()
    {
        var battery = new ComponentDefinition("b") { Kind = "battery", Battery = 20, ChargeRate = 60 };
        Assert.Contains(("Full charge", "11 in-game hours at best"), ComponentTexts.Figures(battery));
    }

    /// <summary>
    /// A speed is told in the player's unit, as the vehicle's window tells it, never in one of the text's own.
    /// </summary>
    [Fact]
    public void AGearboxsMaxSpeedIsToldAsTheGameTellsSpeeds()
    {
        var before = VehicleFramework.Texts.Speed;
        try
        {
            VehicleFramework.Texts.Speed = speed => $"{speed} leagues";
            var gearbox = new ComponentDefinition("b") { Kind = "gearbox", Gearing = new Gearing { TopSpeed = 250 } };
            Assert.Contains(ComponentTexts.Figures(gearbox), f => f.Value == "250 leagues");
        }
        finally
        {
            VehicleFramework.Texts.Speed = before;
        }
    }

    [Fact]
    public void EachAmmunitionOfAPartsWeaponsIsToldOnce()
    {
        static WeaponStationDefinition Station(string id, params string[] ammo) =>
            new(id, default, 0) { Places = [new WeaponPlace(default) { Weapon = GunWeapon.Of(new GunDefinition()) with { Ammo = ammo } }] };
        var launcher = new ComponentDefinition("l") { Kind = "pod", Weapons = [Station("a", "can", "crate"), Station("b", "crate", "belt")] };
        Assert.Equal(["can", "crate", "belt"], ComponentTexts.Ammo(launcher));

        var turret = new ComponentDefinition("t") { Kind = "turret", Weapon = TurretWeapon.Of("harpoon") with { Ammo = [TurretWeapon.HeavyBolts] } };
        Assert.Equal([TurretWeapon.HeavyBolts], ComponentTexts.Ammo(turret));
    }
}
