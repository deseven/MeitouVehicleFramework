# Trailers
A vehicle with a hitch tows another one by its drawbar. The player stops it with the hitch within two metres of the drawbar's eye and chooses Attach in its menu: the trailer moves over to the hitch and hangs there until it is detached. A trailer with a hitch of its own tows the next one, so several in a row make a train.

```csharp
// Any vehicle that stands on wheels or tracks tows once it has a hitch.
static VehicleDefinition Towing(VehicleDefinition truck) => truck with { Hitch = new HitchDefinition(new Vector3(0, -3, -truck.Size.Z / 2 - 3)) };

// The mesh of a drawbar, modelled where the bar lies: it is raised to the hitch, then turned with the axle.
static VehiclePart Bar(string mesh, DrawbarDefinition drawbar) => new(mesh)
{
    Motion = new PartMotion(PartInput.DrawbarTilt)
    {
        Pivot = drawbar.Pivot, Axis = -Vector3.UnitX, Turn = 1,
        Then = new PartMotion(PartInput.DrawbarTurn) { Pivot = drawbar.Pivot, Turn = 1 },
    },
};
```

A trailer is a vehicle with a `Drawbar` and `Power = VehiclePower.None`: no driver's seat and no driven wheel. Anything else a vehicle has it can have too, such as seats for passengers and gunners, [slots](components.md), storage, tanks or a [deck](decks-and-ramps.md). There are two kinds.

## Hanging on the hitch
A trailer with one axle rests its nose on the hitch, and on a jack wheel while it stands alone.

```csharp
static VehicleDefinition Cart()
{
    const string wheel = "mycars_cart_wheel.mesh";
    var drawbar = new DrawbarDefinition(new Vector3(0, -2, 13), new Vector3(0, -2, 27)) { Size = CouplingSize.Light };
    return new VehicleDefinition("mycars-cart")
    {
        Name = "Cart",
        Size = new Vector3(18, 5, 26),                  // the body alone, without the drawbar
        Mass = 250,
        DesignLoad = 500,
        Drag = 0.06f,
        Power = VehiclePower.None,
        Drawbar = drawbar,
        Inventory = new InventoryDefinition(10, 12),
        Wheels =
        [
            new WheelDefinition(new Vector3(8.5f, -1, -2), 3.5f) { Mesh = wheel },                      // a little behind the centre of mass
            new WheelDefinition(new Vector3(-8.5f, -1, -2), 3.5f) { Mesh = wheel, Mirrored = true },
            new WheelDefinition(new Vector3(0, -4.6f, 20), 1) { Travel = 1.2f, Share = 0.2f, Folds = 3, Mesh = "mycars_cart_jack.mesh" },
        ],
        Parts =
        [
            new VehiclePart("mycars_cart_body.mesh"),
            Bar("mycars_cart_drawbar.mesh", drawbar),
            // The jack's leg goes up with its wheel, which takes a second.
            new VehiclePart("mycars_cart_jack_leg.mesh") { Motion = new PartMotion(PartInput.Coupled) { Slide = new Vector3(0, 3, 0), Rate = 1 } },
        ],
    };
}
```

## With an axle that turns
A trailer with an axle at each end stands on its own wheels. Its drawbar carries nothing and turns the front axle.

```csharp
static VehicleDefinition Wagon()
{
    WheelDefinition Wheel(float x, float z) => new(new Vector3(x, -3, z), 4) { Steers = z > 0, Mesh = "mycars_wagon_wheel.mesh", Mirrored = x < 0 };

    var drawbar = new DrawbarDefinition(new Vector3(0, -5, 16), new Vector3(0, -4, 43)) { Steers = true };     // from the middle of the front axle
    return new VehicleDefinition("mycars-wagon")
    {
        Name = "Wagon",
        Size = new Vector3(24, 8, 52),
        Mass = 950,
        DesignLoad = 1500,
        Drag = 0.15f,
        CentreOfMass = new Vector3(0, -2, 0),
        Power = VehiclePower.None,
        Drawbar = drawbar,
        MaxSteer = 1.2f,                                // how far the axle turns
        Hitch = new HitchDefinition(new Vector3(0, -3.5f, -29)),                // it tows the next one
        Seats = [new SeatDefinition(new Vector3(0, 4, 0)) { Name = "Bench", Secured = false }],
        Wheels = [Wheel(8.5f, 16), Wheel(-8.5f, 16), Wheel(8.5f, -16), Wheel(-8.5f, -16)],
        Parts =
        [
            new VehiclePart("mycars_wagon_body.mesh"),
            Bar("mycars_wagon_drawbar.mesh", drawbar),
            // The axle's beam and springs. The wheels turn with it by themselves.
            new VehiclePart("mycars_wagon_axle.mesh") { Motion = new PartMotion(PartInput.DrawbarTurn) { Pivot = drawbar.Pivot, Turn = 1 } },
        ],
    };
}
```

## The fields
| Field | What it does |
|---|---|
| `Hitch`: `Position`, `Size` | Where the ball is, a little behind the tail, and the biggest drawbar it takes. |
| `Drawbar`: `Pivot`, `Eye` | The bar's two ends as you modelled it: where it turns on the body, and, straight ahead of that, the point that meets the middle of the hitch's ball. Model a ring a little below that point, round the ball's neck, or it looks about to jump off. |
| `Drawbar.Size` | The smallest hitch that takes it. |
| `Drawbar.Steers` | The wheels that steer turn with the bar, as one axle about its pivot, by `MaxSteer` at most. Without it such wheels turn by themselves, as casters do. |
| `WheelDefinition.Folds` | How far a jack wheel is folded up while the trailer is towed. It touches nothing then. |
| `Drag` | The air's drag: about 0.06 for each square metre of its front. The default is next to none. |

A hitch takes its own size and the smaller ones. The sizes are the same for every mod, so go by what a trailer weighs laden, and yours will go behind other mods' vehicles:
- `Light`: up to two tons, for cars.
- `Medium`, the default: up to ten tons, for trucks.
- `Heavy`: more than that, for the biggest haulers only.

A hitch or a drawbar can also come with a [component](components.md), through its `Apply`.

Three inputs move a trailer's parts. `DrawbarTilt` raises the bar to the hitch, and `DrawbarTurn` turns it with the axle (0 for a bar that doesn't steer). `Coupled` is 1 while the trailer is towed: a jack folded up, a prop let down, in the time its `Rate` gives it.

## Under way
- **It is only a load.** A towed vehicle takes no orders, its engine is off, its wheels roll, also when it is broken, and it brakes with the one that pulls it. A vehicle that drives itself may have a drawbar too: on a hitch it is a trailer like any other.
- **A train shares its electricity.** The engine that pulls it and the generators and batteries on all its decks supply every lamp, turret and building in it, and its lamps shine with those of the vehicle that pulls. Alone, a trailer has only what its own deck makes.
- **Nothing else is shared.** Fuel, water, carbon, the charge of an electric drive, ammunition and storage stay each vehicle's own. Characters carry things over, as between any two vehicles.
- **Nobody drives it.** A weapon station on a trailer needs a gunner's seat there, and its ramps are worked by whoever is selected.
- **Drivers look ahead only.** On an order they take ways and turns wide enough for the train but never back up, so where they can't go on they stop. By hand the player can back a trailer. A vehicle with a trailer doesn't drive onto a deck or off one, and the combat AI leaves the driving of it to the player.

## For your own code
```csharp
// Attaches the nearest trailer in reach. Name one with Towed to have that one or none.
static void Attach(ModContext context, VehicleId truck) => context.Enqueue(new CoupleVehicle(truck) { Tick = context.Tick });

// Detaches a trailer, with those it tows, from the one ahead of it.
static void Detach(ModContext context, VehicleId trailer) => context.Enqueue(new UncoupleVehicle(trailer) { Tick = context.Tick });

// What a vehicle weighs with all it is coupled to.
static float TrainMass(WorldSnapshot snapshot, VehicleSnapshot vehicle) =>
    vehicle.Coupling is { Head: var head } ? snapshot.Vehicles.Where(v => v.Coupling?.Head == head).Sum(v => v.Mass) : vehicle.Mass;
```

- **The commands follow the player's rules**: both vehicles stand, their ramps are up, neither waits for its turn at a ramp, the eye is in reach and the way over is free. If not, nothing happens and the player is told why.
- **`VehicleSnapshot.Coupling`** has what a vehicle tows, what tows it, the head of its train and the one it could attach now. It is null without a hitch and a drawbar.
- **`IVehicleListener.Coupled` and `Uncoupled`** tell of every change, whoever made it. `Coupled` comes as the trailer sets off for the hitch, which it reaches within two seconds. Two vehicles also come apart when one of them is destroyed or removed, or gets parts that no longer fit the other.
- **A [claim](extending.md#driving-a-vehicle-yourself)** ends when its vehicle is attached to another.

## Pitfalls
- **Put the centre of mass a little ahead of a single axle**, by about a tenth of the way from the axle to the eye. Right over the axle or behind it, the trailer tips onto its tail while it stands alone, and can't be attached like that.
- **Give the bar room to turn.** It turns until a front corner of the trailer would touch the vehicle ahead, and that sets how tight a turn the train can take. Let a fixed bar reach half the trailer's width past its body, and make one that steers half as long again as it is from its pivot to a front corner of the body: either then turns some 55 degrees. Let nothing stand out ahead of the body's box.
- **Weigh it against the truck.** A laden trailer as heavy as the truck halves the slopes it climbs, and more than doubles the time it takes to gain speed. On a slope the grip runs out before the power does, since the trailer weighs on no driven wheel: drive all the wheels of a truck that is made to tow. Sand and mud hold the trailer's wheels back too, by its own `Ground`.
- **The hitch's height matters little.** The bar is raised or lowered to it by up to some 30 degrees, so a longer one reaches hitches of more different heights.
- **Set the jack wheel** so that the trailer stands level on it, and give it a small `Share`: it carries only the nose.
- **To test**, put both into the world with `vehicle-spawn`. `vehicle attach <number>` has that vehicle tow the nearest trailer in reach, `vehicle detach <number>` takes that trailer off, and `vehicles` shows what tows what.
