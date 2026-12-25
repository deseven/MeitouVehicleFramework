using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A deck with a hollow storey over its back half, a hollow flight of stairs up to it through a well, a doorway in its side and its ramp hung
/// from the storey: a passenger on the closed deck walks up the flight onto the storey and down again to the deck under it, each keeps the floor
/// it stands on while carried, and the ramp lowered beside a wall rests on the wall's top.
/// </summary>
public class DeckStoreyTests
{
    const string Tower = "test-storey-tower";
    public const float Deck = 3, Upper = 33, Floor = 2;

    /// <summary>
    /// The storey over the deck's back half, round the stairwell (x -4 to 4, z -10 to 0), and the flight from the deck at z 30 up to it at z -10.
    /// </summary>
    public static readonly DeckLevel[] Storey =
    [
        new(new Vector2(-18, -48), new Vector2(-4, 0), Upper, Upper) { Thickness = Floor },
        new(new Vector2(4, -48), new Vector2(18, 0), Upper, Upper) { Thickness = Floor },
        new(new Vector2(-4, -48), new Vector2(4, -10), Upper, Upper) { Thickness = Floor },
        new(new Vector2(-4, -10), new Vector2(4, 30), Upper, Deck) { Thickness = Floor },
    ];

    /// <summary>
    /// The airship with <see cref="Storey"/>, a doorway in its port side and its ramp hung from the storey's back edge.
    /// </summary>
    public static readonly VehicleDefinition TowerDefinition = TestVehicles.AirshipDefinition with
    {
        Id = Tower,
        Deck = TestVehicles.AirshipDefinition.Deck! with { Levels = Storey, Doors = [new DeckDoor(new Vector2(18, 20), 10, 6)] },
        Ramp = new RampDefinition(new Vector3(0, Upper, -48), 20, 30) { Seconds = 1 },
    };

    /// <summary>
    /// The tower with its flight running on 4 under the storey's floor at its top (z -14 to -10): the flight's last steps and the storey's floor
    /// over one square, as a landing laid over a flight's end.
    /// </summary>
    static readonly VehicleDefinition OverlapDefinition = TowerDefinition with
    {
        Deck = TowerDefinition.Deck! with
        {
            Levels = [.. Storey[..3], new DeckLevel(new Vector2(-4, -14), new Vector2(4, 30), Upper, Deck) { Thickness = Floor }],
        },
    };

    static SimWorld World(Func<float, float, float>? shape = null, VehicleDefinition? definition = null) =>
        new(definitions: new Dictionary<string, VehicleDefinition> { [Tower] = definition ?? TowerDefinition }, shape: shape);

    static (SimWorld Sim, Vehicle Tower) Standing(Func<float, float, float>? shape = null, VehicleDefinition? definition = null)
    {
        var sim = World(shape, definition);
        var tower = sim.Get(sim.Spawn(Tower));
        sim.RunSeconds(2);
        return (sim, tower);
    }

    /// <summary>
    /// A character put on the deck at <paramref name="local"/> of the vehicle's space and taken aboard: its place there.
    /// </summary>
    static DeckPlace Aboard(SimWorld sim, Vehicle tower, Vector3 local)
    {
        var id = sim.AddCharacter(0, 200, player: true);
        sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(id, out int slot));
            world.Characters.Next[slot].Position = tower.Position + Vector3.Transform(local, tower.Rotation);
        });
        sim.Run(2);

        Assert.Contains(id, tower.Aboard);
        Assert.True(sim.World.Characters.TryResolveNext(id, out int at));
        return Assert.IsType<DeckPlace>(sim.World.Characters.Cold(at)!.Aboard);
    }

    /// <summary>
    /// Sends the passenger to <paramref name="goal"/> of the vehicle's space and walks it there: the heights it stood at on the way.
    /// </summary>
    static List<float> WalkTo(SimWorld sim, DeckPlace place, Vector3 goal)
    {
        var heights = new List<float>();
        sim.InTick(_ => place.Goal = goal);
        for (int i = 0; i < 900 && place.Goal is not null; i++)
        {
            sim.Run(1);
            heights.Add(place.Local.Y);
        }

        Assert.Null(place.Goal);
        Assert.InRange(Vector2.Distance(new Vector2(place.Local.X, place.Local.Z), new Vector2(goal.X, goal.Z)), 0, 3);
        return heights;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APassengerWalksUpTheFlightOntoTheStoreyAndDownToTheDeckUnderIt(bool overlap)
    {
        var (sim, tower) = Standing(definition: overlap ? OverlapDefinition : null);
        using var _ = sim;
        var place = Aboard(sim, tower, new Vector3(10, Deck, 20));

        var up = WalkTo(sim, place, new Vector3(-10, Upper, -30));
        Assert.Equal(Upper, place.Local.Y, 0.01f);
        Assert.Contains(up, h => h is > 10 and < 26);

        var down = WalkTo(sim, place, new Vector3(10, Deck, -30));
        Assert.Equal(Deck, place.Local.Y, 0.01f);
        Assert.Contains(down, h => h is > 10 and < 26);
    }

    [Fact]
    public void EachPassengerKeepsTheFloorItStandsOnUnderAndOnTheStorey()
    {
        // Without its doorway, which opens the deck as it parks: nobody is carried on it then.
        var (sim, tower) = Standing(definition: TowerDefinition with { Deck = TowerDefinition.Deck! with { Doors = [] } });
        using var _ = sim;
        var under = Aboard(sim, tower, new Vector3(10, Deck, -30));
        var over = Aboard(sim, tower, new Vector3(-10, Upper, -30));

        sim.RunSeconds(2);

        Assert.Equal(Deck, under.Local.Y, 0.01f);
        Assert.Equal(Upper, over.Local.Y, 0.01f);
    }

    [Fact]
    public void OneAHairPastTheStoreysEdgeIsTakenAboardOnTheStorey()
    {
        var (sim, tower) = Standing(definition: TowerDefinition with { Deck = TowerDefinition.Deck! with { Doors = [] } });
        using var _ = sim;

        // The navmesh lets a walker stand that far past a floor's edge; the deck is 30 under it there.
        var place = Aboard(sim, tower, new Vector3(10, Upper, 1.5f));

        Assert.Equal(Upper, place.Local.Y, 0.01f);
        Assert.InRange(place.Local.Z, -20, 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARampHungFromTheStoreyRestsOnAWallsTop(bool thin)
    {
        // Ground 20 high from 15 behind the deck's back edge on: a wall's top under the lowered ramp's slope. Past a wall 3.2 m thick the ground
        // falls away 6 m, out of reach of the plate's longest stretch: the plate still stops on the wall, the first ground under its slope.
        var (sim, tower) = Standing((_, z) => z >= -63 ? 0 : !thin || z > -95 ? 20 : -60);
        using var _ = sim;
        sim.Send(tick => new RampOrder(tower.Id, true) { Tick = tick });
        sim.RunSeconds(3);

        var edge = tower.Position + Vector3.Transform(TowerDefinition.Ramp!.Edge(1, tower.RampFit), tower.Rotation);

        Assert.True(tower.RampLowered >= 1);
        Assert.InRange(edge.Y, SimWorld.Ground + 19, SimWorld.Ground + 22);
        Assert.True(edge.Z < tower.Position.Z - 63);
    }

    [Fact]
    public void TheOpenDecksNavmeshHasTheStoreysSlabsAndTheDoorwaysSteps()
    {
        var (sim, tower) = Standing();
        using var _ = sim;
        sim.Send(tick => new RampOrder(tower.Id, true) { Tick = tick });
        sim.RunSeconds(3);

        var shape = VehicleDeckNav.Shape(sim.Vehicles.View(sim.World, tower.Id)!);

        Assert.NotNull(shape);
        // A walkable slab Floor thick under the storey, and the doorway's steps sloping out of the port side down to the ground.
        Assert.Contains(shape.Boxes, b => b.Walkable && MathF.Abs(b.Half.Y - Floor / 2) < 0.01f);
        Assert.Contains(shape.Boxes, b => b.Walkable && b.Centre.X > tower.Position.X + 18 && b.Centre.Y < tower.Position.Y + Deck);
    }

    [Fact]
    public void ItsDoorwaysCloseAsItIsSentOffWithThoseOnItsDeckAndOpenAgainWhereItParks()
    {
        var definition = TowerDefinition with
        {
            Medium = VehicleMedium.Ground, Flight = null, Wheels = [.. TowerDefinition.Wheels.Select(w => w with { Driven = true })],
        };
        using var sim = World(definition: definition);
        var tower = sim.Get(sim.Spawn(Tower));
        Assert.True(sim.Seat(tower.Id, sim.AddCharacter(60, 0, player: true)));
        sim.RunSeconds(4);
        Assert.True(tower.DoorsOpen);

        var id = sim.AddCharacter(0, 200, player: true);
        sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(id, out int slot));
            world.Characters.Next[slot].Position = tower.Position + new Vector3(10, Deck, 10);
        });
        sim.RunSeconds(1);
        Assert.DoesNotContain(id, tower.Aboard);

        var start = tower.Position;
        sim.InTick(_ => tower.Route.Set(start + new Vector3(0, 0, 300)));
        sim.RunSeconds(1);
        Assert.False(tower.DeckOpen);
        Assert.Contains(id, tower.Aboard);

        sim.RunSeconds(40);
        Assert.True(tower.Position.Z - start.Z > 150, $"went only {tower.Position.Z - start.Z}");
        Assert.True(tower.DoorsOpen);
    }
}
