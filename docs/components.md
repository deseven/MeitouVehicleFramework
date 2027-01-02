# Components
A vehicle can be a chassis with slots, its engine, tyres and other parts being components: real items with a weight, a price and a size in inventory cells, which the player installs and takes out in the vehicle window. A component fits any vehicle with a matching slot, another mod's too.

```csharp
// One engine for every vehicle with a 4 by 4 engine bay.
static readonly ComponentDefinition Twin = new("mycars-engine-twin")
{
    Name = "Twin 2-stroke", Kind = "engine", Width = 4, Height = 4,
    Weight = 55, Value = 1500, Mesh = "mycars_engine_twin.mesh",
    Watts = 16000,
    Sound = new EngineSoundDefinition(2200, 9500) { Kind = EngineKind.TwoStrokeTwin },
};

static readonly ComponentDefinition RoadTyres = new("mycars-tyres-road")
{
    Name = "Road tires", Kind = "tyres", Width = 4, Height = 4, Weight = 60, Value = 400, Mesh = "mycars_tyre_road.mesh",
};

static readonly ComponentDefinition Paddles = new("mycars-tyres-paddles")
{
    Name = "Sand paddles", Kind = "tyres", Width = 4, Height = 4, Weight = 80, Value = 900, Mesh = "mycars_tyre_paddle.mesh",
    // What it does to any vehicle it is on.
    Apply = d => d with { MaxSteer = d.MaxSteer * 0.85f, Resistance = d.Resistance * 1.2f },
};

static readonly ComponentDefinition Bench = new("mycars-bay-bench")
{
    Name = "Bench seat", Kind = "bay", Width = 6, Height = 4, Weight = 40, Value = 300, Mesh = "mycars_bench.mesh",
    Seats = [new SeatDefinition(new Vector3(-3, 0, 0)), new SeatDefinition(new Vector3(3, 0, 0))],
};

internal static readonly ComponentDefinition[] All = [Twin, RoadTyres, Paddles, Bench];

static VehicleDefinition OnSlots(VehicleDefinition buggy) => buggy with
{
    Mass = 400,                                                     // the chassis alone
    Power = VehiclePower.Engine(0),                                 // the power comes from what is installed
    Resistance = 0.05f,                                             // what holds it back at speed
    EngineSound = null,
    Slots =
    [
        new SlotDefinition("engine")
        {
            Name = "Engine", Kind = "engine", Width = 4, Height = 4, Required = true, Stock = Twin,
            Mount = new Vector3(0, 2, -10),                         // where the engine's mesh is drawn
        },
        new SlotDefinition("tyres")
        {
            Name = "Tires", Kind = "tyres", Width = 4, Height = 4, Required = true, Stock = RoadTyres,
            Draws = false,                                          // shown as the wheels instead
            Empty = SlotDefinition.NoWheels,                        // without tyres it lies on its frame
            Fit = (d, tyres) => d with { Wheels = [.. d.Wheels.Select(w => w with { Mesh = tyres.Mesh })] },
        },
        new SlotDefinition("bay")
        {
            Name = "Bay", Kind = "bay", Width = 6, Height = 4,
            // The shared bench doesn't know this car: here are its seats and its look on it.
            Adapt = part => part.Id != Bench.Id ? part : part with
            {
                Parts = [new VehiclePart("mycars_buggy_bench.mesh")],
                Seats = [new SeatDefinition(new Vector3(-3, -4, -8)) { Name = "Rear right" }, new SeatDefinition(new Vector3(3, -4, -8)) { Name = "Rear left", Side = 1 }],
            },
        },
    ],
};
```

## Registering
Components are game items, so they need records, and those are made in the data phase, before `Initialize`. Keep the definitions in static fields (here in a class `Parts`), so both use the same ones:

```csharp
public sealed class MyCarsMod : IMod, IModDataPhase
{
    public void EditData(ModDataContext context) => VehicleComponents.AddRecords(context, Parts.All);

    public void Initialize(ModContext context)
    {
        var vehicles = context.Dependency<VehicleFrameworkMod>(VehicleFrameworkMod.Id)
            ?? throw new InvalidOperationException("VehicleFramework is not loaded.");
        foreach (var component in Parts.All) vehicles.AddComponent(component with { Translate = context.Tr });
        vehicles.AddVehicle(Parts.Buggy with { Translate = context.Tr });
    }
}
```

Add every component to that list, upgrades for other components too; one that is not registered is no item in the game.

A picture named `icons/<component id>.png` in your mod's folder becomes the item's icon: transparent background, 50 pixels a cell. Without one the game draws the `Mesh`, framed by `Icon`.

To get one while testing, use the dev console's `give "<component id>"`.

## A component's fields
| Field | What it does |
|---|---|
| `Kind`, `Width`, `Height` | What slot it fits. |
| `Weight`, `Value`, `Description` | The item's; the weight is added to the vehicle's. |
| `Mesh`, `Parts` | The item on the ground and on the vehicle; `Parts` when it looks different installed. |
| `Watts`, `Sound`, `Burn`, `Generates`, `Gearing` | An engine's or a gearbox's. Several engines add up. |
| `Fuel`, `FuelCargo`, `Water`, `Carbon`, `Battery` | What a tank, a bunker or a battery holds, one kind each ([Fuel, steam and electricity](fuel-steam-and-electricity.md)). |
| `Seats`, `Inventory` | More seats, the storage ([Seats and cargo](seats-and-cargo.md)). |
| `Weapon`, `Weapons`, `AmmoStore` | A gun, a mount for guns, room for ammunition ([Weapons](weapons.md)). |
| `Apply` | Any other change to the vehicle, whichever it is. |
| `Slots`, `Tune`, `Refuses` | Slots of its own, such as an engine's upgrades. |
| `Details`, `PickerCategory` | Your own rows in the item's tooltip; its group in the debug menu's item picker (`VehicleComponents.AddPickerCategories`). |

## A slot's fields
| Field | What it does |
|---|---|
| `Kind`, `Width`, `Height`, `Smaller` | What fits: the same kind and exactly this size, or one of the smaller ones listed. |
| `Refuses` | A rule of your own: the reason why a component doesn't fit, or null. |
| `Required` | Without a component here the vehicle doesn't move. |
| `OneOf` | A name that several slots share: the vehicle doesn't move without a component in at least one of them. |
| `Stock` | What a new vehicle has in it. |
| `Mount`, `Rotation`, `Draws` | Where the component's mesh is drawn, or that it isn't. |
| `Adapt`, `AdaptBeside` | The component as this vehicle has it: its look, seats and weapon mounts here. |
| `Fit`, `Empty` | What this vehicle is like with the component, and with the slot empty. |
| `Point`, `Box` | Where the slot stands in [the vehicle window](vehicle-window.md). |

What a part does everywhere goes into the component's `Apply`; what it does on this chassis goes into the slot's `Fit` and `Adapt`.

## Slots of a component
A component's `Slots` become the vehicle's while it is installed, with the id `<slot>/<its slot>`. What is fitted there gives the vehicle its `Apply`, and its store if it is a tank, a bunker or a battery, nothing else. To let upgrades change the engine itself, give the engine a `Tune`:

```csharp
static readonly ComponentDefinition Turbo = new("mycars-turbo")
{
    Name = "Turbo", Kind = "engine-upgrade", Width = 2, Height = 2, Weight = 12, Value = 2000, Mesh = "mycars_turbo.mesh",
};

static readonly ComponentDefinition V8 = new("mycars-engine-v8")
{
    Name = "V8", Kind = "engine", Width = 4, Height = 4, Weight = 220, Value = 6000, Mesh = "mycars_engine_v8.mesh",
    Watts = 90000,
    Sound = new EngineSoundDefinition(700, 5500) { Kind = EngineKind.V8 },
    Slots = [new SlotDefinition("upgrade") { Name = "Upgrade", Kind = "engine-upgrade", Width = 2, Height = 2 }],
    Tune = (engine, fitted) => engine with
    {
        Weight = engine.Weight + fitted.Sum(f => f.Weight),
        Watts = engine.Watts * (fitted.Any(f => f.Id == Turbo.Id) ? 1.3f : 1),
    },
};
```

## Templates
`Templates` are named fits for testing: `vehicle-spawn buggy:racer` spawns one, `vehicle-template racer` refits the selected vehicle. Every vehicle also has `stock`, and `bare` when it has slots.

```csharp
static readonly VehicleTemplate Racer = new("racer")
{
    Components = new Dictionary<string, ComponentDefinition> { ["engine"] = V8, ["engine/upgrade"] = Turbo, ["tyres"] = Paddles },
};
```

A template is the whole fit: a slot it doesn't name is empty. Its `Cargo` (item record ids and counts) is loaded into a vehicle spawned with it.

## Pitfalls
- **The definition must hold up in every state.** `AddVehicle` checks it with its stock parts, with each slot empty and with every template, and refuses it when one of these can't be built.
- **A part can't change** the vehicle's `Medium`, its `Size` or its number of seats through `Apply` or `Fit`. Extra seats go into the component's `Seats`.
- **Sizes must match exactly**, so agree on a few sizes for each kind and use them for all your vehicles.
- **Prefix the `Kind`** when your parts should not fit other mods' vehicles; share a plain one when they should.
