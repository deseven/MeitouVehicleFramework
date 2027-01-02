using System.Text;
using System.Text.Json.Nodes;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The player's settings of a vehicle (its speed limit, its flight height, its combat stance) and of the world (whose speeds the vehicles go by) as
/// state: the vehicle's own whoever drives it, set in the paused game too, hashed and through a save, and nothing in either while they are as they
/// come.
/// </summary>
public class SettingsTests
{
    const float UnitsPerMetre = 10;

    public enum Setting
    {
        Speed, Height, Stance, Control,
    }

    public static TheoryData<Setting> Settings => [.. Enum.GetValues<Setting>()];

    /// <summary>
    /// The command that sets <paramref name="setting"/> of <paramref name="v"/> to another value, or back to what it comes with.
    /// </summary>
    static SimCommand Command(long tick, Setting setting, Vehicle v, bool back = false) => setting switch
    {
        Setting.Speed => new SetSpeedLimit(v.Id, back ? SpeedLimit.Max : SpeedLimit.Quarter) { Tick = tick },
        Setting.Height => new SetFlightHeight(v.Id, back ? v.Definition.Flight!.CruiseHeight / UnitsPerMetre : 10) { Tick = tick },
        Setting.Stance => new SetCombatStance(v.Id, back ? CombatStance.Auto : CombatStance.Off) { Tick = tick },
        _ => new SetSpeedControl(!back) { Tick = tick },
    };

    /// <summary>
    /// What the display is told of them all.
    /// </summary>
    static (SpeedLimit, float?, CombatStance, bool) Shown(SimWorld sim, Vehicle v)
    {
        var views = (VehicleViews)sim.Vehicles.Publish(sim.World)!;
        var shown = views.All.Single(s => s.Id == v.Id);
        return (shown.SpeedLimit, shown.Flight?.CruiseHeight, shown.CombatStance, views.CharacterSpeeds);
    }

    static void Step(params SimWorld[] worlds)
    {
        foreach (var world in worlds) world.Run(1);
    }

    static SimWorld Parked(out Vehicle heli, byte[]? save = null)
    {
        var sim = new SimWorld(save: save);
        heli = save is null ? sim.Get(sim.Spawn(TestVehicles.Heli)) : sim.Vehicles.All[0];
        if (save is null) sim.RunSeconds(2);
        return sim;
    }

    [Fact]
    public void TheSettingsShowAtOnceInThePausedGame()
    {
        using var sim = Parked(out var heli);
        long tick = sim.Tick;

        foreach (var setting in Enum.GetValues<Setting>()) sim.World.Commands.Enqueue(Command(tick, setting, heli));
        sim.World.ApplyPausedInterfaceCommands();

        Assert.Equal(tick, sim.Tick);
        Assert.Equal((SpeedLimit.Quarter, 10 * UnitsPerMetre, CombatStance.Off, true), Shown(sim, heli));
    }

    /// <summary>
    /// Another than it comes with is hashed and saved, a world loaded from it going on in step; back as it came, the world is as one that never had it.
    /// </summary>
    [Theory]
    [MemberData(nameof(Settings))]
    public void ASettingIsHashedAndSavedOnlyWhileItIsNotAsItCame(Setting setting)
    {
        using var never = Parked(out _);
        using var sim = Parked(out var heli);
        Assert.Equal(never.Hash(), sim.Hash());
        sim.Send(tick => Command(tick, setting, heli));
        Step(sim, never);
        Assert.NotEqual(never.Hash(), sim.Hash());
        Assert.NotEqual(never.Save(), sim.Save());

        using (var after = Parked(out var loaded, sim.Save()))
        {
            Assert.Equal(Shown(sim, heli), Shown(after, loaded));
            for (int tick = 0; tick < 60; tick++)
            {
                Assert.True(sim.Hash() == after.Hash(), $"the loaded world parted at tick {tick}");
                Step(sim, never, after);
            }
        }

        sim.Send(tick => Command(tick, setting, heli, back: true));
        Step(sim, never);
        Assert.Equal(never.Hash(), sim.Hash());
        Assert.Equal(Encoding.UTF8.GetString(never.Save()), Encoding.UTF8.GetString(sim.Save()));
    }

    /// <summary>
    /// A save from before the settings holds none of them, and one of a later version or a broken one may hold what this one does not know.
    /// </summary>
    [Fact]
    public void ASaveWithNoSettingsOrUnknownOnesLoadsThemAsTheyCome()
    {
        string[] own = ["SpeedLimit", "CombatStance", "CruiseHeight"];
        using var before = Parked(out var heli);
        var file = JsonNode.Parse(before.Save())!;
        var entry = file["Vehicles"]![0]!.AsObject();
        Assert.All(own, name => Assert.False(entry.ContainsKey(name)));
        Assert.False(file.AsObject().ContainsKey("CharacterSpeeds"));

        using (var older = Parked(out var loaded, before.Save())) Assert.Equal(Shown(before, heli), Shown(older, loaded));

        (entry["SpeedLimit"], entry["CombatStance"], entry["CruiseHeight"]) = (77, -3, -100);
        using var odd = Parked(out var unknown, Encoding.UTF8.GetBytes(file.ToJsonString()));
        Assert.Equal(Shown(before, heli), Shown(odd, unknown));
    }

    [Fact]
    public void TheSettingsStayWithTheVehicleWhenItsDriverChanges()
    {
        using var sim = Parked(out var heli);
        var first = sim.AddCharacter(-20, 0, player: true);
        Assert.True(sim.Seat(heli.Id, first));
        foreach (var setting in new[] { Setting.Speed, Setting.Height, Setting.Stance }) sim.Send(tick => Command(tick, setting, heli));
        sim.Run(1);
        var set = Shown(sim, heli);

        sim.InTick(world => Assert.True(sim.Vehicles.Unseat(world, first)));
        Assert.Equal(set, Shown(sim, heli));
        Assert.True(sim.Seat(heli.Id, sim.AddCharacter(20, 0, player: true)));
        Assert.Equal(set, Shown(sim, heli));
        Assert.Equal((SpeedLimit.Quarter, 10 * UnitsPerMetre, CombatStance.Off, false), set);
    }

    [Fact]
    public void AHeightIsKeptWithinTheStepsAndIsAnAirVehiclesOnly()
    {
        using var sim = Parked(out var heli);
        var car = sim.Get(sim.Spawn(TestVehicles.Car, 200));
        void Set(Vehicle v, float metres)
        {
            sim.Send(tick => new SetFlightHeight(v.Id, metres) { Tick = tick });
            sim.Run(1);
        }

        Set(heli, 1);
        Assert.Equal(FlightHeights.Steps[0] * UnitsPerMetre, heli.CruiseHeight);
        Set(heli, 1000);
        Assert.Equal(FlightHeights.Steps[^1] * UnitsPerMetre, heli.CruiseHeight);
        Set(heli, float.NaN);
        Assert.Equal(FlightHeights.Steps[^1] * UnitsPerMetre, heli.CruiseHeight);

        Set(car, 20);
        Assert.Equal(0, car.CruiseHeight);
        Assert.Null(sim.Vehicles.View(sim.World, car.Id)!.Flight);
    }

    /// <summary>
    /// A height nobody set follows the components that change what the vehicle flies at; one the player set stays.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyAHeightThePlayerSetOutlivesAChangeOfItsDefinitions(bool set)
    {
        const string High = "test-high-heli", Slot = "rotor";
        var rotor = new ComponentDefinition("test-high-rotor") { Name = "High rotor", Kind = "rotor", Weight = 10, Apply = d => d with { Flight = d.Flight! with { CruiseHeight = 400 } } };
        var kind = TestVehicles.HeliDefinition with { Id = High, Slots = [new SlotDefinition(Slot) { Kind = "rotor" }] };
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [High] = kind }, components: [rotor]);
        var heli = sim.Get(sim.Spawn(High));
        if (set) sim.Send(tick => new SetFlightHeight(heli.Id, 20) { Tick = tick });
        sim.Run(1);

        sim.Fit(heli.Id, Slot, rotor);

        Assert.Equal(400, heli.Definition.Flight!.CruiseHeight);
        Assert.Equal(set ? 200 : 400, heli.CruiseHeight);
    }
}
