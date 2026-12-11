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

**Why.** The vehicles' scene holds the foliage (`StaticTiles.IncludeFoliage`). A foliage object with a `navmesh cutter` and no collision file (most trees, many stones) is built there by the engine as a thin eight-sided post up to its object's top. What flies looks down for what stands under it and ahead of it, and a post is too thin for those looks to find: a pilot needs to know where the posts are and how tall, before the scene's tile is built, and for zones nobody placed yet. The engine's foliage (`FoliageWorld`) is not reachable from a mod's context, and its obstacles (`FoliageObstacles`) are internal.

**What.** A postfix on `FoliageWorld.Zone` (public, Meitou.Data) notes, once per zone, the place and the top of each object that has a cutter and no collision (the record's `collision` path empty, `navmesh cutter` positive): its mesh's bounds, read once per mesh (`OgreMeshReader.TryReadBounds`, else the whole file: its stored box or the box round its triangles, as most of the game's rock meshes stop the quick walk), their corners turned and scaled as the instance is placed, the highest over its position (at least 1 unit, as the engine's own post). The same postfix keeps the foliage it ran for, so the pilots can ask it for a zone ahead that nobody placed yet (`FoliagePosts.Scout`, one zone every 15 ticks through the public `Zone`). Nothing of the engine's is changed: its posts, its navmesh carvers and the ragdolls are its own.

**Safety.** `FoliageWorld.Zone(ZoneCoordinate)` returning a `FoliageZone` and `FoliageWorld._install` (the `GameInstall`, for the meshes' files) are looked up by name and checked before patching; Harmony's patch info is checked after. Any mismatch or exception logs `the pilots do not know the foliage's posts: <reason>` and nothing is noted: what flies then goes by the scene alone (it may come too near a thin tree). An object whose mesh is not read is left out; a fault inside the postfix or a scouting turns both off for the session (`the foliage posts patch failed and is off`). `the foliage posts patch runs.` is logged on the first zone noted. Deterministic: the tops come from the game's files and the positions, and a pilot reads only zones it asked about itself, the same in every run.

**Observed** (2026-12-07, macOS): the patch applies and runs with the engine building its own posts. A helicopter sent to land on a tree's foot refused that point for its trunk and came down 20 m off, clear of the next trunk; one flown 10 km to a point among 50 m trees climbed over them (the trees' tops in its trace), refused 23 points for trunks and landed in a clearing, unhurt.

**Engine integration (proposal).** A read-only view of the placed foliage for mods' simulation code: the solid objects of a zone (position, cutter, top, as `FoliageObstacles` already has them with `PostTop`), asked by zone or by a circle, placed on demand. Inert without a mod using it.

## Tyre tracks

**Code:** `src/VehicleFramework/Display/TyreTracks.cs`, installed from `VehicleDisplay.Register`.

**Why.** Wheels on sand should leave tracks, and a walker's feet their prints, in the game's ground trails (the `trails` switch, `docs/render-terrain.md` "Ground trails" in the engine): the host presses the characters' marks into its `TerrainTrailRenderer` each frame, but no mod API presses the ground.

**What.** A postfix on the engine's trail update, `GroundTrails.UpdateTrails()` (internal; a class of the host's own that keeps the host in a field; in older engines the method was `GameHost`'s own, and `EngineHost` finds either; both the Vulkan frame and the Metal loop call it, after the host made or kept the trail renderer) hands the frame's furrows to `GameHost.Gpu.Trails.Stamp` (`TrailStamp`, `TrailKind.Drag`). The framework makes them from its frame callback (host thread) under a lock, only while `TerrainTrails.Enabled`: per new snapshot, per grounded wheel on soft ground (its own ground type's softness: sand 1, ash 0.8, dry flats 0.6, dirt 0.4) above the water, within the renderer's reach of the camera's target, a furrow from its last contact to this one, at most 128 a frame. Waiting furrows are dropped when the host has no trail renderer.

**Safety.** The host type, the single parameterless `UpdateTrails` on it or on `GroundTrails` (then also that class's one field holding the host), the host's `Gpu` field and that type's `Trails` field (a `TerrainTrailRenderer`) are looked up by name and checked before patching; Harmony's patch info is checked after. Any mismatch or exception logs `the vehicles' tyre tracks are not available: <reason>` and nothing is pressed. A fault inside the postfix turns it off for the session (`the tyre tracks patch failed and is off`). `the tyre tracks patch runs.` is logged on its first call. Display only: nothing in the simulation or the save changes.

**Engine integration (proposal).** A host-thread `ModContext.PressGround(stamp)` (or a smaller public record: centre, direction, length, width, depth, kind) that queues a mark through the host's own `Press`, so it takes the engine's checks (the biome layer's `GroundSoftness`, the height over the terrain, the water line, cut rooms) and is dropped while the switch is off. Inert without a mod using it.

## Ash ground

**Code:** `src/VehicleFramework/Vehicles/AshGround.cs`, wrapped round the world's ground types in `VehicleFrameworkMod.Build`. Not a Harmony patch: a read of the engine's internals.

**Why.** The game data's BIOMES records give the Ashlands' floor (and some gravels and cracked layers elsewhere) ground type 9, past the nine `GroundType` has. The engine's ground types for mods (`HostGroundTypes`) answer it with none, which the vehicles took for dirt, so a tyre's ash grip held only on the Ashlands' slopes (type 7, `Snow`).

**What.** Where the engine answers none, the framework asks the engine's ground map (`GroundSurfaces.At`, public, the one the engine's answer reads) for the raw type, and takes 9 as `GroundType.Snow` (ash). The map is reached through `HostGroundTypes`' host and database fields, the host's `Sound` field and its `GroundSurfacesOf`. Game data only: deterministic, the same in every run and on every thread.

**Safety.** The fields and the method are looked up by type and name and checked once; any mismatch logs `the Ashlands count as dirt for the vehicles: <reason>` and the engine's ground types are used as they are. A fault in a lookup turns it off for the session. A world with other ground types (the headless check's, the tests') is not wrapped.

**Engine integration (proposal).** A `GroundType` value for the game's type 9 (named after what the game uses it for), given to mods by `IGroundTypes` like the other nine. Inert for the stock game: nothing in it reads a mod's ground types.

## Route map

**Code:** `src/VehicleFramework/Display/UiPatches.cs`, installed from `VehicleDisplay.Register`; used by `Display/RouteMap.cs`.

**Why.** While a vehicle's way is planned, the framework shows the game's map picture over the screen with the candidate routes drawn on it (pictures turned by the engine's `UiNode.ImageAngle`), and nothing else of the interface. Nothing lets a mod hide the game's interface (the F7 switch).

**What.** A prefix on `AgentChannel.PollControl` (internal, called every frame) remembers the channel object; the map then sets its `InterfaceHidden` field (what F7 toggles) while it shows and puts back the value it had. The map's own node is drawn then as `ShowWithHudHidden` allows.

**Safety.** The method and the field are looked up by name and shape and checked before patching; a mismatch or an exception logs why (`the route map does not hide the interface: ...`) and the interface stays visible under the map. A fault setting the field turns the hiding off. The game's own method always runs unchanged. If the map stops showing for any reason, the next frame puts the interface back.

**Observed** (2026-12-11, macOS, Metal, a plan across the map): the patch applies; the HUD is gone while the map shows, with the map picture and the turned route lines.

**Engine integration (proposal).** A host-thread switch on the mod's context to hide the game's interface while a mod shows a full-screen view of its own, counted per mod so two mods do not fight over it.

## Hull wakes

**Code:** `src/VehicleFramework/Display/HullWakes.cs`, installed from `VehicleDisplay.Register`.

**Why.** A moving hull should raise waves in the game's wave field (the `contactfoam` switch, `docs/render-water.md` "Contact foam, wakes and ripples" in the engine) as a swimmer does: the host gives the field the characters' posed bodies each frame (`WaterRipples.AddBody`), but no mod API gives it a body of the mod's own.

**What.** A postfix on the engine's wake update, `WaterWakes.UpdateWakes()` (internal; a class of the host's own that keeps the host in a field; in older engines the method was `GameHost`'s own, and `EngineHost` finds either; both the Vulkan frame and the Metal loop call it, after it started the field's frame and added the characters) adds each offered hull as one more body through the public `WaterRipples.AddBody`. The framework makes the capsules from its frame callback (host thread) under a lock, only while `WaterContact.Enabled`: per hull afloat within the field's reach of the camera's target, rows along its water line within the field's own limits (a radius under its largest, a length under four of those, both ends near the window; it drops and counts anything else itself). The field's limits on bodies (32 groups, 192 capsules) are shared with the characters; a hull takes 1 to 20.

**Safety.** The host type, the single parameterless `UpdateWakes` on it or on `WaterWakes` (then also that class's one field holding the host), the host's `Gpu` field and that type's `Water` field (a `WaterRenderer`) are looked up by name and checked before patching; Harmony's patch info is checked after. Any mismatch or exception logs `the boats' waves are not available: <reason>` and no hull pushes the water. A fault inside the postfix turns it off for the session (`the hull wakes patch failed and is off`). `the hull wakes patch runs.` is logged on its first call. Display only: nothing in the simulation or the save changes, and with the switch off nothing is made or added.

**Engine integration (proposal).** A host-thread `ModContext.PushWater(capsules)` that queues a body of a mod's own for the frame's wave field through the host's own update, dropped while the switch is off or no field exists. Inert without a mod using it.
