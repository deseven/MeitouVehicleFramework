# Roadmap
Where the framework is and where it is going. The phases are an order of work, not dates.

## Phase I: the vehicles themselves (completed)
- Three physics models: ground vehicles on wheels or tracks (steered by their wheels or by their sides' drive, turning on the spot; on two wheels, balanced by their riders), water vehicles on hulls, air vehicles on rotors or gas
- Direct control, move orders with global pathfinding, formations (columns on the ground and at sea, wedges in the air) and obstacle avoidance
- Two means of propulsion: combustion engines and muscle power (paddled, pushed and pulled vehicles, driven by their crew's strength)
- Seats and crew: drivers, passengers, gunners at mounted turrets, walking seats for those who push or pull; animals and those who are down as passengers, put in by whoever carries them; seats out of the weather
- Vehicle jobs for the characters: a seat held as a job, repairs through the Engineer job
- Carrier decks and ramps: characters, other vehicles and buildable objects carried on a vehicle
- Cargo: inventories (one grid or several), and weight that changes how a vehicle drives, floats and flies; some of a destroyed vehicle's cargo thrown out round its wreck
- Damage: crashes, running characters over, fights round and against a vehicle, broken and destroyed states, repairs, explosions and wrecks
- Sound and effects: synthesized engines, rotors, horns, breakdowns and explosions; lights, exhaust smoke, wakes, tyre tracks and walkers' footprints
- Interface: a vehicle's menu and window, translated into nine languages; the routes of the vehicles under way on the world map
- Saving and loading
- For mod authors: definitions for everything above, events, moving parts, own engine tunings and own sounds, translations of a mod's texts, console and debug tools, traces with plots (see [USING_FRAMEWORK.md](USING_FRAMEWORK.md))
- A test suite that runs without the game

## Phase II: what makes them run and fight (in progress)
- More vehicle types and driving models: extending the existing capabilities with more cool stuff (in progress). Done: walkers on legs, an experimental hybrid model (carried on rails over the ground, a procedural walk and run by one rhythm for every speed, knees bending forward, backward or outward, two legs or more under the body or splayed round it, walking, trotting or crawling by their groups, staggered by blows, a balance meter drained by blows and bad footing, physical only when it falls, its legs then bodies hinged at hip and knee that give only a little, Recover, legs that strike the characters and vehicles in their way and crush what they stand on, feet kept out of each other's places by the room their legs have, steps that keep up with the ground at any speed, wading, footsteps, and getting up after a fall)
- Electricity and fuel (in progress). Done: a generator on the engine, its capacity from the components; lamps, manned turrets and the powered buildings on a deck as its consumers, switched off whole in a fixed order when it is short, the load taken off the drive power; an engine only its driver starts and stops, kept running by what draws on it and left as it was with nobody driving; the figures in the vehicle window. To do: vehicles that need to be fuelled or charged, and that run dry; generators and batteries built on a deck adding to the vehicle's own
- More engine types and energy sources beyond combustion and muscle
- Combat AI: crews that use their vehicle in a fight on their own (keeping range, bringing turrets to bear, pulling out when it breaks)
- Modular vehicles built from in-game items (in progress). Done: components as real items with a footprint and a weight, slots that take them by kind and size, required slots and inoperable vehicles, mass from what is installed, top speed from the installed power, a vehicle too weak for what is fitted refusing to move, components as blast debris, console commands to install and remove, the vehicle window as a picture of the vehicle with a block per slot, laid out by the mod, each opening the slot's view at full cell size, and drag and drop; components' icons as pictures the mod ships; the item picker's categories named by the mod; slots that also take smaller footprints; a component's tooltip naming the vehicles it fits and showing its figures, and its name and description translated; components with slots of their own (an engine's upgrades) that tune them and go out with them; a ground vehicle's gearing from a component (a gearbox: a top speed cap and its pull from rest, no simulated gears) and the least slope its pull must take for it to move; turret mounts, gunners' seats that take a turret as a component and are plain seats without one
- Vehicle-specific weapons beyond the game's mounted turrets

## Phase III: a place in the world
- Integration with the game world: vehicles as a part of it, not only something spawned from the console
- Ways to get a vehicle and to refit it: building or buying, and parts for upgrades as things to find, make or pay for
- Vehicles of the world's factions: NPC crews, patrols and convoys
- General polishing

## Later, not planned yet
- More kinds of vehicles: amphibious, fixed-wing. Each needs clean transitions between media or a physics model of its own.
- Poses of a mod's own for those who walk with a vehicle (hands on a cart's bar): needs support from the engine.
- Particle effects of a mod's own for exhaust, wakes and explosions.
