# Ground vehicles
How a vehicle on wheels or tracks is powered, stands, steers and drives. The buggy in [USING_FRAMEWORK.md](../USING_FRAMEWORK.md) is the simplest one; this page is about the choices beyond it. [Trailers](trailers.md) and [machines on legs](walkers.md) have pages of their own.

## Power and top speed
How fast a vehicle goes is an outcome: its power against its weight, the ground's rolling and what resists it at speed. There are two ways to describe it.

- **An engine built in:** give `Power` and the `TopSpeed` it should reach. The framework works out the resistance that speed stands for.
- **Engines as [components](components.md):** give `Power = VehiclePower.Engine(0)` and a `Resistance`. The top speed then follows from whatever engine is installed.

`TopSpeed` is a figure for ideal conditions, not a limit: the same vehicle is slower uphill or laden and faster downhill. The real limits are the redline of its gearing (`Gearing.TopSpeed`, a gearbox component's or the chassis' own) and, for a vehicle moved by muscle, the pace of whoever moves it.

Backwards it goes at `BackShare` of its `TopSpeed` at most. Left out, that is what a reverse gear gives, or a walking pace for a motorcycle, which has none. The player backs it that fast under direct control; drivers by themselves stay slow.

## Wheels
| Field | What it does |
|---|---|
| `Mount`, `Radius` | Where the suspension is fixed to the body, and the wheel's size. |
| `Travel`, `Rest` | How far the wheel moves under its mount, and how far into that the spring is pressed at rest. |
| `Frequency`, `Damping` | How stiff the spring is and how soon it settles. |
| `Steers`, `Driven` | What the wheel does. At least one must be driven, unless the vehicle has no drive at all. |
| `Watts` | The power of a [motor](fuel-steam-and-electricity.md#motors-and-batteries) of its own. The other driven wheels share the rest of the vehicle's. |
| `Grip` | A factor on the ground's grip. |
| `Share` | How much of the weight it carries beside the others. |
| `Mesh`, `Mirrored` | The mesh, its axle along x and its middle at the origin; mirrored for the other side. |
| `MeshSize` | The radius and width the mesh was modelled at: it is then drawn scaled to the wheel. |

On the vehicle: `MaxSteer` is the steering lock, `Braking` the brakes, `Ground` what each type of ground does to rolling and grip, and `CentreOfMass` how steady it is.

- **The hub is not at the mount.** At rest it hangs `(1 - Rest) * Travel` under it, 1.8 units with the defaults. Count that in when you place the body over the ground.
- **What it gets over** follows from its shape: a step by its biggest wheel's radius, a ridge by the clearance under its belly. The route planners go by the same figures, so a low car takes longer ways round.
- **A body wider than its box** needs `MassSize`, its full width, height and length. Without it a motorcycle with a sidecar is thrown about by its own tyres.
- **A narrow, high vehicle tips over** long before its tyres slide. Lower the `CentreOfMass` or widen the track.

## Tracks and turning on the spot
Tracks are drawn only: the physics under them is still wheels. A vehicle steered by its two sides instead of turning wheels has a `Skid`.

```csharp
static VehicleDefinition Crawler()
{
    const float x = 11, mountY = -4, radius = 4;
    float[] road = [15, 5, -5, -15];                                // the road wheels of a side, front to back

    // One belt a side, drawn from that side's first wheel: round a sprocket ahead, under the road wheels, round an idler behind.
    TrackDefinition Belt(int first) => new("mycars_crawler_link.mesh")
    {
        Links = 80,
        Wheels =
        [
            new TrackWheel(new Vector2(23 - road[0], 0), 3) { Mesh = "mycars_crawler_sprocket.mesh" },
            .. road.Select((_, i) => new TrackWheel(Vector2.Zero, 3.4f) { Mesh = "mycars_crawler_roadwheel.mesh", Rides = first + 2 * i }),
            new TrackWheel(new Vector2(-23 - road[0], 0), 3) { Mesh = "mycars_crawler_sprocket.mesh" },
        ],
    };

    WheelDefinition Road(float side, int i) => new(new Vector3(side * x, mountY, road[i]), radius)
    {
        Driven = true, Width = 4,
        Track = i > 0 ? null : Belt(side > 0 ? 0 : 1),              // vehicle wheels 0, 2, 4, 6 are the left side, 1, 3, 5, 7 the right
    };

    return new VehicleDefinition("mycars-crawler")
    {
        Name = "Crawler",
        Size = new Vector3(24, 8, 50),
        Mass = 4000,
        DesignLoad = 500,
        Power = VehiclePower.Engine(90000),
        TopSpeed = 45 / 0.36f,
        Skid = new SkidSteering { TurnRate = 0.7f },
        Impacts = new CharacterImpacts(),
        Parts = [new VehiclePart("mycars_crawler_body.mesh")],
        Wheels = [.. road.SelectMany((_, i) => new[] { Road(1, i), Road(-1, i) })],
        Seats = [new SeatDefinition(new Vector3(0, -3, 8)) { Name = "Driver", Driver = true }],
    };
}
```

- A `TrackWheel` that `Rides` a vehicle's wheel (its index in `Wheels`) follows its suspension; one without it is fixed to the body, its `Centre` given ahead of and above the mount of the wheel that has the `Track`.
- A belt none of whose wheels ride is a **track unit** instead: it takes one wheel's place and steers and moves with it (a tracked kit for a car). The wheel's `Mesh` is then the unit's frame.
- A long, narrow skid-steered vehicle turns badly. With the default `Scrub`, keep the wheels' reach fore and aft under about three times the distance between the sides; with a higher `Scrub`, under twice.

## Motorcycles
Two wheels in line need a `Balance`; its defaults suit a light motorcycle. The rider leans it into turns, a hard blow throws both down, and taking the seat again stands it up.

```csharp
static VehicleDefinition Motorcycle()
{
    var wheel = new WheelDefinition(new Vector3(0, -2, 0), 3.4f) { Travel = 2.5f, Frequency = 2, Damping = 0.5f, Width = 1.3f, Mesh = "mycars_bike_wheel.mesh" };
    return new VehicleDefinition("mycars-motorcycle")
    {
        Name = "Motorcycle",
        Size = new Vector3(6, 7, 20),
        Mass = 160,
        DesignLoad = 80,
        CentreOfMass = new Vector3(0, -1.5f, -0.5f),
        Power = VehiclePower.Engine(14000),
        TopSpeed = 100 / 0.36f,
        Balance = new BalanceDefinition(),
        Impacts = new CharacterImpacts(),
        Parts = [new VehiclePart("mycars_bike_body.mesh")],
        Wheels =
        [
            wheel with { Mount = new Vector3(0, -2, 7.4f), Steers = true },
            wheel with { Mount = new Vector3(0, -2, -7), Driven = true },
        ],
        Seats = [new SeatDefinition(new Vector3(0, -3, -2)) { Name = "Rider", Driver = true, Secured = false }],
        EngineSound = new EngineSoundDefinition(1100, 7000) { Kind = EngineKind.ParallelTwin },
    };
}
```

A component that adds a third wheel (a sidecar) sets `Balance = null` in its `Apply`.

## Moved by muscle
`Power = VehiclePower.Manual()` takes the driver's strength instead of an engine: a bicycle, a rowing boat. For a cart that is pushed or pulled, give the driver's seat `Walks = true` and place it on the ground where the person walks. Set `TopSpeed` over any runner's (MadBeep uses 150), or it holds the cart back; the walker's own legs set the pace.

## Hitting characters
`Impacts` is null by default and the vehicle then passes through characters. Give it a `new CharacterImpacts()` for ordinary behaviour, and raise its `Cut` for blades or spikes on the front.
