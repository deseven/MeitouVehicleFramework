# VehicleFramework – notes for coding agents
A code mod (C#/.NET 11, id `VehicleFramework`) for Meitou, a reimplementation of Kenshi's engine: vehicles for the game, as a base for vehicle mods. It has no vehicles itself; mods register a `VehicleDefinition` with `VehicleFrameworkMod.AddVehicle`.

This file is a map plus what is easy to break. Everything else is in the code and its doc comments: read them rather than relying on this file. The general approach (what gets in, patches, code and docs rules) is in [CONTRIBUTING.md](CONTRIBUTING.md): read it before changing anything.

## Layout
| Path | What |
|---|---|
| `src/VehicleFramework/VehicleFrameworkMod.cs` | The entry point: registers the systems, job types, patches, display and dev tools. |
| `src/VehicleFramework/Vehicles/` | The simulation. `VehicleSystem` (a tick system after the animation) owns the vehicles; `VehicleDefinition` is what mods build. |
| `src/VehicleFramework/Display/` | Everything on the host thread: drawing, effects, picks, menus, the info window, console commands (`VehicleConsole`), dev tools (`VehicleTools`). |
| `src/VehicleFramework/Audio/` | Synthesized sounds: engines, rotors, horns, breaking, explosions. |
| `mod/` | Installed as is: manifest (`meitou.json`), `VehicleFramework.mod`, translations (`locale/`), particle scripts, notices. |
| `tools/` | `EngineSound` (renders the sounds to WAV files without the game), `flightplot.py` and `hullplot.py` (draw a route trace). |
| `PATCHES.md` | Every Harmony patch on the engine. |
| `ROADMAP.md` | The phases of the framework's development: what is done, in progress and planned. Move an item when its state changes. |
| `USING_FRAMEWORK.md` | The quick start for mod authors and the overview of what a vehicle can have. Keep it in step when the public API changes. |
| `workshop.py`, `workshop/` | Publishing to the Steam Workshop: the script (shared with the other published mods as an identical copy) and this mod's page (`description.md`), settings (`workshop.json`: item id, title, tags, visibility) and `preview.png` (the logo, also shown in the README; generated from the prompt in `preview.txt`). `./workshop.py stage` lays the item out in `dist/workshop/` without uploading; `create`, `upload` and `page` (the page without the content) publish and are the owner's to run. The picture is optional. |
| `build.sh`, `Directory.Build.props`, `global.json`, `.gitignore` | Shared with the other Meitou mods as identical copies: a change goes to all of them. |

Main types by area, in `Vehicles/` unless noted:
- Physics: `VehiclePhysics` (the scene), `VehicleDynamics` (wheels), `VehicleBalance` (two wheels in line), `HullDynamics` (water), `FlightDynamics` (air: a rotor's lift or gas).
- Finding the way: `RoutePlanner`, `GroundPaths`, `GroundMap` (ground), `SeaChart`, `WaterPaths` (water), `FlightPilot`, `FlightSurvey`, `FlightSpots` (air), `VehicleDriver` (following it, direct control).
- Groups: `VehicleConvoys`, `VehicleColumns`, `FlightWedges`.
- Crew and cargo: `VehicleRiders`, `VehicleSeatJobs`, `VehicleDecks`, `VehicleRamps`, `VehicleInventories`, `VehicleLoads`, `VehicleOptions`, `VehicleAttachments`.
- Damage: `VehicleCrashes`, `VehicleCollisions`, `VehicleSieges`, `VehicleBlasts`, `VehicleRepairs`.
- State: `VehicleSave` (the save), `VehicleSnapshot` (what the display gets), `VehicleOrders` and `VehicleCommands` (what comes in).

## Worth knowing before you change things
**Simulation**
- **The simulation is deterministic and must stay so**: nothing that decides behaviour may read the wall clock (it only times diagnostics), unseeded randomness or the display and audio side. New simulation state goes into the save (`VehicleSave`) and the state hash (`VehicleSystem` is `IStateHashed`).
- Display and audio only read: they get the simulation's state as snapshots and send orders and commands back. They run on the host thread, the simulation on the tick.
- Vehicles have a physics scene of their own (`VehiclePhysics`), apart from the ragdolls' (that one steps in real time, vehicles in game time). It shares the static ground and building tiles, built a few tiles a tick: never make a vehicle wait for more of the scene and don't raise that budget. What lies far ahead comes from the terrain and survey data (`FlightSurvey`, the planners' maps), not from the scene.
- Units are the world's, 10 to a metre. Vehicle space: x across, y up, z forward, origin at the middle of the body box.
- A vehicle's wheels and seats are read from the definition every tick, and its body is shaped again when an option or attachment is fitted (`VehicleOptions.Refit`): both take effect at once.
- A balanced vehicle (`VehicleDefinition.Balance`, wheels in one line) leans before it turns: its rider's torque brings the lean to the one the asked turn needs, and its steering wheels turn only as far as the lean it has holds (`VehicleBalance.Lock`). Steering ahead of the lean threw it over to the outside. The torque is a rate servo on the body's own inertia: a spring on the lean shook softly sprung ones off their stand.
- The tyres' sideways hold takes the body's inertia for what its boxes say (`MassSize`, else `Size`): a body far wider than that box (a sidecar's rig on a motorcycle's box) is thrown from side to side by its own tyres and gets no drive. Its definition gives the real spread.
- Every wheel is taken to carry its `Share` of the weight (even by default): springs, brakes, the sideways hold and the drive's split go by it.
- Ground vehicles plan their whole way before setting off and then only follow it. Air vehicles fly straight at their goal with no search.
- Over water the engine's `Walkability.GroundHeight` is the water's surface; the bed is `TerrainHeight`.
- The gears are heard only: there is no gearbox in the simulation.
- A skid-steered vehicle (`VehicleDefinition.Skid`) has no steering wheels: `DriveInput.Steer` is the turn rate it asks for, the same going ahead or backing, and its driver stands and turns on the spot where a car backs or loops. Its wheels hold the body's own slide with all their grip and the turn's drag with a share of it (`SkidSteering.Scrub`): with one grip for both, a long vehicle can't turn at all.
- An engine starts when its driver sits down (1 s, the vehicle held), stops after 10 to 30 s of standing with nowhere to go and starts again for the next order (`VehicleEngines`): anything timed from rest has that second in it.
- Hulls turn by their way through the water or by the screw's wash while the engine pushes, never lying still with the engine idle. A hull's `TopSpeed` is only where its drive cuts out; what it makes is `HullDynamics.Attainable` (power against drag).
- A sea convoy is one column with flankers, ordered by each hull's class and turret count, setting off one hull at a time (`VehicleColumns.Sail`). Air vehicles sent together fly as a wedge and land each on its own spot (`FlightWedges`).
- An air vehicle brakes for its goal at half its full lean, so a fast one reaches its top speed only on a long leg.
- A seat held as a job is run by the game's own job chooser: its place in the character's jobs list decides, and a rider with another job to do gets out for it when the vehicle stands.
- A `BodyBox` with `Carries` off (a rotor's sweep) is solid for the vehicle's physics but no obstacle for ragdolls.
- A route plan that shows its map pauses the game until the plan is done (`RouteMap`).
- The routes on the game's world map (`MapRoutes`) are made afresh from the snapshot each frame and share one budget of line pieces: the engine cuts a mod's controls on a screen at 256.
- A deck of several levels is walked two ways: on a closed deck by the framework's own walk map (`DeckWalkMap`), on an open one by the engine's navmesh (`VehicleDeckNav`). Both are built from the same layout (`DeckLayout`: stairwells, the room under the stairs, landings), so a change to where people may stand goes there and shows in both.
- Each deck level is a carrier of its own (`VehicleState.LevelCarrier`; the main deck's is the vehicle's own), and a character, a building or a published floor on a level carries that level's id. Find the vehicle and level of a carrier with `VehicleState.Vehicle` and `VehicleState.Level`; comparing one with the vehicle's own carrier misses everything below or above the main deck.
- Whether a deck is open (a building in the navmesh) or closed (carried in the vehicle's space) is `VehicleRamps.DeckOpen`: the ramp fully down and reaching the ground. Ask it rather than testing the ramp's fields, which miss a ramp hanging short; only a vehicle's physical hold reads the ramp alone.

**Design rules** (decided on purpose, don't tune them away)
- Health: 30% or more left a vehicle works, under that it is broken (an air vehicle under 50%, `VehicleDefinition.BreaksUnder`), none left it is destroyed: a wreck for good.
- Recover is offered by one rule (`VehicleSystem.Recoverable`): a ground vehicle tilted past 30 degrees, a water vehicle that touches the ground or is tilted past 30 degrees, an air vehicle on the ground tilted past 20 degrees; never a wreck.
- A balanced vehicle falls with its riders past its fall tilt and is the one vehicle boarded while it lies: taking a seat stands it up where it is. With nobody on it and standing, it stays upright, struck or not. With an attachment that takes its balance away (a sidecar) it is an ordinary vehicle: Recover only.
- A character who leaves a vehicle's seat is not sent back to a seat job for 3 s (`VehicleSeatJobs.Left`), so getting out is not undone at once.
- Direct control is simple: straight at the point, speed by its distance, no path, plan or stuck handling while it lasts.
- A vehicle hurts a character only with its own motion toward it; a character running into a vehicle is never hurt and never moves it.
- Protection from attackers is a feature of a cabin or a closed deck; the rider of an open seat can be struck over the side. It cuts both ways: a held seat's rider (`SeatDefinition.Secured`) fights from it with a crossbow only, an open seat's strikes back, and a driver does not fight at all while it drives (`VehicleRiders.MayFight`, the engine's engagement filter; a held seat's melee blow that still starts is cancelled, `VehicleSieges.Shut`). Riders get out to fight once their vehicle stands.
- A passenger's order that can't be carried out yet (the vehicle too fast to get out of) waits 5 s at most, unless the vehicle stops for its driver's order: one given on a long drive or in the air is dropped, not carried out at the journey's end. Exit vehicle waits however long (`VehicleExits`).
- Deck levels are joined by stairs only, never ladders: no steeper than 45 degrees (Kenshi's own building stairs; the navmesh takes building faces up to 60), with a landing at each end, walked at a character's ordinary speed (the engine has no slope term).
- Helicopters are risky and a bit unstable: gusts, loose controls, a fragile frame, a pilot who falls when leaving in the air. That is their price. They land straight down over their spot and fly their legs in a slight curve; a curved landing approach was tried and looked erratic.
- A helicopter broken in the air loses 10% of its engine power a second: its pilot makes an emergency landing wherever it can stop while 30% or more is left, then it falls (`FlightPilot.Emergency`). From a big height that is meant to end in an explosion.
- An airship (`FlightDefinition.Gas`) is the safe, slow counterpart: its gas lifts it whatever its engine does, it stays level (its deck's passengers stand through a flight), makes way along its nose only (the air holds it across, `GasLift.Keel`), hangs adrift with nobody at its controls, sinks when broken and falls only when destroyed. Its price is its speed, its climb and the room it needs (`FlightDefinition.Sweep`, half its bag's length all round, to fly and to land).
- An air vehicle's ramp stays up in the air and falls only once a broken one is down; a rider ordered out of one with a deck waits for the landing instead of jumping.
- A broken vehicle with an engine loses health until it is repaired or blows up; a wreck is bare, can't be selected or used, and a hull's wreck sinks.
- A hand-pushed vehicle is an ordinary driving vehicle whose driver's seat is a walking one, not an object that follows a character.
- Sounds are synthesized and tuned by ear: render them with `tools/EngineSound` and listen before and after a change. Settled by ear, don't redo without being asked: the default rotor sound (attempts at a heavier, punchier beat were all rejected), and the break and explosion sounds (nothing that rings; the break is one soft thud and a hiss).

**Mod and engine**
- Content ids and resource names (vehicles, materials, meshes, particle scripts) share a global namespace with the game and every mod: each mod prefixes its own. The framework's own are `vehicle_*`.
- Every text of the framework's own goes through `Texts.Tr` and the catalogs in `mod/locale/` (a new text is added to all nine). A mod's texts go through its definition's `Text`.
- A particle effect's end takes its particles with it: a one-burst effect needs an emitter `duration` in its `.pu` and to be played for as long as its particles live.
- The framework knows nothing about specific vehicle mods, and the engine knows nothing about the framework: what the engine lacks is patched (`PATCHES.md`), an engine change is proposed to the user first.

## What a mod can plug in
Beyond describing a vehicle, a mod has these extension points. Keep them general when adding to them, and add a new one instead of a special case in the framework.
- **Events** (`IVehicleListener`, `VehicleFrameworkMod.AddListener`): spawned, removed, boarded, left, damaged, broke, repaired, destroyed, all raised through `VehicleListeners` inside the tick. A listener is simulation code: it must be deterministic and its mod saves and hashes what it keeps. Loading a save raises none. `VehicleSystem.View` gives a vehicle's state in the tick.
- **Seats**: `SeatDefinition.Clip` and `MovingClip` (held while the vehicle moves, with a short delay both ways so it doesn't flicker) name the game's or the mod's own ANIMATION clips; `Yaw` turns the rider. A walking seat plays no clip: the engine's mod clip replaces the whole body's, so a pusher's arms can't be posed over its gait without an engine change.
- **Moving parts** (`VehiclePart.Motion`): drawn only, driven by steering, throttle, brake, ramp, the way travelled or the engine's turning (`VehicleDrawing`).
- **Track units** (`WheelDefinition.Track`): drawn only, in a wheel's place (`TrackBelt`): the wheel's physics stays a wheel's. A long belt (`TrackWheel.Rides`) is drawn over several wheels, fixed to the body.
- **Sound**: an engine is a kind (`EngineKind`), a mod's own synthesizer settings (`EngineTone`) or a mod's own voice (`IEngineVoice`; `SampledEngine` loops recordings); rotor, horn, breakdown and explosion take a mod's voice too (`IRotorVoice`, `IOneShot`; `Samples` reads WAV files). Every voice runs behind `GuardedStream`: one that throws goes silent and is logged once. The kinds `Single`, `ParallelTwin`, `VTwin`, `Inline3` and `Flat4` are derived from firing intervals and not tuned by ear yet.
- **Texts**: a mod's names (vehicle, seats, attachments, points, slots, options) are written in English and shown through `VehicleDefinition.Text`, which asks the definition's `Translate` (the mod's `ModContext.Tr`). Show a mod's text only through it. Ids, saved values and the dev console's listings stay as written.

## Building and testing
- `./build.sh build` compiles against the engine's built Release assemblies (`MEITOU_GAME_DIR`): build the engine first and again after it changes. Plain `./build.sh` also installs the mod into the game.
- `./build.sh test` builds and runs the tests; `./build.sh release` runs them too and stops when one fails.
- In the game: the console's `vehicles` lists every vehicle with its state, `vehicle ...` gives orders and prints the planners' maps, `vehicle-spawn` and the other dev tools sit behind `vehicle-debug on|off`. Their help texts are in `VehicleConsole` and `VehicleTools`.
- Diagnostics are off unless the game is started with `VEHICLE_ROUTE_TRACE=<file>` (`RouteTrace`): plans, what limits a driver's speed, stuck events, water searches, hulls and flights are logged. `tools/hullplot.py` and `tools/flightplot.py` draw the log: look at the pictures before reasoning from numbers.

## Tests
`tests/VehicleFramework.Tests` (xunit v3; it sees the framework's internals and loads the engine's assemblies from the game's folder, `GameAssemblies`). No game, save or install is needed: only the engine's built assemblies.
- `Definitions/`: what a mod registers (validation, attachments and options, texts), the save format, and the balance maths as properties.
- `Audio/`: every built-in sound for every setting is finite, bounded and not silent; recorded sounds; a mod's failing voice.
- `Paths/`: the searches on synthetic maps (`SyntheticWorld`, `SyntheticSea`): found or walled off, out of closed cells and shallow water, deterministic.
- `Display/`, `Texts/`: the moving parts' maths; every text passed to `Texts.Tr` is in all nine catalogues, with its placeholders.
- `Simulation/`: a real `VehicleSystem` stepped in the engine's `World` on flat ground (`SimWorld`): settling, determinism by state hash, save and load, the health rules, events, riders, skid steering under direct control, a motorcycle and its sidecar, a boat and a helicopter. Whatever acts on characters must run inside a tick (`SerialSteps`). Its searches read the walkability's flat terrain, never the installed game's heightmap (no game data: no heightmap).
- Test what would hurt if it broke silently (a rule, an invariant, a format, a safety net), as properties and not as copies of the formulas. A change to such behaviour comes with its test; a new text comes with its nine catalogue entries, or `TranslationTests` fails.
- A save keeps how a vehicle stood or moved (wheel compression, body velocity, still ticks, held), so a world loaded from a save stays in step by hash with the one it was saved from while its vehicles are parked or coasting (`SaveTests`). A driver's route is not saved: a vehicle under way coasts to a stop after a load.
- The tests don't run `VehicleFrameworkMod.Initialize` (it needs the engine's mod host), so they can't catch a registration the engine refuses (a key action's label over 48 characters, a bad window layout): after touching what `Initialize` registers, load the mod once, in the game or with the engine's `meitou-tools mod-check`, and look for `not loaded` in its output.
- Not covered: drawing, the interface, sound output, seat jobs and the Engineer patch (they need a mod context), inventories and injuries (they need the game's data), planning on the real terrain.

## Rules
- Follow [CONTRIBUTING.md](CONTRIBUTING.md).
- `CLAUDE.md` and `AGENTS.md` are identical: update both together. Add only what is high level, can't be quickly understood from the structure and the code's comments, and is useful to an agent in general (a quirk of the framework, an invariant, a decision made on purpose). No details of single features, no environment-specific notes.
- A new or changed feature comes with its docs: what a mod author uses in `USING_FRAMEWORK.md`, a patch in `PATCHES.md`, what a player sees in `README.md` and `workshop/description.md`, the progress in `ROADMAP.md`, and what an agent should know here.
