using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The vehicle window's Inventory tab: what an inventory's row says and which one its button opens.
/// </summary>
public class InventoryTabTests
{
    static readonly StoreView s_ammo = new("ammo", true, 6, 8, 21, 184.4f);

    static VehicleSnapshot With(params StoreView[] stores) => WindowScene.Snapshot(WindowScene.Unarmed) with { Stores = stores };

    static StoreView Hold(string key, int taken = 0, float weight = 0) => new(key, false, 10, 10, taken, weight);

    [Fact]
    public void AnInventoryIsNamedAndNumberedOnlyAmongSeveral()
    {
        Assert.Equal(["Storage", "Ammunition"], InventoryTab.Rows(With(Hold("a"), s_ammo)).Select(r => r.Name));
        Assert.Equal(["Storage 1", "Storage 2", "Ammunition"], InventoryTab.Rows(With(Hold("a"), Hold("b"), s_ammo)).Select(r => r.Name));
        Assert.Empty(InventoryTab.Rows(With()));
    }

    [Fact]
    public void ItsButtonOpensItWhileItIsThere()
    {
        var v = With(Hold("a"), Hold("vehicle:1:inventory:2"));
        string action = WindowScene.Draw(v, VehicleTab.Inventory).Bindings.Actions[InventoryTab.Open(1)];

        Assert.Equal("vehicle:1:inventory:2", InventoryTab.Opened(v, action));
        Assert.Null(InventoryTab.Opened(With(Hold("a")), action));
        Assert.Null(InventoryTab.Opened(v, "open:rack"));
    }
}
