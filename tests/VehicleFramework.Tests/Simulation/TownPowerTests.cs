using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Production;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;
using TownPower = VehicleFramework.Vehicles.TownPower;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Electric cars plugged in to a town: that they share what it has over and that its own go without nothing for them, what counts as a town to plug in
/// to, and what holds when the framework's patch isn't there. Over outposts the game's own system shares out (<see cref="TestTown"/>); that the patch
/// is applied and works in the game's own towns no test can tell: PATCHES.md, "Town power", has what was seen.
/// </summary>
public class TownPowerTests
{
    static readonly Vector3 Middle = new(0, SimWorld.Ground, 0);
    const float Radius = 300;

    static Vehicle Car(SimWorld sim, float x, float charge = Charge / 4)
    {
        var v = sim.Get(sim.Spawn(Electric, x));
        Fill(sim, v, FuelPool.Battery, charge);
        sim.RunSeconds(1);
        return v;
    }

    static void Plug(SimWorld sim, Vehicle v, bool on = true)
    {
        sim.Send(tick => new PlugVehicle(v.Id, on) { Tick = tick });
        sim.Run(1);
    }

    static ChargeView View(SimWorld sim, Vehicle v) => sim.Vehicles.View(sim.World, v.Id)!.Charging!.Value;

    static string Nowhere(Vehicle v) => Text("{1} can only be plugged in where there is a generator: in a town, an outpost or on the deck of a vehicle.", v);

    [Fact]
    public void TheEngineHasWhatThePatchReaches() => Assert.NotNull(TownPower.Reach());

    /// <summary>
    /// The town with the cars and the same one without, side by side: its lamps and its battery have the same at every moment, and only the generator
    /// has more to do.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void TheyShareWhatTheTownHasOverAndItsOwnGoWithoutNothing(int cars)
    {
        string[] buildings = [TestTown.Generator, TestTown.Battery, TestTown.Lamps, TestTown.Lamps];
        const float Used = 2 * TestTown.Lamp;
        TestTown town = new(), alone = new();
        using SimWorld sim = town.World(), other = alone.World();
        Vehicle[] plugged = [.. Enumerable.Range(0, cars).Select(i => Car(sim, 60 * i - 60))];
        other.Run((int)(sim.Tick - other.Tick));
        Machine[] own = town.Found(sim, "Town", Middle, Radius, buildings), same = alone.Found(other, "Town", Middle, Radius, buildings);
        foreach (var v in plugged) sim.Send(tick => new PlugVehicle(v.Id, true) { Tick = tick });
        sim.Run(3);
        other.Run(3);

        double before = plugged.Sum(v => Left(v, FuelPool.Battery)), given = 0;
        bool charging = false, charged = false;
        for (int i = 0; i < 2 * TestTown.BatterySeconds * 30; i++)
        {
            sim.Run(1);
            other.Run(1);

            float got = plugged.Sum(v => v.Plug!.Got!.Value), over = TestTown.Generates - Used - MathF.Max(0, own[1].Granted);
            given += got / 3600 * sim.World.TickSeconds;
            Assert.All(own.Zip(same).Skip(1), m => Assert.Equal((m.Second.Granted, m.Second.Power, m.Second.Charge), (m.First.Granted, m.First.Power, m.First.Charge)));
            Assert.Equal(MathF.Min(over, cars * Battery.ChargeRate), got, 0.01f);
            Assert.Equal((TestTown.Generates - over + got) / TestTown.Generates, own[0].Usage, 1e-4f);
            Assert.All(plugged, v => Assert.Equal(got / cars, v.Plug!.Got!.Value, 0.01f));
            charging |= own[1].Granted > 0;
            charged |= own[1].Granted == 0;
        }

        Assert.True(charging && charged && own.Skip(2).All(lamp => lamp.Power == 1));
        Assert.Equal(given, plugged.Sum(v => Left(v, FuelPool.Battery)) - before, 1e-4);
        Assert.Equal(Used / TestTown.Generates, same[0].Usage, 1e-4f);
    }

    [Fact]
    public void WithNothingOverItStaysPluggedInAndGetsNothing()
    {
        var town = new TestTown();
        using var sim = town.World();
        var v = Car(sim, 0);
        var own = town.Found(sim, "Town", Middle, Radius, [TestTown.Generator, TestTown.Battery, .. Enumerable.Repeat(TestTown.Lamps, 9)]);
        Plug(sim, v);
        double before = Left(v, FuelPool.Battery);
        sim.RunSeconds(5);

        Assert.Equal(0, v.Plug!.Got);
        Assert.Equal(before, Left(v, FuelPool.Battery));
        Assert.Equal(TestTown.Generates, own.Skip(2).Sum(lamp => lamp.Granted), 1e-3f);
        var view = View(sim, v);
        Assert.Equal((true, null, "Town", 0f, null), (view.Plugged, view.Refusal, view.Place, view.Got, view.SecondsLeft));
        Assert.Equal(Battery.ChargeRate, view.Asked);
    }

    /// <summary>
    /// A town is one where it stands inside the radius and that has a generator, running or not: of those that have, the nearest.
    /// </summary>
    [Fact]
    public void ItIsPluggedInToTheNearestTownWithAGeneratorAndOnlyInsideOne()
    {
        var town = new TestTown();
        using var sim = town.World();
        var v = Car(sim, 0);
        Assert.Equal((Nowhere(v), null), (View(sim, v).Refusal, View(sim, v).Place));
        town.Found(sim, "Dark", Middle with { X = 50 }, Radius, TestTown.Lamps);
        sim.World.TakeMessages();
        Plug(sim, v);
        Assert.Null(v.Plug);
        Assert.Contains(Nowhere(v), sim.World.TakeMessages());

        town.Found(sim, "Far", Middle with { X = 250 }, Radius, TestTown.Generator);
        var near = town.Found(sim, "Near", Middle with { X = 100 }, Radius, TestTown.Generator);
        sim.Run(1);
        Assert.Equal((null, "Near"), (View(sim, v).Refusal, View(sim, v).Place));
        near[0].PowerOn = false;
        Plug(sim, v);
        sim.RunSeconds(1);
        Assert.Equal(("Near", 0f), (View(sim, v).Place, v.Plug!.Got));

        sim.InTick(world => world.Buildings.Remove(world.Buildings.Find(near[0].Site)!));
        sim.RunSeconds(1);
        Assert.Equal(("Far", Battery.ChargeRate), (View(sim, v).Place, v.Plug!.Got));

        sim.World.TakeMessages();
        sim.Send(tick => new PlaceVehicle(v.Id, v.Position with { X = -Radius }, v.Rotation) { Tick = tick });
        sim.Run(2);
        Assert.Null(v.Plug);
        Assert.Contains(Text("{1} came unplugged: there is no electricity here any more.", v), sim.World.TakeMessages());
        Assert.Equal(Nowhere(v), View(sim, v).Refusal);
    }

    /// <summary>
    /// On a deck in a town it is on the town's electricity, which costs the carrier no fuel, for as long as the carrier stands.
    /// </summary>
    [Fact]
    public void OnADeckInATownItIsOnTheTownsUntilTheCarrierDrivesOff()
    {
        var town = new TestTown();
        using var sim = town.World();
        town.Found(sim, "Town", Middle, 2 * Radius, TestTown.Generator);
        var v = Car(sim, 200);
        var lorry = sim.Get(sim.Spawn(DeckPowerTests.Lorry.Id));
        void Ramp(bool down)
        {
            sim.Send(tick => new RampOrder(lorry.Id, down) { Tick = tick });
            sim.RunSeconds(3);
        }

        Ramp(down: true);
        sim.Send(tick => new PlaceVehicle(v.Id, lorry.Position + new Vector3(0, 14, 60), lorry.Rotation) { Tick = tick });
        sim.RunSeconds(3);
        Ramp(down: false);
        var driver = sim.AddCharacter(80, 0, player: true);
        Assert.True(sim.Seat(lorry.Id, driver, 0));
        Plug(sim, v);
        sim.RunSeconds(1);
        Assert.Equal(("Town", Battery.ChargeRate, 0f), (View(sim, v).Place, v.Plug!.Got, lorry.FedLoad));

        Order(sim, new Vector3(0, SimWorld.Ground, 400), driver);
        for (int i = 0; i < 20 && lorry.GroundSpeed < 2 * VehicleExits.ExitSpeed; i++) sim.RunSeconds(1);
        Assert.Equal((lorry.Definition.Name, lorry.Definition.Power.Generates, lorry.Definition.Power.Generates), (View(sim, v).Place, v.Plug!.Got, lorry.FedLoad));

        for (int i = 0; i < 60 && lorry.Route.Goal is not null; i++) sim.RunSeconds(1);
        sim.RunSeconds(5);
        Assert.True(Vector3.Distance(lorry.Position, Middle) < 2 * Radius, $"at {lorry.Position}");
        Assert.Equal(("Town", Battery.ChargeRate), (View(sim, v).Place, v.Plug!.Got));
    }

    /// <summary>
    /// A patch that isn't there, or that goes without a word, gives nothing to anybody and has the player told why, and a deck's generator charges as ever.
    /// </summary>
    [Fact]
    public void WithThePatchLostTownsAreRefusedAndDecksCharge()
    {
        const float Wind = 7;
        var town = new TestTown();
        using var sim = town.World();
        var v = Car(sim, 0);
        town.Found(sim, "Town", Middle, Radius, TestTown.Generator);
        Plug(sim, v);
        sim.RunSeconds(1);
        Assert.Equal(Battery.ChargeRate, v.Plug!.Got);

        town.Patched = false;
        sim.RunSeconds(15);

        Assert.Null(v.Plug);
        string off = Text("{1} can't be charged from a town: this version of the game doesn't let it.", v);
        Assert.Equal(off, View(sim, v).Refusal);
        sim.World.TakeMessages();
        Plug(sim, v);
        Assert.Contains(off, sim.World.TakeMessages());

        var lorry = sim.Get(sim.Spawn(DeckPowerTests.Lorry.Id, 0, 250));
        sim.Send(tick => new RampOrder(lorry.Id, true) { Tick = tick });
        sim.RunSeconds(2);
        DeckPowerTests.Put(sim, lorry, 2, Wind);
        sim.Send(tick => new PlaceVehicle(v.Id, lorry.Position + new Vector3(0, 14, 60), lorry.Rotation) { Tick = tick });
        sim.RunSeconds(3);
        Plug(sim, v);
        sim.Run(1);
        Assert.Equal((lorry.Definition.Name, Wind), (View(sim, v).Place, v.Plug!.Got));
    }
}
