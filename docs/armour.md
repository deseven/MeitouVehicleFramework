# Armour plates
An armour plate is cover with a health of its own. While it stands, bolts, blows and bursts from outside don't reach whoever is behind it, aboard or on the ground in its shadow, and it takes their damage. Broken, it lets everything through until it is repaired.

```csharp
static VehicleDefinition Armoured(VehicleDefinition truck) => truck with
{
    Plates =
    [
        new ArmourPlate(new Vector3(20, 5, -40), new Vector3(22, 25, 40), 500)                  // the left side
        {
            Part = new VehiclePart("mycars_side_plate.mesh"),
            Damaged = new VehiclePart("mycars_side_plate_dented.mesh"),
        },
        new ArmourPlate(new Vector3(-20, 5, -62), new Vector3(20, 40, -60), 500) { Ramp = 0 },  // the ramp, while it is up
    ],
};
```

| Field | What it does |
|---|---|
| `Min`, `Max` | The box it covers, in the vehicle's space. |
| `Health` | How much damage it takes. A hit's cut, blunt and pierce count together. |
| `Part`, `Damaged`, `Broken` | What is drawn while it is whole, from `DamagedAt` of its health gone, and once it is broken. |
| `Ramp` | The index of a ramp it stands for: it covers only while that ramp is up. |

Repairing a vehicle mends its body first, then its plates in order. `vehicle plate <vehicle> <plate> <damage>` in the console damages one.

## Pitfalls
- **Plates side by side should touch.** A hit goes through any gap between them.
- **A bolt at a plate with nobody behind it does nothing.** The game tells of a bolt only where it meets a character.
