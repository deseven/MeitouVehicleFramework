using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Decks of several levels (<see cref="DeckDefinition.Levels"/>): a passenger sent to another level walks there by the stairs at its own speed,
/// round the stairwell and the room under the stairs, on a standing vehicle and on a moving one, rides along on every level, is thrown by the tilt
/// from every level and stands on its level's own floor; once the deck is open every passenger is the navmesh's; a deck of one level is carried as
/// before.
/// </summary>
public class DeckLevelTests
{
    /// <summary>
    /// How near its goal a passenger must stop (units: the deck's arrival distance and a little).
    /// </summary>
    const float Near = 1;

    internal static CharacterCold Cold(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!;
    }

    internal static Vector3 Position(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Previous[slot].Position;
    }

    internal static Vector3 World(Vehicle v, Vector3 local) => v.Position + Vector3.Transform(local, v.Rotation);

    static Vector3 Local(Vehicle v, Vector3 world) => Vector3.Transform(world - v.Position, Quaternion.Conjugate(v.Rotation));

    /// <summary>
    /// A character put at <paramref name="local"/> of vehicle <paramref name="id"/>'s space, taken aboard there over the next tick.
    /// </summary>
    internal static CharacterId Aboard(SimWorld sim, VehicleId id, Vector3 local)
    {
        var who = sim.AddCharacter(0, -200);
        sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(who, out int slot));
            world.Characters.Next[slot].Position = World(sim.Get(id), local);
        });
        sim.Run(1);
        Assert.NotNull(Cold(sim, who).Deck);
        return who;
    }

    /// <summary>
    /// A move order to <paramref name="who"/> to the point <paramref name="local"/> of vehicle <paramref name="id"/>'s space where the vehicle is
    /// now.
    /// </summary>
    internal static void Order(SimWorld sim, CharacterId who, VehicleId id, Vector3 local)
    {
        var at = World(sim.Get(id), local);
        sim.Send(tick => new MoveOrder([who], at) { Tick = tick });
    }

    /// <summary>
    /// Runs ticks until <paramref name="who"/> stands still on level <paramref name="level"/> (at most <paramref name="seconds"/>), noting whether it
    /// was ever on the stairs between the two levels' heights; true when it got there. <paramref name="each"/> sees its place every tick.
    /// </summary>
    static bool WalkTo(SimWorld sim, CharacterId who, int level, float seconds, out bool climbed, Action<DeckPlace>? each = null)
    {
        climbed = false;
        int ticks = (int)MathF.Ceiling(seconds / sim.World.TickSeconds);
        for (int t = 0; t < ticks; t++)
        {
            sim.Run(1);
            var place = Cold(sim, who).Deck!;
            each?.Invoke(place);
            climbed |= place.Stairs >= 0 && place.Local.Y > TestVehicles.HoldHeight + 1 && place.Local.Y < TestVehicles.UpperDeck - 1;
            if (place is { Goal: null, Stairs: < 0 } && place.Level == level) return true;
        }

        return false;
    }

    /// <summary>
    /// Asserts that <paramref name="who"/> stands on vehicle <paramref name="id"/>'s level <paramref name="level"/> at (x, z) of
    /// <paramref name="local"/>, on its level's carrier, where the vehicle has that place in the world.
    /// </summary>
    static void At(SimWorld sim, CharacterId who, VehicleId id, int level, Vector3 local)
    {
        var v = sim.Get(id);
        var place = Cold(sim, who).Deck!;
        Assert.Equal(level, place.Level);
        Assert.Equal(id.LevelCarrier(level), place.Carrier);
        Assert.Equal(v.Definition.Deck!.HeightOf(level)!.Value, place.Local.Y, 0.01f);
        Assert.True(Vector2.Distance(new(place.Local.X, place.Local.Z), new(local.X, local.Z)) < Near, $"stopped at {place.Local}, sent to {local}");
        Assert.True(Vector3.Distance(Position(sim, who), World(v, place.Local)) < Near, "not where the vehicle carries its place");
    }

    /// <summary>
    /// Places on the hold truck: on its deck behind the stairwell, in its hold beside the room under the stairs, and on its deck past the stairs'
    /// head (each way round the stairwell or the stairs).
    /// </summary>
    internal static readonly Vector3 OnDeck = new(-6, TestVehicles.UpperDeck, -14), InHold = new(-6, TestVehicles.HoldHeight, 12),
        PastStairs = new(2, TestVehicles.UpperDeck, 14);

    /// <summary>
    /// The places on the one-level deck truck.
    /// </summary>
    static readonly Vector3 OnSmallDeck = new(0, TestVehicles.DeckHeight, -6), BackOnSmallDeck = new(1, TestVehicles.DeckHeight, -9);

    /// <summary>
    /// The hold truck's stairs.
    /// </summary>
    static StairsShape Stairs => StairsShape.Of(TestVehicles.HoldTruckDefinition.Deck!, TestVehicles.HoldTruckDefinition.Deck!.Stairs[0])!.Value;

    [Fact]
    public void APassengerWalksDownTheStairsToAPointInTheHoldAndBackUpOnAStandingTruck()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var who = Aboard(sim, id, OnDeck);
        At(sim, who, id, 0, OnDeck);

        Order(sim, who, id, InHold);
        Assert.True(WalkTo(sim, who, TestVehicles.Hold, 30, out bool down), "never got to the hold");
        Assert.True(down, "got to the hold without going along the stairs");
        At(sim, who, id, TestVehicles.Hold, InHold);
        Assert.Equal([TestVehicles.Hold], sim.Vehicles.View(sim.World, id)!.AboardLevels);

        Order(sim, who, id, PastStairs);
        Assert.True(WalkTo(sim, who, 0, 30, out bool up), "never got back to the deck");
        Assert.True(up, "got to the deck without going along the stairs");
        At(sim, who, id, 0, PastStairs);
        Assert.Equal([0], sim.Vehicles.View(sim.World, id)!.AboardLevels);
    }

    [Fact]
    public void APassengerWalksDownToTheHoldAndBackUpWhileTheTruckDrivesAndRidesAlongOnBoth()
    {
        const float Moving = 20;
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var who = Aboard(sim, id, OnDeck);
        var driver = sim.AddCharacter(-40, 0);
        Assert.True(sim.Seat(id, driver));
        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 3000));
        sim.RunSeconds(4);
        Assert.True(sim.Get(id).GroundSpeed > Moving, $"the truck is not under way ({sim.Get(id).GroundSpeed:0.0})");

        Order(sim, who, id, InHold);
        Assert.True(WalkTo(sim, who, TestVehicles.Hold, 30, out bool down), "never got to the hold");
        Assert.True(down, "got to the hold without going along the stairs");
        Assert.True(sim.Get(id).GroundSpeed > Moving, "the truck stopped on the way");
        At(sim, who, id, TestVehicles.Hold, InHold);

        // Carried along in the hold.
        var before = Cold(sim, who).Deck!.Local;
        sim.RunSeconds(1);
        At(sim, who, id, TestVehicles.Hold, before);

        Order(sim, who, id, PastStairs);
        Assert.True(WalkTo(sim, who, 0, 30, out bool up), "never got back to the deck");
        Assert.True(up, "got to the deck without going along the stairs");
        Assert.True(sim.Get(id).GroundSpeed > Moving, "the truck stopped on the way");
        At(sim, who, id, 0, PastStairs);
    }

    [Fact]
    public void APassengerWalksDownToTheHoldOfAFlyingAirshipStaysThereThroughItsLandingAndWalksBackUp()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldAirship);
        var pilot = sim.AddCharacter(-40, 0);
        Assert.True(sim.Seat(id, pilot));
        sim.Send(tick => new RampOrder(id, false) { Tick = tick });
        sim.RunSeconds(2);
        var who = Aboard(sim, id, OnDeck);
        var ship = sim.Get(id);
        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 3000));
        sim.RunSeconds(20);
        Assert.True(ship.Flight!.Flown, $"not in the air: {ship.Flight.Phase}");

        Order(sim, who, id, InHold);
        Assert.True(WalkTo(sim, who, TestVehicles.Hold, 30, out bool down), "never got to the hold");
        Assert.True(down, "got to the hold without going along the stairs");
        Assert.True(ship.Flight.Flown, "landed on the way");
        At(sim, who, id, TestVehicles.Hold, InHold);

        // Down to the ground: it stays in the hold where it stood, and the deck stays closed with the ramp up.
        sim.Vehicles.DriveTo(id, ship.Position with { Y = SimWorld.Ground } + Vector3.Transform(new Vector3(0, 0, 400), ship.Rotation));
        for (int second = 0; second < 180 && ship.Flight.Phase != FlightPhase.Parked; second++) sim.RunSeconds(1);
        Assert.Equal(FlightPhase.Parked, ship.Flight.Phase);
        Assert.True(VehicleRamps.Up(ship));
        At(sim, who, id, TestVehicles.Hold, InHold);

        Order(sim, who, id, PastStairs);
        Assert.True(WalkTo(sim, who, 0, 30, out bool up), "never got back to the deck");
        Assert.True(up, "got to the deck without going along the stairs");
        At(sim, who, id, 0, PastStairs);
    }

    [Fact]
    public void APassengerGoesRoundTheStairwellAndTheRoomUnderTheStairsAndNeverOverThem()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var who = Aboard(sim, id, OnDeck);
        float radius = Meitou.Simulation.Combat.CombatSteering.Radius(Cold(sim, who));
        var deck = TestVehicles.HoldTruckDefinition.Deck!;
        var well = DeckCut.On(deck, 0).Single();
        var under = DeckCut.On(deck, TestVehicles.Hold).Single();

        // Its middle never comes within its footprint of the stairwell's fence or the room under the stairs, but at the stairs' ends.
        void Clear(DeckPlace place)
        {
            if (place.Stairs >= 0) return;

            var cut = place.Level == 0 ? well : under;
            Assert.False(cut.Box.Grow(radius - 0.01f, cut.Open).Inside(place.Local.X, place.Local.Z), $"over the stairs at {place.Local} on {place.Level}");
        }

        Order(sim, who, id, PastStairs);
        Assert.True(WalkTo(sim, who, 0, 30, out bool climbed, Clear), "never got past the stairwell");
        Assert.False(climbed);
        At(sim, who, id, 0, PastStairs);

        Order(sim, who, id, InHold);
        Assert.True(WalkTo(sim, who, TestVehicles.Hold, 30, out _, Clear), "never got to the hold");
        At(sim, who, id, TestVehicles.Hold, InHold);
    }

    [Fact]
    public void OnTheStairsAPassengerKeepsItsWalkingSpeedOverTheirRun()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var who = Aboard(sim, id, OnDeck);

        var flat = new List<float>();
        var stairs = new List<float>();
        DeckPlace? last = null;
        Order(sim, who, id, InHold);
        Assert.True(WalkTo(sim, who, TestVehicles.Hold, 30, out _, place =>
        {
            // The step in plan each tick, on the deck's level (between two of its points) and on the stairs (away from both ends).
            if (last is { } before)
            {
                float step = Vector2.Distance(new(before.Local.X, before.Local.Z), new(place.Local.X, place.Local.Z));
                if (place.Stairs >= 0 && before.Stairs >= 0 && place.Climbed is > 0.1f and < 0.9f) stairs.Add(step);
                if (place.Stairs < 0 && before.Stairs < 0 && place.Level == 0 && place.Goal is not null && step > 0) flat.Add(step);
            }

            last = new DeckPlace(place.Vehicle, place.Local, 0, place.Level) { Stairs = place.Stairs, Climbed = place.Climbed, Goal = place.Goal };
        }));

        Assert.NotEmpty(stairs);
        Assert.NotEmpty(flat);
        Assert.Equal(flat.Max(), stairs.Average(), 0.01f);
    }

    [Fact]
    public void AMoveOrderGoesToTheLevelNearestTheTargetsHeight()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var who = Aboard(sim, id, OnDeck);

        // Over the hold and the deck both: a target nearer the deck's height stays on the deck.
        Order(sim, who, id, InHold with { Y = TestVehicles.UpperDeck - 4 });
        Assert.True(WalkTo(sim, who, 0, 30, out bool climbed));
        Assert.False(climbed);
        At(sim, who, id, 0, InHold);
    }

    [Fact]
    public void TheTiltThrowsPassengersFromTheHoldToo()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var below = Aboard(sim, id, InHold);
        At(sim, who: below, id, TestVehicles.Hold, InHold);

        var v = sim.Get(id);
        var rolled = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1) * v.Rotation;
        sim.Send(tick => new PlaceVehicle(id, v.Position, rolled) { Tick = tick });
        sim.Run(1);

        // Thrown: held at its place until its ragdoll starts (the test's characters have no body to knock out, so it is let go the next tick).
        Assert.True(Cold(sim, below).Deck?.Thrown, "the tilt did not throw the passenger in the hold");
        sim.Run(1);
        Assert.Null(Cold(sim, below).Deck);
    }

    [Fact]
    public void EachLevelIsAFloorOfItsOwnClosedWithTheDeckAndOpenWithIt()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);

        var floors = sim.World.CarrierSpaces.Floors;
        Assert.Equal(2, floors.Count);
        Assert.Equal([id.Carrier, id.LevelCarrier(TestVehicles.Hold)], floors.Select(f => f.Carrier));
        Assert.Equal([TestVehicles.UpperDeck, TestVehicles.HoldHeight], floors.Select(f => f.Height));
        Assert.All(floors, f => Assert.True(f.Closed));

        sim.Send(tick => new RampOrder(id, true) { Tick = tick });
        sim.RunSeconds(TestVehicles.HoldTruckDefinition.Ramp!.Seconds + 1);
        Assert.All(sim.World.CarrierSpaces.Floors, f => Assert.False(f.Closed));
    }

    /// <summary>
    /// The deck's levels of vehicle <paramref name="id"/> as surfaces over the flat ground, as the navmesh has an open deck: over the body's plan,
    /// the level nearest the height asked, or the stairs' slope over their run.
    /// </summary>
    static void StackDeck(SimWorld sim, VehicleId id)
    {
        var deck = TestVehicles.HoldTruckDefinition.Deck!;
        var half = TestVehicles.HoldTruckDefinition.Size / 2;
        sim.Walk.Stacked = (x, z, nearY) =>
        {
            var v = sim.Get(id);
            var local = Local(v, new Vector3(x, nearY, z));
            if (MathF.Abs(local.X) > half.X || MathF.Abs(local.Z) > half.Z) return null;

            var (along, side) = Stairs.Measure(new Vector2(local.X, local.Z));
            float[] heights = along >= 0 && along <= Stairs.Run && MathF.Abs(side) <= Stairs.Half
                ? [deck.Height, TestVehicles.HoldHeight, Stairs.SurfaceAt(along)]
                : [deck.Height, TestVehicles.HoldHeight];
            float best = heights.MinBy(h => MathF.Abs(h - local.Y));
            return World(v, new Vector3(local.X, best, local.Z)).Y;
        };
    }

    [Fact]
    public void OnceTheDeckIsOpenEveryPassengerIsTheNavmeshsAndAnOrderFromTheHoldOffTheTruckIsAnOrdinaryWalk()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var below = Aboard(sim, id, InHold);
        var above = Aboard(sim, id, OnDeck);
        var whereBelow = Position(sim, below);
        StackDeck(sim, id);

        sim.Send(tick => new RampOrder(id, true) { Tick = tick });
        sim.RunSeconds(TestVehicles.HoldTruckDefinition.Ramp!.Seconds + 2);

        Assert.True(sim.Get(id).RampLowered >= 1);
        Assert.Null(Cold(sim, below).Deck);
        Assert.Null(Cold(sim, above).Deck);
        Assert.Empty(sim.Get(id).Aboard);
        Assert.True(Vector3.Distance(whereBelow, Position(sim, below)) < Near, "the passenger let go in the hold did not stay where it stood");

        // Off the truck: walked by the engine (the flat test world's straight path), not dropped as it was while it stood aboard in the hold.
        var off = World(sim.Get(id), new Vector3(60, 0, 0)) with { Y = SimWorld.Ground };
        sim.Send(tick => new MoveOrder([below], off) { Tick = tick });
        sim.RunSeconds(2);
        Assert.True(Vector2.Distance(new(whereBelow.X, whereBelow.Z), new(Position(sim, below).X, Position(sim, below).Z)) > 5, "the order off the truck was not walked");
        Assert.Null(Cold(sim, below).Deck);
    }

    [Fact]
    public void WithoutTheNavmeshUnderThemPassengersStayAboardTheOpenDeck()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.HoldTruck);
        sim.RunSeconds(2);
        var below = Aboard(sim, id, InHold);

        // The flat test world has no deck in its navmesh: nobody is let go where the navmesh does not hold them.
        sim.Send(tick => new RampOrder(id, true) { Tick = tick });
        sim.RunSeconds(TestVehicles.HoldTruckDefinition.Ramp!.Seconds + 2);

        Assert.True(sim.Get(id).RampLowered >= 1);
        At(sim, below, id, TestVehicles.Hold, InHold);
    }

    [Fact]
    public void ADeckOfOneLevelCarriesItsPassengersOnTheVehiclesOwnFloorAsBefore()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.DeckTruck);
        sim.RunSeconds(2);
        var who = Aboard(sim, id, OnSmallDeck);
        At(sim, who, id, 0, OnSmallDeck);

        Order(sim, who, id, BackOnSmallDeck);
        sim.RunSeconds(10);

        At(sim, who, id, 0, BackOnSmallDeck);
        Assert.Equal(id.Carrier, Cold(sim, who).Deck!.Carrier);
        var floor = Assert.Single(sim.World.CarrierSpaces.Floors);
        Assert.Equal(id.Carrier, floor.Carrier);
        var view = sim.Vehicles.View(sim.World, id)!;
        Assert.Empty(view.AboardLevels);
        Assert.Equal(0, view.LevelOf(who));

        // A target beside the deck, or far under it, is off it: dropped, as before.
        Order(sim, who, id, new Vector3(20, TestVehicles.DeckHeight, 0));
        sim.RunSeconds(3);
        Order(sim, who, id, OnSmallDeck with { Y = TestVehicles.DeckHeight - 25 });
        sim.RunSeconds(3);
        At(sim, who, id, 0, BackOnSmallDeck);
    }
}
