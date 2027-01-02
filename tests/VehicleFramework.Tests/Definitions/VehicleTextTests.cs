namespace VehicleFramework.Tests.Definitions;

public class VehicleTextTests
{
    /// <summary>
    /// A mod's texts go through its own translation, one it lacks stays English, and nothing is never given to it (gettext answers that with the
    /// catalogue's header).
    /// </summary>
    [Fact]
    public void TextsGoThroughTheModsTranslationWhereItHasOne()
    {
        var car = TestVehicles.Car() with
        {
            Seats = [TestVehicles.Driver(), TestVehicles.Passenger("Gunner"), TestVehicles.Passenger()],
            Translate = s => s switch { "Gunner" => "Schuetze", "" => "Project-Id-Version", _ => "" },
        };

        Assert.Equal(("Schuetze", "Roof", ""), (car.Text("Gunner"), car.Text("Roof"), car.Text("")));
        Assert.Equal(("Schuetze", "Seat 3"), (car.SeatName(1), car.SeatName(2)));
        Assert.Equal("Gunner", (car with { Translate = null }).Text("Gunner"));
    }
}
