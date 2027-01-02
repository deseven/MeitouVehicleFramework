# VehicleFramework: notes for coding agents
A code mod (C#/.NET 11, id `VehicleFramework`) for Meitou, a reimplementation of Kenshi's engine: vehicles for the game, as the base for vehicle mods. It has no vehicles of its own: mods register a `VehicleDefinition` with `VehicleFrameworkMod.AddVehicle`.

How one system works, why, and what was tried and failed is not here but in the doc comment of its type: read that before changing it. Read [CONTRIBUTING.md](CONTRIBUTING.md) first and follow it: what gets in, patches, code and docs.

## Layout
| Path | What |
|---|---|
| `src/VehicleFramework/VehicleFrameworkMod.cs` | The entry point: registers the systems, jobs, patches, display and dev tools |
| `src/VehicleFramework/Definitions/` | What a vehicle mod fills in, data only: `VehicleDefinition` and what it is made of, by subject |
| `src/VehicleFramework/Simulation/` | The tick, by subject: `Core/` has `VehicleSystem`, which owns the vehicles, and `Vehicle` |
| `src/VehicleFramework/Display/` | The host thread, by subject: drawing, effects, sound, menus, the vehicle window, HUD, dev tools |
| `tests/VehicleFramework.Tests/` | Unit and simulation tests, in the sources' folders; `World/` has the test world and its vehicles |
| `mod/` | Installed as is: manifest, translations (`locale/`), particle scripts, textures, toolbar pictures |
| `art/` | The icons of the toolbar and the HUD and `render_toolbar.py`, which renders them into `mod/ui/toolbar/` (never edited by hand) |
| `tools/` | `EngineSound` (renders the sounds to WAV files), `hullplot.py`, `flightplot.py`, `walkplot.py` (draw a trace) |
| `USING_FRAMEWORK.md`, `docs/*.md` | The guide for mod authors: the quick start, and one page a topic |
| `PATCHES.md`, `ROADMAP.md` | Every Harmony patch; what is done and planned |
| `workshop.py`, `workshop/` | Publishing to the Steam Workshop and this mod's page there; the logo is `preview.svg`, `preview.png` is rendered from it (never edited by hand) |

`build.sh`, `workshop.py`, `Directory.Build.props`, `global.json` and `.gitignore` are identical copies in the other Meitou mods: a change goes to all of them.

A folder says what a file is about and on which side of the border between tick and display it stands. The namespaces don't follow it: mods compile against `VehicleFramework.Vehicles` (`Definitions/` and `Simulation/`), `.Display` and `.Audio` (`Display/Sound/`), so a file can move but its type keeps its namespace.

Main types by folder:
- `Simulation/Core`: `VehicleSystem` (a file an aspect: `.Step`, `.Saving`, `.Hash`...), `Vehicle`, `VehicleSave`; `Snapshots`: `VehicleSnapshot` (what the display gets); `Orders`: `VehicleOrders`, `PlayerMoves`, `SpeedLimits` and the commands that come in.
- `ModApi`, for mods' own code: `VehicleClaim` (a mod drives a vehicle), `SceneHit` (what a mod sees of the scene), `IVehicleListener` with `PendingDamage`.
- `Physics`: `VehiclePhysics` (the scene) with `SceneTiles` (its ground, buildings and rocks) and `SceneTrees` (the trees, once a vehicle goes through them), `TopSpeeds`, `Tether`, `VehicleRoom` (a vehicle found inside a rock or a tree). `Foliage`: `FoliageCollision` with `TrunkShape`, `RoughMesh` and `DriveThrough` (what of rocks and trees stops a vehicle), `FoliageFaces` (what of that stops a given one), `FoliagePosts` (for pilots).
- What moves a vehicle: `Wheels` (`VehicleDynamics`, `VehicleBalance` for two wheels in line), `Walkers` (`WalkerDynamics` with `WalkerStance`, and `RunGait` for the run), `Hulls` (`HullDynamics` with `HullPlane`, `HullShape` and `HullSea`; `HelmZones`, `VehicleAnchors`), `Flight` (`FlightDynamics`, `FlightPilot`, `FlightSpots`, `FlightWedges`), or another vehicle (`Coupling`: `VehicleCouplings` with `CouplingShape` and `CouplingJoints`; `Train`, and `TrainShape`, the room one takes).
- `Paths`: `RoutePlanner`, `GroundPaths`, `GroundMap`; `SeaChart`, `WaterPaths`. `Driving`: `VehicleDriver` follows a way, `DirectControl` and `TacticalDriver` go straight at a point. `Convoys`: `VehicleConvoys`, `VehicleColumns`.
- `Combat`: `VehicleCombat` with `GroundTactics`, `AirTactics`, `MechFight`. `Weapons`: `VehicleWeapons`, `WeaponAiming`, `VehicleShells`, `VehicleAmmo`.
- `Fitting`: `VehicleComponents`, `VehicleFitting`, `VehicleInventories`, `VehicleReach`. `Power`: `VehicleEngines`, `VehicleElectrics`, `VehicleFuel`, `FuelTanks`, `VehicleRefuels`; `VehicleBoiler`, `VehicleWater` (drawing it); `VehicleCharging` with `TownPower`.
- `Crew`: `VehicleRiders`, `VehicleBoarding` (the walks to seats), `VehicleThrows`, `VehicleSeatJobs`, `VehicleWorkers` (who works at one on foot). `Decks`: `VehicleDecks` (passengers), `VehicleDeckRoutes` (driving on and off), `VehicleRamps`, `VehicleCargo`. `Damage`: `VehicleCrashes`, `VehicleCollisions`, `VehicleSieges`, `VehicleBlasts`, `VehicleRepairs`.
- `Tracing`: `RouteTrace`, `CombatTrace`.
- `Display`: `Drawing/VehicleDrawing` draws the vehicles and runs `Effects`; `Drawing/EngineRevs` with `EngineCrank` (the one crank that the sound, the steam and the moving parts go by); `Window/VehicleWindow` with a type per tab; `Menus`: `VehicleMenuRows`, `VehiclePicker`; `Hud`: `VehicleToolbar`, `VehicleHud` with `SquadButtons`, `SquadVehicles` (which vehicles it shows); `DevTools`: `VehicleConsole`, `VehicleTools` with its window; `Handover`: what the display hands the simulation and the engine; `PlayerSettings` (the rows on the settings' Mods page).

## Invariants
**Simulation and display**
- The simulation is deterministic: nothing that decides behaviour reads the wall clock, unseeded randomness, the display or the audio. The one exception is the drawn waves (below).
- New simulation state goes into the save (`VehicleSave`) and the state hash (`VehicleSystem` is `IStateHashed`), or into the lists of `VehicleStateTests`, which fails for a vehicle's that is forgotten. Older saves still load, and a vehicle that doesn't use a feature keeps its behaviour and its hash. What a mod has changed about a saved vehicle since is never converted: a component it can't have any more gives way to the slot's stock one, and a vehicle whose own slots or built-in tanks are others comes back as a stock one (user; `VehicleSystem.Renewed`).
- A vehicle keeps its id over a load and no other ever gets it: mods save what they know of it by that id.
- Display and audio run on the host thread and only read snapshots; they send orders and commands back. Why something is refused is worked out in the tick and read from the snapshot, never by a second copy of the rule.
- A sound is played through the `SoundGroup` whose volume the player sets, never through the mod's streams.
- What the display moves over time goes by the frame's game seconds: none while the game is paused.
- Vehicles have a physics scene of their own, in game time (the ragdolls' runs in real time). Its ground and building tiles are built a few a tick: never make a vehicle wait for more of them and don't raise that budget. What lies far ahead comes from the terrain and survey data. What mods look at (`VehicleSystem.SceneReady`) is built from a small budget of its own.
- The list of vehicles changes only through `VehicleSystem`: one spawned or removed while they are stepped, or by a listener, comes or goes right after, in the same tick.
- A rule a path search obeys must also hold where its plan is pulled straight (`PathPull`), or the shortcut breaks it.

**Units and geometry**
- 10 units to a metre. A vehicle's space: x across, y up, z forward, origin at the middle of its body box.
- Speeds and burns (km/h, l/h) go by hours of 3600 seconds of game time. The game clock's hour is 33 times shorter: no figure shown goes by it (user), but for how long a charge takes and what keeping steam up costs, which a player counts by that clock.
- Over water the engine's `Walkability.GroundHeight` is the water's surface; the bed is `TerrainHeight`.
- A vehicle may have no wheels at all (an empty slot, a walker), or no drive and no seat (a trailer): don't read `Wheels[0]` or `Seats[DriverSeat]` or divide by their count, and don't take one without an engine for one moved by muscle.
- What is worked out of a vehicle's mass as a design (top speed, springs, buoyancy, take-off) takes `DesignMass`, its tanks and stores full, never the live load.
- Distances and times a driver goes by scale with the body, and a hull's behaviour follows from its mass, size, form, power and screws by the same laws at every size: no constants for one vehicle.

**One place answers each question**: extend it, don't add a second.
- Which vehicles hang together: `Vehicle.Head`, the one that pulls them, and `Vehicle.Train`; one coupled to nothing is its own head and a train of one. What couples them and takes them apart: `VehicleCouplings`.
- Where a wheel is: `VehicleDefinition.MountOf`, never its `Mount`, since a drawbar may turn its axle.
- What is fitted: what lies in the vehicle's components inventory, nothing else. `VehicleFitting.Sync` refits the vehicle to it, always from its `Bare` definition (`WithInstalled`). What fits a slot is `SlotDefinition.Takes`, whether an item may go in now is `VehicleSystem.Refusal`.
- Who drives or works a weapon now: `Vehicle.Driver`, `Steers`, `Mans`. `VehicleDefinition.Drives` only says what a seat is for, and somebody who is down does nothing from it.
- Whether a vehicle can go on: `Vehicle.Able`. How fast it goes at best now: `Vehicle.Makes`; how fast it may be taken: `Ceiling` and `SpeedCap`, never the player's limit itself. Whether its driver still takes its way off: `Vehicle.Stops`, never `Route.Stopping`, which a dead engine leaves on.
- What an engine runs on and how much it uses: `VehicleDefinition.Feed`, whatever its kind. What it has run out of: `Vehicle.Lacking`.
- Where a vehicle may be plugged in and what it gets there: `VehicleCharging`. Where it can draw water: `VehicleWater`.
- What a hull has in the water, for the live step and the plans alike: `HullShape`.
- Which rocks and trees stop a given vehicle (`VehicleDefinition.TreeCollisions`): `FoliageFaces`, and in the scene `VehiclePhysics.For`, never the environment's `Foliage` itself.
- What ground a walker's feet hold on: `WalkerDynamics.Hold`; what of it its plans take, at what cost and pace: `WalkerFooting`.
- Who reaches a vehicle's inventories: `VehicleReach`. Whether a weapon has ammunition: `VehicleWeapons.Fed`. Where a carriage points: `WeaponAiming`.
- Where a deck's floor is: `FloorAt` or `FloorOr`, never its `Height`. Ramp code works in the ramp's own frame (`RampDefinition.ToRamp`), since a ramp may be on any side.
- What takes a vehicle's health: `VehicleSystem.Hurt`, which asks the mods first (`IVehicleListener.Damaging`).
- Whether Recover is offered: `VehicleSystem.Recoverable`. How a rider is thrown: `VehicleRiders.Throw`.

## Decisions
Made on purpose: don't tune them away or "fix" them. Those marked (user) are the project owner's: ask before changing one. Those about a single type are marked in its doc comment.

**Driving**
- A top speed is only a figure: what the vehicle makes in ideal conditions, shown as such (user). Nothing holds a vehicle to it or is designed back from it: power against resistance sets the speed, so a light one goes faster and a laden one slower.
- Speed limit, flying height and combat stance are the vehicle's own, never its driver's (user). The speed limit holds for move orders only, not under direct control or in combat (user); a mod's driving counts as one.
- Vehicles sent by one order go together, and stop as a whole when any of them can't go on (user).
- A move order is not acted on at once: the vehicle goes on with what it was doing until the button shows to be a click (then a planned move) or held (then direct control, with nothing planned). A stop, a refusal and the combat AI's letting go don't wait (user). `PlayerMoves` alone tells the two apart; everything after it is told which it is.
- What the game gives a collision keeps it. Of the rest everything stops a vehicle but what is listed in `DriveThrough` (user), and of a plant only its trunk (user), unless its mod lets a vehicle through all of that (`TreeCollisions`, user). The shapes are rough on purpose: few triangles matter more than a good fit (user). A vehicle found inside a rock or a tree after a load is moved beside it (user).
- Direct control has no hidden rules: straight at the point, no path, no stuck handling and no protection, on land, on water and in flight alike. How far the point is from the body is how hard the vehicle is driven (`DirectControl.Power`), and nothing slows it for a turn, an edge, steep ground or the point itself: planning ahead is the player's, falls and crashes included. A planned route goes round such ground, and an ordered driver slows for it (user).
- Direct control is for placing a vehicle by hand: let go, the vehicle stops with all it has and never goes on to the last point (user).
- A point close behind a vehicle is backed to, and one close beside a hull with thrusters is slid to (`HelmZones`, user).
- A vehicle that lacks a required component, has too little power or is out of what it runs on is refused orders with the reason. Its seats, storage, damage and repair work as ever.

**Towing**
- Attach is an order on the vehicle with the hitch, Detach one on either (user). The towed one is then moved over quickly and past the physics, or the player is told what or who is in the way (user).
- Coupled vehicles share their electricity and nothing else: fuel, water, carbon, ammunition and cargo are carried over by hand (user).
- On orders a driver never backs up with a trailer: where it can't go on ahead its order ends as stuck. By hand it can be done (user).
- The combat AI doesn't drive a vehicle that tows or is towed, and one with a trailer drives onto no deck (user).

**Steam and batteries**
- A boiler really heats up and shows its temperature (user). Orders to a cold one are taken, and it sets off once it is hot.
- Its fire burns while the driver is aboard, or with the player's switch without them (user).
- Drawing water is an action of its own, never done without being told (user).
- Carbon goes by weight, in kilograms (user).
- Charging is honest: a unit is a kilowatt by the hour of km/h, and a vehicle gets only what the place has to spare (user). It is a switch, nobody's job. A vehicle that is plugged in doesn't move, but its lamps and turrets work (user).

**Combat**
- Who drives a vehicle goes by the player's order first, then a mod's claim (`VehicleClaim`), then the combat AI (user): any new order takes it back at once from either, and the combat AI drives only one that nobody else has. It never flees: pulling out is the player's order.
- An operator aims at one target with all the weapons it works (user).
- An attack order to whoever drives is the vehicle's: its gunners take the target, and it never gets the driver out, armed or not (user).

**Water and air**
- Hulls float on the drawn water, waves included (user), though the engine calls that surface drawing only. `IHullWaves` is the only way to it. So a run at sea is not repeatable; without a renderer the water is flat and it is.
- Nothing but its anchors holds a hull in place, with a captain aboard or not (user). One whose order ends, at its goal or before it (told to stop, the button let go, its convoy stopping), is stopped by its screws first; from then on only the waves move it (user). In a fluid there is no braking first: a screw or an airship's propeller is turned against the way at once (user).
- Helicopters are risky and a bit unstable (gusts, a fragile frame, a fall once the engine is gone): that is their price. Airships are the safe, slow counterpart.

**Riders and damage**
- A thrown rider is a ragdoll that goes on as its seat moved, on land and in deep water, a swimmer too (user). Water that covers an open seat's rider or a deck's standing passenger takes them (user).
- A vehicle that balances on two wheels falls more than a car does (user).
- A vehicle hurts a character only by its own motion toward them; one who runs into it is not hurt and doesn't move it.
- Protection from attackers belongs to cabins and closed decks, and cuts both ways: from a held seat only a crossbow is used, and a driver doesn't fight while driving.

**Stores and interface**
- A vehicle's inventories open from any distance, but items pass only near it (user). A tank's fuel is its item's charges, so it goes where the item goes (user).
- The HUD shows the squad's vehicles, whoever is selected, and those of selected drivers of other squads. It works as the squad's portraits do: a click on a vehicle is one on its driver, and no vehicle moves when somebody gets in or out. The toolbar is for the selected drivers' vehicles (user).
- The toolbar and the HUD are docks of the engine's Meitou interface, which its old interface doesn't have: nothing may be only there. A new setting needs a menu row too, a new button of the HUD a key, unbound by default (user).
- The default rotor, the breakdown, the explosion, the steam engine, the electric motor and the hum of charging are settled by ear: don't redo them without being asked. For any other sound, render it with `tools/EngineSound` and have it listened to before and after.

## Extension points
Keep them general, and add a new one rather than a special case for one mod. `USING_FRAMEWORK.md` and `docs/` describe them for mod authors.
- Events (`IVehicleListener`): raised inside the tick, so a listener is simulation code: deterministic, and its mod saves and hashes what it keeps.
- Driving and seeing (`VehicleSystem.Claim`, `Raycast`, `SceneReady`): for features too specific for the framework, which a mod builds itself. When one can't be built with them, widen the access, don't add the feature.
- Weapons (`IVehicleWeapon`, `IWeaponTargeting`), blast effects (`AddBlastEffect`), fuels, water and carbon (`AddFuel`, `AddSupply`), part motions (`VehiclePart.Motion`), track units (`WheelDefinition.Track`), fits by name (`VehicleDefinition.Templates`).
- Sounds: `EngineTone`, or a mod's own voice (`IEngineVoice`, `IRotorVoice`, `IOneShot`), always run behind `GuardedStream`.
- Components (`AddComponent`): the engine gives a data phase only to a mod's own entry type, so each mod makes its records itself with `VehicleComponents.AddRecords`.
- `Tether` (a line that pulls a body) and `Rope` (a line drawn) know nothing of anchors, their first user: a crane or a tow line should use the same.

## Mod and engine quirks
- Content ids and resource names share one namespace with the game and every mod. The framework's own start with `vehicle_`.
- The framework's texts go through `Texts.Tr`, a new one into all nine catalogs of `mod/locale/`. A mod's names are shown through `VehicleDefinition.Text`.
- A particle effect that ends stops emitting, and its particles live out where they are: a one-burst effect needs an emitter `duration`. A kept effect moves only while it emits, and a new tint restarts it.
- A mod's mesh set that changes its number of meshes, or is left out for a frame, is made anew and fades in: keep a changing set at a fixed size, the unused ones shrunk to nothing.
- The framework knows no vehicle mod, and the engine knows nothing of the framework. What the engine lacks is patched (`PATCHES.md`); propose an engine change to the owner first.

## Building, testing and tracing
- `./build.sh build` compiles against the engine's built Release assemblies: build the engine first, and again after it changes. Plain `./build.sh` also installs the mod into the game. `./build.sh release` runs the tests and makes the zip.
- `./workshop.py stage` only lays the Workshop item out in `dist/workshop/`. Its `create`, `upload` and `page` publish and are the owner's to run.
- `./build.sh test` needs no game or save, only the engine's assemblies. `Simulation/` steps a real `VehicleSystem` on flat ground. Two worlds compared bit for bit must have built the same tiles.
- Test what would hurt if it broke silently (a rule, an invariant, the save format), as properties and not as copies of formulas. A change to such behaviour comes with its test.
- The tests don't run `VehicleFrameworkMod.Initialize`: after touching what it registers, load the mod once, in the game or with the engine's `meitou-tools mod-check`, and look for `not loaded` in the output. Drawing, sound output and real terrain are not covered either.
- In the game, the console's `vehicles` lists every vehicle's state and `vehicle ...` gives orders and prints the planners' maps; the dev tools (`vehicle-spawn` and others, and the window `vehicle-tools` opens) are on unless the player's setting or `vehicle-debug off` switched them off, which is kept over a restart. `vehicle` alone lists its commands; what they print is explained in the doc comments of `VehicleListing` and `ReportCommands`, not in the console, whose help stays a few words a command.
- `VEHICLE_ROUTE_TRACE=<file>` logs plans, drivers, hulls, flights and walkers (`RouteTrace`). Draw it with the plot tools in `tools/` and look at the pictures before reasoning from numbers.
- `VEHICLE_COMBAT_TRACE=<file>` logs the combat AI (`CombatTrace`), `MEITOU_VF_CASUALTIES_REPORT=1` shows a casualty counter, and `HULL_TRACE_DIR=<folder>` has the tests of the hull's model write their runs, for `hullplot.py --model`.

## Rules
- Prefer realism where it doesn't hurt the gameplay. An outcome should follow from the forces at work, through the rules every other case goes through, not from a rule or a limit made for the one case.
- A mistake a player can make keeps the consequences it would really have (a crew thrown off, a boat capsized): don't bound a force or add a protection to make it safe, and don't script an effect that honest physics would produce by itself. Depart from realism only where the game needs it (control, readability, performance, a stable simulation), and say so where you do.
- Each doc has one reader and one level of detail. `README.md` and `workshop/description.md`: what a player gets. `USING_FRAMEWORK.md` and `docs/`: what a mod author can use. `ROADMAP.md`: a line per item. `PATCHES.md`: the patches. This file: the layout, invariants that cross systems, decisions. Doc comments: everything about one type, a failed approach in one sentence.
- A new feature, or a change that makes a doc wrong, updates that doc in the same change; a fix or a refinement usually needs none. Rewrite the sentence or the section, don't append to it. One fact is in one place.
- Leave out what the code says: implementation, figures, lists of what the tests cover. Mark a decision of the owner's as such where it is written down.
- Edit this file; `CLAUDE.md` only imports it.
