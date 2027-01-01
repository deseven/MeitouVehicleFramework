# The vehicle window
Every vehicle has a window (Vehicle info in its menu) with a tab for each thing it has: its condition, weapons, inventories, fuel (a boiler or a battery where it runs on that), drive, electricity and parts. All of it is filled in from the definition. The one tab you lay out yourself is Parts, for a vehicle with [slots](components.md): a picture of the vehicle with a block for each slot round it. Without a picture the blocks stand in plain rows, which is fine to start with.

## The picture
- A PNG of the vehicle from above: nose up, its right side on the right, on a transparent background.
- Draw it with light lines: the panel behind it is the game's parchment.
- The vehicle's origin is in the middle of the picture. Note how much of the vehicle's space the picture covers, in units: every place on it is worked out of that.

## The layout
The room for the picture and its blocks is 660 by 500 pixels at interface scale 1, with a margin of 10 inside. A block is 48 high and at least 140 wide, wider when the longest slot name needs it. So a long vehicle takes a column of blocks either side, and a nearly square one rows over and under it.

```csharp
// The buggy's picture: it covers 2.4 by 5 m and is shown 460 pixels high.
static readonly Vector2 Covers = new(24, 50);
const float Shown = 460;

// The point x across and z forward of the vehicle, on the picture.
static Vector2 On(float x, float z) => VehicleDefinition.OnPicture(Covers, x, z);

// The middle of a block beside the picture, on its left (1) or right (-1), level with z: 20 pixels of gap and half a block out.
static Vector2 Beside(int side, float z) => On(side * (Covers.X / 2 + (20 + 140 / 2) * Covers.Y / Shown), z);

static VehicleDefinition LaidOut(VehicleDefinition buggy, string modFolder) => buggy with
{
    Picture = Path.Combine(modFolder, "mycars_buggy_top.png"),
    PictureSize = Shown,
    Slots = [.. buggy.Slots.Select(slot => slot.Id switch
    {
        "engine" => slot with { Point = On(0, -10) },                               // the block stands on the engine itself
        "tyres" => slot with { Point = On(-7, 8), Box = Beside(-1, 8) },            // beside it, a line leads to the front right wheel
        "bay" => slot with { Point = On(3, -8), Box = Beside(1, -8) },
        _ => slot,
    })],
};
```

| Field | What it does |
|---|---|
| `VehicleDefinition.Picture` | The PNG's full path; `ModContext.Folder` is your mod's folder. |
| `VehicleDefinition.PictureSize` | Its long side in pixels. |
| `SlotDefinition.Point` | Where the part is on the picture: 0 to 1 from its left and from its top. |
| `SlotDefinition.Box` | Where the middle of the block stands, measured the same way; under 0 or over 1 is beside the picture. |

## Pitfalls
- **x is mirrored**: +x is the vehicle's left, so it is on the left of the picture. `OnPicture` takes care of that; a figure worked out by hand often doesn't.
- **Keep blocks at least 6 pixels apart.** The window pushes blocks apart when they meet, and back inside when they leave the room, so a crowded layout is not the one you drew. When it can't sort them out it shows rows.
- **Slot names are translated**, and a longer name in another language makes every block of the vehicle wider. Leave some room.
- **Slots of a component** (an engine's upgrades) need no place: they are shown in that component's own view.
