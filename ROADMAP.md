# Roadmap
Where the framework is and where it is going. The phases are an order of work, not dates.

## Phase I: the vehicles themselves (completed)
- Three physics models: ground vehicles on wheels or tracks (steered by their wheels or by their sides' drive, turning on the spot; on two wheels, balanced by their riders), water vehicles on hulls, air vehicles on rotors or gas
- Direct control, move orders with global pathfinding, formations (columns on the ground and at sea, wedges in the air) and obstacle avoidance
- Two means of propulsion: combustion engines and muscle power (paddled, pushed and pulled vehicles, driven by their crew's strength)
- Seats and crew: drivers, passengers, gunners at mounted turrets, walking seats for those who push or pull
- Vehicle jobs for the characters: a seat held as a job, repairs through the Engineer job
- Carrier decks and ramps: characters, other vehicles and buildable objects carried on a vehicle
- Cargo: inventories, and weight that changes how a vehicle drives, floats and flies
- Attachments and upgrades: swappable bodies on attachment points (one may change the vehicle's wheels and body: a sidecar), and parts picked per vehicle (engines, drives, suspensions, tyres and tracks, cabins, propellers, rotors, frames)
- Damage: crashes, running characters over, fights round and against a vehicle, broken and destroyed states, repairs, explosions and wrecks
- Sound and effects: synthesized engines, rotors, horns, breakdowns and explosions; lights, exhaust smoke, wakes, tyre tracks
- Interface: a vehicle's menu and info window, translated into nine languages; the routes of the vehicles under way on the world map
- Saving and loading
- For mod authors: definitions for everything above, events, moving parts, own engine tunings and own sounds, translations of a mod's texts, console and debug tools, traces with plots (see [USING_FRAMEWORK.md](USING_FRAMEWORK.md))
- A test suite that runs without the game

## Phase II: what makes them run and fight (in progress)
- More vehicle types and driving models: extending the existing capabilities with more cool stuff
- Electricity and fuel: vehicles that need to be fuelled or charged, and that run dry
- More engine types and energy sources beyond combustion and muscle
- Combat AI: crews that use their vehicle in a fight on their own (keeping range, bringing turrets to bear, pulling out when it breaks)
- Vehicle-specific weapons beyond the game's mounted turrets
- Decks of several levels: holds and upper decks joined by stairs, cut away as the game's buildings are. Walking between levels on a closed deck and on an open one (the levels and stairs in the navmesh), sending a character to a lower level with a click, building furniture and turrets on every level, and cutting away the characters, furniture, turrets and items on a hidden level are done, on the ground, at sea and on airships. The cutaway of characters, items and the build ghost rests on an engine change not yet in MeitouClient (a mod's hidden carriers)

## Phase III: a place in the world
- Integration with the game world: vehicles as a part of it, not only something spawned from the console
- Ways to get a vehicle and to refit it: building or buying, and parts for upgrades as things to find, make or pay for
- Vehicles of the world's factions: NPC crews, patrols and convoys
- General polishing

## Later, not planned yet
- More kinds of vehicles: amphibious, fixed-wing. Each needs clean transitions between media or a physics model of its own.
- Poses of a mod's own for those who walk with a vehicle (hands on a cart's bar): needs support from the engine.
- Particle effects of a mod's own for exhaust, wakes and explosions.
