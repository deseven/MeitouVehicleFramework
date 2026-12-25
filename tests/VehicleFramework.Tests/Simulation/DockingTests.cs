using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle told to dock at a wall (<see cref="VehicleDocking"/>, <see cref="DockPlan"/>): from wherever it stands and faces it comes square to
/// the wall and lowers its ramp onto the top, through a gap of the battlements when the plate does not pass over them; its ramp goes up first
/// when it is down; another order or a stop ends it; a wall that is too high, too low or not there is refused with the reason.
/// </summary>
public class DockingTests
{
    const string Front = "test-siege-front", Back = "test-siege-back", Skid = "test-siege-skid", High = "test-siege-high";
    /// <summary>
    /// How high over the ground the ramps' hinges hang about, the wall's walkway and how far the wall is from the origin.
    /// </summary>
    internal const float Hinge = 90, Walkway = 70, Wall = 500;

    static VehicleDefinition Siege(string id, RampSide side = RampSide.Front)
    {
        float end = side == RampSide.Front ? 1 : -1;
        return new VehicleDefinition(id)
        {
            Name = "Siege tower",
            Size = new Vector3(50, 6, 110),
            Mass = 12000,
            MassSize = new Vector3(50, 90, 110),
            Health = 3000,
            Power = VehiclePower.Engine(200_000),
            TopSpeed = 30,
            Wheels = [.. new[] { -40f, 0, 40 }.SelectMany(z => new[] { new WheelDefinition(new Vector3(26, -3, z), 6) { Driven = true, Steers = z > 0 },
                new WheelDefinition(new Vector3(-26, -3, z), 6) { Driven = true, Steers = z > 0 } })],
            Seats = [new SeatDefinition(new Vector3(0, 5, 0)) { Name = "Driver", Driver = true }],
            Deck = new DeckDefinition(new Vector2(-22, -52), new Vector2(22, 52), 3)
            {
                Levels = [new DeckLevel(new Vector2(-22, -52), new Vector2(22, 52), Hinge - 6, Hinge - 6) { Thickness = 2 }],
            },
            Ramp = new RampDefinition(new Vector3(0, Hinge - 6, 54 * end), 20, 45) { Side = side, Lowered = 0.25f, Seconds = 1 },
        };
    }

    /// <summary>
    /// The tower turned by its sides, on big wheels with long springs: uneven ground does not reach its belly.
    /// </summary>
    internal static VehicleDefinition OnHighWheels()
    {
        var d = Siege(High);
        return d with
        {
            Skid = new SkidSteering { TurnRate = 0.3f },
            Wheels = [.. d.Wheels.Select(w => w with { Mount = w.Mount with { Y = 3.5f }, Radius = 9, Travel = 6 })],
        };
    }

    /// <summary>
    /// A world whose ground rises by <paramref name="along"/> a unit along the wall and by <paramref name="toward"/> toward it, or one of
    /// <paramref name="shape"/>.
    /// </summary>
    static SimWorld World(float along = 0, float toward = 0, Func<float, float, float>? shape = null, params VehicleDefinition[] more)
    {
        var all = TestVehicles.All.ToDictionary();
        foreach (var d in more.Concat([Siege(Front), Siege(Back, RampSide.Back), Siege(Skid) with { Skid = new SkidSteering { TurnRate = 0.3f } }, OnHighWheels()])) all[d.Id] = d;
        return new SimWorld(definitions: all, shape: along == 0 && toward == 0 ? shape : (x, z) => x * along + (z - Wall) * toward);
    }

    /// <summary>
    /// A wall along x with its near face at z = <see cref="Wall"/>, its height following the ground at its foot: a walkway 30 deep and
    /// <paramref name="walkway"/> high behind a parapet 4 thick and <paramref name="parapet"/> higher, with gaps in it 30 wide every 90 where
    /// <paramref name="gaps"/>.
    /// </summary>
    internal static void Raise(SimWorld sim, float walkway, bool gaps = false, float parapet = 12)
    {
        const float Long = 720, Thick = 4, Deep = 30, Piece = 10;
        float Foot(float x) => sim.Walk.Terrain((MathF.Floor(x / Piece) + 0.5f) * Piece, Wall);
        for (float x = -Long; x < Long; x += Piece)
        {
            float foot = Foot(x);
            sim.Environment.Build(new Vector3(x, foot - 200, Wall), new Vector3(x + Piece, foot + walkway, Wall + Thick + Deep));
            if (parapet > 0 && !(gaps && (x + Long) % 90 >= 60))
                sim.Environment.Build(new Vector3(x, foot - 200, Wall), new Vector3(x + Piece, foot + walkway + parapet, Wall + Thick));
        }

        sim.Walk.Floors = (x, z) => MathF.Abs(x) < Long && z is > Wall + Thick and < Wall + Thick + Deep ? Foot(x) + walkway : null;
    }

    static (Vehicle Vehicle, CharacterId Driver) Crewed(SimWorld sim, string kind, float x, float z, float yaw)
    {
        var v = sim.Get(sim.Spawn(kind, x, z, yaw));
        var driver = sim.AddCharacter(x + 60, z, player: true);
        Assert.True(sim.Seat(v.Id, driver));
        sim.RunSeconds(1);
        return (v, driver);
    }

    static void Dock(SimWorld sim, Vehicle v, float x, float height = 0) =>
        sim.Send(tick => new DockOrder(v.Id, new Vector3(x, SimWorld.Ground + height, Wall)) { Tick = tick });

    /// <summary>
    /// Runs until the docking ends and the ramp has moved, or <paramref name="seconds"/> are up.
    /// </summary>
    internal static void Finish(SimWorld sim, Vehicle v, float seconds = 240)
    {
        sim.RunSeconds(1);
        for (int i = 0; i < seconds && (v.Route.Dock is not null || v.Ramps[0].Lowered is > 0 and < 1); i++) sim.RunSeconds(1);
        sim.RunSeconds(2);
    }

    /// <summary>
    /// The middle of the lowered plate's free edge.
    /// </summary>
    static Vector3 Edge(Vehicle v) => v.Position + Vector3.Transform(v.Definition.Ramps[0].Edge(v.Ramps[0].Lowered, v.Ramps[0].Fit), v.Rotation);

    static void OnTheWall(SimWorld sim, Vehicle v, float x, float walkway = Walkway, float along = 60)
    {
        Assert.True(v.DeckOpen, $"at {v.Position} its ramp is not down: {string.Join(" ", sim.World.TakeMessages())}");
        var edge = Edge(v);
        Assert.InRange(edge.Y - sim.Walk.Terrain(edge.X, Wall), walkway - 5, walkway + 5);
        Assert.InRange(edge.Z, Wall + 4, Wall + 30);
        Assert.InRange(edge.X, x - along, x + along);
    }

    [Theory]
    [InlineData(Front, 0, 0, 0, 0)]
    [InlineData(Front, 0, 0, 1.6f, 100)]
    [InlineData(Front, 200, 100, 3.1f, -100)]
    [InlineData(Front, -300, 380, 1.5f, 50)]
    [InlineData(Front, 60, 380, 1.5f, 0)]
    [InlineData(Front, 100, 300, -0.4f, 0)]
    [InlineData(Skid, 0, 200, 0.6f, 0)]
    [InlineData(Skid, 250, 300, -1.6f, 0)]
    [InlineData(Back, 0, 0, 0, 0)]
    [InlineData(Back, 100, 100, 3.1f, 0)]
    public void ItComesSquareToTheWallAndLowersItsRampOntoTheTop(string kind, float x, float z, float yaw, float at)
    {
        using var sim = World();
        Raise(sim, Walkway, parapet: 8);
        var (v, _) = Crewed(sim, kind, x, z, yaw);
        Dock(sim, v, at);
        Finish(sim, v);
        OnTheWall(sim, v, at);
    }

    [Theory]
    [InlineData(0.1f, 0, Walkway)]
    [InlineData(0, 0.05f, Walkway + 8)]
    [InlineData(-0.08f, -0.08f, Walkway)]
    public void ItDocksOnSlopingGround(float along, float toward, float walkway)
    {
        using var sim = World(along, toward);
        // Pitched up by the slope, its plate comes down less.
        Raise(sim, walkway, parapet: 8);
        var (v, _) = Crewed(sim, Front, 60, 100, 0.8f);
        Dock(sim, v, 0);
        Finish(sim, v);
        OnTheWall(sim, v, 0, walkway, along: 100);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(7)]
    public void ItDocksOnUnevenGroundThatLeansItOtherwiseThanPlanned(float phase)
    {
        // Bumps, level at the wall's foot.
        using var sim = World(shape: (x, z) => 10 * MathF.Sin(x / 60 + phase) * MathF.Sin(z / 66 + phase) * Math.Clamp((Wall - z) / 40, 0, 1));
        Raise(sim, Walkway, gaps: true, parapet: 14);
        var (v, _) = Crewed(sim, High, 60, 150, 0.8f);
        Dock(sim, v, 0);
        Finish(sim, v);
        OnTheWall(sim, v, 0, along: 110);
    }

    [Fact]
    public void ItsPlateGoesThroughAGapOfBattlementsItDoesNotPassOver()
    {
        using var sim = World();
        Raise(sim, Walkway, gaps: true, parapet: 25);
        var (v, _) = Crewed(sim, Front, 0, 0, 0);
        // The gaps run from x = -30 to 0 and on every 90: ordered at the middle of a merlon.
        Dock(sim, v, 30);
        Finish(sim, v);
        OnTheWall(sim, v, 30);
        float across = ((Edge(v).X + 30) % 90 + 90) % 90;
        Assert.InRange(across, 7, 23);
    }

    /// <summary>
    /// A heavy tower squares up on the spot on a slope: it rolled 3 m down it in the time, and hardly turned.
    /// </summary>
    [Theory]
    [InlineData(0.25f, 0)]
    [InlineData(0, 0.25f)]
    [InlineData(0.2f, 0.2f)]
    public void ItSquaresUpWhereItStandsOnASlope(float across, float ahead)
    {
        using var sim = World(shape: (x, z) => x * across + z * ahead);
        var (v, _) = Crewed(sim, High, 0, 0, 0);
        // Set down level, it drops onto the slope.
        sim.RunSeconds(3);
        var (start, forward) = (v.Position, v.Forward);
        var beside = start + Vector3.Transform(new Vector3(2000, 0, 0), v.Rotation);
        float most = 0;
        for (int tick = 0; tick < 10 / sim.World.TickSeconds; tick++)
        {
            sim.InTick(_ => v.Route.Steer(beside, new TacticalSteer(0.1f, Reverse: false)));
            most = MathF.Max(most, Vector2.Distance(new(v.Position.X, v.Position.Z), new(start.X, start.Z)));
        }

        Assert.True(Vector3.Dot(v.Forward, forward) < 0.2f, $"faces {v.Forward} after {forward}");
        Assert.True(most < 1, $"it slid {most:0.0}");
    }

    /// <summary>
    /// A place is planned by the ground under the wheels, on which the vehicle comes to stand: a hole under the body's corner, before the front
    /// wheels, leans it neither in the plan nor in the world, and a mound under a wheel leans both alike.
    /// </summary>
    [Theory]
    [InlineData(25, 58, -14, 6)]
    [InlineData(26, 40, 5, 12)]
    [InlineData(-26, 0, 4, 12)]
    [InlineData(-26, -40, -3, 12)]
    public void APlaceIsPlannedAsTheWheelsStand(float x, float z, float height, float wide)
    {
        using var sim = World(shape: (px, pz) => height * MathF.Exp(-((px - x) * (px - x) + (pz - z) * (pz - z)) / (wide * wide)));
        var v = sim.Get(sim.Spawn(High));
        sim.RunSeconds(3);
        float ride = v.Definition.Size.Y;
        var ground = new DockGround((gx, gz) => sim.Walk.Terrain(gx, gz), (gx, gz, _) => sim.Walk.Terrain(gx, gz));

        var pose = DockPlan.Pose(v.Definition, ride, new Vector2(v.Position.X, v.Position.Z), MathF.Atan2(v.Forward.X, v.Forward.Z), ground);

        Assert.NotNull(pose);
        var (planned, stands) = (Vector3.Transform(Vector3.UnitY, pose.Value.Rotation), Vector3.Transform(Vector3.UnitY, v.Rotation));
        Assert.True(Vector3.Distance(planned, stands) < 0.02f, $"planned {planned}, stands {stands}");
    }

    /// <summary>
    /// A wall whose ramp comes to lie nowhere any more once the vehicle stands before it (battlements went up meanwhile) ends the docking there: it
    /// does not back off to come to the same place again.
    /// </summary>
    [Fact]
    public void WithNoOtherPlaceItEndsWhereItStandsInsteadOfComingAgain()
    {
        using var sim = World();
        Raise(sim, Walkway, parapet: 8);
        var (v, _) = Crewed(sim, Skid, 0, 0, 0);
        Dock(sim, v, 0);
        for (int i = 0; i < 60 && v.Position.Z < Wall - 250; i++) sim.RunSeconds(1);
        Assert.NotNull(v.Route.Dock);

        Raise(sim, Walkway, parapet: 60);
        float nearest = float.MaxValue, back = 0;
        for (int i = 0; i < 240 && v.Route.Dock is not null; i++)
        {
            sim.RunSeconds(1);
            nearest = MathF.Min(nearest, Wall - v.Position.Z);
            back = MathF.Max(back, Wall - v.Position.Z - nearest);
        }

        Assert.Null(v.Route.Dock);
        Assert.Equal(0, v.Ramps[0].Lowered);
        Assert.True(nearest < 150, $"it came within {nearest:0} of the wall");
        Assert.True(back < 60, $"it backed off {back:0}");
    }

    [Fact]
    public void ADownRampGoesUpFirstAndIsLoweredAgainAtTheWall()
    {
        using var sim = World();
        Raise(sim, Walkway, parapet: 8);
        var (v, _) = Crewed(sim, Front, 0, 0, 0);
        sim.Send(tick => new RampOrder(v.Id, true) { Tick = tick });
        sim.RunSeconds(3);
        Assert.True(v.DeckOpen);
        Dock(sim, v, 0);
        Finish(sim, v);
        OnTheWall(sim, v, 0);
    }

    [Theory]
    [InlineData(150)]
    [InlineData(20)]
    public void AWallTheRampDoesNotComeToLieOnIsRefused(float walkway)
    {
        using var sim = World();
        Raise(sim, walkway);
        var (v, _) = Crewed(sim, Front, 0, 0, 0);
        var stood = v.Position;
        Dock(sim, v, 0);
        Finish(sim, v, 40);
        Assert.Null(v.Route.Dock);
        Assert.False(v.Ramps[0].Down);
        Assert.InRange(Vector3.Distance(stood, v.Position), 0, 2);
    }

    [Fact]
    public void OpenGroundIsRefused()
    {
        using var sim = World();
        var (v, _) = Crewed(sim, Front, 0, 0, 0);
        Dock(sim, v, 0);
        Finish(sim, v, 40);
        Assert.Null(v.Route.Dock);
        Assert.False(v.Ramps[0].Down);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnotherOrderEndsIt(bool stop)
    {
        using var sim = World();
        Raise(sim, Walkway, parapet: 8);
        var (v, driver) = Crewed(sim, Front, 0, 0, 0);
        Dock(sim, v, 0);
        sim.RunSeconds(8);
        Assert.NotNull(v.Route.Dock);
        var away = new Vector3(0, SimWorld.Ground, -300);
        sim.Send(tick => stop ? new StopCommand([driver]) { Tick = tick } : new MoveOrder([driver], away) { Tick = tick });
        sim.RunSeconds(60);
        Assert.Null(v.Route.Dock);
        Assert.False(v.Ramps[0].Down);
        if (!stop) Assert.InRange(Vector3.Distance(v.Position, away), 0, 80);
    }

    /// <summary>
    /// A wall standing at any angle, with buttresses before its face: the face found, the vehicle square to it.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(0.5f)]
    [InlineData(-0.9f)]
    [InlineData(2.2f)]
    public void TheWaySquareToTheWallIsFoundAtAnyAngle(float turned)
    {
        var into = new Vector2(MathF.Sin(turned), MathF.Cos(turned));
        var along = new Vector2(into.Y, -into.X);
        float? Top(float x, float z)
        {
            var at = new Vector2(x, z);
            float deep = Vector2.Dot(at, into), side = Vector2.Dot(at, along);
            return deep is < 0 or > 40 ? 0 : deep < 3 && ((side % 50) + 50) % 50 < 10 ? 75 : Walkway;
        }

        var ground = new DockGround(Top, (x, z, near) => Top(x, z));
        var d = Siege(Front);
        var from = -into * 400 + along * 200;
        var spot = DockPlan.Find(d, d.Ramps[0], 9, from, along * 20, ground, out var why);
        Assert.Equal(DockRefusal.None, why);
        Assert.InRange(MathF.IEEERemainder(spot!.Value.Yaw - turned, MathF.Tau), -0.05f, 0.05f);
        Assert.InRange(Vector2.Dot(spot.Value.At, into), -135, -55);
    }

    /// <summary>
    /// The menu offers to dock on a wall's face, foot and top alone, on level and on sloping ground, not on the open ground about it nor on
    /// something low (<see cref="WallSight"/>).
    /// </summary>
    [Theory]
    [InlineData(Wall - 6, Walkway, 0, true)]
    [InlineData(Wall + 2, Walkway, 0, true)]
    [InlineData(Wall + 17, Walkway, 0, true)]
    [InlineData(Wall + 40, Walkway, 0, true)]
    [InlineData(Wall - 6, Walkway, 0.4f, true)]
    [InlineData(Wall + 17, Walkway, 0.4f, true)]
    [InlineData(Wall - 20, Walkway, 0, false)]
    [InlineData(Wall - 300, Walkway, 0, false)]
    [InlineData(Wall + 60, Walkway, 0, false)]
    [InlineData(Wall - 60, Walkway, 0.4f, false)]
    [InlineData(Wall + 17, 15, 0, false)]
    public void AWallIsSeenOnlyWhereOneStands(float z, float walkway, float slope, bool seen)
    {
        using var sim = World(toward: slope);
        Raise(sim, walkway, parapet: 0);
        sim.Spawn(Front, 0, 0, 0);
        sim.RunSeconds(0.1f);
        float y = sim.Walk.Floors!(0, z) ?? sim.Walk.Terrain(0, z);
        Assert.Equal(seen, sim.Vehicles.Walls!.At(new Vector3(0, y, z)));
    }

    [Fact]
    public void OnlyARampHungHighAtTheFrontOrBackDocks()
    {
        Assert.Equal(0, DockPlan.RampOf(Siege(Front)));
        Assert.Equal(0, DockPlan.RampOf(Siege(Back, RampSide.Back)));
        Assert.Equal(-1, DockPlan.RampOf(Siege("side", RampSide.Port)));
        Assert.Equal(-1, DockPlan.RampOf(TestVehicles.CarDefinition));
        Assert.Equal(-1, DockPlan.RampOf(TestVehicles.AirshipDefinition));
    }
}
