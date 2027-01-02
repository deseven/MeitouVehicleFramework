using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Tests.Paths;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestTrailers;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A train on its driver's own way to where it was sent (<see cref="TrainShape"/>): in loops where one alone would back, with room for all that is behind,
/// and given up where only backing would help.
/// </summary>
public class TrainDrivingTests
{
    /// <summary>
    /// Runs until <paramref name="head"/> has nowhere left to go, at most <paramref name="seconds"/>, and asks of every tick what holds of any drive: no drawbar
    /// turned as far as it goes, nobody backing, nothing hurt.
    /// </summary>
    static void Drive(SimWorld sim, Vehicle head, Vehicle[] behind, float seconds, Action? each = null)
    {
        for (int t = 0; t < seconds * 30 && (t < 3 || head.Route.Goal is not null); t++)
        {
            sim.Run(1);
            Assert.All(behind, v => Assert.True(Turned(v) < 1, $"{v.Definition.Id}'s drawbar is at its end at {t / 30f:0.0} s"));
            Assert.True(head.Speed > -3, $"it backs at {t / 30f:0.0} s");
            each?.Invoke();
        }

        Assert.All(behind.Prepend(head), v => Assert.Equal(0, v.Damage));
    }

    /// <summary>
    /// A hundred metres on, then back to where it came from, and ten metres to its side, inside its own loop.
    /// </summary>
    [Theory]
    [InlineData(Lorry, Wagon, Wagon)]
    [InlineData(Strong, Trailer, null)]
    [InlineData(Tractor, Wagon, null)]
    public void WhereverItIsSentItLoopsThereAndNeverBacks(string kind, string behind, string? last)
    {
        using var sim = World();
        var (head, all, _) = Train(sim, kind, last is null ? [behind] : [behind, last]);
        foreach (var (right, ahead) in new[] { (100f, 1000f), (0, -600), (100, -20) })
        {
            var goal = BodySpace.InWorld(head, new Vector3(-right, 0, ahead)) with { Y = SimWorld.Ground };
            sim.Vehicles.DriveTo(head.Id, goal);
            Drive(sim, head, all, 60);
            Assert.True(head.Route.Goal is null && Vector3.Distance(head.Position with { Y = goal.Y }, goal) < head.Definition.Size.Z, $"sent {ahead} ahead, {right} right: {head.Position}, not {goal}");
        }
    }

    /// <summary>
    /// What a plan leaves beside its line is what a train really takes: on the tightest circle it is given no drawbar comes to its end, and the one that runs
    /// furthest in is inside <see cref="TrainShape.HalfWidth"/>.
    /// </summary>
    [Theory]
    [InlineData(Lorry, Wagon, Wagon, Wagon)]
    [InlineData(Lorry, Wagon, Trailer, null)]
    [InlineData(Strong, Trailer, null, null)]
    [InlineData(Lorry, Towable, null, null)]
    public void RoundItsTightestCircleNothingOfItIsOutsideItsWidth(string kind, string first, string? second, string? third)
    {
        using var sim = World();
        var (head, all, _) = Train(sim, kind, [.. new[] { first, second, third }.OfType<string>()]);
        float circle = TrainShape.Circle(head), half = TrainShape.HalfWidth(head), steer = TrainShape.Lock(head);
        Assert.True(circle >= VehicleDriver.TurningCircle(head.Definition) && half >= head.Definition.HalfWidth);

        float speed = 10 / 0.36f, round = MathF.Tau * circle / speed;
        Go(sim, head, round, 10, steer);
        var (least, most) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
        Go(sim, head, round * 1.1f, 10, steer, () =>
        {
            var at = new Vector2(head.Position.X, head.Position.Z);
            (least, most) = (Vector2.Min(least, at), Vector2.Max(most, at));
            Assert.All(all, v => Assert.True(Turned(v) < 1));
        });
        // Its own middle runs a little outside the circle its axle rolls on.
        Vector2 centre = (least + most) / 2, size = (most - least) / 2;
        Assert.Equal(circle, size.X, 0.15f * circle);
        float inner = all.Append(head).Min(v => Enumerable.Range(0, 41).Min(i =>
        {
            var side = BodySpace.InWorld(v, new Vector3(v.Definition.Size.X / 2, 0, (i / 40f - 0.5f) * v.Definition.Size.Z));
            return Vector2.Distance(centre, new Vector2(side.X, side.Z));
        }));
        Assert.True(size.X - inner < half + 0.05f * circle, $"{size.X - inner} inside its way, not {half}");
    }

    /// <summary>
    /// The corner of a street 14 m wide.
    /// </summary>
    [Theory]
    [InlineData(Lorry, Wagon, Wagon)]
    [InlineData(Tractor, Wagon, null)]
    public void RoundAStreetsCornerNothingOfItTouchesTheWalls(string kind, string behind, string? last)
    {
        (Vector2 From, Vector2 To)[] walls = [(new(-90, -500), new(-70, 590)), (new(-70, 570), new(1100, 590)), (new(70, -500), new(90, 430)), (new(70, 410), new(1100, 430))];
        using var sim = World();
        foreach (var (from, to) in walls) Wall(sim, from, to);
        var (head, all, _) = Train(sim, kind, last is null ? [behind] : [behind, last]);
        var goal = new Vector3(900, SimWorld.Ground, 500);
        sim.Vehicles.DriveTo(head.Id, goal);
        float least = float.MaxValue;
        Drive(sim, head, all, 60, () => least = MathF.Min(least, all.Append(head).Min(v => walls.Min(w => Apart(v, w.From, w.To)))));
        Assert.True(least > 0, $"{-least} into a wall");
        Assert.True(Vector3.Distance(head.Position with { Y = goal.Y }, goal) < head.Definition.Size.Z, $"not there: {head.Position}");
    }

    /// <summary>
    /// Into a yard open only on its far side: its way leads past the goal and away from it, and comes round to it.
    /// </summary>
    [Theory]
    [InlineData(1100)]
    [InlineData(1350)]
    public void RoundToTheFarSideOfAYardItGoesAllTheWayToTheGoal(float ahead)
    {
        using var sim = World();
        foreach (int side in new[] { -1, 1 }) Wall(sim, new(side * 70 - 10, 1000), new(side * 70 + 10, 1400));
        Wall(sim, new(-80, 980), new(80, 1000));
        var (lorry, all, _) = Train(sim, Lorry, Wagon);
        var goal = new Vector3(0, SimWorld.Ground, ahead);
        sim.Vehicles.DriveTo(lorry.Id, goal);
        Drive(sim, lorry, all, 120);
        Assert.True(Vector3.Distance(lorry.Position with { Y = goal.Y }, goal) < lorry.Definition.Size.Z, $"not there: {lorry.Position}");
    }

    static void Wall(SimWorld sim, Vector2 from, Vector2 to) =>
        sim.Environment.Build(new Vector3(from.X, SimWorld.Ground - 10, from.Y), new Vector3(to.X, SimWorld.Ground + 100, to.Y));

    /// <summary>
    /// A long train round the end of a wall and back along its other side, and slowly past a car on the edge of its way: the last wagon as clear of them as
    /// the lorry goes alone.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ItPassesWithAllOfItAsFarOffAsItWouldAlone(bool wall)
    {
        float alone = Least(), train = Least(Wagon, Wagon, Wagon);
        Assert.True(alone > 0 && train > 0.9f * alone, $"{train} instead of {alone}");

        float Least(params string[] behind)
        {
            using var sim = World();
            Vector2 from = new(40, -600), to = new(160, 400);
            if (wall) Wall(sim, from, to);
            var (lorry, all, _) = Train(sim, Lorry, behind);
            if (!wall)
            {
                sim.Send(tick => new SetSpeedLimit(lorry.Id, SpeedLimit.Quarter) { Tick = tick });
                sim.Run(1);
            }

            sim.Vehicles.DriveTo(lorry.Id, wall ? new Vector3(200, SimWorld.Ground, -200) : new Vector3(0, SimWorld.Ground, 800));
            sim.RunSeconds(3);
            var car = wall ? null : sim.Get(sim.Spawn(TestVehicles.Car, 22, lorry.Position.Z + 200, MathF.PI / 2));
            float least = float.MaxValue;
            Drive(sim, lorry, all, 90, () => least = MathF.Min(least, all.Append(lorry).Min(v => car is null ? Apart(v, from, to) : Apart(v, car))));
            Assert.Null(lorry.Route.Goal);
            return least;
        }
    }

    /// <summary>
    /// One put before its nose once its plan is made, and two trains that meet: kept clear of by all that they tow.
    /// </summary>
    [Theory]
    [InlineData("parked")]
    [InlineData("head on")]
    [InlineData("crossing")]
    public void AnotherOnItsWayIsPassedByAllOfIt(string what)
    {
        using var sim = World();
        var (head, all, _) = Train(sim, Lorry, Wagon, Wagon);
        Vector3 to = new(0, SimWorld.Ground, 1500), back = what == "crossing" ? new(900, SimWorld.Ground, 700) : new(0, SimWorld.Ground, -400);
        var (other, towed) = (default(Vehicle), Array.Empty<Vehicle>());
        if (what != "parked") (other, towed, _) = what == "crossing" ? TrainAt(sim, new(-700, 700), MathF.PI / 2, Lorry, Wagon) : TrainAt(sim, new(0, 1300), MathF.PI, Lorry, Wagon);
        sim.Vehicles.DriveTo(head.Id, to);
        if (other is not null) sim.Vehicles.DriveTo(other.Id, back);
        sim.RunSeconds(2);
        if (other is null) towed = [sim.Get(sim.Spawn(TestVehicles.Car, 0, head.Position.Z + 400, MathF.PI / 2))];

        var others = other is null ? towed : [other, .. towed];
        float least = float.MaxValue;
        Drive(sim, head, all, 60, () => least = MathF.Min(least, all.Append(head).Min(v => others.Min(o => Apart(v, o)))));
        Assert.True(least > 0, $"{-least} into it");
        Assert.True(Vector3.Distance(head.Position with { Y = to.Y }, to) < 2 * head.Definition.Size.Z, $"not there: {head.Position}");
        for (int t = 0; t < 1200 && other?.Route.Goal is not null; t++) sim.Run(1);
        Assert.True(other is null || Vector3.Distance(other.Position with { Y = back.Y }, back) < 2 * other.Definition.Size.Z, $"the other is not there: {other?.Position}");
    }

    /// <summary>
    /// A walker that walks over what is lower than its body waits for a wagon on the move, whenever it comes to the train's way: it trod the wagons down.
    /// </summary>
    [Theory]
    [InlineData(440)]
    [InlineData(460)]
    [InlineData(480)]
    [InlineData(500)]
    [InlineData(520)]
    public void AWalkerLetsItsWagonsBy(float from)
    {
        using var sim = World();
        var (lorry, all, driver) = Train(sim, Lorry, Wagon, Wagon);
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker, -from, 600, MathF.PI / 2));
        var pilot = sim.AddCharacter(-from - 30, 570, player: true);
        Assert.True(sim.Seat(walker.Id, pilot, 0));
        sim.RunSeconds(1);
        TestDrives.Order(sim, new Vector3(0, SimWorld.Ground, 2000), driver);
        sim.RunClick();
        TestDrives.Order(sim, new Vector3(500, SimWorld.Ground, 600), pilot);
        sim.RunClick();
        for (int t = 0; t < 60 * 30 && (walker.Route.Goal is not null || lorry.Position.Z < 1000); t++) sim.Run(1);
        Assert.All(all, v => Assert.Equal(0, v.Damage));
        Assert.True(walker.Position.X > 300 && lorry.Position.Z > 1000, $"{walker.Position} {lorry.Position}");
    }

    /// <summary>
    /// Another parks where it was sent while it is on its way there: it stops short of that one and is done, as near as it gets.
    /// </summary>
    [Theory]
    [InlineData(700)]
    [InlineData(1500)]
    public void ItsPlaceTakenItIsDoneBesideIt(float far)
    {
        using var sim = World();
        var (lorry, all, driver) = Train(sim, Lorry, Wagon);
        var goal = new Vector3(0, SimWorld.Ground, far);
        TestDrives.Order(sim, goal, driver);
        sim.RunClick();
        sim.RunSeconds(2);
        var parked = sim.Get(sim.Spawn(Lorry, 0, far, MathF.PI / 2));
        for (int t = 0; t < 45 * 30 && lorry.Route.Goal is not null; t++) sim.Run(1);
        Assert.Null(lorry.Route.Goal);
        Assert.Empty(sim.World.TakeMessages());
        Assert.True(Vector3.Distance(lorry.Position with { Y = goal.Y }, goal) < 300, $"{far - lorry.Position.Z} short of it");
        Assert.All(all.Append(lorry).Append(parked), v => Assert.Equal(0, v.Damage));
    }

    /// <summary>
    /// Its middle wagon is destroyed under way: it goes on to where it was sent with the one it still has, and the last, on its own, comes to a stop unhurt.
    /// </summary>
    [Fact]
    public void AWagonLostUnderWayItGoesOn()
    {
        using var sim = World();
        var (lorry, wagons, driver) = Train(sim, Lorry, Wagon, Wagon, Wagon);
        var goal = new Vector3(0, SimWorld.Ground, 2000);
        TestDrives.Order(sim, goal, driver);
        sim.RunClick();
        for (int t = 0; t < 30 * 30 && lorry.Speed < 60; t++) sim.Run(1);
        sim.Hit(wagons[1].Id, 10 * wagons[1].Definition.Health);
        for (int t = 0; t < 60 * 30 && lorry.Route.Goal is not null; t++) sim.Run(1);
        sim.RunSeconds(3);
        Assert.Equal((wagons[0], null), (lorry.Towing, wagons[0].Towing));
        Assert.True(Vector3.Distance(lorry.Position with { Y = goal.Y }, goal) < 60, $"{lorry.Position}");
        Assert.All(new[] { wagons[0], wagons[2] }, w => Assert.True(w is { Held: true, Damage: 0 }, $"{w.Id.Value} held={w.Held} damage={w.Damage}"));
        Assert.DoesNotContain(sim.World.TakeMessages(), m => m.Contains("Lorry", StringComparison.Ordinal));
    }

    /// <summary>
    /// A wagon loaded high goes over in a bend its lorry takes easily: its driver takes the bends for it.
    /// </summary>
    [Fact]
    public void ATopHeavyOneIsNotTippedOver()
    {
        var tall = WagonDefinition with { Id = "test-tall", CentreOfMass = new Vector3(0, 9, 0) };
        using var sim = World(more: tall);
        var (lorry, all, _) = Train(sim, Lorry, tall.Id);
        Assert.True(Stability.Tip(lorry) < 0.8f * Stability.Tip(lorry.Definition));
        foreach (var goal in new[] { new Vector3(900, SimWorld.Ground, 900), new Vector3(0, SimWorld.Ground, 0) })
        {
            sim.Vehicles.DriveTo(lorry.Id, goal);
            Drive(sim, lorry, all, 60, () => Assert.True(Vector3.Transform(Vector3.UnitY, all[0].Rotation).Y > 0.9f, "it went over"));
            Assert.Null(lorry.Route.Goal);
        }
    }

    [Fact]
    public void ItClimbsLessTheMoreItTows()
    {
        using var sim = World();
        var (lorry, all, _) = Train(sim, Lorry, Wagon, Wagon);
        float[] two = ClimbLimits.Of(lorry);
        sim.InTick(world => sim.Vehicles.Couplings.Uncouple(world, all[1]));
        float[] one = ClimbLimits.Of(lorry), alone = ClimbLimits.Of(lorry.Definition, lorry.Mass);
        Assert.All(two.Zip(one, alone), type => Assert.True(type.First <= type.Second && type.Second <= type.Third));
        Assert.Contains(two.Zip(one, alone), type => type.First < type.Second && type.Second < type.Third);
    }

    /// <summary>
    /// What a plan takes for a slope that the tyres hold with something in tow is one they do hold, and half as steep again they don't. A nose that leans on
    /// the hitch presses the driven axle down: behind the same lorry one trailer is pulled up where another as heavy is not.
    /// </summary>
    [Theory]
    [InlineData(Lorry, Wagon, Wagon)]
    [InlineData(Lorry, "test-nose", null)]
    [InlineData(Strong, "test-nose", null)]
    public void ItClimbsWhatItsPlansTakeItUp(string kind, string behind, string? last)
    {
        string[] towed = last is null ? [behind] : [behind, last];
        // Loose ground, and what is towed on tyres that sink in further.
        static GroundResponse Loose(float rolling) => new([.. Enumerable.Repeat(new GroundGrip(rolling, 0.6f), GroundResponse.Count)]);
        VehicleDefinition[] all =
        [
            .. All.Values.Append(TrailerDefinition with { Id = "test-nose", Mass = 1200, CentreOfMass = new Vector3(0, -1.5f, 2) })
                .Select(d => d with { Ground = Loose(towed.Contains(d.Id) ? 0.14f : 0.06f) }),
        ];
        float limit;
        using (var flat = World(more: all)) limit = ClimbLimits.Of(Train(flat, kind, towed).Head)[0];

        Assert.InRange(limit, 0.06f, 0.4f);
        Assert.True(Up(limit) > 5, $"it doesn't get up {limit}");
        Assert.True(Up(1.5f * limit) < 1, $"it gets up {1.5f * limit}, not just {limit}");

        float Up(float grade)
        {
            using var sim = World(shape: (_, z) => grade * MathF.Max(0, z - 40), more: all);
            var (head, _, _) = Train(sim, kind, towed);
            // All of it onto the slope at a crawl, then with all it has.
            Go(sim, head, 20, 5, 0);
            float crawl = head.Speed;
            for (int t = 0; t < 5 * 30; t++) TestTrailers.Drive(sim, head, 1, 0);
            return head.Speed - crawl;
        }
    }

    /// <summary>
    /// Over a ridge too steep for it to go straight up: slanting, and round every bend of its way in one go, since it can't back out of one.
    /// </summary>
    [Theory]
    [InlineData(Wagon, Wagon)]
    [InlineData("test-nose", null)]
    public void OverARidgeItGoesInBendsItGetsRound(string behind, string? last)
    {
        const float grade = 0.26f, from = 300, to = 800;
        using var sim = World(shape: (_, z) => grade * (Math.Clamp(z, from, to) - from - Math.Clamp(z - to - 200, 0, to - from)), more: TrailerDefinition with { Id = "test-nose", Mass = 2500 });
        var (head, all, _) = Train(sim, Lorry, last is null ? [behind] : [behind, last]);
        Assert.True(ClimbLimits.Of(head)[(int)GroundType.Dirt] < grade && ClimbLimits.Of(head.Definition, head.Mass)[(int)GroundType.Dirt] > grade);
        var goal = new Vector3(0, SimWorld.Ground, 1900);
        sim.Vehicles.DriveTo(head.Id, goal);
        sim.RunSeconds(1);
        var way = head.Route.Path;
        Assert.True(way.Count > 2, "no way over it");
        Assert.Null(SyntheticWorld.TooTight(way, 0.8f * TrainShape.Circle(head)));
        Drive(sim, head, all, 240);
        Assert.Equal([], sim.World.TakeMessages());
        Assert.True(Vector2.Distance(new(head.Position.X, head.Position.Z), new(goal.X, goal.Z)) < head.Definition.Size.Z, $"not there: {head.Position}");
    }

    /// <summary>
    /// Pushing without getting anywhere, one alone backs off and tries again; with a trailer its driver says so at once and leaves it to the player.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StuckItIsGivenUpInsteadOfBackedOff(bool tows)
    {
        using var sim = World();
        var (lorry, _, _) = Train(sim, Lorry, tows ? [Wagon] : []);
        sim.Vehicles.DriveTo(lorry.Id, new Vector3(0, SimWorld.Ground, 2000));
        sim.RunSeconds(4);
        sim.World.TakeMessages();
        sim.InTick(_ =>
        {
            for (int t = 0; t < 100 && lorry.Route is { Goal: not null, Reversing: <= 0 }; t++)
                StuckWatch.Watch(lorry, lorry.Route, throttle: 1, speed: 0, way: 1, sim.World.TickSeconds);
        });
        sim.Run(1);
        string said = string.Join(" | ", sim.World.TakeMessages());
        Assert.Equal(tows, lorry.Route.Goal is null);
        Assert.Equal(tows, lorry.Route.Reversing <= 0);
        Assert.Equal(tows, said.Contains("attached", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OntoADeckItIsNotSent(bool tows)
    {
        using var sim = World(more: DeckLevelTests.PlatformDefinition);
        var (car, _, driver) = Train(sim, Strong, tows ? [Trailer] : []);
        var carrier = sim.Get(sim.Spawn(DeckLevelTests.PlatformDefinition.Id, 400, 300));
        sim.RunSeconds(2);
        sim.Send(tick => new RampOrder(carrier.Id, true) { Ramp = 1, Tick = tick });
        sim.RunSeconds(2);
        sim.World.TakeMessages();
        var deck = carrier.Definition.Deck!;
        TestDrives.Order(sim, BodySpace.InWorld(carrier, new Vector3(0, deck.FloorOr(default), 0)), driver);
        sim.RunSeconds(1);
        string said = string.Join(" | ", sim.World.TakeMessages());
        Assert.Equal(tows, car.Route.Final is null);
        Assert.Equal(tows, said.Contains("deck", StringComparison.Ordinal));
        sim.RunSeconds(3);
        Assert.Equal(tows, car.Speed < 1);
    }
}
