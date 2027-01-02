using System.Numerics;
using Meitou.Data.Gameplay.Combat;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// A vehicle's ammo store as its definition has it (<see cref="VehicleDefinition.AmmoGrid"/>): there exactly while something with weapon stations
/// (or room of its own) is fitted, and one grid however many bring room; and which items are ammunition (<see cref="VehicleAmmo.Kinds"/>).
/// </summary>
public class AmmoStoreTests
{
    static readonly WeaponDefinition Gun = GunWeapon.Of(new GunDefinition { Ammo = ["test-can", "test-crate"] });
    static readonly WeaponStationDefinition BuiltIn = new("fixed", Vector3.Zero, 0) { Places = [new WeaponPlace(Vector3.Zero) { Weapon = Gun }] };

    static ComponentDefinition Mount(string id, AmmoStoreDefinition? store) => TestVehicles.Component(id, "mount") with
    {
        Seats = [TestVehicles.Passenger(id)],
        Slots = [TestVehicles.Slot("gun", "gun")],
        Weapons = [WeaponStationDefinition.Mount("gun", "gun", Vector3.Zero, 0, WeaponOperator.Seat(0))],
        AmmoStore = store,
    };

    static readonly ComponentDefinition Pedestal = Mount("pedestal", new AmmoStoreDefinition(4, 4));
    static readonly ComponentDefinition Arm = Mount("arm", new AmmoStoreDefinition(8, 8));
    static readonly ComponentDefinition Plain = Mount("plain", null);
    static readonly ComponentDefinition Bench = TestVehicles.Component("bench", "mount") with { Seats = [TestVehicles.Passenger("bench")] };
    static readonly ComponentDefinition Rack = TestVehicles.Component("rack", "mount") with { AmmoStore = new AmmoStoreDefinition(6, 2) };

    /// <summary>
    /// The test car with two mount slots and no weapons of its own.
    /// </summary>
    static VehicleDefinition Car() => TestVehicles.Car() with { Slots = [TestVehicles.Slot("a", "mount"), TestVehicles.Slot("b", "mount")] };

    static AmmoStoreDefinition? Store(VehicleDefinition d, params ComponentDefinition[] parts) =>
        d.WithInstalled(parts.Select((part, i) => (Slot: d.Slots[i].Id, part)).ToDictionary(p => p.Slot, p => p.part)).AmmoGrid;

    [Fact]
    public void AVehicleHasAStoreExactlyWhileSomethingBringsWeaponStationsOrRoom()
    {
        Assert.Null(Store(Car()));
        Assert.Null(Store(Car(), Bench));

        Assert.Equal(Pedestal.AmmoStore, Store(Car(), Pedestal));
        Assert.Equal(Rack.AmmoStore, Store(Car(), Rack));
        Assert.NotNull(Store(Car(), Plain));
        Assert.NotNull(Store(Car() with { Weapons = [BuiltIn] }));
    }

    /// <summary>
    /// Side by side they would be wider than a screen, and what lay in one's room has to lie in the whole.
    /// </summary>
    [Fact]
    public void SeveralStoresAreOneGridThatHoldsWhatEachDid()
    {
        var chassis = Car() with { AmmoStore = new AmmoStoreDefinition(6, 3), Weapons = [BuiltIn] };

        Assert.Equal(new AmmoStoreDefinition(8, 12), Store(Car(), Pedestal, Arm));
        Assert.Equal(new AmmoStoreDefinition(8, 13), Store(chassis, Arm, Rack));
    }

    [Fact]
    public void AmmunitionIsWhatAWeaponUsesAndWhatTheGamesCrossbowsLoad()
    {
        var gunPart = TestVehicles.Component("gun-part", "gun") with { Weapon = GunWeapon.Of(new GunDefinition { Ammo = ["test-belt"] }) };
        // A crossbow of one kind, one that loads a list (a data mod's), and one of infinite ammunition.
        var crossbows = new[]
        {
            new CrossbowData { StringId = "test-bow", AmmoId = "test-bolts" },
            new CrossbowData { StringId = "test-bow-2", AmmoId = "test-bolts", Ammo = [new AmmoData { StringId = "test-bolts" }, new AmmoData { StringId = "test-quarrels" }] },
            new CrossbowData { StringId = "test-bow-magic" },
        };

        var kinds = VehicleAmmo.Kinds([Car() with { Weapons = [BuiltIn] }], [gunPart, Bench, Rack], crossbows);

        Assert.Equal(["test-belt", "test-bolts", "test-can", "test-crate", "test-quarrels"], kinds.Order(StringComparer.Ordinal));
    }
}
