using System.Numerics;
using System.Text;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A platform with a ramp at each side and a deck of three levels: the ramps lowered and raised each on its own, the deck open with either down,
/// saved and loaded; a car driven up the slopes to the raised levels and back, a passenger walking there and back, and what stands on every level
/// carried.
/// </summary>
public class DeckLevelTests
{
    const string Platform = "test-platform";
    const int Port = 0, Starboard = 1;
    const float DeckHeight = 5, Raised = 12, Bow = 14;

    /// <summary>
    /// The levels: the raised fore deck (rising 2 toward the bow), the raised aft deck, and two slopes up to each from the main deck's sides.
    /// </summary>
    static readonly DeckLevel Fore = new(new Vector2(-48, 80), new Vector2(48, 145), Raised, Bow);
    static readonly DeckLevel Aft = new(new Vector2(-48, -145), new Vector2(48, -80), Raised, Raised);
    static readonly DeckLevel[] Slopes =
    [
        new(new Vector2(26, 20), new Vector2(48, 80), DeckHeight, Raised), new(new Vector2(-48, 20), new Vector2(-26, 80), DeckHeight, Raised),
        new(new Vector2(26, -80), new Vector2(48, -20), Raised, DeckHeight), new(new Vector2(-48, -80), new Vector2(-26, -20), Raised, DeckHeight),
    ];

    /// <summary>
    /// A platform on six wheels, 10 wide and 30 long, its main deck at 5, a sliding ramp 6 wide at the middle of each side.
    /// </summary>
    public static VehicleDefinition PlatformDefinition { get; } = new(Platform)
    {
        Name = "Platform",
        Size = new Vector3(100, 10, 300),
        Mass = 50_000,
        Health = 5000,
        Power = VehiclePower.Engine(500_000),
        Wheels = [.. new[] { -100f, 0, 100 }.SelectMany(z => new[] { new WheelDefinition(new Vector3(40, -5, z), 3) { Driven = true },
            new WheelDefinition(new Vector3(-40, -5, z), 3) { Driven = true } })],
        Seats = [new SeatDefinition(new Vector3(0, 12, -120)) { Name = "Driver", Driver = true }],
        Deck = new DeckDefinition(new Vector2(-48, -80), new Vector2(48, 80), DeckHeight) { Levels = [Fore, Aft, .. Slopes] },
        Ramps =
        [
            new RampDefinition(new Vector3(49, 4.5f, 0), 60, 50) { Side = RampSide.Port, Name = "Port ramp", Slides = true, Lowered = 0.35f, Seconds = 1,
                Gate = new RampGate(6) { Sink = 7 } },
            new RampDefinition(new Vector3(-49, 4.5f, 0), 60, 50) { Side = RampSide.Starboard, Name = "Starboard ramp", Slides = true, Lowered = 0.35f,
                Seconds = 1, Gate = new RampGate(6) { Sink = 7 } },
        ],
    };

    static IReadOnlyDictionary<string, VehicleDefinition> Definitions()
    {
        var all = TestVehicles.All.ToDictionary();
        all[Platform] = PlatformDefinition;
        return all;
    }

    static (SimWorld Sim, Vehicle Platform) Standing(byte[]? save = null)
    {
        var sim = new SimWorld(definitions: Definitions(), save: save);
        if (save is not null)
        {
            sim.Run(1);
            return (sim, sim.Vehicles.All.Single(v => v.Definition.Id == Platform));
        }

        var platform = sim.Get(sim.Spawn(Platform));
        sim.RunSeconds(2);
        return (sim, platform);
    }

    static void Ramp(SimWorld sim, Vehicle v, bool lower, int ramp)
    {
        sim.Send(tick => new RampOrder(v.Id, lower) { Ramp = ramp, Tick = tick });
        sim.RunSeconds(1.5f);
    }

    static Vector3 World(Vehicle v, Vector3 local) => v.Position + Vector3.Transform(local, v.Rotation);

    static Vector3 Local(Vehicle v, Vector3 world) => Vector3.Transform(world - v.Position, Quaternion.Conjugate(v.Rotation));

    /// <summary>
    /// The world's point on the deck's floor at (x, z) of the platform's space.
    /// </summary>
    static Vector3 OnDeck(Vehicle v, float x, float z) => World(v, new Vector3(x, v.Definition.Deck!.FloorOr(new Vector2(x, z)), z));

    #region Ramps

    [Fact]
    public void EachRampMovesOnItsOwnOrWithAllAndTheDeckIsOpenAndItStandsWithAnyDown()
    {
        var (sim, v) = Standing();
        using var _ = sim;
        Assert.False(v.DeckOpen);
        Assert.True(VehicleRamps.Up(v));

        Ramp(sim, v, lower: true, Port);
        Assert.True(v.Ramps[Port].Open);
        Assert.Equal(0, v.Ramps[Starboard].Lowered);
        Assert.True(v.DeckOpen);

        Ramp(sim, v, lower: true, Starboard);
        Ramp(sim, v, lower: false, Port);
        Assert.Equal(0, v.Ramps[Port].Lowered);
        Assert.True(v.Ramps[Starboard].Open);
        Assert.True(v.DeckOpen);
        Assert.False(VehicleRamps.Up(v), "it drives with a ramp down");

        Ramp(sim, v, lower: false, Starboard);
        Assert.False(v.DeckOpen);
        Assert.True(VehicleRamps.Up(v));

        Ramp(sim, v, lower: true, RampOrder.All);
        Assert.All(v.Ramps, r => Assert.True(r.Open));
        Ramp(sim, v, lower: false, RampOrder.All);
        Assert.All(v.Ramps, r => Assert.Equal(0, r.Lowered));
    }

    [Fact]
    public void ASideRampLowersOntoTheGroundBesideTheVehicle()
    {
        var (sim, v) = Standing();
        using var _ = sim;

        foreach (int ramp in (ReadOnlySpan<int>)[Port, Starboard])
        {
            Ramp(sim, v, lower: true, ramp);

            var edge = World(v, v.Definition.Ramps[ramp].Edge(1, v.Ramps[ramp].Fit));
            Assert.Equal(SimWorld.Ground, edge.Y, 1.5f);
            Assert.True(MathF.Abs(Local(v, edge).X) > 90, $"the edge at {Local(v, edge)}");
            Assert.True(v.Ramps[ramp].Fit < v.Definition.Ramps[ramp].Lowered);
        }
    }

    [Fact]
    public void SeveralRampsAreSavedEachAndASingleRampsSaveIsAsBefore()
    {
        var (sim, v) = Standing();
        using var _ = sim;
        Ramp(sim, v, lower: true, Starboard);

        ulong down = sim.Hash();
        v.Ramps[Starboard].Down = false;
        Assert.NotEqual(down, sim.Hash());
        v.Ramps[Starboard].Down = true;

        var saved = sim.Save();
        Assert.Contains("\"RampsDown\":[false,true]", Encoding.UTF8.GetString(saved));
        var (loaded, w) = Standing(saved);
        using var __ = loaded;
        Assert.Equal([false, true], w.Ramps.Select(r => r.Down));
        Assert.True(w.Ramps[Starboard].Open);

        using var single = new SimWorld();
        var ship = single.Get(single.Spawn(TestVehicles.Airship));
        single.Send(tick => new RampOrder(ship.Id, true) { Tick = tick });
        single.RunSeconds(2);
        Assert.DoesNotContain("RampsDown", Encoding.UTF8.GetString(single.Save()));
    }

    [Theory]
    [InlineData("\"RampDown\":true", true, false)]
    [InlineData("\"RampDown\":false,\"RampsDown\":[false]", false, false)]
    [InlineData("\"RampDown\":false,\"RampsDown\":[false,true,true]", false, true)]
    public void AnOlderOrOddSaveTakesTheFirstRampsStateAndLeavesTheRestUp(string ramps, bool port, bool starboard)
    {
        string json = $$"""[{"Definition":"{{Platform}}","Pose":[0,1012,0,0,0,0,1],"Riders":[""],{{ramps}},"Damage":0,"Items":null}]""";
        var (sim, v) = Standing(Encoding.UTF8.GetBytes(json));
        using var _ = sim;

        Assert.Equal([port, starboard], v.Ramps.Select(r => r.Down));
        Assert.Equal([port ? 1f : 0, starboard ? 1f : 0], v.Ramps.Select(r => r.Lowered));
    }

    #endregion

    #region Levels

    /// <summary>
    /// A car with its driver put on the platform's deck at (x, z) facing <paramref name="yaw"/>, the deck open (the port ramp down).
    /// </summary>
    static VehicleId CarOnDeck(SimWorld sim, Vehicle v, float x, float z, float yaw)
    {
        Ramp(sim, v, lower: true, Port);
        var car = sim.Spawn(TestVehicles.Car, 400, 0);
        sim.RunSeconds(1);
        Assert.True(sim.Seat(car, sim.AddCharacter(400, 20)));
        var at = OnDeck(v, x, z) + Vector3.Transform(new Vector3(0, 6, 0), v.Rotation);
        sim.Send(tick => new PlaceVehicle(car, at, v.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)) { Tick = tick });
        sim.RunSeconds(2);
        return car;
    }

    /// <summary>
    /// Drives <paramref name="id"/> by direct control at the platform's point (x, z) for <paramref name="seconds"/>.
    /// </summary>
    static void Steer(SimWorld sim, Vehicle v, VehicleId id, float x, float z, float seconds)
    {
        var goal = OnDeck(v, x, z);
        for (int tick = 0; tick < seconds / sim.World.TickSeconds; tick++)
        {
            sim.InTick(_ =>
            {
                var route = sim.Get(id).Route;
                if (route.Goal != goal) route.Set(goal);
                (route.Steering, route.SinceOrder) = (true, 0);
            });
        }
    }

    /// <summary>
    /// How high the car's origin stands over the floor under it.
    /// </summary>
    static float OverFloor(Vehicle v, Vehicle car)
    {
        var local = Local(v, car.Position);
        return local.Y - v.Definition.Deck!.FloorOr(new Vector2(local.X, local.Z));
    }

    [Theory]
    [InlineData(37, -5, 0, 37, 115)]
    [InlineData(37, 120, MathF.PI, 37, -5)]
    public void ACarDrivesUpASlopeOntoARaisedLevelAndDownAgain(float x, float z, float yaw, float toX, float toZ)
    {
        var (sim, v) = Standing();
        using var _ = sim;
        var car = CarOnDeck(sim, v, x, z, yaw);
        float stands = OverFloor(v, sim.Get(car));

        Steer(sim, v, car, toX, toZ, 25);

        var at = Local(v, sim.Get(car).Position);
        Assert.True(Vector2.Distance(new Vector2(at.X, at.Z), new Vector2(toX, toZ)) < 25, $"the car at {at}");
        Assert.Equal(stands, OverFloor(v, sim.Get(car)), 1.5f);
        Assert.True(Vector3.Transform(Vector3.UnitY, sim.Get(car).Rotation).Y > 0.98f, "the car tilted");
    }

    [Fact]
    public void ARailStopsACarDrivingOffARaisedLevelsEdge()
    {
        var (sim, v) = Standing();
        using var _ = sim;
        var car = CarOnDeck(sim, v, 0, 120, MathF.PI);
        float stands = OverFloor(v, sim.Get(car));

        Steer(sim, v, car, 0, 0, 10);

        // Still on the fore deck, not fallen to the main deck under its edge (pushing against the rail lifts its nose a little).
        var at = Local(v, sim.Get(car).Position);
        Assert.True(at.Z > Fore.Min.Y, $"the car at {at}, past the fore deck's edge");
        Assert.True(at.Y - Fore.HeightAt(at.Z) > stands - 1.5f, $"the car at {at}, under the fore deck");
    }

    /// <summary>
    /// A player's character put on the closed deck at (x, z) and taken aboard.
    /// </summary>
    static CharacterId Aboard(SimWorld sim, Vehicle v, float x, float z)
    {
        var id = sim.AddCharacter(0, 300, player: true);
        sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(id, out int slot));
            world.Characters.Next[slot].Position = OnDeck(v, x, z);
        });
        sim.Run(2);
        Assert.Contains(id, v.Aboard);
        return id;
    }

    static Vector3 PlaceOf(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return Assert.IsType<DeckPlace>(sim.World.Characters.Cold(slot)!.Aboard).Local;
    }

    [Fact]
    public void APassengerWalksFromTheMainDeckUpToARaisedLevelAndBackAlongItsFloor()
    {
        var (sim, v) = Standing();
        using var _ = sim;
        var deck = v.Definition.Deck!;
        var walker = Aboard(sim, v, 0, 0);
        Assert.Equal(DeckHeight, PlaceOf(sim, walker).Y, 0.01f);

        foreach (var (x, z) in new[] { (0f, 120f), (0f, 0f) })
        {
            sim.Send(tick => new MoveOrder([walker], OnDeck(v, x, z)) { Tick = tick });
            for (int tick = 0; tick < 40 / sim.World.TickSeconds; tick++)
            {
                sim.Run(1);
                var place = PlaceOf(sim, walker);
                // Always on the floor where it is, never off an edge it may not step down.
                Assert.Equal(deck.FloorOr(new Vector2(place.X, place.Z)), place.Y, 0.01f);
            }

            var at = PlaceOf(sim, walker);
            Assert.True(Vector2.Distance(new Vector2(at.X, at.Z), new Vector2(x, z)) < 3, $"the walker at {at}, its goal at ({x}, {z})");
        }

        Assert.Contains(walker, v.Aboard);
    }

    [Fact]
    public void BuildingsOnEveryLevelAreCarried()
    {
        var (sim, v) = Standing();
        using var _ = sim;
        Ramp(sim, v, lower: true, Port);

        var sites = new[] { (0f, 0f), (0f, 120f), (0f, -120f), (37f, 50f) }.Select((p, i) =>
            (Site: new BuildSite { Id = $"{i + 1}-zone0.0-INGAME", Record = "test-seat", Materials = [], Complete = true }, At: OnDeck(v, p.Item1, p.Item2))).ToList();
        sim.InTick(world =>
        {
            foreach (var (site, at) in sites)
            {
                world.Buildings.Add(site);
                world.Buildings.Move(site, at, v.Rotation);
            }
        });
        sim.RunSeconds(2);
        Ramp(sim, v, lower: false, Port);

        Assert.All(sites, s => Assert.NotNull(s.Site.Carried));
        Assert.All(sites, s => Assert.True(s.Site.Stowed));
    }

    #endregion
}
