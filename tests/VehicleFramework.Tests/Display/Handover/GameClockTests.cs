using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Tests.Definitions;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// When the interface tells the simulation the game's speed (<see cref="GameClock"/>).
/// </summary>
public class GameClockTests
{
    static WorldSnapshot World(float speed, int vehicles = 1)
    {
        var car = new VehicleSnapshot(new VehicleId(1), TestVehicles.Car(), Vector3.Zero, Quaternion.Identity, [], [CharacterId.None, CharacterId.None]);
        return new WorldSnapshot(1, []) { Extras = [new VehicleViews([.. Enumerable.Repeat(car, vehicles)]) { ClockSpeed = speed }] };
    }

    [Fact]
    public void ItIsToldOnEntryWhereItDiffersAndOnEachChangeOnce()
    {
        var clock = new GameClock();
        Assert.Null(clock.Ask(1, World(1), 1));
        Assert.Equal(3f, clock.Ask(1, World(1), 3));
        for (int frame = 0; frame < 3; frame++) Assert.Null(clock.Ask(1, World(1), 3));
        Assert.Equal(1f, clock.Ask(1, World(3), 1));

        // Another world entered at the speed the game has.
        Assert.Null(clock.Ask(2, World(1), 1));
        Assert.Equal(2f, clock.Ask(3, World(1), 2));
    }

    [Fact]
    public void NothingIsToldWithoutVehiclesOrAtNoSpeed()
    {
        var clock = new GameClock();
        Assert.Null(clock.Ask(1, World(1, vehicles: 0), 3));
        Assert.Null(clock.Ask(1, World(1), 0));
        Assert.Equal(3f, clock.Ask(1, World(1), 3));
    }
}
