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
    public void APartsFiguresAreItsPowerSeatsTurretsStorageThenTheModsDetails()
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
            Seats = [new SeatDefinition(default), new SeatDefinition(default) { Turret = new TurretSeat("t", default, 0) }],
        };
        Assert.Equal(["1", "1", "4 x 6"], ComponentTexts.Figures(gun).Select(f => f.Value));
        Assert.Empty(ComponentTexts.Figures(new ComponentDefinition("plain") { Kind = "cover" }));
    }
}
