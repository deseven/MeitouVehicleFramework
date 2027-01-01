using System.Numerics;
using System.Text;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

public class VehicleSaveTests
{
    static readonly LastingId Rider = new(0xABCDEF);

    static List<(SavedVehicle Vehicle, string? Items)> Read(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return [.. VehicleSave.Read(stream).Vehicles];
    }

    static SavedVehicle Everything() => new("test-heli", new Vector3(10, 20, 30), Quaternion.Normalize(new Quaternion(0.1f, 0.2f, 0.3f, 0.9f)),
        [Rider, LastingId.None], true, 125.5f)
    {
        Components = new Dictionary<string, string> { ["back"] = "test-box", ["tyres"] = "test-mud" },
        ComponentItems = "[]",
        LightsOff = true,
        FlightMode = FlightMode.Hover,
        Flying = true,
        SeatJobs = [LastingId.None, Rider],
        OwnFuel = 12.5f,
        OwnCargo = 150,
        Uses = ["tank"],
        Gives = ["rack"],
        Takes = ["rack", "tank"],
        Weapons = new Dictionary<string, float[]> { ["rack/gun"] = [1, 2, 0.5f, -0.25f, 1, 3, 0.75f] },
        WeaponTargets = new Dictionary<string, ulong[]> { ["rack/gun"] = [Rider.Value, 0] },
        FuelOwed = 0.004f,
        MoreOwed = [-0.002f],
        Boiler = 123.5f,
        KeepSteam = true,
    };

    [Fact]
    public void ARoundTripKeepsEverythingThatIsSaved()
    {
        var saved = Everything();
        using var stream = new MemoryStream();

        VehicleSave.Write(stream, [saved]);
        stream.Position = 0;
        var (read, items) = Assert.Single(VehicleSave.Read(stream).Vehicles);

        Assert.Null(items);
        Assert.Equal(saved.Definition, read.Definition);
        Assert.Equal(saved.Position, read.Position);
        Assert.Equal(saved.Rotation.X, read.Rotation.X, 5);
        Assert.Equal(saved.Rotation.W, read.Rotation.W, 5);
        Assert.Equal(saved.Riders, read.Riders);
        Assert.Equal(saved.SeatJobs, read.SeatJobs);
        Assert.True(read.RampDown);
        Assert.Equal(saved.Damage, read.Damage);
        Assert.Equal(saved.Components, read.Components);
        Assert.Equal(saved.ComponentItems, read.ComponentItems);
        Assert.True(read.LightsOff);
        Assert.Equal(FlightMode.Hover, read.FlightMode);
        Assert.True(read.Flying);
        Assert.Equal((saved.OwnFuel, saved.OwnCargo), (read.OwnFuel, read.OwnCargo));
        Assert.Equal(saved.Uses, read.Uses);
        Assert.Equal(saved.Gives, read.Gives);
        Assert.Equal(saved.Weapons!["rack/gun"], read.Weapons!["rack/gun"]);
        Assert.Equal(saved.WeaponTargets!["rack/gun"], read.WeaponTargets!["rack/gun"]);
        Assert.Equal(saved.Takes, read.Takes);
        Assert.Equal((saved.FuelOwed, saved.Boiler, saved.KeepSteam), (read.FuelOwed, read.Boiler, read.KeepSteam));
        Assert.Equal(saved.MoreOwed, read.MoreOwed);
    }

    /// <summary>
    /// What only some vehicles have isn't in the others' saves at all: those stay what they were before it came.
    /// </summary>
    [Fact]
    public void APlainVehiclesSaveSaysNothingOfStoresAndBoilers()
    {
        using var stream = new MemoryStream();
        VehicleSave.Write(stream, [new SavedVehicle("test-car", Vector3.Zero, Quaternion.Identity, [LastingId.None], false, 0)]);
        string json = Encoding.UTF8.GetString(stream.ToArray());

        foreach (string field in (string[])["MoreOwed", "Boiler", "KeepSteam"]) Assert.DoesNotContain(field, json);
    }

    [Fact]
    public void AnOlderFilesMarkOfItsFuelChargesIsPassedOver()
    {
        using var old = new MemoryStream(Encoding.UTF8.GetBytes("{\"Notice\":3,\"Vehicles\":[],\"FuelCharges\":true}"));
        Assert.Equal(3, VehicleSave.Read(old).NoticeRead);
    }

    [Fact]
    public void AVehicleWithNoTankSwitchesHasNoneRead()
    {
        using var plain = new MemoryStream();
        VehicleSave.Write(plain, [new SavedVehicle("test-car", Vector3.Zero, Quaternion.Identity, [LastingId.None], false, 0)]);
        plain.Position = 0;
        var vehicle = Assert.Single(VehicleSave.Read(plain).Vehicles).Vehicle;
        Assert.Equal((null, null, null), (vehicle.Uses, vehicle.Gives, vehicle.Takes));
    }

    static Meitou.Simulation.Items.Inventory Holding(string record)
    {
        var grid = new Meitou.Simulation.Items.Inventory(4, 4);
        Assert.True(grid.Add(new Meitou.Simulation.Items.ItemInstance { Record = record, Width = 1, Height = 1 }));
        return grid;
    }

    [Fact]
    public void EveryGridsItemsAreSavedEachInItsOwnPlace()
    {
        using var stream = new MemoryStream();

        VehicleSave.Write(stream, [new SavedVehicle("test-car", Vector3.Zero, Quaternion.Identity, [LastingId.None], false, 0)
        {
            Inventories = [Holding("test-first"), Holding("test-second"), new Meitou.Simulation.Items.Inventory(4, 4)],
        }]);
        stream.Position = 0;
        var (read, items) = Assert.Single(VehicleSave.Read(stream).Vehicles);

        Assert.Contains("test-first", items);
        var more = Assert.IsType<string?[]>(read.MoreItems);
        Assert.Equal(2, more.Length);
        Assert.Contains("test-second", more[0]);
        Assert.Null(more[1]);
    }

    [Fact]
    public void AOneGridStorageIsSavedAsBeforeTheGrids()
    {
        using var stream = new MemoryStream();

        VehicleSave.Write(stream, [new SavedVehicle("test-car", Vector3.Zero, Quaternion.Identity, [LastingId.None], false, 0) { Inventories = [Holding("test-first")] }]);
        string json = Encoding.UTF8.GetString(stream.ToArray());
        stream.Position = 0;
        var (read, items) = Assert.Single(VehicleSave.Read(stream).Vehicles);

        Assert.Contains("test-first", items);
        Assert.Null(read.MoreItems);
        Assert.Contains("\"MoreItems\":null", json);
    }

    [Fact]
    public void AVehicleWithoutComponentsIsReadBackWithNoneAndOneFromBeforeThemWithoutTheField()
    {
        using var stream = new MemoryStream();

        VehicleSave.Write(stream, [new SavedVehicle("test-car", Vector3.Zero, Quaternion.Identity, [LastingId.None], false, 0)
        {
            Components = new Dictionary<string, string>(),
        }]);
        stream.Position = 0;
        var read = Assert.Single(VehicleSave.Read(stream).Vehicles).Vehicle;

        Assert.NotNull(read.Components);
        Assert.Empty(read.Components);
        Assert.Null(read.ComponentItems);
        Assert.Null(read.SeatJobs);
    }

    [Fact]
    public void ADocumentOfTheCurrentVersionStaysReadable()
    {
        const string document = """
            [{"Definition":"test-car","Pose":[1,2,3,0,0,0,1],"Riders":["0000000000abcdef",""],"RampDown":true,"Damage":12.5,
            "Items":null,"Components":{"tyres":"test-mud"},"ComponentItems":"[]","LightsOff":true,
            "FlightMode":1,"Flying":true,"SeatJobs":["none","0000000000abcdef"]}]
            """;

        var read = Assert.Single(Read(document)).Vehicle;

        Assert.Equal("test-car", read.Definition);
        Assert.Equal(new Vector3(1, 2, 3), read.Position);
        Assert.Equal(Quaternion.Identity, read.Rotation);
        Assert.Equal([Rider, LastingId.None], read.Riders);
        Assert.Equal([LastingId.None, Rider], read.SeatJobs!);
        Assert.True(read.RampDown);
        Assert.Equal(12.5f, read.Damage);
        Assert.Equal("test-mud", read.Components!["tyres"]);
        Assert.Equal("[]", read.ComponentItems);
        Assert.True(read.LightsOff);
        Assert.Equal(FlightMode.Hover, read.FlightMode);
        Assert.True(read.Flying);
        Assert.Null(read.MoreItems);
    }

    [Fact]
    public void ASaveFromBeforeTheLaterFieldsStillReads()
    {
        const string old = """[{"Definition":"test-car","Pose":[0,0,0,0,0,0,1],"Riders":[],"RampDown":false,"Damage":0,"Attachment":null,"Items":null}]""";

        var read = Assert.Single(Read(old)).Vehicle;

        Assert.Null(read.Components);
        Assert.False(read.LightsOff);
        Assert.Equal(FlightMode.Land, read.FlightMode);
    }

    [Fact]
    public void AnEntryWithAWrongPoseIsSkippedAndTheOthersAreRead()
    {
        const string document = """
            [{"Definition":"bad","Pose":[1,2,3],"Riders":[],"RampDown":false,"Damage":0},
             {"Definition":"good","Pose":[0,0,0,0,0,0,1],"Riders":[],"RampDown":false,"Damage":0}]
            """;

        var read = Read(document);

        Assert.Equal("good", Assert.Single(read).Vehicle.Definition);
    }

    [Fact]
    public void AnEntryWithoutRidersIsSkippedWithoutThrowing()
    {
        const string document = """
            [{"Definition":"bad","Pose":[0,0,0,0,0,0,1],"RampDown":false,"Damage":0},
             {"Definition":"good","Pose":[0,0,0,0,0,0,1],"Riders":[],"RampDown":false,"Damage":0}]
            """;

        var read = Read(document);

        Assert.Equal("good", Assert.Single(read).Vehicle.Definition);
    }

    [Fact]
    public void AnEmptyDocumentGivesNoVehicles()
    {
        Assert.Empty(Read("null"));
        Assert.Empty(Read("[]"));
    }

    [Fact]
    public void TheNumberOfTheLastNoticeReadIsKeptWithTheVehicles()
    {
        using var stream = new MemoryStream();

        VehicleSave.Write(stream, [new SavedVehicle("test-car", Vector3.Zero, Quaternion.Identity, [LastingId.None], false, 0)], noticeRead: 3);
        stream.Position = 0;
        var read = VehicleSave.Read(stream);

        Assert.Equal(3, read.NoticeRead);
        Assert.Single(read.Vehicles);
    }

    /// <summary>
    /// A save from before the notices were numbered is the vehicles' list alone: its game has read none.
    /// </summary>
    [Fact]
    public void ASaveFromBeforeTheNoticesHasReadNone()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("""[{"Definition":"test-car","Pose":[0,0,0,0,0,0,1],"Riders":[],"RampDown":false,"Damage":0}]"""));

        var read = VehicleSave.Read(stream);

        Assert.Equal(0, read.NoticeRead);
        Assert.Single(read.Vehicles);
    }
}
