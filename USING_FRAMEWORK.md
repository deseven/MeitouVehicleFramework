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
- `vehicles` lists every vehicle with its state, `vehicle-recover` puts the selected one back on its wheels.

There is no way yet to build or buy a vehicle in play: for now they come from the console.

## What a vehicle can have
All of it is set on `VehicleDefinition` and the records it holds; their doc comments in `src/VehicleFramework/Vehicles/VehicleDefinition.cs` are the reference.

| What | Where | Notes |
|---|---|---|
| Kind of vehicle | `Medium` | `Ground` on `Wheels`, `Water` on a `Hull` (`WaterHull`), `Air` with a `Flight` definition: a helicopter's rotor, or `Flight.Gas` for an airship (level, pushed and turned by propellers, `RotorDrive`) |
| Handling | `Power`, `TopSpeed`, `Braking`, `Drag`, `MaxSteer`, `CentreOfMass`, `Ground` | `Ground` is the tyres' grip and rolling on each kind of ground. Wheels that carry unequal parts of the weight say so (`WheelDefinition.Share`): their springs, brakes and drive are sized by it |
| Body | `Size`, `Boxes`, `Parts`, `MassSize` | `Boxes` are more solid boxes (a cabin, a sidecar; the ways planned keep clear of the widest); `Parts` are the meshes, and a part can move (`Motion`: steering wheel, propeller, fan). `MassSize` is the box the mass is spread over when that is not the main box |
| Two wheels | `Balance` | A vehicle on wheels in one line (a motorcycle), which needs only two: its rider keeps it upright and leans it into turns, its steering follows its lean, and pushed too far off its balance (`BalanceDefinition.Hold`) it tips; past `FallTilt` it is down, its riders thrown and hurt by its speed. It lies there until somebody takes a seat, which stands it up. Left by its rider it stays upright |
| Seats | `Seats` | Order of boarding, one driver; held in or open (`Secured`: an open seat's rider can be thrown out, struck over the side and strike back; a held one only shoots), pose (`Clip`, `MovingClip`), facing (`Yaw`), a forward lean (`Pitch`), a turret (`Turret`), a walking seat for carts (`Walks`) |
| Hand power | `VehiclePower.Manual` | Driven by the rider's strength: a kayak, a cart |
| Cargo | `Inventory`, `DesignLoad` | Load changes how it drives and how deep a hull floats |
| Attachments | `Attachments`, `Points` | Swappable bodies on one or several points: seats, cargo, turrets, with their own meshes and mass. One may change the rest of the vehicle while it is fitted (`AttachmentDefinition.Apply`, a function from the definition to a changed one, as an option's): a sidecar adds its wheel and box, moves the centre of mass and takes the `Balance` away |
| Parts to pick | `Options` | Up to six slots with choices (engines, tyres, suspensions, a cabin); a choice is a function from the definition to a changed one: other wheels (their size and place too), a seat held in instead of open, more meshes |
| Skid steering | `Skid` | Steered by its sides' drive instead of turning wheels (a tracked vehicle): it turns on the spot, its driver and the planners know it, and every turn scrubs its wheels sideways (`SkidSteering.Scrub`). Keep the wheels on the ground no longer apart front to back than about twice their gauge, or it can't turn |
| Tracks | `WheelDefinition.Track` | A track unit drawn in a wheel's place: a frame that steers but does not roll, a belt of links running round its wheels. On the ground it is still a wheel. A long belt runs over several of the vehicle's wheels (`TrackWheel.Rides`) and bends with their suspension: those wheels are its physics, and need no mesh of their own |
| Decks and ramps | `Deck`, `Ramp`, `Mounts` | People, vehicles, buildings and the items lying on a closed deck carried on a vehicle; in the air the ramp stays up and the deck closed. The lowered ramp must reach the ground: one hanging short keeps the deck closed (nobody boards), and a ramp that cannot reach level ground at its longest is warned about in the game's log when the vehicle is registered. A deck may have more levels (`Deck.Levels`: a hold, an upper deck) joined by stairs (`Deck.Stairs`: no steeper than 45 degrees, with a landing at each end; there are no ladders; each level keeps a way past its stairwells at least as wide as a person, 8 units), walked on a closed deck by the framework and on an open one by the game's navmesh, and a part tagged with a level (`VehiclePart.Level`) is cut away while the character looked at stands on a level below it, with the characters, furniture, turrets and items on that level. The player builds furniture and turrets on any level, never on stairs, in a stairwell or on a landing |
| Damage | `Health`, `BreaksUnder`, `Crashes`, `Impacts`, `Blast` | When it breaks, what a crash does to it and its riders, what it does to those it hits, how it blows up |
| Lights and smoke | `Lights`, `Exhausts`, `Smoke`, `WreckFire` | Lamps lit at night with the driver in; smoke by the engine's kind |
| Sound | `EngineSound`, `Horn`, `Flight.Sound`, `BreakVoice`, `Blast.Voice` | An engine kind, your own tuning of the synthesizer (`Tone`), or your own sound, generated or recorded (`Voice`; `Samples`, `SampledEngine`). `DieselV6` to `DieselV12` are a truck's or a tank's V diesels (made for about 600 to 2800 rpm, not tuned by ear yet); `EngineTone.DieselV` makes one of another layout |
| Translations | `Translate` | Set it to your `context.Tr` and ship gettext catalogues; names are written in English |

Besides definitions:
- **Events.** `vehicles.AddListener(listener)` with an `IVehicleListener`: spawned, removed, boarded, left, damaged, broke, repaired, destroyed. A listener runs inside the simulation, so it must be deterministic, and your mod saves and hashes whatever it keeps.
- **Commands.** The records in `VehicleCommands.cs` (`SpawnVehicle`, `BoardOrder`, `RemoveVehicle` and others) are how anything, your mod included, acts on vehicles.
- **Reading state.** The published `VehicleSnapshot`s (`VehicleViews`) on the display side, `VehicleSystem.View` inside the tick.

## Good to know
- Units are the game's: 10 to a metre, so speeds are in units per second (km/h divided by 0.36). Vehicle space is x across, y up, z forward, with the origin at the middle of the physics box. Seats are given by where the rider's feet go.
- Ids of vehicles and names of meshes, materials and textures share one namespace with the game and every other mod. Give yours a prefix of your own.
- A wheel's mesh is centred on its axle, which runs along x; `Mirrored` turns it for the other side.
- A vehicle given bigger wheels by an option is lifted by what they add, so it does not start inside the ground. Wheels set wider than its boxes stand outside what the planners keep clear.
- Saves keep vehicles by their definition's id, and the ids of the attachment and options fitted. A vehicle whose mod is gone is dropped from the save when it loads; renaming an id loses the vehicles that had it.
- An option or attachment that changes the body (its boxes, its centre of mass) changes it at once: the body is shaped again where it stands.
- Balance against what exists: MadBeep's vehicles are a reference for masses, powers and health.
