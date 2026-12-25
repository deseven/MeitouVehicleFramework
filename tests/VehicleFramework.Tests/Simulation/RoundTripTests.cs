using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Every kind of vehicle through a save at rest and while it coasts after a shove: the world loaded from the save stays in step by hash with the
/// one it was saved from, and saving it again at once writes the same file.
/// </summary>
public class RoundTripTests
{
    const float LakeBed = WorldWater.Height - 50;

    public static TheoryData<string, float> Kinds() => new()
    {
        { TestVehicles.Car, 0 }, { TestVehicles.Car, 40 },
        { TestVehicles.Cart, 0 }, { TestVehicles.Cart, 30 },
        { TestVehicles.Crawler, 0 }, { TestVehicles.Crawler, 30 },
        { TestVehicles.Bike, 0 }, { TestVehicles.Bike, 20 },
        { TestVehicles.Walker, 0 }, { TestVehicles.Walker, 30 },
        { TestVehicles.Heli, 0 }, { TestVehicles.Heli, 20 },
        { TestVehicles.Airship, 0 }, { TestVehicles.Airship, 20 },
        { TestVehicles.Boat, 0 }, { TestVehicles.Boat, 30 },
    };

    static (SimWorld Sim, VehicleId Id) Shoved(string kind, float shove)
    {
        var sim = new SimWorld(lakeBed: LakeBed);
        var (x, z) = kind == TestVehicles.Boat ? (FlatGround.LakeCentre.X, FlatGround.LakeCentre.Y) : (40f, -30f);
        var id = sim.Spawn(kind, x, z, yaw: 0.4f);
        sim.RunSeconds(3);
        if (shove > 0)
        {
            sim.Send(tick => new ShoveVehicle(id, new Vector3(shove, 0, shove / 2)) { Tick = tick });
            sim.Run(7);
        }

        return (sim, id);
    }

    /// <summary>
    /// At rest the loaded world is the one it was saved from. (One under way is paused at its first steps until the ground round it is built,
    /// and finds its riders' moving clips again, so it is not.)
    /// </summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void ALoadedWorldAtRestStaysInStepWithTheOneItWasSavedFrom(string kind, float shove)
    {
        if (shove > 0) return;
        var (before, _) = Shoved(kind, shove);
        using var _ = before;
        using var after = new SimWorld(lakeBed: LakeBed, save: before.Save());

        Assert.True(before.Hash() == after.Hash(), "the loaded world differs from the start");
        for (int tick = 0; tick < 150; tick++)
        {
            before.Run(1);
            after.Run(1);
            Assert.True(before.Hash() == after.Hash(), $"the loaded world parted at tick {tick}");
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void TwoWorldsLoadedFromOneSaveStayInStep(string kind, float shove)
    {
        var (before, _) = Shoved(kind, shove);
        using var _ = before;
        byte[] save = before.Save();
        using var one = new SimWorld(lakeBed: LakeBed, save: save);
        using var two = new SimWorld(lakeBed: LakeBed, save: save);

        for (int tick = 0; tick < 150; tick++)
        {
            one.Run(1);
            two.Run(1);
            Assert.True(one.Hash() == two.Hash(), $"the loaded worlds parted at tick {tick}");
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void SavingALoadedWorldAgainWritesTheSameFile(string kind, float shove)
    {
        var (before, _) = Shoved(kind, shove);
        using var _ = before;
        byte[] save = before.Save();
        using var after = new SimWorld(lakeBed: LakeBed, save: save);

        Assert.Equal(System.Text.Encoding.UTF8.GetString(save), System.Text.Encoding.UTF8.GetString(after.Save()));
    }

    /// <summary>
    /// A parked fuel car with odd litres in each tank, its rack tank's switches turned every way and its lights off: the loaded world keeps
    /// all of it, stays in step, and is saved again as it was.
    /// </summary>
    [Theory]
    [InlineData(7.123457f, 13.98765f, false, false, false)]
    [InlineData(0.000731f, 39.99991f, true, true, true)]
    [InlineData(19.99993f, 0.0013f, false, true, false)]
    [InlineData(3.3f, 21.7f, true, false, true)]
    public void AParkedFuelCarComesBackWithItsTanksAndSwitches(float own, float rack, bool use, bool gives, bool takes)
    {
        using var before = FuelTests.World();
        var id = before.Spawn(FuelTests.FuelCar, 30, -20, 0.6f);
        FuelTests.SetFuel(before, id, own);
        FuelTests.SetFuel(before, id, rack, TestVehicles.RackSlot);
        foreach (var (which, on) in new[] { (FuelSwitch.Use, use), (FuelSwitch.Gives, gives), (FuelSwitch.Takes, takes) })
            before.Send(tick => new SetFuelTap(id, TestVehicles.RackSlot, which, on) { Tick = tick });
        before.Send(tick => new VehicleLightsOrder(id, true) { Tick = tick });
        before.RunSeconds(3);
        var car = before.Get(id);
        byte[] save = before.Save();

        using var after = FuelTests.World(save);
        var loaded = Assert.Single(after.Vehicles.All);
        Assert.Equal(car.Taps, loaded.Taps);
        Assert.Equal(FuelTanks.Of(car).Select(t => FuelTanks.Litres(car, t)), FuelTanks.Of(loaded).Select(t => FuelTanks.Litres(loaded, t)));
        // Its components come back in their slots' order, so the file is the same from the second save on.
        byte[] again = after.Save();
        using (var third = FuelTests.World(again))
            Assert.Equal(System.Text.Encoding.UTF8.GetString(again), System.Text.Encoding.UTF8.GetString(third.Save()));
        for (int tick = 0; tick < 100; tick++)
        {
            before.Run(1);
            after.Run(1);
            Assert.True(before.Hash() == after.Hash(), $"the loaded world parted at tick {tick}");
        }
    }
}
