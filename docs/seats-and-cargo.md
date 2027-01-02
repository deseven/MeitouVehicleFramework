# Seats and cargo
Where a vehicle's crew sits, how safe it is there, and the vehicle's storage. Standing room, buildings and carried vehicles are in [Decks and ramps](decks-and-ramps.md).

```csharp
static readonly SeatDefinition[] TruckSeats =
[
    // A closed cabin.
    new SeatDefinition(new Vector3(-5, -3, 16)) { Name = "Driver", Driver = true, MovingClip = "mycars drive" },
    new SeatDefinition(new Vector3(5, -3, 16)) { Name = "Passenger", Side = 1 },
    // Two on the open bed, facing back, who climb down over the tail.
    new SeatDefinition(new Vector3(-4, 1, -20)) { Name = "Bed right", Secured = false, Yaw = MathF.PI, Exit = new Vector3(-4, -8, -34) },
    new SeatDefinition(new Vector3(4, 1, -20)) { Name = "Bed left", Secured = false, Yaw = MathF.PI, Exit = new Vector3(4, -8, -34) },
];

static VehicleDefinition Truck(VehicleDefinition chassis) => chassis with
{
    Seats = TruckSeats,
    Boxes = [new BodyBox(new Vector3(0, 9, 16), new Vector3(18, 10, 14))],
    Inventory = new InventoryDefinition(10, 14),
};
```

## Seats
| Field | What it does |
|---|---|
| `Position` | Where the rider's **feet** go, in the vehicle's space. |
| `Driver` | The seat that drives. Exactly one seat has it, none on a [trailer](trailers.md). |
| `Clip`, `MovingClip` | The animation held while seated, and another one while the vehicle moves. |
| `Yaw`, `Pitch` | Turns and tilts the rider: a gunner facing back, a rider leaning back. |
| `Secured` | Held in by a cabin or belts (the default), or an open seat. |
| `Sheltered` | Out of the weather; follows `Secured` unless set. |
| `Animals` | Whether an animal may sit here; by default only on open seats. |
| `Cushion` | How high over `Position` the cushion is, 4.5 units unless set. Only animals with [a pose of their own](#animals) sit by it. |
| `Side`, `Exit` | The side to board from (-1 right, 1 left), or the exact spot to get out at. |
| `LoadsWeapons` | For a gunner at the gun: the rounds it carries count too ([Weapons](weapons.md)). |
| `Walks` | The rider walks along and pushes or pulls ([Ground vehicles](ground-vehicles.md#moved-by-muscle)). |

- **Secured or open is a real choice.** A held rider can't be thrown out or struck, but fights with a crossbow only. An open one can be thrown by a jolt or a roll, struck over the side and washed off by water, and strikes back.
- **Place the feet, not the hips.** With the game's chair pose the seat's cushion is about 4.5 units over the feet.
- **Give an `Exit`** where the side of the body is no place to get out: a tall truck's bed, a helicopter, a boat's wheelhouse.
- **Names are shown** in the seat picker, so give every seat one when there are several.
- **More seats from a part.** A component's `Seats` come after the vehicle's own ([Components](components.md)).

## Poses of your own
The default `Clip` is the game's `sitting chair`. For hands on a wheel or handlebars, ship a clip of your own. MadBeep's `Poses.cs` is a complete example of these steps:
1. Put the clips into a skeleton file for each sex, on the game's own human skeletons.
2. In the data phase (`EditData`), add one `ANIMATION_FILE` record naming the two files and one `ANIMATION` record for each clip. Copying the record of `sitting chair` and changing its `anim name` is the easiest way.
3. In `EditLateData`, add the file to every human race's `animation files`. The late pass also catches races that other mods add. Leave the animals' races out: they have other skeletons and [clips of their own](#animals).
4. Name the `ANIMATION` record in the seat's `Clip`.

A `Walks` seat plays the game's walk and ignores its clips.

### Animals
An animal can't play a seat's `Clip`. It stands in its idles with its feet at the seat's `Position`, unless its own data has a riding clip, which it then plays on every seat of every vehicle mod. MadBeep brings one for dogs and goats. To add one for another animal:
1. Make the clip on the animal's own skeleton, in a file for each body. Its origin is on the cushion right before the backrest, so put the rump at z 0 and let the body sink a little below y 0: animals grow, and a clip made this way fits a pup and a grown one.
2. In `EditData`, add an `ANIMATION_FILE` naming that file as its `male animation`, and an `ANIMAL_ANIMATION` record named `SeatDefinition.AnimalClip` with the clip's `anim name`, `loop` on and a `play speed` of 1.
3. In `EditLateData`, add the file to the race's `animation files` and the record to the `animations` of its `ANIMAL_CHARACTER`s.

One that is knocked out lies on the cushion in the game's own clip.

## Storage
`Inventory` is a grid of cells that opens from the vehicle's menu and its window, like a container. A component can bring one too.

| Field | What it does |
|---|---|
| `Width`, `Height` | The grid's size in cells. |
| `Count` | Several grids of that size, for a big hold that would not fit on the screen as one. |
| `Stacks`, `StackMult` | Whether items stack, and how much more a cell holds than usual. |
| `Only` | The only items it takes, by record id: a rack for one kind of goods. |

What is stored weighs on the vehicle, so set `DesignLoad` to an ordinary load: the springs, brakes and buoyancy are made for it. Ammunition for mounted guns has a store of its own ([Weapons](weapons.md#ammunition)).
