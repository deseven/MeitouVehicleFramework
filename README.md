# VehicleFramework
A code mod for [MeitouClient](https://github.com/VlcekM/MeitouClient) (an open reimplementation of Kenshi's engine) that adds vehicle framework to the game. It has no vehicles of its own: it is the base other mods build theirs on. A vehicle mod declares `VehicleFramework` as a dependency, describes each vehicle as a `VehicleDefinition` (body, wheels or hull or rotor, seats, slots for its components) and registers it; the framework does the rest.

<p align="center"><img src="workshop/preview.png" alt="Meitou Vehicle Framework" width="320"></p>

```csharp
public void Initialize(ModContext context) =>
    context.Dependency<VehicleFrameworkMod>(VehicleFrameworkMod.Id).AddVehicle(definition);
```

Originally developed for [the MadBeep mod](https://github.com/deseven/MeitouMadBeep).

## Features
### Vehicles
- Ground vehicles: wheels with suspension and tyre grip on their own physics, ground types, slopes, tyre tracks (and a walker's footprints); tracked vehicles that steer by their tracks and turn on the spot; motorcycles that their riders balance, that lean into turns and can fall; walkers on two or more legs (experimental): walking, trotting or crawling and running procedurally and following the ground smoothly, staggered by blows and falling, their legs giving way, when hit too hard or losing their footing, their legs crushing who and what gets under them and kicking or tripping over other vehicles, wading through water up to their hips, heard at every step and getting up after a fall with their driver aboard
- Water vehicles: hulls with draft, drag and load, wakes, a world-wide depth chart to find the way
- Air vehicles: helicopters with rotors and airships on gas, lift against weight, landing and hovering, emergency landings
- Hand-pushed and pulled ones (carts, rickshaws) through walking seats

### Driving
- Move orders as for any character: the vehicle plans its way round terrain, buildings and water and follows it
- Direct control with a held button
- Convoys: columns on the ground and at sea, wedges in the air
- Decks and ramps: vehicles and characters carried on other vehicles, buildings on a deck

### Crew and cargo
- Seats for drivers, passengers and gunners, turret mounts that take any turret as a part and are plain seats without one, seats held as jobs (a seat's menu row chosen with Shift held, as the game's jobs are given)
- The injured carried out: a character carrying somebody, a person or an animal, awake or not, puts it in a seat from the vehicle's menu; one who is down stays seated (in an open seat only until a hard bump or a steep tilt) and may come to on the way
- Animals ride in the seats that take them (open ones by default) and drive nothing; a closed seat keeps the weather off its rider
- Inventory (a big one split into several grids, each opened on its own), weight and load that change how a vehicle drives
- Components: a vehicle is a chassis with slots, and its engine, tyres, bodies and other parts are real items installed in them, each with a weight and a size; a vehicle missing a part it needs does not drive, nor does one whose engine is too weak for what is fitted (it says which), and one part fits every vehicle with such a slot (a part's tooltip names them, with its figures: power, seats, storage and what it changes). A part may have slots of its own (an engine's upgrades), which go with it. A gearbox caps a ground vehicle's top speed and sets how hard it pulls from rest and up a slope. The vehicle's window shows whether its power or its gearbox limits its top speed. Parts are changed by drag and drop in the vehicle's window

### Damage
- Crashes, hitting characters, fights round and against a vehicle
- Health, breaking down, repairs (the game's Engineer job included, given by Repair chosen with Shift held), explosions and wrecks; a destroyed vehicle's cargo is mostly lost, but some light goods are thrown out and lie round the wreck

### Look and sound
- Synthesized engine, rotor, horn, break and explosion sounds, no samples needed
- Lights, exhaust smoke, wakes, debris
- Electricity: a running engine's generator powers the lamps, the manned turrets and the buildings on a deck at the cost of some drive power, generators and batteries built on the deck add their own; what it can't supply is switched off, lamps last, and the vehicle's window shows it. Only the driver starts and stops the engine, and one left running stays so
- A vehicle's own menu and window (its figures under tabs, and a picture of the vehicle with its slots), translated into the game's languages
- The routes of the vehicles under way drawn on the world map

### For mod authors
- Events for what happens to a vehicle (spawned, boarded, damaged, broken, destroyed and so on)
- Per-seat poses and facing, parts that move with the steering, the throttle, the ramp or the engine
- Your own engine tunings and your own sounds, generated or recorded
- Translations of your vehicles' names through your mod's own catalogues
- Console commands and debug menu rows to spawn, inspect and test vehicles
- Route, sea and flight traces with tools that draw them (`tools/`)
- Engine sounds rendered to WAV files without the game (`tools/EngineSound`)

## Building
You'll need the [.NET 11 SDK](https://dotnet.microsoft.com/download), a checkout of [MeitouClient](https://github.com/VlcekM/MeitouClient) next to this folder built in Release (`dotnet build -c Release`) and a Kenshi install.

- `./build.sh` - builds the mod, installs it into `$KENSHI_PATH/mods/VehicleFramework/` and enables it in `data/mods.cfg`.
- `./build.sh build` - builds only.
- `./build.sh test` - builds and runs the tests.
- `./build.sh release` - builds, runs the tests and writes a distributable zip to `dist/`.

Environment variables with their defaults are listed at the top of `build.sh` (`KENSHI_PATH`, `MEITOU_REPO`, `MEITOU_GAME_DIR`). Build the engine again after it changes: the mod compiles against its assemblies.

## Making a vehicle mod
See [USING_FRAMEWORK.md](USING_FRAMEWORK.md): a quick start with the smallest mod that adds a car, and an overview of what a vehicle can have.

## Roadmap
See [ROADMAP.md](ROADMAP.md) for what is done and what comes next.

## Contributing
See [CONTRIBUTING.md](CONTRIBUTING.md). The engine sound generator is a port of [enginesound](https://github.com/DasEtwas/enginesound) (MIT, [notices](mod/THIRD_PARTY_NOTICES.md)).
