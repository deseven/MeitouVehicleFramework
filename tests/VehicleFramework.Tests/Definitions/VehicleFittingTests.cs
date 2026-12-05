using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

public class VehicleFittingTests
{
    static readonly AttachmentDefinition Box = TestVehicles.Attachment("box", 100, TestVehicles.Passenger("Back"));
    static readonly AttachmentDefinition Rack = TestVehicles.Attachment("rack", 30);

    static VehicleDefinition WithBox() => TestVehicles.Car() with { Attachments = [Box, Rack] };

    [Fact]
    public void AFittedAttachmentAddsItsMassAndSeatsAfterTheVehiclesOwn()
    {
        var bare = WithBox();
        var fitted = bare.With(Box);

        Assert.Equal(bare.Mass + Box.Mass, fitted.Mass);
        Assert.Equal(bare.Seats.Count + 1, fitted.Seats.Count);
        Assert.Equal("Back", fitted.Seats[^1].Name);
        Assert.Same(Box, fitted.Attached);
    }

    [Fact]
    public void FittingThenUnfittingGivesTheBareDefinitionBack()
    {
        var bare = WithBox();
        var back = bare.With(Box).With((AttachmentDefinition?)null);

        Assert.Equal(bare.Mass, back.Mass);
        Assert.Equal(bare.Seats.Count, back.Seats.Count);
        Assert.Null(back.Attached);
        Assert.Same(bare, back.Bare);
    }

    [Fact]
    public void AnAttachmentIsAlwaysFittedToTheBareDefinitionNotAddedOnTop()
    {
        var bare = WithBox();
        var twice = bare.With(Box).With(Rack);

        Assert.Equal(bare.Mass + Rack.Mass, twice.Mass);
        Assert.Equal(bare.Seats.Count, twice.Seats.Count);
    }

    [Fact]
    public void AnInventoryOfTheAttachmentReplacesTheVehiclesOwn()
    {
        var own = new InventoryDefinition(2, 2);
        var bigger = new InventoryDefinition(6, 4);
        var bare = TestVehicles.Car() with
        {
            Inventory = own,
            Attachments = [new AttachmentDefinition("bed") { Inventory = bigger }, Rack],
        };

        Assert.Equal(bigger, bare.With(bare.Attachments[0]).Inventory);
        Assert.Equal(own, bare.With(Rack).Inventory);
    }

    [Fact]
    public void ARequiredPointIsNeverEmpty()
    {
        var point = new AttachmentPoint("back") { Attachments = [Box, Rack], Required = true };
        var bare = TestVehicles.Car() with { Points = [point] };

        Assert.Equal("box", bare.With((AttachmentDefinition?)null).Fitted["back"].Id);
        Assert.Equal("rack", bare.WithAttachment("back", Rack).Fitted["back"].Id);
    }

    [Fact]
    public void SeatsOfPointsFollowTheirOrderAfterTheVehiclesOwn()
    {
        var first = new AttachmentPoint("front") { Attachments = [Box] };
        var second = new AttachmentPoint("back") { Attachments = [Box] };
        var d = (TestVehicles.Car() with { Points = [first, second] }).WithAttachment("front", Box).WithAttachment("back", Box);
        int own = d.Bare.Seats.Count;

        Assert.Equal((own, 1), d.SeatsOf("front"));
        Assert.Equal((own + 1, 1), d.SeatsOf("back"));
        Assert.Equal(own + 2, d.Seats.Count);
    }

    [Fact]
    public void OptionsApplyAfterTheAttachmentInSlotOrder()
    {
        var seen = new List<string>();
        var slots = new[]
        {
            TestVehicles.Slot("engine", TestVehicles.Option("big", d => { seen.Add($"engine at {d.Mass}"); return d with { Mass = d.Mass * 2 }; })),
            TestVehicles.Slot("tyres", TestVehicles.Option("fat", d => { seen.Add($"tyres at {d.Mass}"); return d with { Mass = d.Mass + 1 }; })),
        };
        var bare = WithBox() with { Options = slots };

        var made = bare.With(Box, new Dictionary<string, string>());

        float afterBox = bare.Mass + Box.Mass;
        Assert.Equal([$"engine at {afterBox}", $"tyres at {afterBox * 2}"], seen);
        Assert.Equal(afterBox * 2 + 1, made.Mass);
    }

    [Fact]
    public void ASlotWithoutAChoiceOrWithAnUnknownOneTakesItsFirst()
    {
        var bare = TestVehicles.Car() with
        {
            Options = [TestVehicles.Slot("tyres", TestVehicles.Option("road", d => d with { Mass = 1 }), TestVehicles.Option("mud", d => d with { Mass = 2 }))],
        };

        Assert.Equal("road", bare.With("tyres", "no-such-tyre").Chosen["tyres"]);
        Assert.Equal(1, bare.With("tyres", "no-such-tyre").Mass);
        Assert.Equal("mud", bare.With("tyres", "mud").Chosen["tyres"]);
        Assert.Equal(2, bare.With("tyres", "mud").Mass);
    }

    [Fact]
    public void AChoiceKeepsTheAttachmentAndTheTranslation()
    {
        var bare = WithBox() with
        {
            Translate = s => s + "!",
            Options = [TestVehicles.Slot("tyres", TestVehicles.Option("road"), TestVehicles.Option("mud"))],
        };

        var made = bare.With(Box).With("tyres", "mud");

        Assert.Same(Box, made.Attached);
        Assert.Equal("mud", made.Chosen["tyres"]);
        Assert.Equal("x!", made.Text("x"));
    }
}
