# Decks and ramps
A deck lets a vehicle of any kind carry people on their feet, buildings and other vehicles. A ramp lets them on: the deck is open while a ramp is down, and the vehicle drives only with every ramp up.

```csharp
static VehicleDefinition Carrier(VehicleDefinition truck) => truck with
{
    Size = new Vector3(44, 10, 120),                                // the deck is the top of this box, at y 5
    Deck = new DeckDefinition(new Vector2(-21, -59), new Vector2(21, 30), 5),
    Ramp = new RampDefinition(new Vector3(0, 5, -60), 36, 40) { Lowered = 0.4f, Mesh = "mycars_carrier_ramp.mesh" },
    Boxes = [new BodyBox(new Vector3(0, 15, 45), new Vector3(42, 20, 28))],                 // the cabin, ahead of the deck
    Mounts = [new VehicleMount(new Vector3(17, 5, 20), 0), new VehicleMount(new Vector3(-17, 5, 20), 0)],
};
```

## The deck
| Field | What it does |
|---|---|
| `Min`, `Max`, `Height` | Its rectangle (x and z) and how high it is in the vehicle's space. |
| `Levels` | Raised floors and the slopes up to them, inside the body box. |
| `Doors` | Doorways in the fence with steps down to the ground. |
| `Pockets` | Small bays outside its left or right edge, for a turret or a lookout. |
| `TiltLimit` | The tilt past which everybody standing on it is thrown. |
| `VehicleDefinition.Mounts` | Spots where the player can build a turret (or a light, with `NodeType = 5`). |

The framework fences the deck round. Where two floors meet more than `Step` apart it puts a rail, so connect them with a sloped `DeckLevel`: its `Aft` and `Fore` are the floor's heights at its back and front end.

### Storeys and stairs
A `DeckLevel` is solid down to the deck unless it has a `Thickness`. With one it is hollow: a floor over the floors under it, which stay walkable, such as a gallery or the storeys of a tower. Build a flight of stairs as a hollow sloped level and leave a well in the floor it rises through. A passenger walks from floor to floor where they meet within `Step`, and is carried on the one it stands on. Carried vehicles keep to the floors under hollow levels.

```csharp
Deck = new DeckDefinition(new Vector2(-20, -40), new Vector2(20, 40), 2)
{
    Levels =
    [
        new DeckLevel(new Vector2(-14, -30), new Vector2(6, 10), 2, 32) { Thickness = 1 },      // stairs up to the storey
        new DeckLevel(new Vector2(-20, 10), new Vector2(20, 40), 32, 32) { Thickness = 1 },     // the storey
    ],
    Doors = [new DeckDoor(new Vector2(0, -40), 20, 9)],                                         // a doorway at the back, 9 over the ground
},
```

A `DeckDoor` is open while the deck is, and also while the vehicle is parked with its ramps up: a way in for a vehicle whose only ramp hangs from a raised level.

## Ramps
`Ramp` is the one ramp most vehicles have; `Ramps` takes several, each lowered on its own.

| Field | What it does |
|---|---|
| `Hinge`, `Width`, `Length` | The middle of its hinge line, and its plate. |
| `Lowered`, `Raised` | How far it tilts down at most, and how it stands when it is up (radians). |
| `Side` | `Back` (the default), `Front`, `Port` or `Starboard`. |
| `Name`, `Id` | The menu's text, and its id; two ramps on one side need ids of their own. |
| `Slides`, `Extension` | It is stowed flat in the body and slides out, in two sections if you like. |
| `Gate` | A gate that closes the opening while the ramp is stowed. |
| `Kneel` | The body sinks on its springs while the ramp is down. |

Three ramps on a barge, for example:

```csharp
static readonly RampDefinition[] BargeRamps =
[
    new(new Vector3(0, 7, 120), 60, 60) { Side = RampSide.Front, Name = "Bow ramp", Mesh = "mycars_barge_ramp_bow.mesh" },
    new(new Vector3(40, 7, 0), 60, 50) { Side = RampSide.Port, Name = "Port ramp", Mesh = "mycars_barge_ramp_side.mesh" },
    new(new Vector3(-40, 7, 0), 60, 50) { Side = RampSide.Starboard, Name = "Starboard ramp", Mesh = "mycars_barge_ramp_side.mesh" },
];
```

A ramp hinged at a raised level's height comes to lie on the first ground under its slope, so beside a wall it lies on the wall's top. The top must be a little under the hinge: how far the ramp comes down is its `Lowered`. People step off its last stretch to both sides as well as past its end, so a narrow walkway will do.

A ramp is not raised while a bystander stands on the deck, who would be carried off. The player's own people, anybody carried, downed or held, and enemies who came aboard to fight don't keep it down.

## Docking at a wall
A vehicle with a ramp at its front or back, hinged at least 2.5 m over the ground, can be ordered to a wall: by "Dock at wall" in a wall's menu, `DockOrder`, or the console's `vehicle dock <vehicle> <x> <z>`. It drives up square to the nearest stretch the ramp comes to lie on, a gap in the battlements included, and lowers the ramp there. A wall too high, too low or without such a place is refused with the reason.

Give a vehicle that is to do this on rough ground big wheels and a belly well over the ground.

## Braces
`Braces` are legs that hold a standing vehicle upright on a slope, so that its ramp lies level. They are for ground vehicles on wheels.

```csharp
Braces = new BracesDefinition(
[
    new BraceLeg(new Vector3(24, 4, 40)) { Rod = "mycars_leg_rod.mesh", Sleeve = "mycars_leg_sleeve.mesh", Foot = "mycars_leg_foot.mesh" },
    new BraceLeg(new Vector3(-24, 4, 40)) { Rod = "mycars_leg_rod.mesh", Sleeve = "mycars_leg_sleeve.mesh", Foot = "mycars_leg_foot.mesh" },
    // two more at the back
], Reach: 40) { Seconds = 8 },
```

| Field | What it does |
|---|---|
| `Legs` | Each leg's `Mount` on the body and its meshes: a `Rod` and a `Sleeve` one unit long down -y, stretched to the leg's length, and a `Foot`. |
| `Reach`, `DrawnIn` | How far the legs reach down under their mounts at most, and drawn in. |
| `Seconds` | How long they take. |
| `Shift` | How far they may push the vehicle to a side to meet a gap in the battlements. |

A vehicle docking at a wall extends its braces before it lowers its ramp. Otherwise they are worked by the vehicle's menu, `BraceOrder` or the console's `vehicle brace <vehicle> up|down`. They are drawn in before the vehicle drives on, and they move only with the ramps up.

## What the player can do there
- **Characters** walk on with a move order, stay on their feet while the vehicle drives, and use beds, seats and turrets built there.
- **Buildings** are built on the open deck and travel with the vehicle. Their power comes from [the vehicle](fuel-and-electricity.md#electricity).
- **Vehicles** ordered onto the deck wait their turn, drive up and park; ordered away, they leave by the ramp nearest their goal.

## Pitfalls
- **Make the ramp wide**: the widest vehicle it should take, plus about half a metre each side.
- **Keep the way in clear.** A body box right behind the ramp leaves no room to drive on.
- **A gentle ramp is a long one.** Every vehicle has a steepest slope it climbs. If the deck is high, lengthen the plate, use `Slides` or let the body `Kneel`.
- **Make stairs and doorways about 2 m wide.** The game's paths leave out narrow ways.
- **A side ramp** needs a deck and must be hinged on the deck's edge at that side, within the deck's length.
- **At sea** a ramp opens only on calm water, and with [anchors](hulls.md#anchors) only at anchor or aground. In the air it stays up.
- **A deck is no safe place.** Water that washes over it, a hard crash or a big tilt throws whoever stands there.
- **Count the cargo in `DesignLoad`.** People and vehicles on the deck weigh on the springs, or sink a hull deeper.
- **No carrier on a carrier**: a vehicle with a deck of its own is not carried on another's.
