using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

public class VehicleTextTests
{
    [Fact]
    public void TextIsAsWrittenWithoutATranslation()
    {
        Assert.Equal("Cargo box", TestVehicles.Car().Text("Cargo box"));
    }

    [Fact]
    public void TextGoesThroughTheTranslationAndKeepsTheEnglishWhereItHasNone()
    {
        var car = TestVehicles.Car() with { Translate = s => s == "Cargo box" ? "Frachtkiste" : "" };

        Assert.Equal("Frachtkiste", car.Text("Cargo box"));
        Assert.Equal("Roof", car.Text("Roof"));
    }

    [Fact]
    public void AnEmptyTextStaysEmptyWhateverTheTranslationSays()
    {
        var car = TestVehicles.Car() with { Translate = _ => "x" };

        Assert.Equal("", car.Text(""));
    }

    [Fact]
    public void ANamedSeatIsTranslatedThroughTheDefinition()
    {
        var car = TestVehicles.Car() with
        {
            Seats = [TestVehicles.Driver(), TestVehicles.Passenger("Gunner")],
            Translate = s => s == "Gunner" ? "Schuetze" : s,
        };

        Assert.Equal("Schuetze", car.SeatName(1));
    }

    [Fact]
    public void AnUnnamedSeatIsCalledSeatAndItsNumberFromOneInEnglishWithNoModLoaded()
    {
        var car = TestVehicles.Car() with { Translate = _ => "never used for the default" };

        Assert.Equal("Seat 2", car.SeatName(1));
    }
}
