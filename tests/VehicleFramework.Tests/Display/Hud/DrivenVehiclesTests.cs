using VehicleFramework.Tests.Definitions;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// Whose vehicles the HUD's docks are about (<see cref="VehicleFramework.Display.DrivenVehicles"/>).
/// </summary>
public class DrivenVehiclesTests
{
    static string[] Pilots(DrivenScene scene) => [.. scene.Driven.Select(d => $"{d.Pilot.Name} in {d.Vehicle.Id.Value}")];

    [Fact]
    public void OnlyWhoIsSelectedAndDrivesBringsAVehicle()
    {
        var scene = new DrivenScene();
        var car = scene.Park(TestVehicles.Car());
        scene.Seat("Driver", car, 0, selected: false);
        scene.Seat("Passenger", car, 1);
        scene.Seat("Down", scene.Park(TestVehicles.Car(), v => v with { Passive = [true, false] }), 0);
        scene.Seat("Wrecked", scene.Park(TestVehicles.Car(), v => v with { Destroyed = true }), 0);
        Assert.Empty(scene.Driven);

        scene.Seat("Second driver", scene.Park(TestVehicles.Car()), 0);
        Assert.Equal(["Second driver in 4"], Pilots(scene));
    }

    [Fact]
    public void ATeamBringsItsVehicleOnceWithTheFirstOfThemWhoCanDrive()
    {
        var scene = new DrivenScene();
        var cart = scene.Park(DrivenScene.TeamCart);
        scene.Seat("On the bench", cart, 2);
        scene.Seat("Right", cart, 1);
        scene.Seat("Left", cart, 0);
        Assert.Equal(["Right in 1"], Pilots(scene));

        var tired = new DrivenScene();
        cart = tired.Park(DrivenScene.TeamCart, v => v with { Passive = [true, false, false] });
        tired.Seat("Left", cart, 0);
        tired.Seat("Right", cart, 1);
        Assert.Equal(["Right in 1"], Pilots(tired));
    }
}
