# Harmony patches

The framework patches the engine only where the engine has no mod API for what it needs. Each patch is listed here: what it patches, why, how it fails safe, and how the engine could offer the same thing as a generic mod API, so the patch can be dropped. The rules for adding one are in [CONTRIBUTING.md](CONTRIBUTING.md).

## Moving lamps

**Code:** `src/VehicleFramework/Display/VehicleLamps.cs`, installed from `VehicleDisplay.Register`.

**Why.** Vehicle lights have to move with the vehicle and be lit by the game's own rules. The renderer already has moving lamps: each frame it clears `WorldLamps.Moving`, fills it with the lanterns characters carry and photo mode's lights, then calls `WorldLamps.Update`, which bins them with the world's lamps by each lamp's `WorldLightRule`, so a `Night` lamp is drawn only while the daylight factor is at most 0.1, as the game's outdoor lights and lanterns are, and the traced lamp shadows take moving lamps too. No mod API adds to that list: `Glow` lights no scene, and `ModMeshes` draws meshes only.

**What.** A prefix on `WorldLamps.Update` (internal, render side) appends the lamps the framework shows this frame to `Moving`. The framework gives them from its frame callback (`VehicleLamps.Show`, host thread) as one immutable array swapped whole, so the patch can run on any thread; lamps not shown again within 250 ms are dropped (the title, a world change). The game's own update always runs.

**Safety.** The type, the single `Update` method and the `Moving` property (a `List<WorldLight>`) are looked up by name and checked before patching; Harmony's patch info is checked after. Any mismatch or exception logs `the vehicles' lights are not available: <reason>` and the lamps are simply not shown. A fault inside the prefix turns it off for the session (`the lamps patch failed and is off`). A patch that applies but never runs (a caller inlined `Update`) is reported after 600 frames with lamps to show. `the lamps patch runs.` is logged on its first call.

**Observed** (2026-11-30, macOS, Metal, `vehicles_base` by day): the patch applies and runs; a test point lamp (red, `WhenBuildingOn`) shown over the squad lit the ground round it, and the picture went back to the same as before once it was no longer shown.

**Engine integration (proposal).** A host-thread API on `ModContext` beside `Meshes`, e.g. `context.Lamps`, for a mod's moving lamps, keyed per mod as moving meshes are: the mod sets this frame's lamps (`WorldLight`s in world space, or a smaller public record the engine turns into them), and a key not set in a frame is gone. The frame's lamp step (`WorldFrame.UpdateLamps`) adds every mod's lamps to `Moving` after the lanterns and photo lights, with the existing cap (`WorldLamps.MaxLamps`) and rules. Display only, never read by the simulation. Inert without a mod using it: the stock game's lamps, picture and state hash are unchanged. Possibly later: an option for such lamps to count in the sight light level (`SightMap`), which would need them in the simulation and is a separate decision.

## Foliage posts

**Code:** `src/VehicleFramework/Vehicles/FoliagePosts.cs`, installed from `VehicleFrameworkMod.Initialize`.

**Why.** The vehicles' scene holds the foliage (`StaticTiles.IncludeFoliage`). A foliage object with a `navmesh cutter` and no collision file is built there by the engine as an eight-sided post (`ZoneGeometryGatherer.AddCutterPost`) from `CutterHalfHeight` (100) under its position to 100 over it, a tree's trunk. Many stones are of that kind: a stone a wheel could ride over was an invisible 10 m wall, and the barge struck it with the top of its bulwark at walking pace (**Observed** 2026-12-01, macOS, the `dromedary_stone` save: the contact on the bulwark's front corner about 5 m above the ground; the barge stopped dead, took damage, and could not pass). Nothing gives a mod the post's height.

**What.** A postfix on `FoliageWorld.Zone` (public, Meitou.Data) notes, once per placed zone, the top of each object that has a cutter and no collision (the record's `collision` path empty, `navmesh cutter` positive): its mesh's bounds, read once per mesh (`OgreMeshReader.TryReadBounds`, else the whole file: its stored box or the box round its triangles, as most of the game's rock meshes stop the quick walk), their corners turned and scaled as the instance is placed, the highest over its position; kept by its position. A prefix on the static `AddCutterPost` (internal) builds the same post (its bottom, width and sides the engine's) up to that top (at least 1 unit) instead, when the position is known. The engine's navmesh carvers and the ragdolls (which leave the foliage out) are not touched: only the mod bodies' posts change.

**Safety.** The gatherer type, the static `AddCutterPost(Vector3, float, List<Vector3>)`, the `CutterHalfHeight` float constant, `FoliageWorld.Zone(ZoneCoordinate)` returning a `FoliageZone`, and `FoliageWorld._install` (the `GameInstall`) are looked up by name and checked before patching; Harmony's patch info is checked after. Any mismatch or exception logs `foliage posts stay the engine's full height: <reason>` and the posts are the engine's. An object whose top is not known (its mesh not read) keeps the engine's post; a fault inside either patch turns it off for the session (`the foliage posts patch failed and is off`). `the foliage posts patch runs.` is logged on the first post it builds. Deterministic: the tops come from the game's files and the positions, the same in every run.

**Observed** (2026-12-01, macOS, `dromedary_stone`): every cutter object's mesh read (none left full height); the barge drove over the stone between its wheels with no contact, then with a wheel track over it each wheel rode up the stone on its suspension; no impact, no damage.

**Engine integration (proposal).** Make the post as tall as its object in the engine: `FoliageObstacles` already holds each instance's mesh when it makes the `FoliageObstacle`; give the record a `Top` (the mesh's bounds turned and scaled as placed, read once per mesh as above) and let `AddCutterPost` end the post there (a tree's trunk keeps its height). Only `IncludeFoliage` scenes build posts (the mod bodies'; the ragdolls leave the foliage out, the navmesh uses the carvers), so the stock game's behaviour, saves and state hash are unchanged.

## Tyre tracks

**Code:** `src/VehicleFramework/Display/TyreTracks.cs`, installed from `VehicleDisplay.Register`.

**Why.** Wheels on sand should leave tracks in the game's ground trails (the `trails` switch, `docs/render-terrain.md` "Ground trails" in the engine): the host presses the characters' marks into its `TerrainTrailRenderer` each frame, but no mod API presses the ground.

**What.** A postfix on the engine's trail update, `GroundTrails.UpdateTrails()` (internal; a class of the host's own that keeps the host in a field; in older engines the method was `GameHost`'s own, and `EngineHost` finds either; both the Vulkan frame and the Metal loop call it, after the host made or kept the trail renderer) hands the frame's furrows to `GameHost.Gpu.Trails.Stamp` (`TrailStamp`, `TrailKind.Drag`). The framework makes them from its frame callback (host thread) under a lock, only while `TerrainTrails.Enabled`: per new snapshot, per grounded wheel on soft ground (its own ground type's softness: sand 1, ash 0.8, dry flats 0.6, dirt 0.4) above the water, within the renderer's reach of the camera's target, a furrow from its last contact to this one, at most 128 a frame. Waiting furrows are dropped when the host has no trail renderer.

**Safety.** The host type, the single parameterless `UpdateTrails` on it or on `GroundTrails` (then also that class's one field holding the host), the host's `Gpu` field and that type's `Trails` field (a `TerrainTrailRenderer`) are looked up by name and checked before patching; Harmony's patch info is checked after. Any mismatch or exception logs `the vehicles' tyre tracks are not available: <reason>` and nothing is pressed. A fault inside the postfix turns it off for the session (`the tyre tracks patch failed and is off`). `the tyre tracks patch runs.` is logged on its first call. Display only: nothing in the simulation or the save changes.

**Engine integration (proposal).** A host-thread `ModContext.PressGround(stamp)` (or a smaller public record: centre, direction, length, width, depth, kind) that queues a mark through the host's own `Press`, so it takes the engine's checks (the biome layer's `GroundSoftness`, the height over the terrain, the water line, cut rooms) and is dropped while the switch is off. Inert without a mod using it.

## Route map

**Code:** `src/VehicleFramework/Display/UiPatches.cs`, installed from `VehicleDisplay.Register`; used by `Display/RouteMap.cs` and, for the turned pictures, `Display/MapRoutes.cs` (the routes on the game's world map, through `Display/RouteLines.cs`).

**Why.** While a vehicle's way is planned, the framework shows the game's map picture over the screen with the candidate routes drawn on it as lines, and nothing else of the interface. A mod's `UiNode` has panels and pictures only, laid out upright: no line, no turned picture. And nothing lets a mod hide the game's interface (the F7 switch).

**What.**
- *Turned pictures.* A postfix on `UiHost.Control(UiNode, ...)` (private; it makes a node's drawn `UiControl`): for a picture node whose `Argument` starts with `vehicle-turn:` it adds the painter's `ImageAngle` property (radians clockwise about the box's middle, what the world map's camera marker uses). A route is a chain of 32 pixel square nodes, each showing a picture of a horizontal line turned along its stretch (`mod/ui/line3.png`, `line5.png`), tinted.
- *Hidden interface.* A prefix on `AgentChannel.PollControl` (internal, called every frame) remembers the channel object; the map then sets its `InterfaceHidden` field (what F7 toggles) while it shows and puts back the value it had. The map's own node is drawn then as `ShowWithHudHidden` allows.

**Safety.** Both are looked up by name and shape and checked before patching; a mismatch or an exception logs why (`the route map's lines are not available: ...`, `the route map does not hide the interface: ...`) and that part is off: no lines (the map and its marks still show), or the interface stays visible under the map. A fault inside the postfix turns the lines off for the session; a fault setting the field turns the hiding off. The game's own methods always run unchanged. If the map stops showing for any reason, the next frame puts the interface back.

**Observed** (2026-12-02, macOS, Metal, a 9 km plan): both patches apply; the map shows centred with grey and yellow route lines, the HUD is gone while it shows and back after it fades.

**Engine integration (proposal).** `UiNode.ImageAngle` (an init property passed through as the painter's `ImageAngle`) for a mod's turned pictures, or a line node kind; and a host-thread switch on the mod's context to hide the game's interface while a mod shows a full-screen view of its own, counted per mod so two mods do not fight over it.

## Hull wakes

**Code:** `src/VehicleFramework/Display/HullWakes.cs`, installed from `VehicleDisplay.Register`.

**Why.** A moving hull should raise waves in the game's wave field (the `contactfoam` switch, `docs/render-water.md` "Contact foam, wakes and ripples" in the engine) as a swimmer does: the host gives the field the characters' posed bodies each frame (`WaterRipples.AddBody`), but no mod API gives it a body of the mod's own.

**What.** A postfix on the engine's wake update, `WaterWakes.UpdateWakes()` (internal; a class of the host's own that keeps the host in a field; in older engines the method was `GameHost`'s own, and `EngineHost` finds either; both the Vulkan frame and the Metal loop call it, after it started the field's frame and added the characters) adds each offered hull as one more body through the public `WaterRipples.AddBody`. The framework makes the capsules from its frame callback (host thread) under a lock, only while `WaterContact.Enabled`: per hull afloat within the field's reach of the camera's target, rows along its water line within the field's own limits (a radius under its largest, a length under four of those, both ends near the window; it drops and counts anything else itself). The field's limits on bodies (32 groups, 192 capsules) are shared with the characters; a hull takes 1 to 20.

**Safety.** The host type, the single parameterless `UpdateWakes` on it or on `WaterWakes` (then also that class's one field holding the host), the host's `Gpu` field and that type's `Water` field (a `WaterRenderer`) are looked up by name and checked before patching; Harmony's patch info is checked after. Any mismatch or exception logs `the boats' waves are not available: <reason>` and no hull pushes the water. A fault inside the postfix turns it off for the session (`the hull wakes patch failed and is off`). `the hull wakes patch runs.` is logged on its first call. Display only: nothing in the simulation or the save changes, and with the switch off nothing is made or added.

**Engine integration (proposal).** A host-thread `ModContext.PushWater(capsules)` that queues a body of a mod's own for the frame's wave field through the host's own update, dropped while the switch is off or no field exists. Inert without a mod using it.

## Engineer job

**Code:** `src/VehicleFramework/Vehicles/EngineerRepairs.cs`, installed from `VehicleFrameworkMod.Initialize`; the work is `VehicleRepairs`'.

**Why.** Repairing vehicles should be work of the game's Engineer job, at that job's place in the character's list. The job (task type 125) is run by the production system's list jobs, whose finder (`ConstructionSystem.EngineerPick`) weighs building sites and doors only, and a mod can register a job contributor only for a type of its own (`ChooserRegistry.Jobs`).

**What.** Two patches on `ProductionSystem` (simulation, serial):
- a postfix on `Runnable(World, int slot, CharacterCold, int k)` (private; whether a list job may run now): for an Engineer job the engine cannot run, true while `VehicleRepairs.Wanted` has a vehicle for the character (which notes the character and the tick);
- a prefix on `StartJob(World, int slot, int k)` (private): an Engineer job the framework answered for in that tick starts its repair (`VehicleRepairs.StartJob`: a walk or a stand of the framework's own row as the job's task) and the engine's start is skipped. The engine's own work always comes first: the postfix does nothing when the engine can run the job. Deterministic: the answer reads only the world and the framework's hashed state.

**Safety.** Both methods are looked up by name, parameter types and names and return type before patching; Harmony's patch info is checked after. Any mismatch or exception logs `the engineer job does not repair vehicles: <reason>` and the job is the game's alone (repairs are still ordered from the vehicle's menu). A fault inside either patch turns both off for the session (`the engineer job patch failed and is off`). `the engineer job patch runs.` is logged the first time it lets a job run.

**Observed** (2026-12-04, macOS, the flat ground of a coast save): both patches apply; a squad member given the Engineer job beside a Geep damaged by 35% took up "Repairing vehicle" within a second and mended it whole.

**Engine integration (proposal).** Let a mod add work to a game job type: `ChooserRegistry.JobWork(type, IJobSource)`, a second contributor the chooser asks for a listed job of that type only when the game's own cannot run it. Inert without a mod using it: the stock game's jobs, saves and state hash are unchanged.

## Job labels

**Code:** `src/VehicleFramework/Display/JobLabels.cs`, installed from `VehicleDisplay.Register`.

**Why.** A seat held as a job should read as its seat in the jobs list ("Vehicle seat: Mule, Driver"). The list names a mod's job by its type's registered name alone; the target after it is the game's to find (a building, a rock, a character).

**What.** A postfix on `OrdersPanel.JobRowText(PermaJob)` (private, host thread; the row's text): for a job of the framework's seat type whose site names a vehicle in the snapshot on screen, the text gets that vehicle's name and the seat's. Display only.

**Safety.** The type, the method by its parameter's type and name and its return type are checked before patching; Harmony's patch info is checked after. A mismatch or an exception logs `the seat jobs' rows do not name their seats: <reason>` and the rows read "Vehicle seat". A fault inside the postfix turns it off for the session. The game's own text is always made first.

**Observed** (2026-12-04, macOS): the row read "Vehicle seat: Geep, Driver".

**Engine integration (proposal).** A mod job's own row text: a `Func<PermaJob, string?>` beside the name in `AddJobType`, asked on the host thread for the part after the type's name.
