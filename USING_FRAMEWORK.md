# Using VehicleFramework
A guide for mod authors: the smallest mod that adds one simple car, then what else a vehicle can have and where to read about it. For a complete mod with vehicles of every kind, see [MadBeep](https://github.com/deseven/MeitouMadBeep).

The pages in `docs/` show how to do a thing. The exact meaning, unit and default of every field is in the doc comments of the public types, most of them in `src/VehicleFramework/Definitions/`.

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
  "apiVersion": 10,
  "version": "0.1.0",
  "gameVersion": ">=0.40.0",
  "assemblies": ["MyCars.dll"],
  "entry": "MyCars.MyCarsMod",
  "dependencies": [{ "id": "VehicleFramework", "version": ">=0.3.0" }]
}
```

The project references the engine's assemblies and the framework's with `<Private>false</Private>`, so none of them is copied to the output: the game supplies them.

The easiest way to get all of this right is to copy MadBeep's `build.sh`, `Directory.Build.props`, `global.json` and `src/MadBeep/MadBeep.csproj`, rename, and put your mod's folder next to the framework's and the engine's. `./build.sh` then builds the framework and your mod, installs both and enables them.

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
        // Wheels: 0.63 m either side of the middle, 0.76 m ahead of and behind it, mounted 0.3 m under it, 0.3 m in radius.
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
            Impacts = new CharacterImpacts(),           // it hits characters; without this it passes through them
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
There is no way yet to build or buy a vehicle in play: for now they come from the dev tools.
- Ctrl+Shift+D opens a window that lists every registered vehicle by the way it moves, with its templates, and has the cheats.
- `vehicle-spawn buggy` puts one at the middle of the view; `vehicle-spawn` alone lists every registered vehicle.
- Select a character and right-click the car to board it; a move order to the driver drives it.
- `vehicles` lists every vehicle with its number and state, `vehicle-recover` moves the selected one upright to the middle of the view, `vehicle-clone` puts a copy of it there.
- `vehicle-despawn` takes the selected one out of the world for good, with its parts and cargo.
- The window's Debug tab also fills or empties the selected vehicle's tanks and batteries and heats or cools its boiler.

## What a vehicle can have
| Topic | What it covers |
|---|---|
| [Ground vehicles](docs/ground-vehicles.md) | Power and top speed, wheels, tracks, motorcycles, hand carts, hitting characters. |
| [Seats and cargo](docs/seats-and-cargo.md) | Seats, open and closed cabins, the riders' poses, storage. |
| [Components](docs/components.md) | Slots and the parts that fit them: engines, tyres, benches as real items; templates. |
| [The vehicle window](docs/vehicle-window.md) | The picture of the vehicle and where its slots stand on it. |
| [Fuel, steam and electricity](docs/fuel-steam-and-electricity.md) | What an engine runs on: fuel, a steam engine's water and carbon, an electric one's batteries; the electricity aboard. |
| [Weapons](docs/weapons.md) | Turrets and guns, who works them, ammunition. |
| [Weapons of your own](docs/own-weapons.md) | Weapon behaviour in code, shells, choosing targets. |
| [Trailers](docs/trailers.md) | Hitches and drawbars, trailers with one axle or with a front axle that turns, trains. |
| [Hulls](docs/hulls.md) | Boats and ships, their screws, thrusters and anchors. |
| [Walkers](docs/walkers.md) | Machines on legs (experimental). |
| [Aircraft](docs/aircraft.md) | Helicopters and airships. |
| [Decks and ramps](docs/decks-and-ramps.md) | Carrying characters, buildings and other vehicles. |
| [Looks and sound](docs/looks-and-sound.md) | Moving parts, lights, smoke, engine and horn sounds, voices of your own. |
| [Extending](docs/extending.md) | Events, commands and state for your own code, driving a vehicle from it, custom explosions. |

A few things need no page: `Health` and `BreaksUnder` (when it breaks down), `Crashes` (what a crash does to it and its riders), `Blast` (its explosion) and `TreeCollisions` (false for one so big that trees and boulders shouldn't stop it) are on `VehicleDefinition`.

## Good to know
- **Units** are the game's: 10 to a metre, so a speed in units per second is km/h divided by 0.36.
- **Vehicle space** is x across, y up, z forward, with the origin at the middle of the physics box. Facing forward, +x is the left side and -x the right.
- **Prefix your names.** Ids of vehicles and components, and names of meshes, materials, textures and particle systems, share one namespace with the game and every other mod.
- **Never rename an id** once players have saves. A save knows a vehicle and its components by their ids: a vehicle whose id is gone is dropped when the save loads, with the buildings on its deck.
- **Parts and slots may change after that.** In a saved vehicle a component that is gone, or that its slot no longer takes, gives way to the slot's stock one, and a new slot is empty. A vehicle saved with a slot it no longer has, or with other built-in tanks, comes back as a stock one: what the player had fitted to it is lost, what is in its storage is not.
- **A model may change after that.** A vehicle saved before it got taller wheels or a higher deck is lifted onto them when the save loads, with everybody and everything on its deck.
- **Texts are written in English** and shown through the definition's `Translate`. Set it to your `ModContext.Tr` to have them translated.
- **Make changed copies with `with`.** Definitions are immutable records, so a variant of a vehicle is `Buggy() with { ... }` under another id.
- **A solid cabin needs a box.** `Size` is only the main physics box: add `Boxes` for a cabin or anything else that stands out of it, or it passes through what it hits.
- **Balance against what exists.** MadBeep's vehicles are the reference for masses, powers, health and prices.
