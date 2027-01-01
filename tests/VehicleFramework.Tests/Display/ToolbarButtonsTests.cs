using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Tests.Definitions;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The toolbar's icons (<see cref="ToolbarButtons"/>) for the vehicles driven: which there are, what they show of several vehicles and what a click
/// orders of each.
/// </summary>
public class ToolbarButtonsTests
{
    const long Tick = 500;
    const float UnitsPerMetre = 10;

    static VehicleSnapshot Of(int id, VehicleDefinition definition) =>
        new(new VehicleId(id), definition, Vector3.Zero, Quaternion.Identity, [], new CharacterId[definition.Seats.Count]);

    static VehicleSnapshot Car(int id, SpeedLimit limit = SpeedLimit.Max) => Of(id, TestVehicles.Car()) with { SpeedLimit = limit };

    static VehicleSnapshot Heli(int id, float metres = 30, FlightMode mode = FlightMode.Land) =>
        Of(id, TestVehicles.Helicopter()) with { Flight = new FlightView(mode, default, 0, 0, 0) { CruiseHeight = metres * UnitsPerMetre } };

    static VehicleSnapshot Ship(int id, params AnchorPhase[] anchors) =>
        Of(id, TestVehicles.Boat()) with { Anchors = [.. anchors.Select(phase => new AnchorView(phase, default, default, default, 0, 0, 0))] };

    static VehicleSnapshot Ferry(int id, params RampView[] ramps) => Of(id, TestVehicles.Car()) with { Ramps = ramps };

    static VehicleSnapshot Lamped(int id, bool off = false) =>
        Of(id, TestVehicles.Car() with { Lights = [new VehicleLight(default, default)] }) with { LightsOff = off };

    static VehicleSnapshot Steamer(int id, bool keeps = false, bool draws = false, string? refusal = null) =>
        Of(id, TestVehicles.Car()).OnSteam(DriveViews.Hot with { Keep = keeps }) with { DrawsWater = draws, DrawRefusal = refusal };

    static VehicleSnapshot Electric(int id, bool plugged = false, string? refusal = null) => Of(id, TestVehicles.Car()).OnBatteries(new ChargeView(plugged, refusal, "Heng"));

    static readonly RampView Up = new(0, false, 1), Lowering = new(0.5f, true, 1), Lowered = new(1, true, 1), Raising = new(0.5f, false, 1);

    static ToolbarButton Button(string id, params VehicleSnapshot[] vehicles) => ToolbarButtons.Of(vehicles).Single(b => b.Id == id);

    static string[] Ids(params VehicleSnapshot[] vehicles) => [.. ToolbarButtons.Of(vehicles).Select(b => b.Id)];

    /// <summary>
    /// The commands of a click, each for the tick given and its vehicle once.
    /// </summary>
    static T[] Clicked<T>(ToolbarButton button, bool back = false) where T : SimCommand
    {
        var given = button.Click(back, Tick);
        Assert.All(given, command => Assert.Equal(Tick, command.Tick));
        return [.. given.Cast<T>()];
    }

    [Fact]
    public void AnIconIsThereWhileOneVehicleHasWhatItSets()
    {
        Assert.Empty(Ids());
        Assert.Equal(["speed", "combat"], Ids(Car(1)));
        Assert.Equal(["speed", "height", "mode", "combat", "anchor", "ramp", "lights", "draw", "steam", "plug"],
            Ids(Car(1), Electric(7), Steamer(6), Ferry(2, Up), Ship(3, AnchorPhase.Stowed), Heli(4), Lamped(5)));
        Assert.Equal(ToolbarButtons.Most, Ids(Car(1), Electric(7), Steamer(6), Ferry(2, Up), Ship(3, AnchorPhase.Stowed), Heli(4), Lamped(5)).Length);
    }

    [Fact]
    public void AClickTakesEveryVehicleToTheStateAfterTheFirsts()
    {
        VehicleSnapshot[] cars = [Car(1, SpeedLimit.Half), Car(2, SpeedLimit.Quarter), Car(3, SpeedLimit.Half)];
        var speed = Button("speed", cars);

        Assert.Equal("speed_50", speed.Icon);
        Assert.True(speed.Mixed);
        Assert.Equal([(1, SpeedLimit.Quarter), (2, SpeedLimit.Quarter), (3, SpeedLimit.Quarter)],
            Clicked<SetSpeedLimit>(speed).Select(c => (c.Vehicle.Value, c.Limit)));
        Assert.All(Clicked<SetSpeedLimit>(speed, back: true), c => Assert.Equal(SpeedLimit.Max, c.Limit));

        // Round from the last to the first and back.
        Assert.Equal(SpeedLimit.Max, Clicked<SetSpeedLimit>(Button("speed", cars[1])).Single().Limit);
        Assert.Equal(CombatStance.Off, Clicked<SetCombatStance>(Button("combat", cars), back: true)[0].Stance);
        Assert.False(Button("combat", cars).Mixed);
    }

    [Theory]
    [InlineData(30, 30, 40, 20)]
    [InlineData(50, 50, 10, 40)]
    [InlineData(10, 10, 20, 50)]
    [InlineData(33, 30, 40, 20)]
    [InlineData(80, 50, 10, 40)]
    public void AHeightGoesByTheStepNearestToIt(float metres, int shown, float next, float previous)
    {
        // The car, first of them all, has none: the first that flies is shown, and only those that fly are set.
        var height = Button("height", Car(1), Heli(2, metres), Heli(3));

        Assert.Equal($"altitude_{shown}", height.Icon);
        Assert.Equal(metres != 30, height.Mixed);
        Assert.Equal([(2, next), (3, next)], Clicked<SetFlightHeight>(height).Select(c => (c.Vehicle.Value, c.Metres)));
        Assert.All(Clicked<SetFlightHeight>(height, back: true), c => Assert.Equal(previous, c.Metres));
    }

    [Fact]
    public void TheLightsGoOffAndBackToAuto()
    {
        var lights = Button("lights", Car(1), Lamped(2), Lamped(3, off: true));

        Assert.Equal("lights_auto", lights.Icon);
        Assert.True(lights.Mixed);
        Assert.Equal([(2, true), (3, true)], Clicked<VehicleLightsOrder>(lights).Select(c => (c.Vehicle.Value, c.Off)));
        Assert.False(Clicked<VehicleLightsOrder>(Button("lights", Lamped(3, off: true)), back: true).Single().Off);
    }

    [Theory]
    [InlineData("anchor_up", true, AnchorPhase.Stowed, AnchorPhase.Stowed)]
    [InlineData("anchor_moving", false, AnchorPhase.Waiting, AnchorPhase.Falling)]
    [InlineData("anchor_moving", false, AnchorPhase.Down, AnchorPhase.Falling)]
    [InlineData("anchor_down", false, AnchorPhase.Down, AnchorPhase.Down)]
    [InlineData("anchor_down", false, AnchorPhase.Down, AnchorPhase.Stowed)]
    [InlineData("anchor_moving", true, AnchorPhase.Heaving, AnchorPhase.Stowed)]
    public void TheAnchorsAreDroppedWhileNoneIsLetGoAndElseWeighed(string icon, bool drops, AnchorPhase one, AnchorPhase other)
    {
        var anchor = Button("anchor", Ship(1, one, other));

        Assert.Equal(icon, anchor.Icon);
        Assert.Equal(drops, Clicked<AnchorOrder>(anchor).Single().Drop);
        Assert.Equal(drops, Clicked<AnchorOrder>(anchor, back: true).Single().Drop);
    }

    [Fact]
    public void AShipThatLiesAtAnchorAlreadyIsNotToldToDropIt()
    {
        var anchor = Button("anchor", Ship(1, AnchorPhase.Stowed), Ship(2, AnchorPhase.Down), Ship(3, AnchorPhase.Hauling));

        Assert.True(anchor.Mixed);
        Assert.Equal([(1, true), (3, true)], Clicked<AnchorOrder>(anchor).Select(c => (c.Vehicle.Value, c.Drop)));
    }

    [Fact]
    public void TheRampsAreAllRaisedWithAnyOfTheFirstVehiclesDownOrOnItsWay()
    {
        (RampView[] Ramps, string Icon, bool Lower)[] cases =
        [
            ([Up, Up], "ramp_up", true), ([Lowering, Up], "ramp_moving", false), ([Lowered, Up], "ramp_down", false),
            ([Lowering, Lowered], "ramp_moving", false), ([Lowered, Lowered], "ramp_down", false), ([Raising], "ramp_moving", true),
        ];
        Assert.All(cases, c =>
        {
            var ramp = Button("ramp", Ferry(1, c.Ramps));
            Assert.Equal(c.Icon, ramp.Icon);
            var order = Clicked<RampOrder>(ramp).Single();
            Assert.Equal((c.Lower, RampOrder.All), (order.Lower, order.Ramp));
        });

        // One that has a ramp down already is not told to lower its other.
        Assert.Equal([1], Clicked<RampOrder>(Button("ramp", Ferry(1, Up), Ferry(2, Lowered, Up))).Select(o => o.Vehicle.Value));
    }

    [Fact]
    public void AnOrderAllWouldRefuseIsDisabledWithTheReasonOfTheFirst()
    {
        var refusing = Ferry(1, Up) with { RampRefusal = "It moves." };
        var alsoRefusing = Ferry(2, Up) with { RampRefusal = "The sea is rough." };
        var ready = Ferry(3, Up);

        var ramp = Button("ramp", refusing, alsoRefusing);
        Assert.True(ramp.Disabled);
        Assert.Contains("It moves.", ramp.Tooltip);
        Assert.DoesNotContain("rough", ramp.Tooltip);

        ramp = Button("ramp", refusing, ready);
        Assert.False(ramp.Disabled);
        Assert.DoesNotContain("It moves.", ramp.Tooltip);
        Assert.Equal([1, 3], Clicked<RampOrder>(ramp).Select(c => c.Vehicle.Value));

        // One with nothing to lower does not make the click worth giving, and a ramp is raised whatever refuses the lowering.
        Assert.True(Button("ramp", refusing, Ferry(4, Lowered)).Disabled);
        Assert.False(Button("ramp", Ferry(4, Lowered), refusing).Disabled);

        var anchor = Button("anchor", Ship(1, AnchorPhase.Stowed) with { AnchorRefusal = "Too deep." }, Ship(2, AnchorPhase.Down));
        Assert.True(anchor.Disabled);
        Assert.Contains("Too deep.", anchor.Tooltip);
    }

    [Fact]
    public void SteamIsKeptUpOrNotByAllAsTheFirstWasNot()
    {
        var steam = Button("steam", Car(1), Steamer(2), Steamer(3, keeps: true));

        Assert.Equal("steam_off", steam.Icon);
        Assert.True(steam.Mixed);
        Assert.Equal([(2, true), (3, true)], Clicked<KeepSteam>(steam).Select(c => (c.Vehicle.Value, c.On)));
        Assert.False(Clicked<KeepSteam>(Button("steam", Steamer(3, keeps: true)), back: true).Single().On);
    }

    /// <summary>
    /// What is done only where there is a lake or electricity can be refused, but never its end.
    /// </summary>
    [Fact]
    public void WaterAndThePlugAreRefusedWhereNoneCouldAndEndedAnywhere()
    {
        const string NoWater = "No water here.", NoPower = "No electricity here.";
        var draw = Button("draw", Steamer(1, refusal: NoWater), Steamer(2, refusal: NoWater));
        Assert.Equal(("draw_off", true), (draw.Icon, draw.Disabled));
        Assert.Contains(NoWater, draw.Tooltip);
        Assert.False(Button("draw", Steamer(1, refusal: NoWater), Steamer(2)).Disabled);

        var plug = Button("plug", Electric(1, refusal: NoPower));
        Assert.Equal(("plug_off", true), (plug.Icon, plug.Disabled));
        Assert.Contains(NoPower, plug.Tooltip);

        draw = Button("draw", Steamer(1, draws: true, refusal: NoWater));
        Assert.Equal(("draw_on", false, false), (draw.Icon, draw.Disabled, Clicked<DrawWater>(draw).Single().On));
        plug = Button("plug", Electric(1, plugged: true, refusal: NoPower));
        Assert.Equal(("plug_in", false, false), (plug.Icon, plug.Disabled, Clicked<PlugVehicle>(plug, back: true).Single().On));
    }

    [Fact]
    public void OneThatIsPluggedInAlreadyIsNotToldToPlugIn()
    {
        var plug = Button("plug", Electric(1), Electric(2, plugged: true), Electric(3));
        Assert.True(plug.Mixed);
        Assert.Equal([(1, true), (3, true)], Clicked<PlugVehicle>(plug).Select(c => (c.Vehicle.Value, c.On)));

        // It alone could, but it is: the click would do nothing.
        Assert.True(Button("plug", Electric(1, refusal: "It moves."), Electric(2, plugged: true)).Disabled);
    }

    [Fact]
    public void ATooltipTellsWhenTheVehiclesDiffer()
    {
        const string Differ = "The vehicles differ";
        Assert.DoesNotContain(Differ, Button("speed", Car(1), Car(2)).Tooltip);
        Assert.Contains(Differ, Button("speed", Car(1), Car(2, SpeedLimit.Half)).Tooltip);
        Assert.Contains("50%", Button("speed", Car(2, SpeedLimit.Half)).Tooltip);
        Assert.Contains("33 m", Button("height", Heli(1, 33)).Tooltip);
    }

    /// <summary>
    /// A name with no picture would only show as a gap in the game.
    /// </summary>
    [Fact]
    public void EveryIconHasItsPicture()
    {
        VehicleSnapshot[] all =
        [
            .. Enum.GetValues<SpeedLimit>().Select(limit => Car(1, limit)),
            .. Enum.GetValues<CombatStance>().Select(stance => Car(1) with { CombatStance = stance }),
            .. FlightHeights.Steps.Select(metres => Heli(1, metres)),
            .. Enum.GetValues<FlightMode>().Select(mode => Heli(1, mode: mode)),
            .. Enum.GetValues<AnchorPhase>().Select(phase => Ship(1, phase)),
            Ferry(1, Up), Ferry(1, Lowering), Ferry(1, Lowered), Lamped(1), Lamped(1, off: true),
            Steamer(1), Steamer(1, keeps: true, draws: true), Electric(1), Electric(1, plugged: true),
        ];
        string folder = Path.Combine(GameAssemblies.RepoRoot, "mod", "ui", "toolbar");
        Assert.All(all.SelectMany(v => ToolbarButtons.Of([v])).Select(b => b.Icon).Append("mark_mixed").Distinct(),
            icon => Assert.True(File.Exists(Path.Combine(folder, icon + ".png")), icon));
    }
}
