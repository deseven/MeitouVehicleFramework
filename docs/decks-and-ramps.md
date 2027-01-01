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
| `Pockets` | Small bays outside its left or right edge, for a turret or a lookout. |
| `TiltLimit` | The tilt past which everybody standing on it is thrown. |
| `VehicleDefinition.Mounts` | Spots where the player can build a turret (or a light, with `NodeType = 5`). |

The framework fences the deck round. Where two floors meet more than `Step` apart it puts a rail, so connect them with a sloped `DeckLevel`: its `Aft` and `Fore` are the floor's heights at its back and front end.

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

## What the player can do there
- **Characters** walk on with a move order, stay on their feet while the vehicle drives, use beds, seats and turrets built there, and put captives in cages.
- **Buildings** are built on the open deck and travel with the vehicle. Their power comes from [the vehicle](fuel-steam-and-electricity.md#electricity-aboard), and electric vehicles standing there can be plugged in to it.
- **Vehicles** ordered onto the deck wait their turn, drive up and park; ordered away, they leave by the ramp nearest their goal.

## Pitfalls
- **Make the ramp wide**: the widest vehicle it should take, plus about half a metre each side.
- **Keep the way in clear.** A body box right behind the ramp leaves no room to drive on.
- **A gentle ramp is a long one.** Every vehicle has a steepest slope it climbs. If the deck is high, lengthen the plate, use `Slides` or let the body `Kneel`.
- **A side ramp** needs a deck and must be hinged on the deck's edge at that side, within the deck's length.
- **At sea** a ramp opens only on calm water, and with [anchors](hulls.md#anchors) only at anchor or aground. In the air it stays up.
- **A deck is no safe place.** Water that washes over it, a hard crash or a big tilt throws whoever stands there.
- **Count the cargo in `DesignLoad`.** People and vehicles on the deck weigh on the springs, or sink a hull deeper.
- **No carrier on a carrier**: a vehicle with a deck of its own is not carried on another's.
