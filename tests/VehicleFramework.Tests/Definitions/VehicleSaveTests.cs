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
        Attachment = "box",
        Attachments = new Dictionary<string, string> { ["back"] = "box" },
        Options = new Dictionary<string, string> { ["tyres"] = "mud" },
        LightsOff = true,
        FlightMode = FlightMode.Hover,
        Flying = true,
        SeatJobs = [LastingId.None, Rider],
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
        Assert.Equal("box", read.Attachment);
        Assert.Equal(saved.Attachments, read.Attachments);
        Assert.Equal(saved.Options, read.Options);
        Assert.True(read.LightsOff);
        Assert.Equal(FlightMode.Hover, read.FlightMode);
        Assert.True(read.Flying);
    }

    [Fact]
    public void WithoutAttachmentsOptionsOrJobsTheyAreReadBackAsNone()
    {
        using var stream = new MemoryStream();

        VehicleSave.Write(stream, [new SavedVehicle("test-car", Vector3.Zero, Quaternion.Identity, [LastingId.None], false, 0)]);
        stream.Position = 0;
        var read = Assert.Single(VehicleSave.Read(stream).Vehicles).Vehicle;

        Assert.Null(read.Attachments);
        Assert.Null(read.Options);
        Assert.Null(read.SeatJobs);
    }

    [Fact]
    public void ADocumentOfTheCurrentVersionStaysReadable()
    {
        const string document = """
            [{"Definition":"test-car","Pose":[1,2,3,0,0,0,1],"Riders":["0000000000abcdef",""],"RampDown":true,"Damage":12.5,
            "Attachment":"box","Items":null,"Options":{"tyres":"mud"},"LightsOff":true,"Attachments":{"back":"box"},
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
        Assert.Equal("box", read.Attachment);
        Assert.Equal("box", read.Attachments!["back"]);
        Assert.Equal("mud", read.Options!["tyres"]);
        Assert.True(read.LightsOff);
        Assert.Equal(FlightMode.Hover, read.FlightMode);
        Assert.True(read.Flying);
    }

    [Fact]
    public void ASaveFromBeforeTheLaterFieldsStillReads()
    {
        const string old = """[{"Definition":"test-car","Pose":[0,0,0,0,0,0,1],"Riders":[],"RampDown":false,"Damage":0,"Attachment":null,"Items":null}]""";

        var read = Assert.Single(Read(old)).Vehicle;

        Assert.Null(read.Options);
        Assert.Null(read.Attachments);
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
