# Meitou Vehicle Framework
**Tech preview.** Vehicles for Kenshi: cars, boats and helicopters that drive, float and fly, carry crews and cargo, break down and blow up.

**This is a code mod for Meitou, the open reimplementation of Kenshi's engine. It does nothing in the original game.**

The framework has no vehicles of its own: it is the base that vehicle mods are built on. To get something to drive, subscribe to a vehicle mod such as [Mad Beep](https://steamcommunity.com/sharedfiles/filedetails/?id=3851326964).

## What it does
- **Vehicles of all kinds**: cars, trucks and tracked vehicles, motorcycles that lean and fall, walkers on legs (experimental), boats and ships, helicopters, airships, and carts you push or pull
- **Real physics**: weight, power, ground and slopes matter, boats ride the waves you see, and a helicopter lifts only what it can
- **Orders or direct control**: send vehicles as you would any character and they find their way, or steer by holding the right button
- **Convoys** that set off together, keep together and fight together
- **A window for every vehicle**, where everything is controlled: condition, weapons, inventories, fuel, boiler or batteries, what limits the speed, electricity and parts
- **A HUD** for your squad's vehicles (in the Meitou interface): their health, what they run on and their ammunition, their drivers a click away, a button that gets everyone in, and a toolbar for speed limit, flying height, combat AI, anchors, ramps, lights, steam and charging
- **Crews**: drivers, passengers and gunners, seats given as jobs, the injured and animals carried to a seat and driven away
- **Weapons**: the game's turrets and a mod's own guns, worked by a gunner or the driver, with ammunition from the vehicle's ammo store and switches to disarm them or hold their fire
- **Combat AI**: crews without orders defend themselves; your orders always come first
- **Carriers**: decks and ramps for people, other vehicles and buildings, usable on the way
- **Trailers**: vehicles with a hitch tow them, several in a row too, with passengers, cargo and turrets aboard
- **Parts that are in-game items**: engines, tyres, armour, seats and turrets, changed by drag and drop
- **Fuel**: engines burn the game's own Fuel item, and characters refuel vehicles by order or as a job, also from other vehicles
- **Steam**: water and carbon instead of fuel, and a boiler that takes a few minutes to heat up. Water can be drawn from lakes and rivers
- **Batteries**: electric vehicles are plugged in where there is a generator: in a town, in an outpost or on the deck of another vehicle
- **Electricity**: a running engine or the batteries power lamps, weapons and the buildings on a deck, and what they can't supply is switched off
- **Damage**: crashes, repairs through the Engineer job, explosions and wrecks
- **Sound and effects**: synthesized engines and guns, lights, smoke, wakes, spray and tracks, with volumes and switches in the game's settings under Mods

## Limitations of the preview
- Vehicles are not part of the world yet: spawn them in the Vehicles window, opened with Ctrl+Shift+D (rebindable) or from Mods in the debug menu
- NPCs can't use vehicles and have no good weapons against them

## Make your own vehicles
Want to make your own vehicle mod? [Start here](https://github.com/deseven/MeitouVehicleFramework/blob/main/USING_FRAMEWORK.md): the guide begins with the smallest mod that adds a car and leads to a page for each topic.

## Feedback
Feedback is very welcome: in the comments here, in the repository's issues or on the MeitouClient Discord.

Source: https://github.com/deseven/MeitouVehicleFramework
