using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Cars driven aboard a carrier by a move order to a point on its deck and off it by one to the ground (<see cref="VehicleDeckRoutes"/>): over a
/// back, a front, a port and a starboard ramp from different places and headings, several together and parked apart facing out, turned about
/// on a deck with one ramp and off it nose first (backing off one too narrow to turn on), up a slope to a raised level, refused with a reason
/// when they can't, an order to a carried car leaving its carrier alone, a carried car's engine off on the way, the carrier's own driver told
/// to its deck staying put, and the same run twice the same.
/// </summary>
public class DeckBoardingTests
{
    const string Back = "test-lorry-back", Front = "test-lorry-front", Narrow = "test-lorry-narrow", Broad = "test-lorry-broad", Wide = "test-wide-car", Long = "test-long-car";
    const float DeckHeight = 5;

    /// <summary>
    /// A flat-decked lorry 10 wide and 30 long with a sliding ramp 6 wide at its back or front, a cab on the deck's far end and a gantry over its
    /// middle high enough for a car to pass under.
    /// </summary>
    static VehicleDefinition Lorry(string id, RampSide side)
    {
        float end = side == RampSide.Front ? -1 : 1;
        return new VehicleDefinition(id)
        {
            Name = "Lorry",
            Size = new Vector3(100, 10, 300),
            Mass = 50_000,
            Health = 5000,
            Power = VehiclePower.Engine(500_000),
            Wheels = [.. new[] { -100f, 0, 100 }.SelectMany(z => new[] { new WheelDefinition(new Vector3(40, -5, z), 3) { Driven = true },
                new WheelDefinition(new Vector3(-40, -5, z), 3) { Driven = true } })],
            Seats = [new SeatDefinition(new Vector3(0, 12, 130 * end)) { Name = "Driver", Driver = true }],
            Boxes = [new BodyBox(new Vector3(0, 15, 130 * end), new Vector3(40, 20, 30)), new BodyBox(new Vector3(0, 30, -20 * end), new Vector3(96, 4, 10))],
            Deck = new DeckDefinition(new Vector2(-48, -146), new Vector2(48, 146), DeckHeight),
            Ramp = new RampDefinition(new Vector3(0, 4.5f, -150 * end), 60, 50)
            {
                Side = side, Slides = true, Lowered = 0.35f, Seconds = 1, Gate = new RampGate(6) { Sink = 7 },
            },
        };
    }

    /// <summary>
    /// The back-ramped lorry 4 wide: no room on its deck to turn a car about.
    /// </summary>
    static VehicleDefinition NarrowLorry() => Lorry(Narrow, RampSide.Back) with
    {
        Size = new Vector3(40, 10, 300),
        Wheels = [.. new[] { -100f, 0, 100 }.SelectMany(z => new[] { new WheelDefinition(new Vector3(16, -5, z), 3) { Driven = true },
            new WheelDefinition(new Vector3(-16, -5, z), 3) { Driven = true } })],
        Boxes = [new BodyBox(new Vector3(0, 15, 130), new Vector3(36, 20, 30))],
        Deck = new DeckDefinition(new Vector2(-19, -146), new Vector2(19, 146), DeckHeight),
        Ramp = new RampDefinition(new Vector3(0, 4.5f, -150), 30, 50) { Side = RampSide.Back, Slides = true, Lowered = 0.35f, Seconds = 1 },
    };

    /// <summary>
    /// A lorry 20 wide, its port side one ramp 25 wide: a long car's way in over it takes more of the deck's cells than the places tried for one.
    /// </summary>
    static VehicleDefinition BroadLorry() => Lorry(Broad, RampSide.Back) with
    {
        Size = new Vector3(200, 10, 300),
        Wheels = [.. new[] { -100f, 0, 100 }.SelectMany(z => new[] { new WheelDefinition(new Vector3(90, -5, z), 3) { Driven = true },
            new WheelDefinition(new Vector3(-90, -5, z), 3) { Driven = true } })],
        Boxes = [],
        Deck = new DeckDefinition(new Vector2(-98, -146), new Vector2(98, 146), DeckHeight),
        Ramp = new RampDefinition(new Vector3(99, 4.5f, 0), 250, 50) { Side = RampSide.Port, Slides = true, Lowered = 0.35f, Seconds = 1 },
    };

    static IReadOnlyDictionary<string, VehicleDefinition> Definitions()
    {
        var all = TestVehicles.All.ToDictionary();
        all[Back] = Lorry(Back, RampSide.Back);
        all[Narrow] = NarrowLorry();
        all[Broad] = BroadLorry();
        all[Front] = Lorry(Front, RampSide.Front);
        all[DeckLevelTests.PlatformDefinition.Id] = DeckLevelTests.PlatformDefinition;
        all[TestDrives.SlowSteam] = TestDrives.SlowSteamCar;
        all[Wide] = TestVehicles.CarDefinition with { Id = Wide, Name = "Wide car", Size = new Vector3(60, 6, 24) };
        all[Long] = TestVehicles.CarDefinition with
        {
            Id = Long, Name = "Long car", Size = new Vector3(15, 6, 80), Wheels = [.. TestVehicles.CarDefinition.Wheels.Select(w => w with
            {
                Mount = w.Mount with { Z = MathF.CopySign(30, w.Mount.Z) },
            })],
        };
        return all;
    }

    /// <summary>
    /// A world with <paramref name="carrier"/> standing at the origin facing +z, the ramps <paramref name="ramps"/> lowered.
    /// </summary>
    static (SimWorld Sim, Vehicle Carrier) Carrier(string carrier, params int[] ramps)
    {
        var sim = new SimWorld(definitions: Definitions());
        var c = sim.Get(sim.Spawn(carrier));
        sim.RunSeconds(2);
        foreach (int ramp in ramps) Ramp(sim, c, true, ramp);
        return (sim, c);
    }

    static void Ramp(SimWorld sim, Vehicle c, bool lower, int ramp)
    {
        sim.Send(tick => new RampOrder(c.Id, lower) { Ramp = ramp, Tick = tick });
        sim.RunSeconds(1.5f);
    }

    /// <summary>
    /// A car of <paramref name="kind"/> at (x, z) facing <paramref name="yaw"/>, its player's driver seated.
    /// </summary>
    static (VehicleId Car, CharacterId Driver) Car(SimWorld sim, float x, float z, float yaw, string kind = TestVehicles.Car)
    {
        var car = sim.Spawn(kind, x, z, yaw);
        var driver = sim.AddCharacter(x + 30, z, player: true);
        Assert.True(sim.Seat(car, driver));
        sim.RunSeconds(1);
        return (car, driver);
    }

    static Vector3 World(Vehicle v, Vector3 local) => v.Position + Vector3.Transform(local, v.Rotation);

    static Vector3 Local(Vehicle v, Vector3 world) => Vector3.Transform(world - v.Position, Quaternion.Conjugate(v.Rotation));

    /// <summary>
    /// The world's point on the carrier's floor at (x, z) of its space.
    /// </summary>
    static Vector3 OnDeck(Vehicle c, float x, float z) => World(c, new Vector3(x, c.Definition.Deck!.FloorOr(new Vector2(x, z)), z));

    static void Order(SimWorld sim, Vector3 goal, params CharacterId[] drivers) =>
        sim.Send(tick => new MoveOrder([.. drivers], goal) { Tick = tick });

    /// <summary>
    /// Runs until none of <paramref name="cars"/> has an order left, at most <paramref name="seconds"/>; whether they are all done.
    /// </summary>
    static bool Done(SimWorld sim, float seconds, params VehicleId[] cars)
    {
        for (float t = 0; t < seconds; t += 0.5f)
        {
            sim.RunSeconds(0.5f);
            if (cars.All(id => sim.Get(id).Route is { Goal: null, Final: null })) return true;
        }

        return false;
    }

    /// <summary>
    /// The clear gap between two bodies' footprints (units; separating axes of the two boxes, flat).
    /// </summary>
    static float Gap(Vehicle a, Vehicle b)
    {
        static (Vector2 At, Vector2 Along, Vector2 Half) Box(Vehicle v) =>
            (new(v.Position.X, v.Position.Z), Vector2.Normalize(new Vector2(v.Forward.X, v.Forward.Z)), new(v.Definition.HalfWidth, v.Definition.Size.Z / 2));

        var (pa, ua, ha) = Box(a);
        var (pb, ub, hb) = Box(b);
        float Reach(Vector2 axis, Vector2 along, Vector2 half) =>
            MathF.Abs(Vector2.Dot(axis, new Vector2(along.Y, -along.X))) * half.X + MathF.Abs(Vector2.Dot(axis, along)) * half.Y;

        float gap = float.MinValue;
        foreach (var axis in (ReadOnlySpan<Vector2>)[ua, new(ua.Y, -ua.X), ub, new(ub.Y, -ub.X)])
            gap = MathF.Max(gap, MathF.Abs(Vector2.Dot(pb - pa, axis)) - Reach(axis, ua, ha) - Reach(axis, ub, hb));
        return gap;
    }

    /// <summary>
    /// Whether the car faces the way out of the carrier's ramp <paramref name="ramp"/> (within 30 degrees).
    /// </summary>
    static bool FacesOut(Vehicle c, Vehicle car, int ramp = 0)
    {
        var forward = Local(c, c.Position + car.Forward) - Local(c, c.Position);
        return Vector2.Dot(Vector2.Normalize(new Vector2(forward.X, forward.Z)), Vector2.Normalize(new Vector2(c.Definition.Ramps[ramp].Outward.X,
            c.Definition.Ramps[ramp].Outward.Z))) > MathF.Cos(0.55f);
    }

    /// <summary>
    /// Runs until none of <paramref name="car"/>'s order is left, at most <paramref name="seconds"/>, noting the way it drives each time its
    /// middle crosses ramp <paramref name="ramp"/>'s hinge going out: whether it is done and the speeds it crossed at (positive: ahead).
    /// </summary>
    static (bool Done, List<float> Crossings) Leaving(SimWorld sim, Vehicle c, VehicleId car, float seconds, int ramp = 0)
    {
        var crossings = new List<float>();
        var hinge = c.Definition.Ramps[ramp];
        float Depth() => hinge.ToRamp(Local(c, sim.Get(car).Position)).Z;
        float before = Depth();
        for (float t = 0; t < seconds; t += 0.1f)
        {
            sim.RunSeconds(0.1f);
            float depth = Depth();
            if (before >= 0 && depth < 0) crossings.Add(sim.Get(car).Speed);
            before = depth;
            if (sim.Get(car).Route is { Goal: null, Final: null }) return (true, crossings);
        }

        return (false, crossings);
    }

    static float Off(Vehicle c, Vehicle car, Vector3 goal) =>
        Vector2.Distance(new Vector2(Local(c, car.Position).X, Local(c, car.Position).Z), new Vector2(Local(c, goal).X, Local(c, goal).Z));

    #region Aboard and off

    [Theory]
    [InlineData(Back, 0, -80, -500, 0f, 0, 60)]
    [InlineData(Back, 0, 150, -450, 1.2f, -20, 100)]
    [InlineData(Back, 0, -250, -350, MathF.PI, 20, -60)]
    [InlineData(Front, 0, 60, 500, MathF.PI, 0, -60)]
    [InlineData(Front, 0, -200, 420, 2.2f, 10, -100)]
    [InlineData(Front, 0, 250, 250, -1.5f, -15, 40)]
    [InlineData("test-platform", 0, 450, 40, -1.6f, 0, -30)]
    [InlineData("test-platform", 0, 400, -250, 0.4f, 10, 0)]
    [InlineData("test-platform", 1, -450, -40, 1.6f, -10, -30)]
    [InlineData("test-platform", 1, -350, 260, 2.8f, 0, 10)]
    public void ACarDrivesAboardOverTheRampAndOffAgain(string carrier, int ramp, float x, float z, float yaw, float toX, float toZ)
    {
        var (sim, c) = Carrier(carrier, ramp);
        using var _ = sim;
        var (car, driver) = Car(sim, x, z, yaw);
        sim.World.TakeMessages();

        var goal = OnDeck(c, toX, toZ);
        Order(sim, goal, driver);
        Assert.True(Done(sim, 120, car), $"still going at {Local(c, sim.Get(car).Position)}");
        Assert.Empty(sim.World.TakeMessages());
        Assert.True(VehicleLoads.OnDeck(sim.Get(car), c), $"not aboard: at {Local(c, sim.Get(car).Position)}");
        Assert.True(Off(c, sim.Get(car), goal) < 40, $"parked at {Local(c, sim.Get(car).Position)}, ordered to ({toX}, {toZ})");

        var ashore = new Vector3(x, SimWorld.Ground, z);
        Order(sim, ashore, driver);
        Assert.True(Done(sim, 120, car), $"still leaving at {Local(c, sim.Get(car).Position)}");
        Assert.Empty(sim.World.TakeMessages());
        Assert.False(VehicleLoads.OnDeck(sim.Get(car), c));
        Assert.True(Vector2.Distance(new Vector2(sim.Get(car).Position.X, sim.Get(car).Position.Z), new Vector2(x, z)) < 80,
            $"ended at {sim.Get(car).Position}, ordered to ({x}, {z})");
    }

    /// <summary>
    /// A trip aboard is one order to the display (<see cref="VehicleSnapshot.Ordered"/>) from the moment it is given until the car is parked, also for
    /// one that waits its turn before the ramp; a stop ends it on any stage.
    /// </summary>
    [Fact]
    public void AnOrderAboardIsUnderWayOnEveryStageAndAStopEndsIt()
    {
        var (sim, c) = Carrier(Back, 0);
        using var _ = sim;
        var cars = new[] { Car(sim, -80, -500, 0), Car(sim, 80, -520, 0) };
        bool Ordered(VehicleId id) => sim.Vehicles.View(sim.World, id)!.Ordered;
        Order(sim, OnDeck(c, 0, 60), cars[0].Driver, cars[1].Driver);
        sim.RunClick();
        bool waited = false;
        for (float t = 0; t < 120 && cars.Any(x => Ordered(x.Car)); t += 0.5f)
        {
            sim.RunSeconds(0.5f);
            waited |= t > 5 && cars.Any(x => Ordered(x.Car) && sim.Get(x.Car).GroundSpeed < 1);
            Assert.All(cars, x => Assert.True(Ordered(x.Car) || VehicleLoads.OnDeck(sim.Get(x.Car), c)));
        }

        Assert.True(waited, "neither had to wait");
        Assert.All(cars, x => Assert.False(Ordered(x.Car)));

        Order(sim, new Vector3(0, SimWorld.Ground, -900), cars[0].Driver, cars[1].Driver);
        sim.RunSeconds(2);
        Assert.All(cars, x => Assert.True(Ordered(x.Car)));
        foreach (var (car, _) in cars) sim.Send(tick => new StopVehicle(car) { Tick = tick });
        sim.Run(1);
        Assert.All(cars, x => Assert.True(!Ordered(x.Car) && sim.Get(x.Car).Route is { Goal: null, Final: null }));
        sim.RunSeconds(5);
        Assert.All(cars, x => Assert.True(sim.Get(x.Car).GroundSpeed < 1));
    }

    [Fact]
    public void SeveralCarsOrderedTogetherBoardOneAfterAnotherAndParkApart()
    {
        var (sim, c) = Carrier(Back, 0);
        using var _ = sim;
        var cars = new[] { Car(sim, -60, -450, 0), Car(sim, 0, -480, 0), Car(sim, 60, -450, 0.3f) };

        Order(sim, OnDeck(c, 0, 60), [.. cars.Select(k => k.Driver)]);
        Assert.True(Done(sim, 240, [.. cars.Select(k => k.Car)]), "not all of them aboard");
        Assert.Empty(sim.World.TakeMessages());

        var prints = cars.Select(k => sim.Get(k.Car)).ToList();
        Assert.All(prints, car => Assert.True(VehicleLoads.OnDeck(car, c), $"not aboard: at {Local(c, car.Position)}"));
        for (int a = 0; a < prints.Count; a++)
            for (int b = a + 1; b < prints.Count; b++)
                Assert.True(Gap(prints[a], prints[b]) >= 3, $"parked {Gap(prints[a], prints[b]):0.0} apart: {Local(c, prints[a].Position)} and {Local(c, prints[b].Position)}");
        Assert.All(prints, car => Assert.True(FacesOut(c, car), $"parked facing in at {Local(c, car.Position)}"));

        // And off again together.
        Order(sim, new Vector3(0, SimWorld.Ground, -500), [.. cars.Select(k => k.Driver)]);
        Assert.True(Done(sim, 240, [.. cars.Select(k => k.Car)]), "not all of them off");
        Assert.All(cars, k => Assert.False(VehicleLoads.OnDeck(sim.Get(k.Car), c)));
    }

    /// <summary>
    /// A car whose steam takes longer to get up than anybody waits for a ramp to be free: it waits where it stands and neither takes the ramp nor
    /// gives its order up; one sent after it goes aboard and off meanwhile; then it boards, and off the deck it goes the same way.
    /// </summary>
    [Fact]
    public void ACarGettingUpSteamWaitsForItWithoutHoldingUpTheRamp()
    {
        var (sim, c) = Carrier(Back, 0);
        using var _ = sim;
        var (cold, coldDriver) = Car(sim, 0, -400, 0, TestDrives.SlowSteam);
        var (car, driver) = Car(sim, 80, -450, 0);
        var ashore = new Vector3(80, SimWorld.Ground, -450);
        sim.World.TakeMessages();
        void Waits(float seconds)
        {
            for (float t = 0; t < seconds; t += 1)
            {
                sim.RunSeconds(1);
                if (sim.Get(cold) is not { Awaits: true, GroundSpeed: < 1 }) Assert.Fail($"it waits no more after {t} s: {string.Join(" / ", sim.World.TakeMessages())}");
            }
        }

        Order(sim, OnDeck(c, 20, 60), coldDriver);
        Waits(5);
        Assert.Contains("gets up steam", Assert.Single(sim.World.TakeMessages()));
        Order(sim, OnDeck(c, -20, 60), driver);
        Assert.True(Done(sim, 50, car), $"held up at {Local(c, sim.Get(car).Position)}");
        Assert.True(VehicleLoads.OnDeck(sim.Get(car), c));
        Order(sim, ashore, driver);
        Assert.True(Done(sim, 50, car), $"held up aboard at {Local(c, sim.Get(car).Position)}");
        Waits(5);
        Assert.Empty(sim.World.TakeMessages());

        TestDrives.Heat(sim, sim.Get(cold));
        Assert.True(Done(sim, 120, cold), $"still going at {Local(c, sim.Get(cold).Position)}");
        Assert.True(VehicleLoads.OnDeck(sim.Get(cold), c), $"not aboard: at {Local(c, sim.Get(cold).Position)}");

        TestDrives.Heat(sim, sim.Get(cold), SteamPlant.Ambient);
        Order(sim, new Vector3(0, SimWorld.Ground, -500), coldDriver);
        Waits(60);
        Assert.Contains("gets up steam", Assert.Single(sim.World.TakeMessages()));
        TestDrives.Heat(sim, sim.Get(cold));
        Assert.True(Done(sim, 120, cold), $"still leaving at {Local(c, sim.Get(cold).Position)}");
        Assert.False(VehicleLoads.OnDeck(sim.Get(cold), c));
        Assert.Empty(sim.World.TakeMessages());
    }

    /// <summary>
    /// What makes an order aboard impossible is told at once, not once the steam is up.
    /// </summary>
    [Fact]
    public void ACarWithoutSteamIsRefusedAClosedDeckAtOnce()
    {
        var (sim, c) = Carrier(Back);
        using var _ = sim;
        var (cold, driver) = Car(sim, 0, -400, 0, TestDrives.SlowSteam);
        sim.World.TakeMessages();

        Order(sim, OnDeck(c, 0, 60), driver);
        sim.RunSeconds(5);

        Assert.True(sim.Get(cold).Route is { Goal: null, Final: null });
        Assert.Contains(sim.World.TakeMessages(), m => !m.Contains("gets up steam"));
    }

    [Fact]
    public void LeavingTakesTheRampThatLeadsToTheGoal()
    {
        var (sim, c) = Carrier(DeckLevelTests.PlatformDefinition.Id, 0, 1);
        using var _ = sim;
        var (car, driver) = Car(sim, 400, 0, -MathF.PI / 2);
        Order(sim, OnDeck(c, 0, 0), driver);
        Assert.True(Done(sim, 120, car));

        // The goal lies off the starboard side (-x): it leaves by the starboard ramp though it came in by the port one.
        sim.World.TakeMessages();
        Order(sim, new Vector3(-400, SimWorld.Ground, 0), driver);
        Assert.True(Done(sim, 120, car));
        Assert.Empty(sim.World.TakeMessages());
        Assert.True(sim.Get(car).Position.X < -200, $"left by the port ramp: at {sim.Get(car).Position}");
    }

    [Theory]
    [InlineData(0, -450, 0f)]
    [InlineData(80, -400, MathF.PI)]
    public void ACarTurnsAboutOnADeckWithOneRampAndLeavesNoseFirst(float x, float z, float yaw)
    {
        var (sim, c) = Carrier(Back, 0);
        using var _ = sim;
        var (car, driver) = Car(sim, x, z, yaw);
        Order(sim, OnDeck(c, 0, 40), driver);
        Assert.True(Done(sim, 120, car), $"still going at {Local(c, sim.Get(car).Position)}");
        Assert.True(VehicleLoads.OnDeck(sim.Get(car), c));
        Assert.True(FacesOut(c, sim.Get(car)), $"parked facing in at {Local(c, sim.Get(car).Position)}");

        sim.World.TakeMessages();
        Order(sim, new Vector3(0, SimWorld.Ground, -500), driver);
        sim.RunClick();
        var (done, crossings) = Leaving(sim, c, car, 120);
        Assert.True(done, $"still leaving at {Local(c, sim.Get(car).Position)}");
        Assert.Empty(sim.World.TakeMessages());
        Assert.False(VehicleLoads.OnDeck(sim.Get(car), c));
        Assert.NotEmpty(crossings);
        Assert.All(crossings, speed => Assert.True(speed > 0, $"backed out over the hinge at {speed}"));
    }

    [Fact]
    public void OnADeckTooNarrowToTurnACarBacksOff()
    {
        var (sim, c) = Carrier(Narrow, 0);
        using var _ = sim;
        var (car, driver) = Car(sim, 0, -450, 0);
        Order(sim, OnDeck(c, 0, 40), driver);
        Assert.True(Done(sim, 120, car), $"still going at {Local(c, sim.Get(car).Position)}");
        Assert.True(VehicleLoads.OnDeck(sim.Get(car), c));

        Order(sim, new Vector3(0, SimWorld.Ground, -500), driver);
        sim.RunClick();
        var (done, crossings) = Leaving(sim, c, car, 120);
        Assert.True(done, $"still leaving at {Local(c, sim.Get(car).Position)}");
        Assert.False(VehicleLoads.OnDeck(sim.Get(car), c));
        Assert.NotEmpty(crossings);
        Assert.All(crossings, speed => Assert.True(speed < 0, $"drove out nose first at {speed}"));
    }

    [Fact]
    public void ACarriersDriverOrderedOntoItsOwnDeckWithACarLeavesTheCarrierWhereItIs()
    {
        var (sim, c) = Carrier(Back, 0);
        using var _ = sim;
        var captain = sim.AddCharacter(80, 0, player: true);
        Assert.True(sim.Seat(c.Id, captain));
        var (car, driver) = Car(sim, 0, -450, 0);
        var at = c.Position;

        Order(sim, OnDeck(c, 0, 40), driver, captain);
        sim.RunSeconds(1);
        Assert.Null(c.Route.Goal);
        Assert.True(Done(sim, 120, car));
        Assert.True(VehicleLoads.OnDeck(sim.Get(car), c));
        Assert.True(Vector3.Distance(at, c.Position) < 2, $"the carrier moved to {c.Position}");
    }

    [Fact]
    public void AnOrderToARaisedLevelTakesTheSlope()
    {
        var (sim, c) = Carrier(DeckLevelTests.PlatformDefinition.Id, 0);
        using var _ = sim;
        var (car, driver) = Car(sim, 400, 0, -MathF.PI / 2);
        Order(sim, OnDeck(c, 0, 0), driver);
        Assert.True(Done(sim, 120, car));

        var fore = OnDeck(c, 0, 115);
        sim.World.TakeMessages();
        Order(sim, fore, driver);
        Assert.True(Done(sim, 120, car), $"still going at {Local(c, sim.Get(car).Position)}");
        Assert.Empty(sim.World.TakeMessages());
        var at = Local(c, sim.Get(car).Position);
        Assert.True(at.Z > 80, $"not on the fore deck: at {at}");
        Assert.True(Off(c, sim.Get(car), fore) < 40, $"parked at {at}");

        // And back down onto the main deck.
        Order(sim, OnDeck(c, 0, -10), driver);
        Assert.True(Done(sim, 120, car));
        Assert.True(MathF.Abs(Local(c, sim.Get(car).Position).Z) < 60, $"not back on the main deck: at {Local(c, sim.Get(car).Position)}");
    }

    #endregion

    [Fact]
    public void AnOrderJustInsideAWideRampParksBeyondItsWayIn()
    {
        var (sim, c) = Carrier(Broad, 0);
        using var _ = sim;
        var (car, driver) = Car(sim, 350, 0, -MathF.PI / 2, Long);
        sim.World.TakeMessages();

        Order(sim, OnDeck(c, 90, 0), driver);
        Assert.True(Done(sim, 240, car), $"still going at {Local(c, sim.Get(car).Position)}");
        Assert.Empty(sim.World.TakeMessages());
        Assert.True(VehicleLoads.OnDeck(sim.Get(car), c), $"not aboard: at {Local(c, sim.Get(car).Position)}");
    }

    #region By hand

    /// <summary>
    /// Orders <paramref name="driver"/> to <paramref name="goal"/> every tick for <paramref name="seconds"/>, as a held right button does.
    /// </summary>
    static void Hold(SimWorld sim, Vector3 goal, float seconds, CharacterId driver)
    {
        for (int tick = 0; tick < seconds / sim.World.TickSeconds; tick++)
        {
            Order(sim, goal, driver);
            sim.Run(1);
        }
    }

    [Fact]
    public void AHeldButtonDrivesACarStraightUpTheRampAndOffAgain()
    {
        var (sim, c) = Carrier(Back, 0);
        using var _ = sim;
        var (car, driver) = Car(sim, 0, -300, 0);
        sim.World.TakeMessages();

        Hold(sim, OnDeck(c, 0, 60), 1, driver);
        Assert.True(sim.Get(car).Route is { Steering: true, Trip: null, Final: null }, "not under direct control");
        Hold(sim, OnDeck(c, 0, 60), 20, driver);
        Assert.True(VehicleLoads.OnDeck(sim.Get(car), c), $"not aboard: at {Local(c, sim.Get(car).Position)}");

        // Let go near the point: it stays there.
        sim.RunSeconds(3);
        Assert.True(sim.Get(car).Route is { Goal: null, Final: null });
        Assert.True(sim.Get(car).GroundSpeed < 1);

        Hold(sim, new Vector3(0, SimWorld.Ground, -500), 1, driver);
        Assert.True(sim.Get(car).Route is { Steering: true, Trip: null, Final: null }, "not under direct control");
        Assert.Empty(sim.World.TakeMessages());
    }

    /// <summary>
    /// A click's button is down for some ticks: orders in succession, but no direct control, also to a point so near that a held button let go
    /// there would end the drive.
    /// </summary>
    [Fact]
    public void AClickOnADeckIsOneOrder()
    {
        var (sim, c) = Carrier(Back, 0);
        using var _ = sim;
        var (car, driver) = Car(sim, 0, -260, 0);
        var goal = OnDeck(c, 0, -90);
        Hold(sim, goal, 0.15f, driver);
        sim.RunClick();
        Assert.True(sim.Get(car).Route is { Steering: false, Trip: not null, Final: not null });
        Assert.True(Done(sim, 60, car));
        Assert.True(VehicleLoads.OnDeck(sim.Get(car), c), $"not aboard: at {Local(c, sim.Get(car).Position)}");

        // Refused: told once.
        Ramp(sim, c, false, 0);
        var captain = sim.AddCharacter(80, 0, player: true);
        Assert.True(sim.Seat(c.Id, captain));
        sim.RunSeconds(1);
        sim.World.TakeMessages();
        Hold(sim, new Vector3(0, SimWorld.Ground, -500), 0.15f, driver);
        sim.RunSeconds(2);
        Assert.Single(sim.World.TakeMessages());
    }

    [Fact]
    public void AHeldButtonLetGoFarFromItsPointOnTheDeckStopsTheCarWhereItIs()
    {
        var (sim, c) = Carrier(Back, 0);
        using var _ = sim;
        var (car, driver) = Car(sim, 60, -600, 0.5f);
        sim.World.TakeMessages();

        Hold(sim, OnDeck(c, 0, 60), 1.5f, driver);
        var from = sim.Get(car).Position;
        sim.RunSeconds(3);
        Assert.Empty(sim.World.TakeMessages());
        Assert.True(sim.Get(car).Route is { Goal: null, Final: null, Trip: null } && sim.Get(car).GroundSpeed < 1);
        Assert.True(Vector3.Distance(from, sim.Get(car).Position) < 40, $"went on to {Local(c, sim.Get(car).Position)}");
    }

    #endregion

    #region Refused

    [Fact]
    public void ACarIsRefusedAboardAClosedDeckAndStays()
    {
        var (sim, c) = Carrier(Back);
        using var _ = sim;
        var (car, driver) = Car(sim, 0, -450, 0);
        var start = sim.Get(car).Position;
        sim.World.TakeMessages();

        Order(sim, OnDeck(c, 0, 0), driver);
        sim.RunSeconds(3);
        Assert.Single(sim.World.TakeMessages());
        Assert.Null(sim.Get(car).Route.Final);
        Assert.True(Vector3.Distance(start, sim.Get(car).Position) < 2);
    }

    [Fact]
    public void ACarTooWideForTheRampIsRefused()
    {
        var (sim, c) = Carrier(Back, 0);
        using var _ = sim;
        var (car, driver) = Car(sim, 0, -450, 0, Wide);
        var start = sim.Get(car).Position;
        sim.World.TakeMessages();

        Order(sim, OnDeck(c, 0, 0), driver);
        sim.RunSeconds(3);
        Assert.Single(sim.World.TakeMessages());
        Assert.Null(sim.Get(car).Route.Final);
        Assert.True(Vector3.Distance(start, sim.Get(car).Position) < 2);
    }

    [Fact]
    public void ACarriedCarsOrderIsRefusedAndLeavesItsCarrierAlone()
    {
        var (sim, c) = Carrier(Back, 0);
        using var _ = sim;
        var (car, driver) = Car(sim, 0, -450, 0);
        Order(sim, OnDeck(c, 0, 60), driver);
        Assert.True(Done(sim, 120, car));
        var captain = sim.AddCharacter(80, 0, player: true);
        Assert.True(sim.Seat(c.Id, captain));
        Ramp(sim, c, false, 0);
        sim.RunSeconds(2);
        Assert.NotNull(sim.Get(car).Carrier);
        sim.World.TakeMessages();

        Order(sim, new Vector3(0, SimWorld.Ground, -500), driver);
        sim.RunSeconds(3);
        Assert.Single(sim.World.TakeMessages());
        Assert.Null(sim.Get(car).Route.Goal);
        Assert.Null(sim.Get(car).Route.Final);
        Assert.Null(c.Route.Goal);
        Assert.NotNull(sim.Get(car).Carrier);
    }

    /// <summary>
    /// The deck's motion is no reason for a carried car's driver to keep the engine on.
    /// </summary>
    [Fact]
    public void ACarriedCarsDriverStopsItsEngineOnTheWay()
    {
        var (sim, c) = Carrier(Back, 0);
        using var _ = sim;
        var (id, driver) = Car(sim, 0, -450, 0);
        Order(sim, OnDeck(c, 0, 60), driver);
        Assert.True(Done(sim, 120, id));
        var captain = sim.AddCharacter(80, 0, player: true);
        Assert.True(sim.Seat(c.Id, captain));
        Ramp(sim, c, false, 0);
        sim.RunSeconds(2);
        var car = sim.Get(id);
        Assert.NotNull(car.Carrier);

        Order(sim, new Vector3(0, SimWorld.Ground, 20_000), captain);
        sim.RunSeconds(VehicleEngines.IdleMost + 2);

        Assert.True(VehicleExits.Moving(c) && car.GroundSpeed > VehicleExits.ExitSpeed, $"the carrier goes at {c.GroundSpeed}, its car at {car.GroundSpeed}");
        Assert.Equal(driver, car.Driver);
        Assert.False(car.EngineOn);
    }

    #endregion

    [Fact]
    public void BoardingRunsTheSameTwice()
    {
        ulong Run()
        {
            var (sim, c) = Carrier(Back, 0);
            using var _ = sim;
            var (car, driver) = Car(sim, 40, -450, 0.5f);
            Order(sim, OnDeck(c, 0, 60), driver);
            sim.RunSeconds(20);
            return sim.Hash();
        }

        Assert.Equal(Run(), Run());
    }
}
