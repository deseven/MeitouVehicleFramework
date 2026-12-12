# Meitou Vehicle Framework
**Tech preview.** Vehicles for Kenshi: cars, boats and helicopters that drive, float and fly, carry crews and cargo, break down and blow up.

**This is a code mod for Meitou, the open reimplementation of Kenshi's engine. It does nothing in the original game.**

The framework has no vehicles of its own: it is the base that vehicle mods are built on. To get something to drive, subscribe to a vehicle mod such as [Mad Beep](https://steamcommunity.com/sharedfiles/filedetails/?id=3851326964).

## What it does
- Ground, water and air vehicles, each with its own physics, motorcycles that lean and fall among them, and walking machines on legs (experimental) that crush who gets under their feet and kick or trip over other vehicles
- Move orders with pathfinding and convoys, or direct control with a held right button
- Seats for drivers, passengers and turret gunners; seats can be given as jobs (Shift with a seat's row)
- Turret mounts that take any turret as a part, and electricity: the engine's generator powers lamps, turrets and the buildings on a deck, at the cost of some drive power
- The injured and animals can be carried to a seat and driven away; closed seats keep the weather out
- Decks and ramps that carry characters, other vehicles and buildings; chests, turrets, beds, chairs and lights built on a deck work under way
- Cargo, and vehicles built from parts that are real items
- Crashes, damage, repairs through the Engineer job, explosions and wrecks; some of a destroyed vehicle's light cargo survives, thrown out round the wreck
- Synthesized engine sounds, lights, smoke, wakes, tyre tracks and walkers' footprints

## Limitations of the preview
- Vehicles are not part of the world yet: they come from the console (`vehicle-spawn`) or the debug menu (F10)
- There is no fuel: every vehicle runs forever
- NPCs can't use vehicles and have no good weapons against them

## Feedback
Feedback is very welcome: in the comments here, in the repository's issues or on the MeitouClient Discord.

Source and documentation for mod authors: https://github.com/deseven/MeitouVehicleFramework
