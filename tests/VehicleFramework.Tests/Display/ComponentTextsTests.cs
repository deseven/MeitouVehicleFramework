using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The rows a component's tooltip names its vehicles in: every name in order, none split, at most three rows.
/// </summary>
public class ComponentTextsTests
{
    [Fact]
    public void AFewVehiclesFitOneRow()
    {
        Assert.Equal(["Fits: Geep, Puma"], ComponentTexts.Rows("Fits:", ["Geep", "Puma"]));
    }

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

    [Fact]
    public void APartsFiguresAreItsPowerSeatsTurretsStorageAmmoStoreThenTheModsDetails()
    {
        var engine = new ComponentDefinition("e") { Kind = "engine", Watts = 30000, Details = [new("Health", "+20%"), new("Engine power cost", Watts: 30000)] };
        var figures = ComponentTexts.Figures(engine).ToList();
        Assert.Equal(3, figures.Count);
        Assert.Contains("30", figures[0].Value);
        Assert.Equal(("Health", "+20%"), figures[1]);
        Assert.Equal(figures[0].Value, figures[2].Value);

        var gun = new ComponentDefinition("g")
        {
            Kind = "bay", Inventory = new InventoryDefinition(4, 6),
            Seats = [new SeatDefinition(default), new SeatDefinition(default)],
            Slots = [new SlotDefinition("gun") { Kind = "turret" }],
            Weapons = [WeaponStationDefinition.Mount("mount", "gun", default, 0, WeaponOperator.Seat(1))],
        };
        // Its stations bring the default ammo store, or the one it says.
        Assert.Equal(["1", "1", "4 x 6", "4 x 4"], ComponentTexts.Figures(gun).Select(f => f.Value));
        Assert.Equal(("Ammo store", "8 x 6"), ComponentTexts.Figures(gun with { AmmoStore = new AmmoStoreDefinition(8, 6) }).Last());
        Assert.Empty(ComponentTexts.Figures(new ComponentDefinition("plain") { Kind = "cover" }));
    }

    /// <summary>
    /// A wait is told in the game's hours: 20 kWh with up to 60 kW take a third of an hour of the speeds, 11 of the clock's.
    /// </summary>
    [Fact]
    public void AStoresFiguresAreWhatItHoldsAndABatterysHowItChargesToo()
    {
        Assert.Equal([("Water tank", "40 l")], ComponentTexts.Figures(new ComponentDefinition("w") { Kind = "water", Water = 40 }));
        Assert.Equal([("Carbon bunker", "30 kg")], ComponentTexts.Figures(new ComponentDefinition("c") { Kind = "carbon", Carbon = 30 }));
        // A store that starts otherwise than most says so.
        Assert.Equal(3, ComponentTexts.Figures(new ComponentDefinition("r") { Kind = "water", Water = 40, FuelUsed = false, FuelGives = true }).Count());

        var battery = new ComponentDefinition("b") { Kind = "battery", Battery = 20, ChargeRate = 60 };
        Assert.Equal([("Battery", "20 kWh, charges with up to 60"), ("Full charge", "11 in-game hours at best")], ComponentTexts.Figures(battery));
        Assert.Equal([("Battery", "2.5 kWh")], ComponentTexts.Figures(battery with { Battery = 2.5f, ChargeRate = 0 }));
    }

    [Fact]
    public void AnItemThatIsFuelWaterOrCarbonTellsWhatOneHolds()
    {
        Assert.Equal([("-Fuel:", "1 l"), ("-Water:", "10 l"), ("-Carbon:", "2 kg")],
            new[] { ComponentTexts.SupplyLine(Supply.Fuel, 1), ComponentTexts.SupplyLine(Supply.Water, 10), ComponentTexts.SupplyLine(Supply.Carbon, 2) }.Select(l => (l.Label, l.Value)));
    }

    /// <summary>
    /// A part with a weapon built into it tells what that draws, as the weapon's own item would.
    /// </summary>
    [Fact]
    public void ABuiltInWeaponsElectricityIsToldAsATurretsIs()
    {
        var gun = new WeaponDefinition(new TurretWeapon()) { Draw = 2 };
        var pod = new ComponentDefinition("p")
        {
            Kind = "pod", Weapons = [new WeaponStationDefinition("s", default, 0) { Operator = WeaponOperator.Driver, Places = [new WeaponPlace(default) { Weapon = gun }] }],
        };
        Assert.Contains(("Electricity", "2"), ComponentTexts.Figures(pod));
        Assert.Contains(("Electricity", "2"), ComponentTexts.Figures(new ComponentDefinition("t") { Kind = "turret", Weapon = gun }));
        Assert.DoesNotContain(ComponentTexts.Figures(new ComponentDefinition("m") { Kind = "bay" }), f => f.Label == "Electricity");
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
    public void AWeaponsAmmunitionIsItsOwnAndItsStationsBuiltInWeaponsEachOnceAndNoneForBareMounts()
    {
        var turret = new ComponentDefinition("t") { Kind = "turret", Weapon = TurretWeapon.Of("harpoon") with { Ammo = [TurretWeapon.HeavyBolts] } };
        Assert.Equal([TurretWeapon.HeavyBolts], ComponentTexts.Ammo(turret));
        Assert.Empty(ComponentTexts.Ammo(new ComponentDefinition("plain") { Kind = "turret", Weapon = TurretWeapon.Of("harpoon") }));

        var gun = GunWeapon.Of(new GunDefinition { Ammo = ["can", "crate"] });
        var launcher = new ComponentDefinition("l")
        {
            Kind = "pod",
            Weapons =
            [
                new WeaponStationDefinition("a", default, 0) { Places = [new WeaponPlace(default) { Weapon = gun }] },
                new WeaponStationDefinition("b", default, 0) { Places = [new WeaponPlace(default) { Weapon = gun with { Ammo = ["crate", "belt"] } }] },
            ],
        };
        Assert.Equal(["can", "crate", "belt"], ComponentTexts.Ammo(launcher));

        var mount = new ComponentDefinition("m")
        {
            Kind = "bay", Slots = [new SlotDefinition("gun") { Kind = "turret" }],
            Weapons = [WeaponStationDefinition.Mount("mount", "gun", default, 0, WeaponOperator.Driver)],
        };
        Assert.Empty(ComponentTexts.Ammo(mount));
    }
}
