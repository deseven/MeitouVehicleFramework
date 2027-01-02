# VehicleFramework
A code mod for [MeitouClient](https://github.com/VlcekM/MeitouClient) (an open reimplementation of Kenshi's engine) that vehicle mods are built on: it does the driving, floating and flying, and has no vehicles of its own. A vehicle mod declares `VehicleFramework` as a dependency, describes each vehicle as a `VehicleDefinition` (body, wheels or hull or rotor, seats, slots for its components) and registers it; the framework does the rest.

<p align="center"><img src="workshop/preview.png" alt="Meitou Vehicle Framework" width="320"></p>

```csharp
public void Initialize(ModContext context) =>
    context.Dependency<VehicleFrameworkMod>(VehicleFrameworkMod.Id).AddVehicle(definition);
```

Originally developed for [the MadBeep mod](https://github.com/deseven/MeitouMadBeep).

## Features
### Vehicles
- **Ground**: wheels with suspension and tyre grip, tracks, half-tracks, motorcycles that lean and can fall, and walkers on two or more legs (experimental). The kind of ground, slopes and load all matter.
- **Water**: hulls that float on the waves the game draws, with screws, rudders, side thrusters and anchors. A skiff is thrown about, a big ship lies steady and takes its time to turn and stop.
- **Air**: helicopters that lift only what their power allows, and airships on gas.
- **By hand**: carts, rickshaws and kayaks, moved by the strength of their crew.

### Driving
- Move orders as for any character: vehicles find their way round terrain, buildings, water and each other
- Direct control with a held right button, to place a vehicle by hand: the further away you point, the harder it drives, an arrow shows how it goes there (ahead, turning, backing or sideways) and how hard, and it stops when you let go
- Convoys: columns on the ground and at sea, wedges in the air, all at the pace of the slowest
- Settings of each vehicle's own: speed limit, flying height, and what its crew does when attacked

### Crew and cargo
- Seats for drivers, passengers and gunners. Choosing one with Shift held gives it as a permanent job, and so does Board for several characters at once.
- Animals and the injured can be carried to a seat and driven away
- Open seats leave their riders to the weather, attackers, hard bumps and deep water; closed ones protect them
- Storage that weighs the vehicle down
- Decks and ramps: characters, other vehicles and buildings carried on a vehicle, and usable on the way

### Trailers
- Vehicles with a hitch tow trailers, and a trailer with a hitch of its own tows the next one. Hitches come in three sizes: the vehicle's window says which trailers go behind it.
- Stop with the hitch within two metres of the trailer's drawbar and choose Attach in the vehicle's menu: the trailer moves over by itself, if nothing is in the way. Detach is in the menus of both.
- Trailers can have seats, storage, turrets and decks like any other vehicle. They get electricity from the vehicle that pulls them, while fuel, water, carbon, ammunition and cargo stay each vehicle's own.
- A trailer makes its vehicle slower, above all uphill, and needs room in bends. Under orders a driver never backs up with one or takes it onto a deck, and in a fight the crew shoots but doesn't drive by itself. Backing up works under direct control.

### Parts
- Vehicles are built from parts that are real items: engines, tyres, armour, seats, turrets and whatever else a mod adds, changed by drag and drop in the vehicle's window
- What a vehicle can do follows from its parts: their weight, their power, and whether anything it needs is missing

### Fuel
- Engines burn fuel by the work they do, from one tank or several. A vehicle that runs dry stops, and a helicopter comes down.
- The fuel is the game's own Fuel item, a litre each.
- Refuel in the vehicle's menu sends characters to fill it up, with Shift held as a permanent job. They use what they carry, what is in the vehicle's storage, or another vehicle nearby.
- Each tank has switches: whether the engine uses it, whether others may take fuel from it, and whether it gets refilled. That is how a fuel truck works.

### Steam
- Steam engines run on water and carbon, the game's own items. Refill water and carbon in the vehicle's menu works as Refuel does, as an order or a job.
- Water is free at a lake, a river or the sea, unless it is acid: stop beside it with the driver aboard and choose Draw water. Sent there, a ground vehicle with a boiler drives into the shallows by itself.
- A cold boiler takes a few minutes to heat up. You can send the vehicle off at once: it leaves when it is ready, and the vehicles sent with it wait.
- The fire burns as long as the driver is aboard. Keep steam up has it burn on without them, at the cost of some carbon.

### Batteries
- Electric vehicles are ready at once, and their motors use nothing while they stand.
- Plug in charges one where there is a generator: in a town, in an outpost or on the deck of another vehicle. It gets what the place has to spare, so a full charge can take many hours.
- A vehicle that is plugged in doesn't move until you unplug it, but its lamps and turrets work.

### Electricity
- An engine makes electricity while it runs (a steam engine once it is hot), at the cost of some drive power. An electric vehicle has it from its batteries, standing or driving. Generators and batteries built on a deck add to it.
- It feeds the lamps, the weapons that need it, the powered buildings on a deck and the vehicles plugged in there. When it runs short, those at the end of this list are cut off first and the lamps last.
- Only the driver starts and stops the engine. One that burns fuel they start on getting in, for an order, or when the lamps, a manned turret or a building on the deck lack power, and stop once the deck's batteries are charged and nothing has needed it for 10 to 30 seconds.
- A driver getting out stops it too, unless a turret or a building (not just the lamps) still needs it. It then runs until a driver is back, a steam engine until nothing needs it.

### Weapons
- Mounts take the game's turrets or a mod's own guns, Gatling guns and launchers, and are worked by a gunner or by the driver. Aim goes by the shooter's Turrets skill.
- Ammunition comes from the vehicle's ammo store, an inventory that takes nothing else. A gunner at the gun uses what they carry first.
- Each weapon can be disarmed, or told to fire only at what you order its gunner to attack. An attack order to the driver goes to every gunner aboard.

### Fighting and damage
- A combat AI: a crew without orders defends itself, together with the vehicles it was sent with; your orders always come first
- Crashes, characters run over, breakdowns, repairs (the Engineer job included), explosions and wrecks
- An optional casualty counter during your vehicles' fights: start the game with the environment variable `MEITOU_VF_CASUALTIES_REPORT=1`

### The vehicle's window
Everything about a vehicle is in one window, opened with Vehicle info in its menu or from the HUD. It has a tab for each thing the vehicle has:

| Tab | What is there |
|---|---|
| Overview | Condition, speed, mass, seats, what it tows, and what keeps the vehicle from moving |
| Weapons | Every weapon with its status, ammunition and switches |
| Inventory | The storage and the ammo store, to open from any distance (items are moved within 10 m) |
| Fuel | Every tank with its switches, the consumption and how far the fuel lasts, or how long while it stands |
| Boiler or Battery | The same for what runs on steam or on batteries, with the boiler's temperature, or the charge and how long until it is full |
| Drive | Power, gearbox and drag, and which of them limits the top speed |
| Electricity | What is made, what is used, and what goes without |
| Parts | A picture of the vehicle with its slots, to drag parts in and out |

### The HUD
In the Meitou interface vehicles get two panels:
- **Status**: the vehicles your current squad drives or has driving jobs in, with bars for health, what it runs on and ammunition, and a boiler's temperature while it heats up. Gray ones have nobody at the controls.
- **Toolbar**: speed limit, flying height, landing or hovering, combat AI, anchors, ramps, lights, drawing water, keeping steam up and charging. A click sets the vehicles of all the selected drivers at once.

A click on a vehicle in the status selects its driver (with Shift held, adds or removes them), a right click opens its window. Its two buttons get everyone who has a seat as a job into their vehicles and select all the drivers. Both can be given keys, which work in the old interface too.

The panels can be moved, turned vertical or hidden in HUD Edit Mode, and the status also has a compact look. In the old interface, or with the toolbar hidden, the settings are in the vehicle's menu.

### Look and sound
- Synthesized engines, rotors, horns, guns and explosions, no samples needed
- Lights, smoke, steam, wakes, spray, tyre tracks and footprints
- Translated into nine languages

### Settings
On the game's settings screen, under Mods:
- **Behaviour**: whether trees and rocks stop vehicles, how long the search for a route may take, routes on the world map, and the developer tools
- **Effects**: tracks, dust, water spray, wakes and exhaust smoke, each on or off
- **Sounds**: the volume of engines, weapons, explosions and everything else

### For mod authors
- One definition per vehicle, with workable defaults; parts that fit any mod's vehicles
- Your own sounds, poses, moving parts, weapons and explosion effects, and events for what happens to a vehicle
- A window (Ctrl+Shift+D) and console commands to spawn, refit and inspect vehicles and switch cheats, and tools that draw their traces

## Building
You'll need the [.NET 11 SDK](https://dotnet.microsoft.com/download), a checkout of [MeitouClient](https://github.com/VlcekM/MeitouClient) next to this folder built in Release (`dotnet build -c Release`) and a Kenshi install.

- `./build.sh` - builds the mod, installs it into `$KENSHI_PATH/mods/VehicleFramework/` and enables it in `data/mods.cfg`.
- `./build.sh build` - builds only.
- `./build.sh test` - builds and runs the tests.
- `./build.sh release` - builds, runs the tests and writes a distributable zip to `dist/`.

Environment variables with their defaults are listed at the top of `build.sh` (`KENSHI_PATH`, `MEITOU_REPO`, `MEITOU_GAME_DIR`). Build the engine again after it changes: the mod compiles against its assemblies.

## Making a vehicle mod
See [USING_FRAMEWORK.md](USING_FRAMEWORK.md): a quick start with the smallest mod that adds a car, and an overview that leads to a page for each topic in `docs/`.

## Roadmap
See [ROADMAP.md](ROADMAP.md) for what is done and what comes next.

## Contributing
See [CONTRIBUTING.md](CONTRIBUTING.md). The engine sound generator is a port of [enginesound](https://github.com/DasEtwas/enginesound) (MIT, [notices](mod/THIRD_PARTY_NOTICES.md)).
