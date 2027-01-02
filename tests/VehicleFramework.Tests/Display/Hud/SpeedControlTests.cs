using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Tests.Definitions;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// When the interface asks for the characters' speeds or the vehicles' own (<see cref="SpeedControl"/>).
/// </summary>
public class SpeedControlTests
{
    static WorldSnapshot World(bool characters, int vehicles = 1)
    {
        var car = new VehicleSnapshot(new VehicleId(1), TestVehicles.Car(), Vector3.Zero, Quaternion.Identity, [], [CharacterId.None, CharacterId.None]);
        return new WorldSnapshot(1, []) { Extras = [new VehicleViews([.. Enumerable.Repeat(car, vehicles)]) { CharacterSpeeds = characters }] };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWorldIsAskedOnceOnEntryAndOnlyWhereItDiffers(bool toolbar)
    {
        var control = new SpeedControl();
        Assert.Null(control.Ask(1, World(characters: !toolbar), toolbar));

        // A load of one that differs; it still does in the next frames: another player's interface may have set it back.
        Assert.Equal(!toolbar, control.Ask(2, World(characters: toolbar), toolbar));
        for (int frame = 0; frame < 3; frame++) Assert.Null(control.Ask(2, World(characters: toolbar), toolbar));
    }

    [Fact]
    public void AToolbarShownOrHiddenAsksAgain()
    {
        var control = new SpeedControl();
        Assert.Null(control.Ask(1, World(characters: false), toolbar: true));
        Assert.True(control.Ask(1, World(characters: false), toolbar: false));

        // Shown again before the snapshot tells of the first: what is asked last must hold.
        Assert.False(control.Ask(1, World(characters: false), toolbar: true));
        Assert.Null(control.Ask(1, World(characters: true), toolbar: true));
    }

    [Fact]
    public void NothingIsAskedOfAWorldUntilItHasVehicles()
    {
        var control = new SpeedControl();
        Assert.Null(control.Ask(1, new WorldSnapshot(0, []), toolbar: false));
        Assert.Null(control.Ask(1, World(characters: false, vehicles: 0), toolbar: false));
        Assert.True(control.Ask(1, World(characters: false), toolbar: false));
    }
}
