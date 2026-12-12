# Using VehicleFramework
A quick start for mod authors: the smallest mod that adds one simple car, then an overview of what else a vehicle can have. For a complete example with multiple vehicles of every kind, see [MadBeep](https://github.com/deseven/MeitouMadBeep).

Several mods can use the framework at the same time. Each registers its own vehicles; the only thing they share is the namespace of ids and file names, so prefix yours (see [Good to know](#good-to-know)).

## What you need
- A working build setup for Meitou code mods: the [.NET 11 SDK](https://dotnet.microsoft.com/download) and a built checkout of [MeitouClient](https://github.com/VlcekM/MeitouClient). Its `docs/modding.md` describes code mods in general.
- A built checkout of this framework: your mod compiles against `VehicleFramework.dll`.
- Meshes for the body and the wheels in the game's format (Ogre `.mesh` with a `.material`). Without them the car works but is invisible.

## The mod
A code mod is a folder in `<Kenshi>/mods/`:

```
mods/MyCars/
  MyCars.mod        the data mod, may hold no records
  meitou.json       the code mod's manifest
  MyCars.dll        your code
  mycars_buggy_body.mesh, mycars_buggy_wheel.mesh, mycars_buggy.material
```

`meitou.json` names the framework as a dependency, so it is loaded first and the game refuses your mod without it:

```json
{
  "id": "MyCars",
  "apiVersion": 4,
  "version": "0.1.0",
  "assemblies": ["MyCars.dll"],
  "entry": "MyCars.MyCarsMod",
  "dependencies": ["VehicleFramework"]
}
```

The project references the engine's assemblies and the framework's, none of them copied to the output (the game supplies them):

```xml
<Reference Include="VehicleFramework">
  <HintPath>path/to/VehicleFramework.dll</HintPath>
  <Private>false</Private>
</Reference>
```

The easiest way to get all of this right is to copy MadBeep's `build.sh`, `Directory.Build.props`, `global.json` and `src/MadBeep/MadBeep.csproj`, rename, and put your mod's folder next to the framework's: `./build.sh` then builds the framework and your mod, installs both and enables them.

## A simple car
The entry class asks for the framework and registers a definition. Everything not set has a workable default.

```csharp
using System.Numerics;
using Meitou.Modding;
using VehicleFramework;
using VehicleFramework.Vehicles;

namespace MyCars;

public sealed class MyCarsMod : IMod
{
    public void Initialize(ModContext context)
    {
        var vehicles = context.Dependency<VehicleFrameworkMod>(VehicleFrameworkMod.Id)
            ?? throw new InvalidOperationException("VehicleFramework is not loaded.");
        vehicles.AddVehicle(Buggy());
    }

    static VehicleDefinition Buggy()
    {
        // Wheels: 0.63 m either side of the middle, 0.76 m ahead of and behind it, hubs 0.3 m under it, 0.3 m in radius.
        const float x = 6.3f, y = -3, z = 7.6f, radius = 3;
        const string wheel = "mycars_buggy_wheel.mesh";
        return new VehicleDefinition("mycars-buggy")
        {
            Name = "Buggy",
            Size = new Vector3(15, 6, 24),              // the physics box: 1.5 m wide, 0.6 m tall, 2.4 m long
            Mass = 500,                                 // kg, empty
            DesignLoad = 100,                           // kg the springs and brakes are set for
            Power = VehiclePower.Engine(30000),         // watts
            TopSpeed = 80 / 0.36f,                      // 80 km/h in units per second
            Parts = [new VehiclePart("mycars_buggy_body.mesh")],
            Wheels =
            [
                new WheelDefinition(new Vector3(x, y, z), radius) { Steers = true, Mesh = wheel },
                new WheelDefinition(new Vector3(-x, y, z), radius) { Steers = true, Mesh = wheel, Mirrored = true },
                new WheelDefinition(new Vector3(x, y, -z), radius) { Driven = true, Mesh = wheel },
                new WheelDefinition(new Vector3(-x, y, -z), radius) { Driven = true, Mesh = wheel, Mirrored = true },
            ],
            Seats =
            [
                new SeatDefinition(new Vector3(-3, -4.5f, -3)) { Name = "Driver", Driver = true },
                new SeatDefinition(new Vector3(3, -4.5f, -3)) { Name = "Passenger", Side = 1 },
            ],
            EngineSound = new EngineSoundDefinition(800, 6000) { Kind = EngineKind.Inline4 },
        };
    }
}
```

`AddVehicle` throws when a definition can't be built (no driver's seat, a mass of zero, an id that is taken) and says why: the game then refuses the mod with that message.

## Trying it
Start the game, load a save and open the dev console:
- `vehicle-spawn buggy` puts one at the middle of the view (`vehicle-spawn` alone lists every registered vehicle).
- Select a character and right-click the car to board it; a move order to the driver drives it.
- `vehicles` lists every vehicle with its state, `vehicle-recover` puts the selected one back on its wheels, `vehicle-despawn` takes it out of the world for good with its parts and cargo (a wreck too, by its number from `vehicles`).

There is no way yet to build or buy a vehicle in play: for now they come from the console.

## Components
The buggy above is whole as it is. A vehicle can instead be a chassis with slots, its engine and other parts being components: real items of the game with an inventory footprint and a weight, installed in the slots.

```csharp
// One engine for every vehicle with a 4 by 4 engine bay, whoever made it.
static readonly ComponentDefinition Twin = new("mycars-engine-twin")
{
    Name = "Twin 2-stroke", Kind = "engine", Width = 4, Height = 4,
    Weight = 55, Value = 1500, Mesh = "mycars_engine_twin.mesh",
    Watts = 16000,
    Sound = new EngineSoundDefinition(2200, 9500) { Kind = EngineKind.TwoStrokeTwin },
};

static readonly ComponentDefinition Paddles = new("mycars-tyres-paddles")
{
    Name = "Sand paddles", Kind = "tyres", Width = 4, Height = 4, Weight = 80, Mesh = "mycars_wheel_paddle.mesh",
    // What it does to any vehicle: less steering lock, and a fifth more of what holds it back at speed.
    Apply = d => d with { MaxSteer = d.MaxSteer * 0.85f, Resistance = d.Resistance * 1.2f },
};

// A bench for any vehicle with a 6 by 4 bay: two seats, placed by each vehicle's slot.
static readonly ComponentDefinition Bench = new("mycars-bay-bench")
{
    Name = "Bench seat", Kind = "bay", Width = 6, Height = 4, Weight = 40, Mesh = "mycars_bench.mesh",
    Seats = [new SeatDefinition(new Vector3(-3, 0, 0)), new SeatDefinition(new Vector3(3, 0, 0))],
};

static VehicleDefinition Buggy() => new("mycars-buggy")
{
    Mass = 400,                                                   // the chassis alone
    Power = VehiclePower.Engine(0),                               // its engines are components
    DesignLoad = 100,
    Resistance = 0.05f,                                           // fitted: about 90 km/h on the twin's 16 kW; more power, more speed
    Slots =
    [
        new SlotDefinition("engine")
        {
            Name = "Engine", Kind = "engine", Width = 4, Height = 4, Required = true, Stock = Twin,
            Mount = new Vector3(0, 2, -10),                       // where the engine's mesh is drawn
        },
        new SlotDefinition("bay")
        {
            Name = "Bay", Kind = "bay", Width = 6, Height = 4,
            // A shared bench knows nothing of this car: here are its seats and its mesh on it.
            Adapt = bench => bench.Id != Bench.Id ? bench : bench with
            {
                Parts = [new VehiclePart("mycars_buggy_bench.mesh")],
                Seats = [new SeatDefinition(new Vector3(-3, -4, -8)) { Name = "Rear right" }, new SeatDefinition(new Vector3(3, -4, -8)) { Name = "Rear left" }],
            },
        },
        new SlotDefinition("tyres")
        {
            Name = "Tires", Kind = "tyres", Width = 4, Height = 4, Required = true, Stock = RoadTyres,
            Draws = false,                                        // shown as the wheels instead
            Empty = SlotDefinition.NoWheels,                      // without tyres it lies on its frame
            Fit = (d, tyres) => d with { Wheels = [.. d.Wheels.Select(w => w with { Mesh = tyres.Mesh })] },
        },
    ],
    // ...
};
```

- **What fits where.** A slot takes a component of its `Kind` and exactly its size in cells (at most 12 by 20), or one of the smaller footprints its `Smaller` lists (a bigger armour slot that takes the lighter kits too); `Refuses` adds a rule of your own (only the tyres made for this chassis). `SlotDefinition.Takes` answers both. So a component fits every vehicle with such a slot, another mod's too, and its item's tooltip lists the vehicles whose slots take it. Above that list the tooltip shows the component's figures: its power (kW and hp), seats, turrets and storage, then its `Details`, rows of your own (`new ComponentDetail("Health", "+50%")`: the label goes through your `Translate`, the value is shown as written, a power given as `Watts` as an engine's is, and a detail with no value is a feature of one line).
- **What a vehicle needs.** A vehicle with a `Required` slot empty is inoperable: it is boarded, loaded, struck and repaired as ever, but its engine does not start and a move order is refused with what it lacks. `Empty` says what it is like meanwhile. One that has everything but whose top speed as fitted is none (`Powerless`: a component takes more power than the engine gives, or a rotor does not lift what is fitted) is refused a move order too, and its window says that it has not enough power for what is fitted.
- **What a component does.** Its `Weight` is added to the chassis' `Mass` and its `Watts` to the power (several engines add up, and the most powerful one's `Sound` is heard); `Seats` and `Inventory` are more seats after the vehicle's own and the storage. Anything else is `Apply` (any vehicle) and the slot's `Fit` (this vehicle only: its wheel meshes for these tyres).
- **What a slot makes of it.** A component that fits other vehicles too can't know where its seats are on yours or what it looks like there: the slot's `Adapt` returns the component as your vehicle has it (its `Parts`, its `Seats` with their places, names and turrets; as many seats as it has), and the vehicle is made with that.
- **The top speed** is set last and is one figure for the window, the planners and the drivers (`TopSpeeds.Of`). An engine's is worked out of the installed power: on wheels against the rolling of the laden weight (`Mass` and `DesignLoad`, the tyres' rolling on dirt) and your `Resistance`, a figure of the chassis that you fit so the stock engine gives the stock speed (for a speed v in units per second: 100 times the watts, less rolling times mass times 98.1 times v, over v cubed); on water against the hull's `Drag`; under a rotor from what hovering with the laden weight leaves, against `Resistance` (none when it does not take off with that weight, by the rule its pilot checks the real weight with, `FlightDefinition.TakesOff`: give a helicopter the `DesignLoad` it is meant to carry, since a fit that does not lift it stays down however little is aboard); under gas from the propeller's push against `Drag`. A ground vehicle's gearing (`Gearing`, given by a component such as a gearbox, `ComponentDefinition.Gearing`; none by default) caps its top speed (`Gearing.TopSpeed`, shown on the component's tooltip as its max speed: the power may hold the vehicle under it) and sets its pull from rest, the power over `Gearing.PullSpeed` (first gear's: the lower, the harder it pulls from rest and up a slope, 0.5 m/s without one); its `Gears` are heard only. A ground vehicle's `LeastClimb` (degrees, none by default) is the slope its pull from rest must take on dirt with its `Mass` and `DesignLoad` for it to move at all: under it the vehicle is powerless however slowly it would crawl on the flat (the planners don't know an engine's power, and send every vehicle up slopes to 30 degrees). The ground's grip is not counted. A heavier component makes a car and a helicopter slower, and a component gears a vehicle through those figures (`Resistance`, the hull's drag), not through `TopSpeed`. A speed worked out under 1 unit per second is none. A wheeled vehicle or a rotor craft without a `Resistance`, and anything driven by muscle, keeps the `TopSpeed` you give it. The vehicle window shows under a wheeled vehicle's top speed what it is made of (`TopSpeeds.Limits`): the speed its power gives, the gearbox's cap and which of them limits it, and its `Resistance` as fitted beside the chassis' when a component changed it.
- **A component's own slots.** A component may take components itself (an engine its upgrades): its `Slots` are slots like a vehicle's, never required and without a stock component. Installed in a vehicle's slot, each becomes a slot of the vehicle with the id `<slot>/<its slot>` (`SlotDefinition.FittedId`; `VehicleDefinition.AllSlots` lists them after the vehicle's own), shown in the vehicle window in the component's slot view, in a row at the bottom under their names, while the component is installed. What is fitted there gives the vehicle nothing of its own but its `Apply` (after the component's): the component's `Tune` takes it and what is fitted to it, in its slots' order, and returns the component as the vehicle has it (its power, weight, sound; without a `Tune` the fittings' weights are added to it), and its `Refuses` says why it does not take a fitting beside the others (only one of a kind). Taking the component out puts what was fitted to it on the ground beside the vehicle; another component dropped in its place keeps what its own slots take. A fitting has no slots of its own, and its item's tooltip lists the components that take it.
- **How it looks.** The component's `Mesh` is drawn at the slot's `Mount` (or its `Parts`, in the mount's space), thrown by the blast that destroys the vehicle and gone from the wreck. The same mesh is the item's on the ground.
- **Electricity.** A component's `Generates` is what it adds to the vehicle's generator (`VehiclePower.Generates`), in the game's power units, made only while the engine runs. What draws on it, in this order: the lamps at night (each light's `Draw`), every manned turret (its `Draw`), and the powered buildings built on the vehicle's deck (their own figures; they are in no town and powered by the vehicle alone). Generators built on the deck add what the game has them make (wind, fuel), engine or no engine, are used first and cost no drive power; batteries built there give what is missing while they hold charge and charge from what is left over, the engine's spare included. What does not fit under the generator's figure is switched off whole, the last in that order first, and the vehicle's window says what is without power. Every unit in use takes `VehiclePower.UnitWatts` (1 kW) off the power that drives the vehicle; the top speed shown does not change. A manned turret or a deck's building in need keeps the engine running, lamps alone do not. A vehicle with no generator is as before for its lamps and turrets, which work for nothing; its deck's buildings have only what is built there.
- **Turret mounts.** A component may be a turret (`Turret = new TurretGun(building) { Draw = ... }`, the building whose gun it is) and a seat may be a mount for one: `Turret = TurretSeat.Mount(slot, position, yaw)`, where `slot` is one of the seat's own component's `Slots` (or one of the vehicle's, for a chassis seat). With a turret in that slot the seat is its gunner's, without one it is a plain seat. An engine with nobody driving keeps the state it was left in, so a parked vehicle's turrets are powered only if its engine was left running.
- **Its icon.** Ship a picture of it as `icons/<component id>.png` in your mod's folder (transparent background, 50 pixels a cell of its footprint) and that is its icon. Without one the game draws the icon from the `Mesh`: `Icon` frames it (by default the mesh's origin is the middle of the picture), with one material, the mesh's first, so a mesh of several materials or one made far from its origin is better shipped as a picture.
- **Registering.** `vehicles.AddComponent(component)` in `Initialize` for every component (a slot's `Stock` one is known without). The items' records are made in the data phase, which the engine gives only to your own entry type: implement `IModDataPhase` and call `VehicleComponents.AddRecords(context, components)` from `EditData`, with the same definitions (keep them in static fields: the entry is not initialized yet). A component's `Name` and `Description` are its item's, shown in the player's language through its `Translate` (the engine doesn't translate a record a mod adds). Its `PickerCategory` and `PickerSubCategory` are where the debug menu's item picker lists it (names of your own, shown as given, so translate them yourself): `VehicleComponents.AddPickerCategories(context, components)` in `Initialize` hands them to the game.
- **In play.** A new vehicle has each slot's `Stock` component. Components are ordinary items: carried, dropped, traded and given as any other (the dev console's `give "<component id or name>"`, the debug menu's item picker: under Items, Other, or where you list them, see Registering). They are changed in the vehicle window, opened from the vehicle's menu (Vehicle info): a slot's button there opens its view, where the slot is an item slot, so a component is dragged in and out as in any inventory, and one dropped on a taken slot swaps with what is in it. The character that moves it must sit in the vehicle or stand within 3 m of its box. A component of another kind or size is refused with a message, nothing goes in or out while the vehicle moves, and a wreck keeps what it had. The console does the same without the window: `vehicle install <vehicle> <slot> <component>` takes the item from the selected character's inventory (`ground` at the end: from the ground; what was in the slot goes to that character), `vehicle remove <vehicle> <slot>` gives it back (onto the ground beside the vehicle when it has no room), `vehicle slots <vehicle>` lists them.
- **The vehicle window.** One size for every vehicle, with tabs: a tab for each group of figures (Overview, Capacity, Drive and, for a vehicle that makes or draws any, Electricity; what it can't move without under the Overview's), and last, for a vehicle with slots, Parts: the vehicle's doll, `VehicleDefinition.Picture`, a PNG of the vehicle seen from above (nose up, its right side on the right, transparent background, light lines: the panel behind it is the game's parchment), and every slot in a block of its own: a button with the slot's name and under it what is installed, or Not installed (red when the slot is `Required`). The button opens the slot's view in the doll's place: the slot at the game's cell size (smaller only when it does not fit the page), its component's own slots in a row at the bottom, and a Back button. The doll does what the definition says:
  - `SlotDefinition.Point` is the slot's install point, where its part is on the picture: 0 to 1 from the picture's left and from its top. `VehicleDefinition.OnPicture(size, x, z)` gives it for a point of the vehicle when the picture covers `size` units of its space round its origin.
  - `SlotDefinition.Box` is where the middle of the slot's block stands, measured the same way, so under 0 or over 1 it stands beside the picture. Without it the block is centred on the install point; a slot with neither goes into a row under the picture. A block that does not cover its install point gets a leader line from it toward the middle of the block, with a mark at the point.
  - The doll's room is 460 by 440 pixels of the interface at scale 1, with a margin of 10 inside: lay each vehicle out for it, its blocks in a column either side of the picture for a long vehicle, in rows over and under it for a nearly square one, or both. `VehicleDefinition.PictureSize` is the picture's long side in those pixels; without it the picture is as large as leaves room for a column of blocks either side. All of a vehicle's blocks are alike: 48 high (the button 26, what is installed under it) and 140 wide, or as wide as its longest slot name needs, so a larger picture gives them more room on it.
  - One safety net, whatever you give: no two blocks come nearer than 6 pixels and nothing leaves the doll's room. Blocks that meet are moved apart, each pair by half of what they overlap, along the direction they overlap the least; a block that reaches out is moved back in; blocks that stand clear are never moved. When that can't be done, and without a picture, all blocks are shown in rows, in the slots' order.

  ```csharp
  static readonly Vector2 Top = new(24, 50);                      // what the picture covers of the buggy: 2.4 by 5 m
  // ...
  Picture = Path.Combine(context.Folder, "mycars_buggy_top.png"),
  Slots =
  [
      // Over the engine, at the back.
      new SlotDefinition("engine") { /* ... */ Point = VehicleDefinition.OnPicture(Top, 0, -19) },
      // The part is at the rear right wheel, its box stands to the right of the picture: a leader line joins them.
      new SlotDefinition("tyres") { /* ... */ Point = VehicleDefinition.OnPicture(Top, 11, -16), Box = VehicleDefinition.OnPicture(Top, 22, -16) },
  ],
  ```

  A required slot that is empty has its name and its frame in red. A vehicle without slots has no Parts tab.
- **For your own code.** What is installed is what lies in the vehicle's components inventory, a container (`VehicleComponents.Key`) with one section per slot named by the slot's id (so a slot can't be called `main` or `backpack_content`); the vehicle follows it at once, however an item got there, also in the paused game. `VehicleSystem.Refusal` answers whether an item may go into a slot and why not (`VehicleDefinition.Refusal(slot, component)` the same without the vehicle's state), and a `VehicleSnapshot` has the `Slots` with their contents (its components' own slots too), `Operable` and `Missing`.

## What a vehicle can have
All of it is set on `VehicleDefinition` and the records it holds; their doc comments in `src/VehicleFramework/Vehicles/VehicleDefinition.cs` are the reference.

| What | Where | Notes |
|---|---|---|
| Components | `Slots`, `Resistance`, `Picture`, `PictureSize` | See [Components](#components): engines, tyres, bodies and other parts as items in slots, changed in the vehicle window |
| Kind of vehicle | `Medium` | `Ground` on `Wheels`, `Water` on a `Hull` (`WaterHull`), `Air` with a `Flight` definition: a helicopter's rotor, or `Flight.Gas` for an airship (level, pushed and turned by propellers, `RotorDrive`) |
| Handling | `Power`, `TopSpeed`, `Resistance`, `Braking`, `Drag`, `MaxSteer`, `CentreOfMass`, `Ground` | `Ground` is the tyres' grip and rolling on each kind of ground. An engine's top speed is worked out of its power (`TopSpeeds`): `TopSpeed` counts for muscle power and for a wheeled vehicle or a rotor craft that gives no `Resistance`. Wheels that carry unequal parts of the weight say so (`WheelDefinition.Share`): their springs, brakes and drive are sized by it |
| Body | `Size`, `Boxes`, `Parts`, `MassSize` | `Boxes` are more solid boxes (a cabin, a sidecar; the ways planned keep clear of the widest); `Parts` are the meshes, and a part can move (`Motion`: steering wheel, propeller, fan). `MassSize` is the box the mass is spread over when that is not the main box |
| Two wheels | `Balance` | A vehicle on wheels in one line (a motorcycle), which needs only two: its rider keeps it upright and leans it into turns, its steering follows its lean, and pushed too far off its balance (`BalanceDefinition.Hold`) it tips; past `FallTilt` it is down, its riders thrown and hurt by its speed. It lies there until somebody takes a seat, which stands it up. Left by its rider it stays upright |
| Legs | `Walker` | A ground vehicle that walks instead of rolling (`WalkerDefinition`, experimental): no wheels, two or more legs (`LegDefinition`: a hip, a thigh and a shin with a knee that bends forward, backward or outward (`Knee`), an ankle and a sole) in groups that step in turn (`Group`: two legs in two groups walk as a biped, four in two diagonal pairs trot, four in four groups crawl one foot at a time; a leg stretched nearly straight steps out of its turn where more than two groups share the work; a foot whose step would end on a standing foot of the leg before or behind it is put down beside that one, unless that one leaves first). Legs that share a line or stand close round the body bound each other's steps: a foot goes no further ahead or behind than half the room to the next leg's foot of another group, and the walker turns no faster than its quickest steps keep its feet apart round it, so place the hips (or pick the groups) to leave room: fore and hind legs of one side in one group (a pace) never meet at all. A leg stands under its hip, or out from it by its `Splay` with its sole turned by `Toes` (a spider's stance: the body lower, the stride shorter, a knee that bends outward standing over the hip); `Lean` (1 by default) is how far the body leans into its pull and its run, less for one held level by legs fore and aft. It moves on rails, its gait procedural and graded by its speed, its body carried by its standing legs and following the ground's slope; its steps quicken with its speed so that a foot is always down, and from `RunFrom` to `RunFull` (units per second) it changes to a run, its body lower and its stride longer, each foot landing with its knee bent and pushing off far behind (an infinite `RunFrom` never runs); running, all its feet are in the air between steps for `Flight` of a step (0.2 by default; 0: a foot always down), and its steps quicken with its speed, so its legs keep up with the ground, down to `RunSeconds`, which sets its pace; running, a stepping foot is lifted higher by `RunLift` of the leg's length (0.1 by default), no higher than keeps its knee under its hip; left out, its step times (`StepSeconds`, `DoubleSeconds`, `RunSeconds`) and run speeds are those of any walker of its size, from its hips' height against gravity (a person's, scaled: a walker four times as tall steps twice as slowly and starts to run twice as fast); `Stomp` (0 to 1) is how a foot comes down, gliding in low or stomping straight down; a blow staggers it (it leans and steps to catch it) and costs it balance, as do tripping, landing a foot on rough or steep ground and a foot that finds nothing under it; its body goes no lower over a standing foot than its knees bend (`Fold`, a share of the legs' length), so a foot stepping over an edge whose ground is out of its leg's reach takes all its balance at once; down a slope it slows to what its steps reach and steps shorter, and its soles lie flat on ground up to `AnkleTilt` (30 degrees by default). With its balance gone (`KnockSpeed` is the change of speed that takes all of it, `Recovery` how much it gets back a second) it falls as physics has it: each leg becomes a thigh and a shin hinged at hip and knee, which turn only a little from where they were and never past straight, so it tumbles and comes to lie on its body and its legs without them swinging loose. Past `FallTilt` it is down; with its driver aboard, on ground level enough and not on its back it gets up by itself in `RiseSeconds` (4 by default; 0: never), else it lies until Recover stands it up. One with `Collapses` (for a low, wide stand) does not go over on level ground: its legs buckle and its body comes down on the ground between its feet; thrown over after all (off an edge), it falls as the others do. Its pace is what its stride makes running, or walking if it doesn't run (`WalkerDefinition.Pace`, a cap on the top speed its power gives, as a gearbox's on wheels), its power pays for slopes and the cost of walking first and what is left speeds it up, no harder than its `Acceleration`; it turns on the spot, and its feet's grip and the cost of walking are its `Ground` (default `WalkerDynamics.Feet`). Each leg's `ThighMesh`, `ShinMesh` and `FootMesh` are drawn bent between the hip and the foot: the thigh's and the shin's origin at their top joint, hanging down their -y, the foot's at the ankle Its legs meet what is in their way: with `Impacts` set, a leg that swings into a character or a sole that comes down on one hurts it by its speed (a little by chance, more under the sole), knocks it out and throws it; a leg that meets another vehicle, or is driven into, pushes it off by the two masses and takes the same push against its balance, so a light vehicle is kicked aside, a heavy one trips the walker, and both take crash damage; a vehicle lighter than the weight a foot stands on it with is crushed under it. On four legs or more one leg's bad footing costs it no balance, two legs' half, three legs' is a fall. `Paced(speed)` sets its quickest step so that its gait carries it just that fast, `StepVoice` replaces the built-in footstep (heard on every step, louder and harder the faster it goes), and `WalkerDefinition.Feet` is the feet's grip to make a vehicle's own `Ground` from: its plans take slopes up to `AnkleTilt` where its feet's grip holds, it puts no foot up a face steeper than its feet hold and stops before one, and water up to its hips (only water over its whole body harms it). With its legs a component (a slot's function adding the `Walker`), a vehicle without them is one without wheels, lying on its body, and is lifted onto its legs when they go in. |
| Seats | `Seats` | Order of boarding, one driver; held in or open (`Secured`: an open seat's rider can be thrown out, struck over the side and strike back; a held one only shoots, and one who is down stays in a held seat where an open one loses it to a bump or a tilt), out of the weather (`Sheltered`, as `Secured` unless set), whether an animal may have it (`Animals`, an open seat unless set; an animal or one who is down drives nothing and mans no turret), pose (`Clip`, `MovingClip`), facing (`Yaw`), a forward lean (`Pitch`), a turret (`Turret`: a building's gun fixed to the seat, or `TurretSeat.Mount(slot, ...)`, a mount that is a plain seat until a turret component is in that slot), a walking seat for carts (`Walks`) |
| Hand power | `VehiclePower.Manual` | Driven by the rider's strength: a kayak, a cart |
| Cargo | `Inventory`, `DesignLoad` | Load changes how it drives and how deep a hull floats. A big storage can be split into grids that each fit on a screen (`InventoryDefinition.Count`: that many grids of its width by height, each a menu row of its own, "Inventory 1", "Inventory 2"; its own container key, `VehicleInventories.Key(id, grid)`). When the vehicle is destroyed, some of its storage survives: every unit on its own, the lighter the likelier (60% for one that weighs nothing, none from 20 kg), thrown out onto the ground round the wreck |
| Skid steering | `Skid` | Steered by its sides' drive instead of turning wheels (a tracked vehicle): it turns on the spot, its driver and the planners know it, and every turn scrubs its wheels sideways (`SkidSteering.Scrub`). Keep the wheels on the ground no longer apart front to back than about twice their gauge, or it can't turn |
| Tracks | `WheelDefinition.Track` | A track unit drawn in a wheel's place: a frame that steers but does not roll, a belt of links running round its wheels. On the ground it is still a wheel. A long belt runs over several of the vehicle's wheels (`TrackWheel.Rides`) and bends with their suspension: those wheels are its physics, and need no mesh of their own |
| Decks and ramps | `Deck`, `Ramp`, `Mounts` | People, vehicles and buildings carried on a vehicle; in the air the ramp stays up and the deck closed |
| Damage | `Health`, `BreaksUnder`, `Crashes`, `Impacts`, `Blast` | When it breaks, what a crash does to it and its riders, what it does to those it hits, how it blows up |
| Lights and smoke | `Lights`, `Exhausts`, `Smoke`, `WreckFire` | Lamps lit at night with the driver in, each drawing its `Draw` units of electricity where the vehicle has a generator (0 for a lantern); smoke by the engine's kind |
| Sound | `EngineSound`, `Horn`, `Flight.Sound`, `BreakVoice`, `Blast.Voice` | An engine kind, your own tuning of the synthesizer (`Tone`), or your own sound, generated or recorded (`Voice`; `Samples`, `SampledEngine`). `DieselV6` to `DieselV12` are a truck's or a tank's V diesels (made for about 600 to 2800 rpm, not tuned by ear yet); `EngineTone.DieselV` makes one of another layout |
| Translations | `Translate` | Set it to your `context.Tr` and ship gettext catalogues; names are written in English |

Besides definitions:
- **Events.** `vehicles.AddListener(listener)` with an `IVehicleListener`: spawned, removed, boarded, left, damaged, broke, repaired, destroyed. A listener runs inside the simulation, so it must be deterministic, and your mod saves and hashes whatever it keeps.
- **Commands.** The records in `VehicleCommands.cs` (`SpawnVehicle`, `BoardOrder`, `RemoveVehicle` and others) are how anything, your mod included, acts on vehicles.
- **Reading state.** The published `VehicleSnapshot`s (`VehicleViews`) on the display side, `VehicleSystem.View` inside the tick.

## Good to know
- Units are the game's: 10 to a metre, so speeds are in units per second (km/h divided by 0.36). Vehicle space is x across, y up, z forward, with the origin at the middle of the physics box. Seats are given by where the rider's feet go.
- Ids of vehicles and names of meshes, materials and textures share one namespace with the game and every other mod. Give yours a prefix of your own.
- A wheel's mesh is centred on its axle, which runs along x; `Mirrored` turns it for the other side. Give its `MeshSize` (the radius and the width it was modelled at) and it is drawn scaled to the wheel's `Radius` and `Width`, so one mesh serves wheels of every size; a track unit (not a long belt) is scaled the same way as a whole: its frame, wheels, belt and links, all modelled at the size `MeshSize` gives.
- A vehicle given bigger wheels by a component is lifted by what they add, so it does not start inside the ground. Wheels set wider than its boxes stand outside what the planners keep clear.
- The planners and the driver go by what a ground vehicle gets over, worked out of its definition: a step of most of its biggest wheel's radius, a ridge as high as its belly stands over its wheels' contact (measured over half its wheelbase), and an obstacle no lower than its tallest box. A big truck crosses rougher ground than a buggy and keeps out from under low branches; vehicles sent together plan for what all of them get over.
- Saves keep vehicles by their definition's id, with the component in each slot by its id. A vehicle whose mod is gone is dropped from the save when it loads; renaming an id loses the vehicles that had it, and a component whose id is gone leaves its slot empty.
- A component that changes the body (its boxes, its centre of mass, its wheels) changes it at once: the body is shaped again where it stands.
- Balance against what exists: MadBeep's vehicles are a reference for masses, powers and health.
