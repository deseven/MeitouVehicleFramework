using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What tows and what is towed in the tests, without meshes: a lorry, a wagon whose drawbar turns its front axle and which has a hitch of its own, a
/// trailer on one axle that leans on the hitch and stands on a jack without one, the test car with a drawbar at its nose, which drives itself while
/// nothing tows it, a heavier one that is strong enough to tow, and a crawler.
/// </summary>
static class TestTrailers
{
    public const string Lorry = "test-lorry", Wagon = "test-wagon", Trailer = "test-trailer", Towable = "test-towable", Strong = "test-strong", Tractor = "test-tractor";

    /// <summary>
    /// The seat of the wagon's only passenger.
    /// </summary>
    public const int WagonSeat = 0;

    public static VehicleDefinition LorryDefinition { get; } = new(Lorry)
    {
        Name = "Lorry",
        Size = new Vector3(24, 10, 78),
        Mass = 4300,
        DesignLoad = 600,
        Health = 2500,
        CentreOfMass = new Vector3(0, -1, 6),
        MaxSteer = 0.5f,
        Power = VehiclePower.Engine(110000),
        Drag = 0.35f,
        Resistance = 0.35f,
        Wheels = [.. Axle(10, -1.3f, 25, 5, 3.2f, w => w with { Steers = true }), .. Axle(8.9f, -1.3f, -18, 5, 6.1f, w => w with { Driven = true })],
        Seats =
        [
            new SeatDefinition(new Vector3(-6, 4, 8)) { Name = "Driver", Driver = true },
            new SeatDefinition(new Vector3(6, 4, 8)) { Name = "Passenger" },
        ],
        Hitch = new HitchDefinition(new Vector3(0, -3, -42)),
    };

    public static VehicleDefinition WagonDefinition { get; } = new(Wagon)
    {
        Name = "Wagon",
        Size = new Vector3(24, 8, 52),
        Mass = 950,
        DesignLoad = 1500,
        Health = 1600,
        CentreOfMass = new Vector3(0, -2, 0),
        MaxSteer = 1.2f,
        Power = VehiclePower.None,
        Drag = 0.15f,
        Resistance = 0.15f,
        Wheels = [.. Axle(8.6f, -3.24f, 16, 4.2f, 2.8f, w => w with { Steers = true }), .. Axle(8.6f, -3.24f, -16, 4.2f, 2.8f, w => w)],
        Seats = [new SeatDefinition(new Vector3(0, 4, 0)) { Name = "Passenger" }],
        Drawbar = new DrawbarDefinition(new Vector3(0, -4.8f, 16), new Vector3(0, -4, 43)) { Steers = true },
        Hitch = new HitchDefinition(new Vector3(0, -3.5f, -29)),
    };

    public static VehicleDefinition TrailerDefinition { get; } = new(Trailer)
    {
        Name = "Trailer",
        Size = new Vector3(19, 5, 26),
        Mass = 260,
        DesignLoad = 500,
        Health = 500,
        CentreOfMass = new Vector3(0, -1.5f, 0),
        Power = VehiclePower.None,
        Drag = 0.06f,
        Resistance = 0.06f,
        Wheels =
        [
            .. Axle(8.6f, -0.9f, -3, 3.6f, 2.4f, w => w),
            new WheelDefinition(new Vector3(0, -4.28f, 21), 1) { Travel = 1.2f, Width = 1, Share = 0.3f, Folds = 3 },
        ],
        Drawbar = new DrawbarDefinition(new Vector3(0, -1.5f, 13), new Vector3(0, -1, 27)) { Size = CouplingSize.Light },
    };

    public static VehicleDefinition TowableDefinition { get; } = TestVehicles.CarDefinition with
    {
        Id = Towable,
        Name = "Towable car",
        Drawbar = new DrawbarDefinition(new Vector3(0, -2, 12), new Vector3(0, -2, 20)) { Size = CouplingSize.Light },
        Hitch = new HitchDefinition(new Vector3(0, -2, -15)) { Size = CouplingSize.Light },
    };

    /// <summary>
    /// Of about a ton and a half with its load.
    /// </summary>
    public static VehicleDefinition StrongDefinition { get; } = TowableDefinition with
    {
        Id = Strong, Name = "Strong car", Mass = 1000, DesignLoad = 300, Power = VehiclePower.Engine(60000), Slots = [], Drag = 0.3f, Resistance = 0.3f, CentreOfMass = new Vector3(0, -1, 0),
    };

    /// <summary>
    /// The lorry, shorter and on four driven wheels a side that do not steer: alone it turns on the spot.
    /// </summary>
    public static VehicleDefinition TractorDefinition { get; } = LorryDefinition with
    {
        Id = Tractor, Name = "Tractor", Skid = new SkidSteering { TurnRate = 0.7f }, Size = new Vector3(24, 10, 62), MaxSteer = 0, CentreOfMass = new Vector3(0, -1, 0),
        Wheels = [.. new[] { 20f, 7, -7, -20 }.SelectMany(z => Axle(9, -1.3f, z, 5, 4, w => w with { Driven = true }))],
        Hitch = new HitchDefinition(new Vector3(0, -3, -34)),
    };

    /// <summary>
    /// These and the other test vehicles, by id.
    /// </summary>
    public static IReadOnlyDictionary<string, VehicleDefinition> All { get; } = TestVehicles.All.Values
        .Concat([LorryDefinition, WagonDefinition, TrailerDefinition, TowableDefinition, StrongDefinition, TractorDefinition]).ToDictionary(d => d.Id);

    static WheelDefinition[] Axle(float x, float y, float z, float radius, float width, Func<WheelDefinition, WheelDefinition> made) =>
        [.. new[] { x, -x }.Select(side => made(new WheelDefinition(new Vector3(side, y, z), radius) { Travel = 2.5f, Width = width }))];

    /// <summary>
    /// A world with these vehicles.
    /// </summary>
    public static SimWorld World(IReadOnlyList<IVehicleListener>? listeners = null, byte[]? save = null, Func<float, float, float>? shape = null, params VehicleDefinition[] more) =>
        new(listeners, All.Values.Where(d => more.All(m => m.Id != d.Id)).Concat(more).ToDictionary(d => d.Id), save: save, shape: shape);

    /// <summary>
    /// A vehicle of <paramref name="definition"/> put where the eye of its drawbar is <paramref name="gap"/> units behind the hitch of
    /// <paramref name="ahead"/> and <paramref name="aside"/> to its left, <paramref name="turned"/> from that one's heading (radians).
    /// </summary>
    public static Vehicle SpawnBehind(SimWorld sim, Vehicle ahead, string definition, float gap = 8, float aside = 0, float turned = 0)
    {
        var at = Behind(ahead, sim.Vehicles.Definitions[definition], gap, aside, turned);
        return sim.Get(sim.Spawn(definition, at.X, at.Z, ahead.Yaw + turned));
    }

    /// <summary>
    /// The place <see cref="SpawnBehind"/> puts one.
    /// </summary>
    public static Vector3 Behind(Vehicle ahead, VehicleDefinition towed, float gap = 0, float aside = 0, float turned = 0) =>
        BodySpace.InWorld(ahead, new Vector3(aside, 0, ahead.Definition.Hitch!.Position.Z - gap))
        - Vector3.Transform(new Vector3(0, 0, towed.Drawbar!.Eye.Z), Quaternion.CreateFromAxisAngle(Vector3.UnitY, ahead.Yaw + turned));

    /// <summary>
    /// Puts <paramref name="v"/>, standing as high as it does, at (<paramref name="at"/>) by the command.
    /// </summary>
    public static void Put(SimWorld sim, Vehicle v, Vector3 at, Quaternion? rotation = null)
    {
        sim.Send(tick => new PlaceVehicle(v.Id, at with { Y = v.Position.Y }, rotation ?? v.Rotation) { Tick = tick });
        sim.Run(1);
    }

    /// <summary>
    /// Has <paramref name="towed"/> attached to <paramref name="ahead"/> by the command and waits until it is there, unless it is to be on its way still
    /// (<paramref name="lands"/>).
    /// </summary>
    public static void Couple(SimWorld sim, Vehicle ahead, Vehicle towed, bool lands = true)
    {
        sim.Send(tick => new CoupleVehicle(ahead.Id) { Towed = towed.Id, Tick = tick });
        sim.Run(1);
        Assert.True(towed.Towed, string.Join(" | ", sim.World.TakeMessages()));
        if (!lands) return;

        for (int i = 0; i < 90 && towed.Head.Train.Moving; i++) sim.Run(1);
        Assert.False(towed.Head.Train.Moving);
    }

    /// <summary>
    /// A vehicle of <paramref name="head"/> with the player's driver and one of each of <paramref name="behind"/> in tow, in a line along z, standing.
    /// </summary>
    public static (Vehicle Head, Vehicle[] Behind, Meitou.Simulation.CharacterId Driver) Train(SimWorld sim, string head, params string[] behind) =>
        TrainAt(sim, default, 0, head, behind);

    /// <summary>
    /// The same with its head at (<paramref name="at"/>), facing <paramref name="yaw"/>.
    /// </summary>
    public static (Vehicle Head, Vehicle[] Behind, Meitou.Simulation.CharacterId Driver) TrainAt(SimWorld sim, Vector2 at, float yaw, string head, params string[] behind)
    {
        var first = sim.Get(sim.Spawn(head, at.X, at.Y, yaw));
        var driver = sim.AddCharacter(at.X - 30, at.Y - 30, player: true);
        Assert.True(sim.Seat(first.Id, driver, 0));
        sim.RunSeconds(1);
        var towed = new List<Vehicle>();
        foreach (string id in behind)
        {
            var ahead = towed.Count > 0 ? towed[^1] : first;
            var v = SpawnBehind(sim, ahead, id);
            sim.RunSeconds(1);
            Couple(sim, ahead, v);
            towed.Add(v);
        }

        return (first, [.. towed], driver);
    }

    /// <summary>
    /// One tick driven so; a parked one is let go for it, as an order does.
    /// </summary>
    public static void Drive(SimWorld sim, Vehicle head, float throttle, float steer, float brake = 0) => sim.InTick(_ =>
    {
        head.Manual = new DriveInput(throttle, brake, steer);
        if (throttle != 0) head.StillTicks = 0;
    });

    /// <summary>
    /// Drives for <paramref name="seconds"/> at <paramref name="kmh"/> (negative: astern) with the wheel turned by <paramref name="steer"/> of its lock.
    /// </summary>
    public static void Go(SimWorld sim, Vehicle head, float seconds, float kmh, float steer, Action? each = null)
    {
        for (int t = 0; t < seconds * 30; t++)
        {
            Drive(sim, head, Math.Clamp((kmh / 0.36f - head.Speed) * 0.05f, -1, 1), steer);
            each?.Invoke();
        }
    }

    /// <summary>
    /// How far the eye of <paramref name="v"/>'s drawbar is from the hitch it hangs on (units).
    /// </summary>
    public static float Gap(Vehicle v) => Vector3.Distance(Eye(v), Ball(v.Coupling!.Ahead));

    /// <summary>
    /// Where the hitch of <paramref name="v"/> is, and the eye of its drawbar as that points now.
    /// </summary>
    public static Vector3 Ball(Vehicle v) => BodySpace.InWorld(v, v.Definition.Hitch!.Position);
    public static Vector3 Eye(Vehicle v) => BodySpace.InWorld(v, CouplingShape.Eye(v.Definition, v.DrawbarTurn, v.DrawbarTilt));

    /// <summary>
    /// How far <paramref name="v"/> is turned against the one ahead of it (radians, positive toward its left).
    /// </summary>
    public static float Fold(Vehicle v) => MathF.IEEERemainder(v.Yaw - v.Coupling!.Ahead.Yaw, MathF.Tau);

    /// <summary>
    /// How far <paramref name="v"/>'s drawbar is turned against the one ahead of it, as a share of how far it can be.
    /// </summary>
    public static float Turned(Vehicle v) =>
        MathF.Abs(MathF.IEEERemainder(Fold(v) + (v.Definition.Drawbar!.Steers ? v.DrawbarTurn : 0), MathF.Tau)) / CouplingShape.Swing(v.Coupling!.Ahead.Definition, v.Definition);

    /// <summary>
    /// How far apart the bodies of two are, seen from above (units; negative: they overlap); the same from a body to the box <paramref name="from"/> to
    /// <paramref name="to"/> of the ground.
    /// </summary>
    public static float Apart(Vehicle a, Vehicle b) => Apart(a, new(b.Position.X, b.Position.Z), FootprintSweep.Heading(b), new(b.Definition.Size.X / 2, b.Definition.Size.Z / 2));
    public static float Apart(Vehicle v, Vector2 from, Vector2 to) => Apart(v, (from + to) / 2, Vector2.UnitY, (to - from) / 2);

    static float Apart(Vehicle v, Vector2 centre, Vector2 heading, Vector2 half) =>
        FootprintSweep.Gap(new(v.Position.X, v.Position.Z), FootprintSweep.Heading(v), v.Definition.Size.X / 2, v.Definition.Size.Z / 2, centre, heading, half.X, half.Y);
}
