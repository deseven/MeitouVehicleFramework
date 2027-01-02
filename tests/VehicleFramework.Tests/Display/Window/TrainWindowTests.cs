using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// What the vehicle's window tells of one that tows or is towed: what goes with what, what it is coupled to, whose electricity it is on, and no figures
/// of a drive or of seats it has not.
/// </summary>
public class TrainWindowTests
{
    static readonly VehicleId s_lorry = new(2), s_wagon = new(3), s_cart = new(4);

    /// <summary>
    /// Two wagons behind a lorry; each has lamps, and the last is as <paramref name="last"/> says.
    /// </summary>
    static (VehicleSnapshot Lorry, VehicleSnapshot Wagon, VehicleSnapshot Cart) Train(VehicleDefinition? last = null)
    {
        static VehicleSnapshot Of(VehicleId id, string name, VehicleDefinition d, VehicleId ahead, VehicleId behind) =>
            WindowScene.Snapshot(d with { Name = name, Lights = TestVehicles.PoweredDefinition.Lights }) with { Id = id, Coupling = new(ahead, behind, s_lorry) };
        return (Of(s_lorry, "Lorry", TestTrailers.LorryDefinition, VehicleId.None, s_wagon), Of(s_wagon, "Wagon", TestTrailers.WagonDefinition, s_lorry, s_cart),
            Of(s_cart, "Cart", last ?? TestTrailers.TrailerDefinition, s_wagon, VehicleId.None));
    }

    static string? Value((string Name, string Value)[] rows, string name) => rows.Where(r => r.Name == name).Select(r => r.Value).SingleOrDefault();

    [Theory, InlineData(CouplingSize.Light), InlineData(CouplingSize.Medium), InlineData(CouplingSize.Heavy)]
    public void WhatItSaysGoesWithAHitchOrADrawbarIsWhatDoes(CouplingSize size)
    {
        var hitch = new HitchDefinition(default) { Size = size };
        var drawbar = TestTrailers.TrailerDefinition.Drawbar! with { Size = size };
        var rows = WindowScene.Rows(WindowScene.Snapshot(WindowScene.Unarmed with { Hitch = hitch, Drawbar = drawbar }), VehicleTab.Overview);
        foreach (string coupling in new[] { "Hitch", "Drawbar" })
        {
            Assert.StartsWith(size.ToString(), Value(rows, coupling), StringComparison.Ordinal);
            string told = Value(rows, coupling)!.Split('(')[1];
            foreach (var other in Enum.GetValues<CouplingSize>())
                Assert.Equal(coupling == "Hitch" ? hitch.Takes(drawbar with { Size = other }) : (hitch with { Size = other }).Takes(drawbar),
                    told.Contains("any", StringComparison.Ordinal) || told.Contains(other.ToString(), StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void EachTellsTheOneAheadOfItAndTheOneBehind()
    {
        var (lorry, wagon, cart) = Train();
        (string? Ahead, string? Behind) Told(VehicleSnapshot v)
        {
            var rows = WindowScene.Rows(v, VehicleTab.Overview, cart, wagon, lorry);
            return (Value(rows, "Towed by"), Value(rows, "Tows"));
        }

        Assert.Equal((null, "Wagon"), Told(lorry));
        Assert.Equal(("Lorry", "Cart"), Told(wagon));
        Assert.Equal(("Wagon", null), Told(cart));
        Assert.Equal((null, null), Told(cart with { Coupling = new(VehicleId.None, VehicleId.None, s_cart) }));
    }

    [Fact]
    public void ATrailersFiguresAreWithoutADriveAndWithoutTheSeatsItHasNot()
    {
        var (lorry, wagon, cart) = Train();
        string[] Names(VehicleSnapshot v) => [.. WindowScene.Rows(v, VehicleTab.Overview).Select(r => r.Name)];
        Assert.Equal(["RPM", "Seats"], Names(lorry).Intersect(["RPM", "Seats"]));
        Assert.Equal(["Seats"], Names(wagon).Intersect(["RPM", "Seats"]));
        Assert.Empty(Names(cart).Intersect(["RPM", "Seats"]));
        Assert.DoesNotContain(VehicleTab.Drive, VehicleTabs.Of(cart));
    }

    /// <summary>
    /// The whole train is one system, but for the batteries a towed one's own drive runs on.
    /// </summary>
    [Fact]
    public void ATowedOneTellsWhoseElectricityItIsOn()
    {
        var (lorry, wagon, cart) = Train();
        string? Shared(VehicleSnapshot v) => Value(WindowScene.Rows(v, VehicleTab.Electricity, lorry, wagon), "Shared with");
        Assert.Equal([null, "Lorry", "Lorry"], new[] { lorry, wagon, cart }.Select(Shared));
        Assert.Equal("12", Value(WindowScene.Rows(cart with { ElectricLoad = 12 }, VehicleTab.Electricity, lorry), "In use"));

        var electric = Train(TestDrives.ElectricCar.Stocked with { Drawbar = TestTrailers.TowableDefinition.Drawbar }).Cart;
        Assert.Null(Shared(electric));
        Assert.Equal("Lorry", Shared(electric with { Dry = true }));
        Assert.Null(Shared(electric with { Dry = true, Coupling = new(VehicleId.None, VehicleId.None, s_cart) }));
    }

    [Fact]
    public void TheRowsHaveRoomOnTheirPage()
    {
        var v = WindowScene.Snapshot(WindowScene.Armed with { Hitch = new HitchDefinition(default), Drawbar = TestTrailers.WagonDefinition.Drawbar }) with
        {
            Load = 500, Coupling = new(s_lorry, s_wagon, s_lorry),
        };
        var (lorry, wagon, _) = Train();
        Assert.Equal(["Lorry", "Wagon"], WindowScene.Rows(v, VehicleTab.Overview, lorry, wagon).Where(r => r.Name is "Towed by" or "Tows").Select(r => r.Value).Order());
        VehicleTabsTests.StaysInItsPageAndApart(WindowScene.Draw(v, VehicleTab.Overview, lorry, wagon).Bindings, VehicleWindowLayout.FiguresPage);
    }
}
