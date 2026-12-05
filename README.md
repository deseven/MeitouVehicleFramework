# Meitou vehicle framework

A Meitou code mod (id `VehicleFramework`): the vehicles, Meitou's own (the original has none). Vehicle mods declare it as a dependency
and register their vehicles with `context.Dependency<VehicleFrameworkMod>(VehicleFrameworkMod.Id).AddVehicle(definition)` in their `Initialize`.
The engine sound ports enginesound (MIT, [notices](mod/THIRD_PARTY_NOTICES.md)).
Code (`src/VehicleFramework/`): `Vehicles/` (the simulation: `VehicleSystem`, a tick system after the animation), `Display/` (drawing, picks, menus, the info window, the
console commands) and `Audio/` (the engine sounds). It is built on the engine's generic mod hooks
([modding](../MeitouClient/docs/modding.md#carriers): carriers, order takers, snapshot extras, mod containers, moving meshes, generated sounds, navmesh
shapes, world objects, windows); its texts are in its own catalogs (`mod/locale/`).

Build: `./build.sh build`. `./build.sh` also installs into `$KENSHI_PATH/mods/VehicleFramework/` and enables the mod in `mods.cfg`;
`./build.sh release` writes a zip to `dist/`. Build the engine first (`meitou`). Defaults and overrides are listed at the top of `build.sh`.

Layout: `src/VehicleFramework/` (code), `mod/` (installed as is: manifest, `VehicleFramework.mod`, translations, notices).

## Definitions

`VehicleDefinition` (public, built by a mod and registered with `VehicleFramework.AddVehicle`): medium (`Ground` on wheels, `Water` on a
`Hull`, `Air` on a rotor, [Flight](#flight)), body box `Size`, `Mass` (kg, empty), `DesignLoad` (kg, [Load](#load)), `CentreOfMass`, `Parts` (meshes drawn with the body), `Wheels` (ground: three or more, one driven;
water: none, optional `Drivetrain` (ground, drawn only, [Drawing](#drawing)), `Seats` (in the order they are taken, each with a `Name` the menus show, the mod's own English; exactly one `Driver`), `Power`, `MaxSteer`, `TopSpeed`, `Braking`, `Drag`, optional `Ground` table, optional `Hull`
(`WaterHull`: `Draft`, `Drag`, `SideDrag`, `TurnRate`, `TurnLengths`, `Wash`, `Class`), optional `Flight` (`FlightDefinition`, an air vehicle's), optional `Impacts` (`CharacterImpacts`: hits on characters, their damage and blame, [Hitting characters](#hitting-characters)), `Boxes` (more solid boxes, [Physics](#physics)), `Ramp` ([Ramp](#ramp)), `Deck` ([Deck](#deck)), optional `Inventory` ([Inventory](#inventory)), optional `Blast` ([Explosion](#explosion)), optional `EngineSound` ([Engine sound](#engine-sound)), optional `Horn` (`HornDefinition`, [Hitting characters](#hitting-characters)), `Exhausts` and optional `Smoke` ([Exhaust](#exhaust)), `Attachments` ([Attachments](#attachments)) and optional `WreckFire` ([Wrecks](#wrecks)). Vehicle space: x across, y up, z forward, origin at
the body box's middle; units are the world's (10 a metre). `Problem()` names what keeps a definition from being built.

## Physics

- A Bepu scene of its own (`VehiclePhysics`): the ragdolls' scene steps in real time ([ragdolls](../MeitouClient/docs/game/ragdolls.md)), vehicles in game time,
  so the two cannot share one. Deterministic, stepped on the serial `SlowWorld` phase, two steps a tick of two solver substeps. Its static
  ground and building tiles are the ragdolls' (`Physics/StaticTiles`, the same `IRagdollEnvironment`). A body whose tiles are not all
  built, whose driver is dormant, or that stood still undriven for 60 ticks (on another vehicle: only while that one is held) is held
  kinematic (its velocity zeroed); one standing on a vehicle that drives off is let go. Tiles are built 64 units
  and a second's travel farther out than the body needs, so a moving body finds them ready: a fresh tile's buildings are read on a worker, and
  a 30 m body crossing into fresh tiles was held dead every few seconds (**Observed**, the example barge at 1.5 m/s).
- The body is its box (a ground vehicle's as a convex hull with its bottom front and rear edges cut at 30 degrees, at most a quarter of the
  length off each end, `VehiclePhysics.Chamfered`: approach and departure angles; a square tail landing first dug its corner in, and the box's
  rear face met the terrain as a wall and stopped the buggy dead from 12 m/s, **Observed**), its definition's `Boxes` (`BodyBox`: a cabin) and,
  with a `Deck`, the deck's fence and a skirt 60 down from its
  bottom (the parked deck's, [Parked deck](#parked-deck)); compound children offset so the body's point is the centre of mass, the inertia
  the main box's. It collides with the tiles and the other vehicles; the skirt touches only the other vehicles (nothing drives under the
  body). The ramp's plate is a kinematic box of its own (`SetPlate`) where it is drawn, moved with the body each tick; the other vehicles
  drive up it and are swept by it. Each body is tagged with its vehicle (`VehicleTag`): a vehicle's body and plate never touch.
- **Contacts** (`VehicleContacts`, engine choice): friction 0.6, a stiff critically damped contact pushing apart at 2 m/s at most; a
  wall-like contact (the first normal under 45 degrees from flat: a building, a rock's flank, another vehicle's side) friction 0.3, its
  spring's damping ratio 0.3 and pushing apart at up to 6 m/s, so a body glances off a wall and rebounds a little from a head-on hit
  (Bepu has no restitution: a soft, under-damped contact gives some of the closing speed back) instead of stopping dead.
  The tiles also hold the foliage (`StaticTiles.IncludeFoliage`), which the ragdolls' leave out as the original's do: the collision of
  rocks and trees with a collision file (the wheels followed the terrain through a flat rock the characters stood on), and an eight-sided
  post 0.3 the width of the navmesh's hole round each tree with only a `navmesh cutter` (most trees: vehicles drove through them; the hole
  spans the crown's low branches, a post that wide stopped vehicles far from the trunk), up to the object's top ([PATCHES.md](PATCHES.md)
  "Foliage posts": the engine's post stands 100 units over any such object, and a stone of that kind was an invisible wall the barge struck
  with its bulwark, **Observed** 2026-12-01; ended at its mesh's top, the wheels ride over it). Paths still go round them as characters' do.
- **Wheels** (`VehicleDynamics`, `VehiclePhysics.Sweep`): the wheel's shape, a cylinder of its radius and its `Width` on its axle (0.7 of the radius when it has none; the
  body's x turned by the steering), swept down the body from a radius above its mount through its travel, against the statics and the other
  vehicles' bodies and plates (not a skirt); what it is already in at the start is passed over. A ray from the mount missed a bump in front of
  the tyre or over the mount, and the hull struck it instead (a buggy could break on a single bump); a sphere caught a deck's fence beside the
  wheel and rolled the vehicle. Met past its travel (a bump over the mount) the wheel rides up into its arch on a bump stop: 8
  times the spring's stiffness on the overshoot, critically damped, at most 3 g on its share of the design mass ([Load](#load)). On another vehicle the ground is metal, the tyre's speeds are measured against that body's
  motion there (it carries the vehicle), and the push goes back into it (none into a kinematic one). Its hit gives a
  spring and damper load along the body's up (natural frequency `Frequency`, damping ratio `Damping`, the design mass shared over the wheels, [Load](#load); the
  damper's speed held within 30 units/s, 3 m/s, and none on the step a wheel lands: a rock's edge met under the tyre jumps its compression
  in one step, and read as a speed it kicked the 40 t barge with 57 g on one wheel and threw it, **Observed** 2026-12-01; the
  spring's free length set so it carries its share at `Rest`, 0.4, of its travel, so a wheel droops that much into a dip before it leaves the
  ground, whatever its stiffness: with the spring's own sag alone, 1.1 units at 1.5 Hz, wheels hung over any dip) and a
  tyre push at the contact: grip across the wheel (half the sideways slip of a step) and drive, rolling resistance and brake along it, each
  within the ground's grip x the tyre's `Grip` x the load, both shrunk together onto that friction circle when they ask for more (the grip
  across served first left a sliding wheel no brake or drive: on slopes and in turns the vehicles slid as on ice). The drive, and a steering
  wheel's brake, take only the grip the cornering leaves (traction control, and anti-lock on the steering wheels; the other wheels' brakes keep
  the shared circle, so a vehicle still holds on a slope): drive and brake ask for more than the grip at low speed and in hard braking, and
  sharing the circle took half the grip from the turn. **Observed** (the example Geep, 600 kg and 37 kW, on sand at 17 m/s, ordered 78°
  off its heading): before, it braked straight on for about 55 m and stalled at about 32° while slow; after, it turned through within about
  32 m and 2 s. The brake holds as static
  friction does: up to `Braking` (0.8 g by default) x the wheel's share of the design mass (a fixed force: a laden vehicle stops later), the force that would hold the wheel still this step, its
  speed along taken out and the slope's pull held (one only against the motion let a stopped vehicle creep down). Drag: `Drag` x speed², and the mass's worth below 4 units under the water level. A wheel is drawn rolling with the ground
  under it, faster while its drive asks for more than the tyre's whole grip (ground x `Grip` x load) could hold: by up to 25 units/s as the excess
  reaches the grip (spinning; drawn only; `WheelView.Spinning`; measured against the push along the wheel, the rolling resistance had every
  driven wheel drawn spinning at any speed, as on ice). A wheel hanging
  free keeps a roll of its own (`WheelState.SpinRate`, drawn only): a driven one follows the throttle toward the top speed's roll at 1.5 a
  second, the brake stops it (6 a second at full brake), any other coasts down at 0.3 a second. The tyre's push is computed from the ground's
  speed under the wheel and the drive power, not from a wheel's own spin: a slip model integrating each wheel's spin needs far shorter steps
  than two a tick.

## Power

Drive force per driven wheel = its share of the power / max(speed, 0.5 m/s), only in the throttle's direction and below `TopSpeed`. A watt
is 100 world units (kg u² / s³). `PowerSource.Engine`: `Watts`. `PowerSource.Manual`: lerp(`ManualWatts`, driver's strength / 100) x
`Efficiency` (defaults 75 to 400 W, a sustained cyclist's), summed over the driver and every other rider of a walking seat
([Walking seats](#walking-seats); `VehicleSystem.Watts`, counted each tick). Slopes need no term of their own: gravity and the load do it. The riders' own
mass is not added to the body.

## Ground

The ground type under each wheel is the original's GroundType (`Meitou.Data.World.GroundType`, Sand .. Dirt; **Verified**, docs/audio.md
"Surface"): the terrain's from the biome and overlay maps, a building floor's from its building's `exterior material`, or its `interior
material` when the contact lies within 4 units of an interior's navmesh face; Water below the water level; Dirt while the maps load or for
an unknown floor. The host answers (the engine's `IGroundTypes`, `HostGroundTypes`: `GroundSurfaces` and the locked `BuildingFloors`); a
headless world uses `PlainGround` (Dirt, Concrete). A wheel on the terrain where the overlay leaves the biome's base layer takes the biome's
`slope type` once the terrain is steep enough for its slope layer to be half drawn (1 − the normal's up at least `slope min 1` + half `slope
fade 1`, each x 0.01, [terrain](../MeitouClient/docs/formats/terrain.md#biomes-fields-and-shader-parameters)); the footsteps keep the original's base type.
`GroundResponse` maps each type to rolling resistance and grip (a definition's `Ground` replaces the table: a mod's tyres); the defaults are
engine choices (road tyres; the original's Mud and Snow are
mostly dry: its biomes type cracked mud flats, tar flats and gritty mud rock as Mud and ash as Snow):

| Type | Rolling | Grip |
|---|---|---|
| Sand | 0.16 | 0.58 |
| Grass | 0.06 | 0.75 |
| Concrete | 0.015 | 1.0 |
| Wood | 0.02 | 0.85 |
| Metal | 0.015 | 0.8 |
| Water (shallow) | 0.15 | 0.4 |
| Mud | 0.08 | 0.65 |
| Snow | 0.08 | 0.5 |
| Dirt | 0.04 | 0.8 |

## Driving

`VehicleDriver`, each tick for a vehicle with a driver and a goal:
- The path is the vehicle's plan ([Planning](#planning); a water vehicle's from the water grid, [Water](#water)).
- A path point is passed once the vehicle is past the line across its way in, or its body is over it (the first point within the
  body's radius, or once past it along the first leg). The aim is the point `max(length, 0.8 x speed)` along the path; the steering
  is pure pursuit's atan(2 L sin a / d) (L the wheelbase).
- **A new goal** stops the vehicle while its plan is worked out. Direct control (below) asks for none.
- **Direct control** (engine choice, `VehicleDriver.Direct`; ground and water): move orders less than 0.5 s apart
  (`VehicleRoute.SteerGap`: the right button held and dragged; whether the order before still stands or not) make the driver go
  straight at the point, whatever lies between, turning toward it: no path, no plan asked, no arrival, no stuck handling (its
  crashes apply). The speed is by how far the point is from the body's footprint: within 1 m the brakes, a full stop; from 10 m on
  the full speed; in between the share of the way from 1 to 10 m. The full speed is `TopSpeed`, no more than the turn allows (the
  corner speed, 35 units/s while it turns round to a point behind) and the speed mode's cap. A point behind (past a right angle off
  the nose, until it is within 80 degrees again) no farther than 10 m is backed up to, the rear turned toward it, at no more than
  30 units/s (a hull: half its top speed); a farther one is turned round to going ahead. A column's followers keep following their
  leader. While it lasts the driver stays in its seat however slow the vehicle is: no fight or job takes it out (`VehicleExits.MayLeave`); only the player's own order to it does. 0.5 s after the last order (the button let go): a last point within 10 m of the body ends the move where the vehicle is
  (it brakes); a farther one is driven to as any order's, its way planned from where the vehicle is.
  **Observed** (2026-12-05, a Geep over the channel, an order every 0.3 s): backed up to a point 7 m behind and stopped when the
  orders ended; drove to a point 5 m ahead and stood 1 m short of it; turned round for one 60 m behind and, let go, planned its way
  there. Before, an order to a point close behind ended at once (`Near`), the next one was no second order, and it never moved.
- Speed: the least of `TopSpeed`, the corner speed (sideways pull 0.5 g on the steered arc), what the path has ahead (`Anticipated`) and
  the stopping speed sqrt(2 a x distance left) + 5, a half the brakes less the slope's pull downhill (at least a fifth of the brakes).
  What the path has ahead, reached by braking on half the brakes from here: each stretch's ground, `TopSpeed` over the root of its cost
  (30 degrees of slope: about a third; close past a wall: a half), and each bend of more than 0.1 rad, the speed the pursuit takes it at
  with 0.5 g sideways (a right angle: about 12 km/h for a 4.4 m car). Before, the driver braked for a bend only once it steered into it.
  Throttle 1/20 and brake 1/6 per unit/s off the wanted speed; from 5 under it on, downhill, the brake also holds the slope's pull.
  Rolling the other way than it wants, it brakes (the engine's pull, power over speed, is weak at speed); backing up and getting unstuck
  likewise keep to 30 units/s.
- The goal is reached once it lies within the body's footprint grown by 4 units, or, for a path that ends short of it (a boat's goal on land,
  a car's in a rock), once the last point is within half the body's length + 4; the brakes then hold.
- An aim more than ~110° off the nose with the goal within 4 body lengths is backed up to (pursuit of the rear, steering mirrored) until it
  is within ~60° of the nose; a farther one is reached by a loop at full lock at 35 units/s or less.
- Standing though it wants to go, it opens the throttle further the longer it stands (full after 2 s); the speed for a turn is
  counted for no more than the wheels' lock.
- **Stuck** (throttle over half, under 3 units/s for 2.5 s, or for 1 s while the body touches something): the ground at the end it pushed with
  is closed for its searches for 30 s (a disc of its half width + 6), it backs 2 s the other way (at most 30 units/s, the nose swung toward
  the aim on odd tries and away on even ones), and a near search leads round the spot back onto its path. After 4 tries within 30 m of
  each other the order is given up ([Failed orders](#failed-orders)).
- **Ground not ready:** the physics ground is made ready round the vehicle and along where it heads. Held for ground still missing in
  mid drive, it keeps its motion for up to 3 s and goes on as it went; its riders stay in.

### Planning

Engine choice. A ground vehicle's whole way is worked out before it sets off, and then only followed (`RoutePlanner`, on workers; the
vehicle stands and waits, a second or so for a few kilometres, about ten seconds for ten):
- **Where it ends** (`GoalFit`): the goal as given when the vehicle (its whole convoy) fits there on even, open, dry ground it can
  stand on, else the nearest such spot within 320 m. A goal set on the map lands on a mountain top or in a rock as often as not.
  Whether the spot can be reached is the plan's to find out.
- **The way across the world** (`TripPaths`): A* over the terrain in 20 m cells, as far as it takes, from a decimated copy of the
  heightmap (72 units a sample, read once). A cell costs more the more of it is steeper than the vehicle drives up and on ground it
  bogs down on, less on a road (`RoadCells`: the level's roads, ground off them x1.6), is closed where most of it is cliff or deep
  water, and is not entered where the ground rises into it more than the vehicle climbs.
- **Stages** of 1.5 km along that way, each a far search (`CoarsePaths`, 5 m cells, checked against the fine map) driven ahead with
  the near search (`FarCheck`: `GroundPaths` toward the point 60 m on, 25 m of its answer taken, and again from there, each search
  starting with a turn the vehicle can make). What it gets through is the path; where it makes no headway the far search goes round,
  and where a stage ends short another way across the world is looked for round that spot and driven on from where it leaves the
  last one (60 m before, along what is driven): what is driven up to there stays.
- **Candidates:** up to six ways across the world, each over ground the earlier ones did not take, are driven ahead at once, each until it ends by itself: no time limit. Once
  three reach the goal, or one does and the plan has taken 30 s, or all have ended, the one with the least driving time, counted as
  the driver counts its speed and weighted by its share of hard ground, is taken.
- **Given up:** a candidate after 10 of its ways ended nowhere (the way across the world is closed 45 m round the spot ahead of
  each, twice as far each time it stops near there again, so it backs out of a pocket), the plan when all are or when no candidate
  got any farther for 60 s.
- **The path** is then straightened: points within 0.5 m of the line between their neighbours go, and stretches are replaced by one
  line wherever the body with its room passes over ground no worse and no steeper (`RoutePlanner.Pull`).
- No way to the goal ends the order before the vehicle moves ([Failed orders](#failed-orders)).

**What a vehicle can do** (`ClimbLimits`): the steepest ground it drives up, by ground type, from its own tyres as the physics counts
them (the load moved to the rear on a grade, the driven wheels' grip against the grade and every wheel's rolling resistance), its
power against its mass as loaded, and 85 % of that; a convoy's is its weakest member's. A rear-drive car holds about 16 degrees on
sand and 3 in shallow water, the same with all wheels driven about 22. Ground rising more than that the way a search goes is closed
that way; ground steeper than that whichever way costs 8 times more (a vehicle there cannot turn back); a ground type it holds
under 10 degrees on costs up to 12 times more (it bogs down).

**The ground's costs** (`GroundMap`, 1 m cells in blocks of 16 x 16, kept; dropped when the buildings change): a cell is closed where
the terrain is steeper than 30 degrees, a ridge would lift the wheels off it, the water is deeper than 1.2 m, or a face of the
buildings' or the foliage's collision stands in the band 0.4..2.5 m above its ground. Open ground costs 1 up to 15 degrees, rising to
30 at 30; a crest or dip by the speed it may be crossed at; water 2, and 6 past 0.5 m. The near search (`GroundPaths`, a 128 x 128
window) keeps the body's half width + 1.2 m off closed cells, costs more up to 4 m farther out, and cuts its cells' way down to the
corners a straight line cannot skip.

**What the workers read:** the terrain's ground types from the host a 3.7 km square at a time (`GroundKinds`; read ahead round a
driven vehicle), the collision in patches of 128 m, three askers at a time (`CollisionPatches`: the host keeps 24 zones' collision and
reads a dropped one again), kept while plans are in the works.

**Following:** the driver follows the path as it is (pure pursuit). More than 8 m off it (and 0.3 s of its speed), or after backing
off something, one near search leads to the path's point 50 m on and into the rest of it (`VehiclePaths.Rejoin`); the path past that
point never changes. A column's followers close up on the one ahead with near searches of their own, as before.

**On screen** (`RouteMap`, PATCHES.md "Route map"): a plan that takes longer than 0.6 s shows the game's map picture, the part the
candidates cross, at 80 % of the screen's height over everything, the interface hidden: a faint line where a search across the world
reaches, the ground being read lit, each candidate one smooth curve, grey as it is driven ahead, yellow once it reaches the goal, red when it fails (and the stretch
a candidate leaves behind where it ended nowhere stays red), and at the end the one taken green and thicker while the map fades out
over a second. The curve shows where the way goes, not its every turn. While the map shows a plan in the works the game is paused (`ModInterface.HoldPause`: the world does not go on round the waiting vehicle, and the player's speed is put back after). Esc while the map shows a plan in the works calls it off: the
searches stop, the map goes and the vehicle's order (its convoy's) ends.

### Failed orders

An order ends, and the player is told so ("... found no way on and stopped.", "... got stuck and stopped."), when no plan
reaches the goal (before the vehicle moves), when it got stuck 5 times within 30 m, when 4 searches in a row found no way back onto
its path, or after 90 s without getting 50 m farther along it (`RouteFailure`). A message about the driving names the driver with
the vehicle ("Beep (on Mule) got stuck and stopped.", `VehicleSystem.Who`), in a convoy's and a flight's texts too; one about the
vehicle itself (broken, destroyed, too heavy to take off, its ramp) names the vehicle.

**Thrown off** (`VehicleSystem.Lost`): when somebody is thrown from a vehicle on its way (out of an open seat in a rollover or a
crash, off their feet on its deck by a tilt or a crash) the order ends, its column's too, and an air vehicle hovers where it is:
"... was thrown from ...: it stopped.", "The convoy stopped: ... was thrown from ...". Not for a rider shot down or killed in its seat
(the game says so itself), nor one already down on the deck. **Observed** (2026-12-04, a driven Rat rolled by `vehicle tip`): its
driver thrown, the goal dropped, the message shown.

### Debugging

Off unless asked for:
- `VEHICLE_ROUTE_TRACE=<file>` (environment) writes a log of every plan (its candidates, each one's stages, where its time went and
  why one failed, with the far and the fine map round the spot), every 2 s what holds a driver's speed back (bend, steering, ground,
  stop, cap), each stuck event with the body's pitch, the ground under the wheels and its climb limits, each rejoin, each time a body
  is held and why, a vehicle that shuffles ahead and back with what its driver sees, and why an order was given up (`RouteTrace`).
- With the trace on, each water search writes its ends, the depth and clearance asked for, its points and its time (`water-path`).
- With the trace on, the hulls are pictured once a second while any has a goal (`hulls`: each one's place, heading, size, speed, the
  point it steers for, its turn off its way, its cap, how it comes to its place in its column and that place), a column of hulls
  says where it stands every 5 s (`column head`), and two hulls coming to touch write a `bump` line with a picture at once.
  `tools/hullplot.py <trace> <out dir> [--bumps [n]] [--at HH:MM:SS ...] [--every s] [--trail s]` draws them from above (PNG through
  macOS Quick Look or ImageMagick, else SVG): each hull's rectangle, name, speed and cap, a line to the point it steers for, a dashed
  line to its place, its track; red the two that bumped. Look at these before guessing why hulls collide.
- With the trace on, an air vehicle off the ground writes a `flight` line every 10 ticks: its phase, place, height over what lies
  under it, velocity, what its pilot asks (velocity, rise), lift, lean, heading, station, landing spot and health. Also the ground under it, the height it is asked to hold (`floor`),
  the tallest thing in mind (`tall`), the trees round it (`trees=mean/tallest`), in a wedge its place (`slot`) or its pace
  (`lead`), and `avoid`; a `flight-seen` line for each thing its looks meet. `tools/flightplot.py <trace> <out dir> [--from tick]
  [--to tick] [--around tick [--span ticks]] [--name file]` draws a flight in two views: from above (tracks, rotors' sweeps, what
  was met) and from the side along the leg (each one's height, the height asked, the ground, the trees, what was met as sticks up
  to their tops; a red star where one lost health, a cross where it began to fall). Look at the side view before guessing why
  one climbed, slowed or hit something.
- `VEHICLE_PLAN_CANDIDATES`, `VEHICLE_PLAN_DRIVING` (environment): how many candidates a plan has and how many are driven ahead at
  once (6 and 6).
- `vehicle ground <vehicle> [cells]` and `vehicle far <vehicle> [cells]` print the fine and the far map round a vehicle
  ([Agent commands](#agent-commands)).

## Seats

A rider has the framework's `VehicleSeat` (vehicle, seat) as its mod state (`CharacterCold.Riding`), the engine's hold of its vehicle's carrier
id (`CharacterCold.ModHold`, published as `CharacterSnapshot.Riding`) and the seat's clip (`ModClip`). Each tick after the step it
is put at the seat's point (where its feet go) facing the vehicle's way, drawn there (not lowered to a water bed as a swimmer is), with no velocity; movement holds it still and separation skips its own push (others still keep clear of
it); the animation holds the seat's `Clip` (default `sitting chair`). Its water state is cleared as it is seated (and a deck passenger's as it is taken aboard): the engine finds it in the character's own movement step, which a held one skips, so whoever swam to a boat sat in the swimming idle clip (**Observed** 2026-12-03, fixed). Seating stops its orders and gives it a lasting id (the save names
riders by it). It gets out at its seat's `Exit` (the vehicle's space; the example barge's driver steps out onto the deck beside the cabin,
a deck passenger then while the deck is closed) when it has one, else beside the body on its seat's `Side`, else the other side, the front
or the back, at the first spot it can stand on. The spot is looked for at the body's own height, then at the height of
what it stands on (a helicopter on a roof: its origin is too far over the floor to step down from). The rider of a vehicle standing on another's deck gets out onto that deck, at the first of those spots over it (`VehicleRiders.OnDeck`; a closed deck is in no navmesh, and looked for there the rider was put on the ground under the carrier; **Observed** 2026-12-04: out of a Mule on the Dugong's closed deck, at the deck's height and aboard at once). A rider leaves when it is gone, dead, down, carried, in a fight, called by another job of its list ([Seat jobs](#seat-jobs)), or its vehicle is removed.
A seat is held (`SeatDefinition.Secured`, the default: a cabin or belts) or open (a buggy's). The rider of an open seat is thrown out once the
vehicle rolls past its side (its up below the horizon, `VehicleRiders.Upturned`): beside the body at the seat's height (not under the ground),
on the seat's side, else the other side, the front or the back, the first over ground it could stand on (ragdolls meet no foliage, as the
original's: one thrown into a rock or a tree's hole got up stuck in it), down for `CrashDefinition.ThrownSeconds` (5), its ragdoll flung on at the body's motion there plus 15 units/s out from the
body and 10 up (`VehicleSystem.Roll`); a hard jolt may throw it too ([Crashes](#crashes)). Every other rider of a vehicle that breaks or lies
overturned (its up under 0.5, the Recover row's limit; `VehicleRiders.Usable`) stays seated while it still slides or tumbles and gets out once it
is under the exit speed (0.5 m/s; it stepped out of a rolling vehicle on its feet at once before), engine choices, and nobody boards one until it is
repaired or recovered: its menu offers no seats, a board order is refused with a message, and
one walking to a seat gives up. A driver getting out or moving to another seat
drops the vehicle's goal (it brakes to a stop).
- **Getting out** (`VehicleExits`, engine choice): nobody gets out of a vehicle going faster than 0.5 m/s over the ground, and for 5 s after
  sitting down only the player's order gets a rider out: one getting in to flee is not pulled out by the fight it flees, and one still slow
  after 5 s (blocked in) gets out to fight. A rider in a fight stays seated until it may get out. A player's order that would get a rider out
  (a leave order too) is held only while the vehicle is too fast: then the rider gets out and the order is given again at the next tick. An order to the driver also drops the vehicle's
  goal, so it brakes. A newer order to the rider replaces its held one; held exits and seating times are not saved (a restored rider sits down
  again on load). A rider gone, dead, down or carried off still leaves at once, and so do all riders of a removed vehicle.

### Walking seats

A seat with `Walks` is one whose rider walks along on the ground instead of sitting: who pushes a hand cart by its bar, each of a
team pulling a carriage. A vehicle may have several, its driver's among them or not. The vehicle is
an ordinary one in everything (its own physics, steering, turning circle, planner and orders; with `PowerSource.Manual` its walker's
strength drives it): the seat only changes how its rider is kept.
- Its point is where the walker stands, in the vehicle's space; the walk to it goes there. Its row in the menu is the seat's own
  `Name` alone (the mod's text: "Push", "Pull: front left"), and Exit vehicle reads Let go for those who walk.
- The walker is held as any rider is (no movement of its own, its orders the vehicle's), but with no clip: each tick it is put on the
  ground under the seat's point, upright, facing the vehicle's way, with the vehicle's speed over the ground, and the game's own gait
  plays for that speed (walk, jog, run). It lets go where it stands, by the rules of getting out.
- It is put there before the tick's animation (`VehicleWalkers`, a system of its own ahead of the animation, in its parallel step: each
  partition's walkers, from the vehicles as their last step left them), not after the physics as the seated are: the animation plays
  a gait for the way a character moved in the tick, and to it one put there afterwards stands still. So a walker is a tick behind
  the body.
- **Who drives:** with a driver who walks, every walking seat drives (`VehicleDefinition.Drives`): a move or stop order to any of a
  team is the vehicle's, the others (and who sits) stay as they are, and it keeps its goal while one of them is left
  (`Vehicle.Driver`: the driver's seat's rider, else the first other walker). An order to somebody seated alone still gets that one out.
- **Pace:** the vehicle's speed is capped each tick at the slowest of its walkers' running speeds now: the game's own
  calculated one (`CharacterHot.MaxSpeed`: athletics, the weight carried, injuries, sneaking, water), not the athletics skill alone
  (`VehicleConvoys.Step`), under the definition's `TopSpeed` (give it one no walker reaches)
  and the speed mode's cap. The info window shows no top speed for a vehicle whose driver walks.
- **Power:** with `PowerSource.Manual` every walker works, each by its own strength, on top of the driver ([Power](#power)): the
  sum is the vehicle's power (`Vehicle.Watts`, the info window's Power row in kW and hp, 0 with nobody at it). How fast it gets
  going, what it hauls up a slope and through sand.
- It is not the vehicle's load, and it has no turret. Its arms are not posed yet: each vehicle will need its own pose or animation.

**Observed** 2026-12-04 (MadBeep's Cart, the `air` save's flat ground): taken by `vehicle board`, sent 16 m and back through a U-turn
(a real arc, about 4 m across in its tracks), 41 units/s on the way, the pusher behind its bar in `walk` then `jog` layers and idle
at the end; Let go waits for it to stop and leaves the pusher where it stands. MadBeep's Rickshaw there: two pullers in its
front row and a passenger on its seat, driven 15 m through a curve (two tracks only: its undrawn front wheels leave none); in the
user's `rickshaw` save, four pullers and a passenger: a move order to the back right one alone, then to two others at once, drove it
with everybody in place. Left on a steep dune without a pusher it rolled off
down it.

### Seat jobs

Engine choice (`VehicleSeatJobs`, `SeatJobOrder`): a seat can be a character's job. With Shift held the vehicle's menu (and its
riders') has one row per seat, taken or not ("Job: Driver"), and nothing else; choosing one gives the first selected character of
the player's that seat as a job of its list, a job of the framework's own type ("Vehicle seat", [mod jobs](../MeitouClient/docs/modding.md)),
in the place of a seat job it had (one per character), and takes it from whoever held that seat. The agent's `vehicle job <vehicle> <seat>`.
- The game's chooser runs it as any job, by its place in the list, while the jobs switch is on: in its seat the job runs (so the jobs
  under it wait, as under any job that always has work); out of it, it can run when the seat is free, the vehicle usable and within the
  game's job range (650 m), and the character walks to the seat's side and sits (moves over at once inside the vehicle; a walk that
  did not get there is tried again after 3 s).
- A fight gets its holder out as it does any rider (not at speed, not a gunner); so does a job higher in its list that can run: a
  rider whose task is another list job's leaves once it may (`VehicleSystem.CheckRiders`). When that is over the seat job runs
  again and it comes back. An order comes first as for any job: Exit vehicle on its holder is undone at once while the job is on.
- The jobs list names the seat ("Vehicle seat: Geep, Driver") through a Harmony patch ([PATCHES.md](PATCHES.md) "Job labels"); the HUD's
  Goal line reads "Vehicle seat" on the walk.
- Saved: the game keeps the job in its list; the framework keeps each seat's holder with the vehicle ([Saving](#saving)) and names the
  job's seat again after a load (vehicle ids are not kept across saves). A job whose vehicle is gone stays in the list and never runs.

**Observed** (2026-12-04, the `air` save's flat ground): given the Geep's driver's seat by `vehicle job`, a squad member 4 m off
walked over and sat down, and was back in the seat a second after Exit vehicle; the jobs list read "Vehicle seat: Geep, Driver".
Not looked at: a fight, a higher job calling the holder out, a load.

## Orders

Each tick's commands pass `VehicleSystem.TakeOrders` after the getting-up skip, in the tick and in the paused step
(`World.RidersOrders`):
- a `MoveOrder` to a driver becomes its vehicle's goal and goes no further for it; `StopCommand` stops the vehicle; a passenger the same move
  or stop names with its driver stays seated;
- any other order to a rider gets it out first, then it carries the order out (a passenger's own move: it gets out and walks); at speed
  it waits for the vehicle to slow down ([Seats](#seats));
- `BoardOrder` (Getting in): each character walks to the seat side of a free seat, in the seats' order, the first to the order's `Seat` when it
  is free, and sits once within the footprint radius + 12; a walk that ends elsewhere or is replaced by another order is dropped. A character
  already in the vehicle moves to `Seat` at once (`VehicleRiders.Switch`); one in another vehicle gets out first;
- `LeaveVehicleOrder` (Getting out) only gets its riders out (at speed once the vehicle slows down).

### Convoys

Engine choice (`VehicleConvoys`), serial. The vehicles one move order sends make a convoy of their own (`Vehicle.Convoy`, a new number per
order, one vehicle included; not saved).
- **Places:** several vehicles go each to its own place of a grid round the target, ceil(sqrt(n)) columns, facing the way from their middle to
  the target: the widest body + 40 apart sideways, the longest + 50 apart in rows behind the target. The vehicles nearest the target along
  that way take the front row, each row's places left to right in the order they stand. One vehicle: the target itself.
- **Speed modes:** a player's driver keeps to its HUD speed mode (`SpeedMode`): walk caps the vehicle at the driver's walk speed, run at
  half its `TopSpeed` times the mean grip of the ground its wheels last met ([Ground](#ground); concrete 1, sand 0.55; a boat's: half; the
  engine's character run cap, 55 units/s, held every vehicle to 20 km/h), free not at all. Group: its convoy's slowest `TopSpeed`; a vehicle with less way left (`VehicleDriver.Remaining`)
  than the convoy's hindmost by more than 150 units keeps to the hindmost's ground speed less 0.25/s per unit past that, 5 units/s at least.
  Another order's vehicles are not in the convoy and keep their own mode.
- **Keeping behind:** a driver keeps behind another vehicle of its convoy on its way (not a parked one, without a goal and under 2 units/s):
  one ahead of its body within 3 s of its speed past its length, within both bodies' half widths + 10 of its middle line. It goes no faster
  than that one's speed along its way plus half the gap past 25 units. Two on each other's way (meeting, crossing): the lower id goes first.

### Columns

Engine choice (`VehicleColumns`). The vehicles of one move order whose player drivers keep **group speed** drive as a column when they are
at least two of one medium and start 150 m or more from the target; in any other speed mode each drives for itself. Not saved.
- **The leader** is the vehicle nearest the target. It drives as any vehicle does and leaves a trail (a point every 1.5 m: its speed
  limit for the ground and the bends there, and how far the ground is open to each side).
- **The followers** drive along the trail without searches of their own, in the order they stood. Each keeps to one side of it (the first
  to the right, the next to the left, and so on) as far as the ground beside the trail is open, up to a lane of its half width + 1.5 m +
  the leader's half width: two abreast on open ground, one behind the other where it narrows. The width changes by half a lane a second.
- **Spacing:** a follower's place is `rank x (longest body + 30 + headway x leader's speed)` behind the leader along the trail, the
  headway 0.45..0.75 s by vehicle; rank is its number in the column, or half of it where the column drives two abreast. Its cap is the
  leader's speed + 0.35..0.6 /s (by vehicle) of how far behind its place it is, no more than what keeps a body's gap behind each
  follower ahead of it on its side, and no more than 1.15 times the leader's limit on the stretch ahead. So each closes up in its own
  time (before, all kept to one cap and sped up and slowed down as one).
- **The leader** keeps to 0.85 of the slowest member's `TopSpeed`, less 0.3 /s per unit a follower is more than 12 m behind its place
  (8 units/s at least): it waits for the others at the start and after a hold-up.
- A follower more than 6 m off the trail, or for 8 s after getting stuck, finds its own way to the trail 30 m ahead of it (a near search).
- Within 90 m of the target the column parts and each drives to its own place.
- A member sent elsewhere, without its driver or out of group speed leaves the column; when the leader does, the next one leads on a new
  trail.
- **A member that gets stuck, finds no way or breaks ends the order for the whole column** (while it drives, and after it parted until
  the last member arrives): "The convoy stopped: ... got stuck." Nobody is left behind.
- Water vehicles make a column of their own (**at sea**, `VehicleColumns.Sail`, engine choice): one column and its flankers. They
  share the leader's planned route and one formation, measured back along the route from its head; none follows another's wake:
  - **Classes:** a hull's definition says what it is in a convoy (`WaterHull.Class`: `Small` by default, `Medium`, `Large`,
    `Carrier`: one the convoy is there to bring across), whatever its size. How well armed it is: the number of its turret seats,
    manned or not (what it can do does not change from one order to the next).
  - **Order:** the leader is the hull with the most turrets among the large ones, else among the medium ones, the small ones, the
    carriers. Behind it the carriers and the hulls without a turret, then the medium and large ones with turrets; within each group
    as they lie along the route, the foremost first. The small ones with turrets are not in the column: they flank its rows after
    the leader's, one to the left and one to the right of each: the carriers' rows first, the heaviest carrier's first, then the
    others in their order; to each row the two nearest along the route, each on the side it lies on where it can. Those left over
    sail two abreast astern. With no medium or large hull with turrets to close the column, the hindmost small one does.
  - **Distances:** 30 m of water between two hulls of the column; a flanker 10 m + half the width of the column's widest hull off
    the side of the hull it flanks (it clears the widest one too when that is the next or the one before). They sway: each hull's
    distance to the one ahead and each flanker's to its hull by up to 15 %, each its own way (two slow waves of its own periods,
    60..120 s and 25..50 s), so the formation breathes. The slowest hull does not sway: the others keep their places by it and
    would all sway as one.
  - **Setting off, one at a time** (`SetOff`): the leader at once, at its own speed until it is the foremost of them all along the
    route, then at half the slowest member's speed (`HullDynamics.Attainable`): a hull has not joined the column until it is in
    its place, and until then it makes what speed it has.
    Each next hull of the column sets off once the one before it is under way and ahead of it along the route with 6 m of water
    between them (it has passed it, or lay ahead of it from the start), and follows slowly until its place has opened up behind
    that one: they leave the others in the column's order and nobody passes anybody. The flankers set off once all of the column is under way and their place has come up to within 6 m of
    them: one that lies ahead waits for it, one that lies behind sets off at once. A hull whose turn has not come lies still and is
    closed water for the others' searches (the leader's way is searched round them); the others lie still only while the leader's
    way is searched.
  - **Keeping its place:** a hull under way goes the formation's speed (its head's, smoothed over 2 s), faster or slower by
    0.12 /s of how far it is off its place: behind it, no faster than it stops for its place again at 0.2 m/s² (far behind, all
    the speed it has); ahead of it, 6 units/s slower at most and half the formation's speed at least; along
    the route off to its side. Its line slides sideways toward its lane at 0.3 of its speed: it does not turn across. Farther off
    its line than half its width + 12 m (until within 5 m), or for 8 s after backing off something, it searches a way of its own
    (`WaterPaths`, its own draught and width) to a point of its line ahead of its place. A flanker keeps its place by where the
    hull it flanks sails, not by where that one should; more than its length + 15 m behind its place it comes up in an outer lane
    at the formation's side and comes in when abreast; on the wrong side of its hull it takes that side when free, changes places
    with its fellow when both are wrong, and else waits for the formation to pass and crosses astern of it.
  - **Formed:** once every member has been within 8 m of its place on its line, the head of the formation is where the slowest
    member is, which sails as fast as it goes: the fleet goes as fast as it can together and nobody's speed swings. It eases off
    while a hull is behind its place by more than 6 m past what its own speed makes up in 10 s (down to half at 40 m more, then on
    down from 100 m, stopped from 150 m; 5 % a second). Once it has waited 120 s the one behind is stuck: the convoy stops with
    the player's message.
  - **Narrows:** how far the water is deep enough for every member to each side of the route is looked at every 4 m of it (the
    terrain at every heightmap sample, the deepest hull as loaded). A flanker without the water for its side over the stretch
    ahead tucks in astern of the hull it flanks and the rows behind lie that much farther back; with the water there again it
    comes out. No path lies nearer the shore than the water lets it.
  - **Arriving:** over the last 150 m before the head is at the route's end the column closes up, to 15 m of water between two
    hulls; each hull comes in to its last place slowly (braking at 0.2 m/s²) and stops there: they lie in their formation.
  - **A member that cannot go on stops the convoy,** as on the ground: stuck too often, no way found, broken, left behind (above),
    or run aground on the way ("The convoy stopped: ... ran aground."; a hull that beaches ends its move so only alone, or within
    15 m of the convoy's end).
  - **Steered by hand** (the leader's helm): the route is a line ahead of the leader, the head is the leader itself and all are
    under way at once; when it lets go and stops, the others stop where they are.
  - Hulls keep clear of one another as any do ([Water](#water), keeping clear); two of one column on their lines only when about
    to touch, and then only the one that keeps clear acts: one not in its place yet of one that is, a flanker of the column's
    hulls, else the one whose place is behind.
  - **Observed** (2026-12-03, the `marine` save's six hulls): the Dogfish led, then the Goby, the Pelican and the Dugong, a Cod
    astern and the other on the Dugong's flank. Sent across the map, all were in their places after about two minutes and went on
    at 25.2 units/s (the Dugong's own speed), no bump. A 3 km trip the other way (the Pelican and the Dugong lay behind the
    others) took about two and a half minutes to form and ended with all six stopped in formation at the goal, no bump. Not looked at: narrows, a leader boxed in by the others at the start, the
    convoy stopping for a member aground or left behind, a leader steered by hand.

### Deck lanes

Engine choice (`VehicleDeckRoutes`, `VehicleRoute.Final`/`Forced`): a ground vehicle without a deck of its own drives onto and off an open deck
(ramp fully down) straight, never turning on it.
- **Lanes:** straight lines along the ramp's way through the opening (the deck's and the ramp's widths both, less the body's half width + 4
  each side), as many as fit at the body's width + 12 apart, spread evenly.
- **Entering** (the goal within 30 of an open deck's height over its rectangle): the lane nearest the goal's x with room, a lane another vehicle
  is going into taken only when no other has room; the place is kept with the order (`VehicleRoute.Lane`). Its place is the goal's
  depth, kept 15 past the hinge and short of the deck's end, a body box standing in the lane and any vehicle already on the deck in it (its
  footprint circle) or the place another is going to in it, 15 clear. The vehicle drives as usual to the lane's lead-in point, 60 past the
  plate's free edge plus 2.5 body lengths, waits there while another vehicle goes to a deeper place of its lane, then crawls (25 units/s)
  along the line onto its place: nose first, tail first when it got there facing away. No lane with room: it drives to the goal as usual.
- **Leaving** (standing on an open deck, the goal off it): it crawls along its own line (kept in the opening) until its middle is 20 plus its
  half length past the plate's free edge: forward when it faces the ramp's way out, else backing. Then it goes on as usual.
- A straight leg is driven the way it is given (the backing rule does not choose) and ends once the body's middle is within 4 of the line
  across its end. The order's goal is kept while the stages run, and each stage is planned when the last ends; a new order, a stop or a
  dropped goal drops them.
**Observed** (the example barge parked with its ramp down, a buggy 40 m to its side): sent to the deck's middle, the buggy drove to the
lead-in point, overshot it facing away, backed straight up the lane and stopped at the deck's middle; sent off again, it drove out forward
along its line and on to the goal. Two buggies sent together took two lanes and both backed in; one stuck once at the ramp's foot, backed
off and went in on its second try.

## Fights

Riders fight by the game's own rules; only getting out is held ([Seats](#seats)). A rider whose own fight starts stays seated while the vehicle
goes faster than 0.5 m/s and during its 5 s boarding grace, then gets out and fights; the player's attack order only waits for the speed. So a vehicle driving away from a fight keeps its riders,
one stopped or blocked in loses them to it, and a squad that gets in to flee has 5 s to get going. A turret seat's gunner stays: it fights
with the gun ([Turret seats](#turret-seats)).

## Ramp

A definition's `Ramp` (`RampDefinition`, engine choice) is a plate hinged along x at `Hinge` (the deck's back edge), `Width` wide and `Length`
long, upright at `Raised` (π/2) behind the deck or sloping down backwards at `Lowered` (0.5 rad), moving between them in `Seconds` (4, its gate's and slide's included)
(`VehicleRamps`; `Vehicle.RampLowered`, 0 up to 1 down). With `AtFront` it is a bow ramp: hinged at the deck's front edge and turned round
(`Pose` turns it a half turn about up after its tilt; `Out` is the way it lies along z), the fence's gap at the bow.
- **Sliding** (`Slides`): the plate is stowed flat inside the body, its free edge at the hinge, and slides its whole `Length` out
  (`SlideShare` of the time) before it tilts down about the hinge; it tilts only as far as the ground needs (`FitAngle`: the least angle that
  sets both free corners on the ground, by halving, at most `Lowered`), fitted once it is out and the body has knelt, and keeps its own length
  (drawn unstretched). A long, gentle ramp that does not stand up over the vehicle when raised. `Vehicle.RampFit` is its angle (a plate that
  only tilts: its stretch).
- **Gate** (`RampGate`: `Height`, `Thickness`, `Sink`, `Mesh`): a wall across the ramp's width on the hinge line, just outside it, closing the
  deck's gap while the ramp is up; it sinks by `Sink` into the body in the first `GateShare` of the ramp's travel (before the plate moves) and
  rises last. A kinematic box like the plate (`VehicleRamps.GateBox`): the other vehicles meet it.
- **Kneeling** (`Kneel`, units): the body sinks on its springs as the ramp lowers, by the time the plate tilts (its spring pushes as if that much
  less pressed, `RampDefinition.Kneeled`), and rises as it is raised: the deck nearer the ground, a gentler ramp. A vehicle whose ramp kneels
  does not park while the ramp moves (held, it would not sink). Keep `Kneel` within the travel the springs leave at rest.
- **Orders:** `RampOrder` (the driver's Lower ramp / Raise ramp menu row, offered when a selected character drives a vehicle with a ramp; the
  agent's `vehicle ramp`). Lowering is refused while the vehicle goes faster than 0.5 m/s (the player is told) and drops its goal. Raising is
  refused while anyone not of the player's stands on the deck (`Deck.Holds`, riders in seats aside; the player is told); whoever stands on the
  plate then is put on the ground 8 units behind its free edge, where they stood across it.
- **Driving:** the driver holds the vehicle (`DriveInput.Hold`) until the ramp is fully up and not going down; a goal given meanwhile waits.
- **Reaching the ground** (a plate that only tilts): as it goes down, the plate keeps its angle and is made longer (`Vehicle.RampStretch`, 0.5 to 3 times `Length`):
  along its slope from each end of the hinge, the run to where the ground is met (halving the run 16 times), the longer one. Over water
  (where the walkable ground is the water's surface) the ground is the terrain's bed, but never deeper than 1 m under the water level, so a
  ramp lowered afloat ends there and swimmers climb it. The corner over the
  deeper ground lands on it, the other ends a little in it; the plate stays a rectangle. Drawn stretched along its length, its mesh's origin on
  the hinge's middle, lying along -z.
- **Spawned** (`SpawnVehicle`): its ramp starts down at once, so its deck can be reached.
- **Saving:** the ramp's state ([Saving](#saving)); its length is fitted again at the first tick after a load.
- While the ramp is fully down the body is held kinematic (a boat does not drift off the navmesh its deck was built into).

## Deck

A definition's `Deck` (`DeckDefinition`) is the rectangle `Min`..`Max` (x, z) of the vehicle's space at `Height` where characters stand; a
point counts as on it within 6 of that height. The ramp's raising reads it. `TiltLimit` (0.4 rad) and `KnockOutSeconds` (20) are for its
passengers.
- **Pockets** (`Pockets`, `DeckArea` rectangles of x and z, engine choice): each touches the rectangle's left or right side (`SideOf`) and is
  deck too (`Holds`): the side's fence opens onto it and it is fenced round its other three sides (1.5 thick), on a 4-thick floor slab whose top
  is the deck's height. The fence and the slabs are in the physics body, the ragdoll obstacle and the parked deck's navmesh shape (the slabs
  walkable); a passenger walks into a pocket from the side it opens on (`VehicleDecks.Kept`: the nearest of the rectangle and the pockets).

### Mount nodes

A definition's `Mounts` (`VehicleMount`: a place on the deck or a pocket, a `Yaw`, a snap `NodeType`, 3 `Node Turret` by default; engine
choice) are snap nodes of its open deck. Build mode's snap targets of a ghost's node type (`BuildMode.FillNodeSnapTargets`) take them in
too (the decks' carrier floors' `FloorNode`s, `BuildMode.AddFloorNodes`, record `GhostSnap.CarrierNode`: a node of no host
building, picked as a building's node is), drawn as blue nodes as a building's are; a ghost snapped there takes the node's place and its yaw as it is (no
half turn, unlike a turret on a building's node) and finds the deck under the node. On a vehicle with turret nodes a turret goes only on one
(`PlacementQuery.NeedsSnap`: "needs a snap node" elsewhere on its deck). What is built there is deck furniture, carried with the deck
([Deck furniture](#deck-furniture)). The agent's `build` judges the spot it is given and does not snap.
**Observed** (the example barge, its ramp down, a Harpoon Turret built by the agent's `build --top` on the front right wheel pocket's node
facing out): it stood in the pocket, its barrel over the side; with the ramp raised and the barge driven 50 m it rode there in place.

### Parked deck

A vehicle with a deck and a ramp whose ramp is fully lowered and staying down is a building in the navmesh (engine choice;
`VehicleDeckNav`), so anyone walks up the ramp onto the deck: the host (`VehicleNav`, once a frame with the buildings) adds its shape where
it stands then as a runtime shape (`NavSystem.AddRuntimeShape`, `NavRuntimeShapes`: boxes gathered with the buildings, in the zone's
building hash), and takes it out when the ramp starts up or the vehicle is gone (the zones it reaches are built again each time). Its boxes:
the body box and the plate (2 thick under its surface, at its fitted length) walkable; obstacles: the other body boxes (a cabin), a fence
12 high between the deck's rectangle and the body's sides (along the stern either side of the ramp's width), each wheel (its radius high and
long, 0.4 of it wide each side, where it is drawn) and a skirt 60 down from the body (nobody walks under it). The long-range grid does not
see it. A right click on the deck or the ramp is a move there (only the other body boxes are the vehicle's pick, `VehiclePicks`). A rail
along each side of the plate (2 wide, 12 high) keeps the mesh over it from reaching past its sides.
**Observed** (the barge parked on a slope, ramp down): the deck was walkable at the body's top and the lead's path went up the ramp to its
middle.

### Deck passengers

A vehicle with a deck and a ramp whose deck is not open takes everyone standing on it aboard (engine choice; `VehicleDecks`,
`CharacterCold.Aboard`): not seated, carried, held, down or dead, within `Deck.Holds`; their tasks stop. The vehicle carries them in its own
space each tick after its step (`Settle`) and turns them with it; their own movement step (`MovementSystem.OnDeck`) only shows the walk it
gave them, so the animation sees that speed. A passenger walks only on the deck: the rectangle less its footprint radius, pushed out of the
other body boxes that stand on the deck by the nearer side.
- **A space of its own:** nothing outside a closed deck reaches it and nothing on it reaches outside. A path asked to a goal over a closed deck
  (its rectangle or a pocket, at any height) is refused as one with no way there (the deck is a closed carrier floor, `VehicleSpaces`, `CarrierSpaces.ClosedAt`, `MovementSystem.FailWalk`:
  dropped, the walker waits before asking again, a move order ends), and as a deck closes the walks under way to it from outside fail too
  (`CutOff`). A passenger's move order to a target off the deck (not within 20 of its height over it) is dropped; its own walk ending off
  it fails.
  **Observed** (the barge standing with its ramp raised, a passenger on its deck): the passenger ordered to the ground 26 m behind it stayed
  where it stood; a squad member 48 m away ordered onto the deck's middle did not move, its order dropped as "no path found".
- **Its own walks** (a job's, a task's: the path it asks for, which no path service answers aboard): one ending on the deck, or within 20 of
  it, is walked over the deck to that place in the vehicle's space where it is when the walk starts, and ends as a path's end does
  (`VehicleDecks.OwnWalk`, `MovementSystem.FinishWalk`). A passenger let go mid-walk goes on to that place where the deck has it now (a
  path asked for there). A turret a mind holds (`AiMind.Guard`) has its post read again once its building moved (`AiSystem.Moved`).
- **Orders:** a move order walks a passenger at its speed mode's speed toward the target's place in the vehicle's space, kept on the deck; a stop stands it; any other order is dropped; a board order to its own vehicle seats it at once. A
  right click on the vehicle's body (not its cabin) with one of its passengers selected is a move to where the ray met it
  (`VehiclePicks.DeckPress`).
- **Leaving:** once the deck is open and the navmesh has it within 3 of a passenger's height, the passenger walks on its own again. A
  passenger downed, dead, seated or carried leaves the deck; a removed vehicle lets everyone go where they stand.
- **Tilt:** past `TiltLimit` from upright, everyone aboard is knocked out for `KnockOutSeconds` at least and launched at the speed the body
  moves their point at. The ragdolls start over a few ticks: a thrown passenger stays at its place on the deck, its launch the deck's speed
  there each tick, until its ragdoll takes the launch (`DeckPlace.Thrown`), then leaves the deck. A deck vehicle's solid boxes, fence and plate are in the ragdoll scene ([Hitting
  characters](#hitting-characters)'s moving obstacles), so the ragdolls land on its deck inside the fence, or go over it at a steep tilt.
  **Observed** (the barge driving north at 3 m/s, a squad member on its deck, rolled 30 degrees by `vehicle tip 1 30`): the ragdoll landed on
  the deck and rode 50 m against its right side fence, 9 above the barge's origin (the deck at 10); once it stood it was aboard again.
- **Test:** `TiltVehicle` (the agent's `vehicle launch <vehicle> <degrees> <m/s> [seconds]`, `VehicleTilt`) holds a vehicle and drives it ahead at
  the speed while it pitches nose down evenly to the angle over the seconds (1.5 by default), lifted so its nose stays over the ground,
  then lets it go.
  **Observed** (the `vehicle launch 1 45 5` test on the example barge with 16 aboard): every ragdoll started on the deck; when the barge was let
  go it slammed down nose first and threw them up to 10 m over the deck; most landed back on it against the cabin and the bow fence or in
  the pockets, a few went over the side, none went through the deck.
- Not saved: whoever stands on a closed deck is taken aboard again.
**Observed** (the barge, lead on the deck, ramp raised, a driver in the cabin): the barge reversed 500 units with the lead kept at the deck's
middle and height; parked, a move order walked the lead 110 units over the deck; with the ramp lowered again the lead left the deck about 6 s
after the order and walked back over the navmesh.

### Vehicles on a deck

A vehicle with no deck whose wheels stand on a deck vehicle with a ramp, its deck closed, is fixed there (engine choice; `VehicleLoads`,
`Vehicle.Carrier`): its body held (kinematic) and touching the carrier no more (`VehicleTag.Carrier`), put each step where the carrier has it,
moving as the carrier moves that point; it neither drives nor hits anyone. It is let go, a body again with that motion, when the deck opens,
the carrier tilts past `TiltLimit` (as the passengers are thrown) or is gone, or it is placed elsewhere; it is taken on again once its wheels
stand on a closed deck while it sits within 10° of the deck's level with its middle over the deck (`VehicleLoads.SitsOn`: one hanging half
off the edge after a tilt, a wheel still on the deck, was fixed there in the air). Let go because the deck opened, it still stands on the carrier (`Vehicle.Under`): parked there it is held only while
the carrier is, and it is taken on again when the deck closes (a held body's wheels do not look again, so it was left held in the air when the
carrier drove off). Not saved: one standing on a closed deck is taken on again; one parked there when the game was saved (held: its wheels
look at nothing) is found on load from where it stands (its middle over a deck, its origin from the deck up to its own height above it; **Observed** 2026-12-03:
before, a barge loaded so drove off under its two cars, which hung in the air, and bumped into them).
**Observed** (the example buggy driven by a squad member, the barge parked with its ramp down): the buggy drove up the ramp onto the deck; with
the ramp raised the barge drove 60 m north-east, turning, with the buggy held the whole way, 33 units from the barge's origin at every reading.

### Deck furniture

On an open deck only furniture and turrets are built (`BUILDING` `is interior furniture`, `is exterior furniture` or a `gun turret`; engine
choice): build mode's ghost and the agent's `build --top` find the deck under them (the open decks are carrier floors, `BuildMode.FloorUnder`,
`PlacementQuery.Carrier`), refuse anything else (the framework's placement rule, `VehicleDisplay.Refuse`: "Only furniture and turrets can be
built on a vehicle."; the engine has no rule of its own there), take interior furniture as inside, and
lift the town rule there (the simulation's too: an open carrier floor, `CarrierSpaces.OpenAt`).
- **Cargo** (`VehicleCargo`): as the deck closes (and every 30 ticks while it is closed, which catches a loaded save), every player building
  standing on it (not in another building, not destroyed, within 10 of the deck's height) becomes cargo: `BuildSite.Mount` (`DeckMount`: its
  place and turn in the vehicle's space), kept in `Vehicle.Cargo`. After each step a moved vehicle moves its cargo
  (`BuildingRegistry.Move`, counted in `Moves`): the site's pose, its machine's position, its turret's place and facing
  (`CombatSystem.MoveTurret`; `PlacedTurrets` lists again on `Moves`). A removed vehicle lets its cargo stand where it is.
- **Stowed** (`BuildSite.Stowed`, while the deck is closed): the host takes it out of the static objects, the navmesh, the lamps and effects
  (`BuildingSync`) and draws it with the vehicle (`CargoDrawing`: each building laid out once at the origin, moving objects at its deck place);
  its fixtures (beds, locks) are dropped and registered again where it stands once the deck opens. A stowed machine is not worked
  (`ProductionSystem.AtSite`), but for a turret: a passenger ordered to it walks on the deck to 6 behind it and mans it from within its use
  range there, within 15 units of its height (a floor's limit: with the open ground's 45, a gunner under the deck manned it from the ground). A storage's inventory is reached as ever: its place follows (the storage window opens when the walker is near where it is now).
**Observed** (the barge, a General Storage Boxes and a Harpoon Turret built on its open deck by squad members): with the ramp raised and the
barge driven 50 m both rode on the deck in place, nothing stayed at the build spot, and a passenger's order to the turret walked it to the
turret's post on the moving deck.

## Load

A vehicle's mass is its definition's `Mass` (the empty vehicle: its chassis, the parts its options add, its attachment's `Mass`) and its load
(`VehicleWeights`, `Vehicle.Load`): each rider and deck passenger (a man 80 kg, a woman 60, and everything in their inventory, what they wear
included, `Inventory.ContentWeight` as the game's own Total Weight counts it), the items in its own inventory, and each vehicle held on
its closed deck ([Vehicles on a deck](#vehicles-on-a-deck)), its whole mass with its load as last counted (held, it pushes nothing on the
carrier; one standing on an open deck weighs on it through its wheels already, so it is not counted). The load is counted once a
second, each vehicle on its own tick of the second (its id's) so the counts spread out, and at once when its riders or deck passengers change
(a key over their ids and the carried vehicles', checked each tick: boarding, leaving, being thrown, dying, a deck passenger stepping off, a vehicle taken on or let go) or it takes a new definition (an
attachment, a part); the body is given the new mass (its inertia, a held body's when it is let go) only when it changes by half a kilogram or
more. **Observed** (macOS, 2026-12-01, 31 vehicles, 20 characters on a barge's deck): 0.05 µs a vehicle a tick, at most 9.5 µs for the barge's
count. Not saved: counted again on the first tick after a load (hashed, `VehicleSystem.Hash`).
The load acts through the mass: the drive's power moves more (slower, a slope climbed slower), the tyres' grip and rolling resistance grow
with their load (as much grip for the mass, so a weak drive spins less), a crash costs more and a character is hit harder. The springs, bump
stops, brakes and buoyancy are set for the design mass (`DesignMass`: `Mass` and `DesignLoad`, the load the mod expects, a driver for a car):
a heavier load sags the springs toward the bump stops (more hard knocks, [Crashes](#crashes)), stops later and floats deeper; a lighter one
rides higher. The centre of mass stays the definition's. The info window shows the total, the base and the load.

## Inventory

A definition's `Inventory` (`InventoryDefinition(Width, Height)`; `Stacks` false: every item a cell of its own, `Inventory.Limited`) gives the
vehicle a grid of its own (`Vehicle.Inventory`, `VehicleInventories`), opened from its menu's Inventory row as a container is
(`OpenContainerOrder` on the key `vehicle-inventory:<id>`, which `GroundBags.Find` resolves to a fixture made for each ask, not registered):
the player's own (no theft), its spot on the ground beside the body's left side by its middle, where the opener walks to (the body is solid);
its riders open it from their seats wherever they sit (the order does not take them out, `VehicleOrders`; `ContainerAccess` counts them in reach). Its items are saved with the vehicle ([Saving](#saving)); the published `VehicleSnapshot.Items` is
their count.

## Attachments

`Attachments` (`AttachmentDefinition(Id)`: `Name`, `Parts`, `Mass`, `Seats`, `Inventory`; engine choice) are what the vehicle's attachment point
takes, one at a time, none at first (a point with `Required` is never empty: its first attachment wherever none is named, a new
vehicle, an old save or a fit of none, and no None in its dropdown). `VehicleDefinition.With(attachment)` is the definition fitted with it (made from `Bare`, the one the mod
registered; `Attached` names it): its seats after the vehicle's own, its meshes drawn with the body, its inventory in place of the vehicle's
when it has one, its `Mass` (kg) added to the vehicle's. `AttachVehicle(vehicle, id)` (null: none; the info window's dropdown) refits a vehicle (`VehicleAttachments`): the riders of
seats it no longer has get out beside it, then its inventory is made again for the new grid, each item put back in order and what does not
fit (or all, with no grid now) dropped on the ground beside it. An attachment's seat may not be the driver's; ids are unique. The physics
body's box does not change; its mass does ([Load](#load)). Saved by id (an id the definition no longer has loads as none).

**Points** (`Points`, `AttachmentPoint(Id)`: `Name`, `Attachments`; at most `MaxPoints`, 3; instead of `Attachments`, which is one unnamed
point): a vehicle with several attachment points, each taking one of its own attachments or none. `AttachmentPoints` is every point either
way, `Fitted` the attachment at each by point id (`Attached` is the first point's), `WithAttachment(point, attachment)` the definition
refitted at one point and `WithFitted` the one made from all of them: in the points' order their seats after the vehicle's own, their
meshes, their masses, and the first inventory among them in place of the vehicle's. `AttachVehicle`'s `Point` names the point (null: the
point that has an attachment of that id, the first one for none); the info window has a dropdown a point, labelled with its `Name`. A
point's seats come after the earlier points', so when a refit changes its seat count the riders of the later points' seats get out too
(their seats' numbers move; `VehicleDefinition.SeatsOf`). Saved by point and attachment id (a save from before the points names the first
point's).

## Options

`Options` (`OptionSlot(Id)`: `Name`, `Choices`; at most `VehicleDefinition.MaxOptionSlots`, 4; engine choice) are parts the player picks one
choice of in the info window, as a mod defines them (an engine, a suspension, tyres): each `VehicleOption(Id)` has a `Name` and an `Apply`, the
definition with it made (the mass, power, top speed, engine sound, wheels' travel and grip, ground response, steering: what the mod sees fit;
it must keep the seats, size and wheel count). `VehicleDefinition.With(attachment, chosen)` makes a vehicle's definition from `Bare`: the
attachment, then each slot's choice (`Chosen`, by slot id; one not named or unknown: the slot's first) applied in the slots' order. A new
vehicle has every slot's first choice. `ConfigureVehicle(vehicle, slot, choice)` (the info window's dropdowns; `vehicle option`) refits it at
once, free (`VehicleOptions`): the new definition, its body's mass and inertia (a held body's when it is let go), each wheel's compression
kept within its new travel (the wheels drawn at the new ride height), and a parked vehicle let go for `ParkTicks` (its still count restarted)
so it settles on its new suspension and mass before it parks again. It is taken while the game is paused too (`IPausedCommand`, as
`AttachVehicle` and `VehicleLightsOrder`; `VehicleSystem` is an `IPausedCommandHandler`): before, a choice made while paused waited for the next
tick, and a save made before it was lost. Saved by slot and choice id (a save without them, or an id the
definition no longer has: the first choices).

### Turret seats

A seat's `Turret` (`TurretSeat(Building, Position, Yaw)`: a BUILDING with a gun turret, where its foot is and its facing in the vehicle's
space) makes its rider that turret's gunner (`TurretManning.SeatPost`, before the other posts): its key `vehicle-turret:<vehicle>:<seat>`,
placed where the vehicle has it each tick, efficiency 1 and no research multiplier (no power is read: a gun that needs it is the mod's
mistake), manned while the rider is awake with an arm that works; the gunner stays seated through its fights and keeps facing the seat's way (no barrel facing). It is a seat, not a building: no job or AI post takes it. The gun is drawn
with the vehicle (`TurretSeatDrawing`: the building laid out once at the origin, its parts turned each frame by the gun's pose under the turret key about the layout's own pivots; the renderer's `JointPoses` turns about world pivots only when a pose changes, which a moving gun cannot use).

## Explosion

Engine choice (`VehicleBlasts`, a definition's `Blast`, a `BlastDefinition`; null: the default one for a vehicle with an engine, none
for one without). A destroyed vehicle blows up at a random point under the middle 40% of its body (its upper side when it
lies on its back). A big one blows up several times (the user's wish: one blast on a ship looked silly): one blast per `Area`
(2500 square units, 25 m²) of its footprint, width x length, rounded, 1 to `Most` (8) (`BlastDefinition.Count`: the cars and
small boats 1, a hull of 4.4 by 13 m 2, the carriers 8), 0.15 to 0.45 s apart (`VehicleBlasts.Step`, `Vehicle.BlastsLeft`; not
saved), the later ones anywhere within 85% of the body's width and length, at a height of their own in it. Each blast:
- **The vehicle** is pushed up from under the blast's place, leaning up to 20 degrees any way, so off its middle it also rolls or
  pitches; of several blasts each pushes by the push over the square root of their number. The push is
  `Impulse` (9000 N·s, x 0.7 to 1.3) for a vehicle of one tonne and grows with the square root of the mass (`BlastDefinition.Push`:
  a bigger vehicle has more to blow up, but not by its whole mass), and gives it `MaxSpeed` (9 m/s) at most: a car of 1.2 t leaves
  the ground at about 8 m/s, a truck of 4 t at 4.5, a barge of 130 t at 0.8. For 10 s the body is its own (`Vehicle.ThrownUntil`:
  let go by its carrier, not held as parked or as a building with its ramp down, not stopped as a broken one).
- **Riders**, at the first blast, each take the whole blast (`Blunt` 150 and `Cut` 50, each x 0.5 to 1.5, over `Parts` 3 body parts, no armour counted, as
  the crashes) and are thrown out over the body (an air vehicle's by its seat's side), down for the crashes' `ThrownSeconds`, at
  `Fling` (90 units/s, x 0.7 to 1.3) on top of the vehicle's motion, each its own way, 35 to 70 degrees up; the fall hurts too
  (`FlightFalls`). A held seat does not protect.
- **Whoever is near** takes the blast's share at its distance from the point: all of it there, falling as the square of what is left
  to nothing at `Reach` (80). Those on its deck (0.3 at least at the first blast) are hurt and knocked off their feet (`VehicleDecks.Knock`); anyone
  else on foot within reach (the repairers too) is hurt, knocked out for 5 s and thrown away from the point and up.
- **Other vehicles** within reach (from their body's nearest side), and those on its deck (0.3 at least at the first blast), are let go the same way,
  pushed away from the point and up by half the push times their share, and take `Damage` (300) times it, which can blow them up in turn.
- A falling body (a helicopter in `Falling`, anything within 10 s of a blast's throw) is not held for a physics scene that is
  not built under it while its underside is more than 1 m over the bare terrain (`VehicleSystem.Prepare`, `FallClear`): with no
  character near, wrecks hung in the air until somebody came. Without the scene it stops on the terrain's height.
- Whoever is thrown out of a vehicle (a blast, a crash, a roll, a seat left in the air) is down for the crash's `ThrownSeconds`
  or, when that is longer, until 3 s after a free fall from there would end (`FlightFalls.Down`): one whose knockout ran out in
  the air froze there, stood up and fell on.
- Rolls: the framework's `ModContext.RngPurpose`, by the vehicle or the character and the tick.
- **A wreck is bare and no longer an object to use.** It has no wheels (`VehicleDynamics.Step`: they carry nothing, so the body
  lies on the ground; a loaded wreck too), and its attachments' meshes and its rotors are not drawn (`VehicleDrawing.Pose`). It is
  not picked by the pointer, has no menu and no panel (`VehiclePicks`, `VehicleMenus`), and nobody boards it.
- **The buildings on its deck are destroyed with it** (`VehicleCargo.Wreck`, in `Destroy`, also without an explosion): its cargo
  and what stands on an open deck, with what is mounted on them, are removed from the game (`BuildingRegistry.Remove`), their
  storages emptied first (the engine would drop a removed storage's items where it stood).
- **Debris** (`BlastDebris`, display only). The first blast throws the wheels, the attachments' meshes (each about its own
  middle, read from the mesh file's bounds, `MeshSizes`), the rotors and the destroyed deck buildings (`VehicleSnapshot.Blown`,
  drawn as their records, `ModMeshes.DrawBuilding`: not sooty, the engine has no tint for them). Every blast throws 4 to 7 pieces
  of scrap from its point (the game's `metal1-3.mesh` plates and `bar1-2.mesh` bars, 0.2 to 1.4 m, sooty), 28 a vehicle and 140
  in all at most (the oldest wreck's scrap goes first). A piece flies away from the point (up to 35 degrees off; scrap any way)
  at 2 to 11 m/s and up at 3 to 12, one longer than 0.6 m slower in proportion, tumbling; it falls on the terrain (`BlastFloor`:
  the heights 384 units round the blast, sampled once by the simulation, since the display has no ground to ask; through water
  slowly, to the bed), bounces, slides out, turns onto its flat side (a wheel on its side, a building upright) and stays
  (the user's wish: shrinking away looked silly), until the camera's target is 600 m from it or the world changes. The pieces
  touch nothing, the wreck and a carrier's deck included (one that comes down on a deck falls through it), and are not saved.
- **A wreck's hull sinks** (`VehicleSystem.Afloat`, `HullDynamics.Float`): its buoyancy falls evenly to none over 12 s from the
  blast (a loaded wreck has none), against three times the buoyancy's damping, so it goes down at about 0.5 m/s instead of falling.
  Until it lies still on the bed it is not held, whatever its ramp (`VehicleSystem.Sinking`: a carrier with its ramp down is a body
  again). A destroyed carrier holds no vehicles on its deck (`VehicleLoads.Keeps`); once its deck is under the water it takes
  nobody aboard and those on it are thrown off as by a tilt (`VehicleDecks.Awash`); its deck is not in the navmesh while it moves
  or lies under the water (`VehicleDeckNav.Open`). Nothing burns under the water, whatever the vehicle (`WreckEffects`: the fire and smoke
  stop while the fire's point is under `WorldWater.Height` and come back if it rises while the vehicle still burns; a blast
  whose point is under the water is heard only).

Heard and seen (`BlastEffects`, display only; `VehicleSnapshot.BrokeTick`, `BlastTick`, `BlastPoint`, not saved):
- **Breaking** plays a `BreakSynth` at the vehicle (heard to 2000): one soft thud (a low note falling from 70 to 42 Hz with a dull
  knock of noise) and pressure hissing away for half a second or so. A vehicle destroyed at once does not play it.
- **The explosion** plays an `ExplosionSynth` at the point (`VolumeDb` 6, `HeardTo` 6000): a sharp crack, a roar of noise that darkens
  as it fades, a boom falling to 38 Hz, a rumble after them and two faint echoes; its size (lower and longer) by the
  vehicle's mass, 1 at 1.5 t and 0.42 more for each ten times that, within 0.7 to 1.9 (330 kg: 0.72, 3.8 t: 1.17, 37 t: 1.58), and
  each blast of its own character by its seed (pitch by a tenth, the layers' levels and lengths and the echoes' times by 20 to
  50%); every blast of a big vehicle plays its own, those after the first up to 30% smaller and 4 dB quieter. With it three effects of `mod/meitou_blast.pu` at the blast's place, sized
  by the body's width (/ 8, 1 to 3.5: a big body has several blasts instead): `meitou_blast_fire` (a fireball gone within a second), `meitou_blast_smoke` (one burst of dark
  smoke that billows out and rises for up to 6.5 s, lit by the scene) and `meitou_blast_sparks`. Each emits once (its emitter's
  `duration`) and is kept as long as its particles live: an effect's end takes its particles with it. The game's own
  `kenshi_explosion1` showed as a small glow only.
- `vehicle-debug [on|off]` (console; `VehicleDebug`) allows or refuses the test tools: the test keys, `vehicle-spawn`,
  `vehicle-recover`, the cheats (console and debug rows) and the `vehicle` command's `damage`, `break`, `tip`, `launch` and `engineer`. On at
  every start for now (the user's choice), not saved; a refused command answers "vehicle-debug is off". Switching it off also switches the cheats off.
- Test keys (`VehicleDisplay.Test`, "Break vehicle (test)" Z and "Destroy vehicle (test)" X by default, on the Controls page):
  the selected vehicle, else each one a selected character rides or stands on the deck of, is damaged down to 29% (broken) or
  takes all its health (destroyed); held with Shift, 5 s of game time later.
- `tools/EngineSound break|explosion [--seed n] [--count n] [--size x]` renders them to `break-<seed>.wav` and
  `explosion-<seed>.wav` ([Engine sound](#engine-sound)). Tried for the break and dropped (the user's ear): crunches with ringing
  metal (bells, beaten tubes), an engine's last knocks with dry cracks, and rows of small blasts.

**Observed** (2026-12-05, macOS, the `air` save): a Geep (585 kg) with its driver, given 5000 damage, was 3.7 m up and on its back
0.4 s later and stood on its wheels again within 2 s; the driver lay 5 m off, two limbs hurt, and two who stood beside it were
knocked down. Broken with 27% left it lost 1% in 10 s, and the squad's engineer then repaired it past 30%. The Dugong (134 t,
beached, its ramp down) rose 17 cm and slid 20 cm; the Mule and the Puma on its deck hopped about 0.6 m and lost 4% and 10%.
A Geep's wheels flew off and were gone 7 s later, the body on the ground. A Cod afloat (1.8 t) heeled and sank 5.8 m to the bed in
about 22 s; a Pelican at sea with three aboard, its ramp falling with the blast, sank 8.7 m in about 20 s and was held there.
With several blasts the Dugong (10 by 30 m, 8 blasts) was covered in smoke and fire along its length within 2.5 s; a wheel of a
Geep lay where it fell 10 s later; a sinking Cod showed no fire.
Not looked at: an air vehicle blown up in flight, what became of everyone thrown off a sinking deck, the sounds in the game by ear.

## Wrecks

Engine choice, display only: while a vehicle is broken ([Health](#health): it burns down), and for 3 minutes of game time after it was destroyed (`VehicleSnapshot.Burning`;
not saved: a loaded wreck is burnt out), the game's `kenshi_fire1_small` burns on top of its engine (the definition's
`WreckFire`, its space; null: no engine, nothing burns), made a tenth wider than the engine or the hood over it (`WreckFireSize`, units, 6 by default; the fire is about 6 wide at size 1, so its size is 1.1 x that / 6), with dark smoke rising from over it (the exhaust's `meitou_exhaust_thick`
straight up, tinted (0.32, 0.3, 0.28); from 2 above and size 0.8 for a fire of size 1, both growing with it), both lit by the scene (`WreckEffects`, renewed each frame; a wreck has no other effect: no exhaust, wake, hull foam or lamps, `VehicleDrawing.Draw`; stopped on repair or removal, and while the fire's point is under the water).
A broken vehicle is drawn as it is (a rust tint over the whole of it looked silly); a destroyed one is drawn sooty, its meshes
tinted (0.22, 0.2, 0.19) (`VehicleDrawing.BurntTint`). Both backends draw them through the shared object and
particle renderers.

## Tyre tracks

With the engine's ground trails on (the `trails` switch, Tab "Ground trails"; display only), a wheel leaves a track
(`TyreTracks`, engine choice, [PATCHES.md](PATCHES.md) "Tyre tracks"): each new snapshot, a grounded wheel with a mesh (one not drawn
stands for what else carries the body there, a team pulling it) above the water within the trail
renderer's reach (240 units) of the camera's target presses a furrow (`TrailKind.Drag`) from its last contact to this one, as wide as its tyre (the wheel's `Width`),
 0.5 past each end so the next joins it; one that moved over 40 units (put there) starts a new track. Its depth is the vehicle's mass with
its load over 3000 kg, between 0.5 and 1 of a footprint's, times its ground's softness: Sand 1, Snow (ash) 0.8, Mud (dry flats) 0.6, Dirt 0.4,
anything else nothing. At most 128 furrows a frame. The marks wear as the trails' do.

## Engine sound

A definition's `EngineSound` (`EngineSoundDefinition(IdleRpm, MaxRpm)`, `Kind`, `Turbo`, `VolumeDb`, `Reach`: heard to that many units, 1000
by default, full at the vehicle and falling linearly to silence; null: silent, as a pedalled or paddled one) gives it an engine heard while it
runs ([starting and stopping](#starting-and-stopping); `VehicleEngineAudio`, engine choice, display only): the six nearest to the ears for their reach, within 1.1
times it, each run an `EngineSynth` on a sound object of their own at the vehicle's origin, fading in and out over 0.4 s
([generated sounds](../MeitouClient/docs/audio.md#generated-sounds)). A vehicle whose sound's kind, turbo or speeds change (another engine
fitted) has its engine started anew.

The synthesizer is enginesound's model (DasEtwas, MIT; Baldan et al. 2015): cylinders whose piston and combustion drive waveguide pipes to the
intake and the exhaust, valves opening the pipes' ends in the cycle, a collector and a straight pipe for each exhaust bank, and a muffler. The
speed heads for idle plus the span times max(speed share of the top speed, 0.4 x throttle) + 0.1 x throttle, rising and falling over the span
at the kind's pace (still while paused; `EngineRevs`, which the [exhaust](#exhaust) follows too); the throttle (`VehicleSnapshot.Throttle`, the driver's input) is its load, the loudness going from the
kind's idle share to 1 at full; its master level is enginesound's 0.1 times 4.

`Kind` (`EngineKind`) picks the engine it sounds like, an `EngineTone` each (`EngineTone.For`; the tunings but the first are Meitou's, by the
numbers and not yet by ear):

| Kind | Tone |
|---|---|
| `Inline4` (default) | enginesound's default preset: four cylinders on an uneven crank, rough |
| `Inline6` | six, fired evenly, a steadier crank |
| `V6` | six fired 90 and 150 degrees apart in turn, an exhaust pipe a bank |
| `V8` | eight fired evenly but two in a row on a bank twice a cycle (a cross-plane crank), longer pipes of two lengths: the burble |
| `V10`, `V12` | ten and twelve fired evenly on two banks, shorter pipes |
| `TwoStrokeTwin` | a one-turn cycle with ports open around the bottom of the stroke, ringing exhaust pipes, a small muffler; no stutter off the throttle (`EngineTone.Misfire`, weak combustions at random, is left at 0: it sounded clicky); a piston thump half the others', a low-pass from 2.5 kHz at idle opening to 14 kHz at the top (`EngineTone.Cutoff`), against single firings heard as clicks; revs in 0.6 s, falls in 1 s |
| `Diesel` | four cylinders with pipes 3 times as long, a long straight pipe and muffler, a softened combustion, a two-pole 1400 Hz low-pass over the mix, loud at idle; revs in 1.8 s, falls in 2.6 s |

The others rev over the span in 1 s of game time and fall in 1.6 s. A tone's `Gain` evens the kinds' loudness out. The cost grows with the
cylinders (a V12 is made about 100 times faster than it plays on an M-series core, an inline-four over 150).

`Turbo` adds a turbocharger over any kind (`EngineTurbo`, Meitou's): a turbine whose speed follows the engine's share of its span times
(0.3 + 0.7 x load) with a lag (0.6 s up, 1.1 s down), heard as a whistle from 1.8 to 7 kHz and a rush of air, their level its speed squared, so
loudest at the top rpm under load; closing the throttle on a turbine past 0.45 lets off a short hiss.

`tools/EngineSound` renders the sounds to WAV files without the game (16 bit, mono, 48 kHz: idle, a pull to the top at full throttle, a hold,
the throttle closed and the fall back), printing each one's peak, loudness and making speed:

```sh
dotnet run --project tools/EngineSound -c Release -- [kind...|all] [--turbo] [--idle rpm] [--max rpm] [--seconds pull] [--out folder]
```

It writes to `dist/enginesound` by default (`dotnet` from `~/.dotnet`). It compiles the synthesizers' own files (`Audio/Engine*.cs`,
`HornSynth.cs`, `BreakSynth.cs`, `ExplosionSynth.cs`, `SoundParts.cs`, `Vehicles/EngineKind.cs`), which must keep using nothing of the game.

### Starting and stopping

Engine choice (`VehicleEngines`, simulation; hashed, not saved). A ground or water vehicle driven by an engine (`PowerSource.Engine`):
- starts when a driver sits down, and when it is sent somewhere with its engine off;
- a start takes 1 s, and until it is over the driver holds the vehicle (its plan is worked out meanwhile);
- stops after standing (under 0.2 m/s) with nowhere to go for 10 to 30 s, a time of its own by the vehicle and its last start
  (`VehicleEngines.IdleFor`, the same on every run: a convoy that stopped together does not switch off as one), and at once
  without a driver or broken.
Its lights stay as they are (they need the driver, not the engine). The sound, the exhaust and the RPM rows follow
(`VehicleSnapshot.EngineOn`, `EngineAge`; `vehicles` prints `engine off|starting|on`). An air vehicle's engine runs while it is crewed (its
rotor has its own run-up), as does anything pedalled or pushed. A loaded vehicle's engine starts as its driver is seated again.

Heard (`EngineRevs.Start`): for the first 0.55 s the engine turns over at 0.3 of its idle speed, then it catches and runs up to
idle over the rest of the second with a little load, and the exhaust puffs. No starter's noise: one was tried (a whine near 210 Hz)
and taken out as too loud and cartoonish (the user, 2026-12-04). **Observed** (2026-12-04): a seated driver's Geep
read `engine on`, `off` after 25 s (the timeout was a fixed 20 s then), and on a move order `starting` with the body still, then
driving a second later.

### Gears

Engine choice, heard only (`EngineRevs.Shift`; the simulation has no gearbox): a ground vehicle's engine speed goes through four
gears whose tops are 0.28, 0.5, 0.75 and 1 of its `TopSpeed`, the speed's share of the gear's span being the engine's share of its
own; in first the clutch slips while it pulls away (up to 0.35 of the span by the throttle). It shifts up at 0.55 of the gear's span
with the throttle shut and up to 0.95 at full, down once the lower gear would be under 0.3 to 0.7 of its span (a kick-down), by the
throttle averaged over 2 s (a driver dabbing at it does not shift back and forth), at most every 0.7 s. A shift shuts the throttle
for 0.25 s (the load off, the speed falling 4 times as fast: a turbo lets off its hiss, the exhaust puffs when it opens again).
Boats and helicopters have no gears. Not judged by ear yet.

The example mod: the buggy a two-stroke twin, 2200 to 9500 rpm heard to 1200, the scout an inline-four, 800 to 6800 heard to 1000, the land
barge a diesel, 650 to 2200 at +6 dB heard to 3000, the landing craft a V8 diesel, 650 to 2800 at +4 dB heard to 2500; their engine options
set the kind and the turbo with the speeds (the Rat's and the Geep's top engines have one).

## Exhaust

A definition's `Exhausts` (`ExhaustPipe(Position, Direction)`, its space: the pipe's end and the way it points; `Scale`: a factor on its
smoke's size and speed on top of the engine's `Smoke`, 1 for a car's tailpipe, several for a funnel) smoke while its engine runs
(an `EngineSound`, [started](#starting-and-stopping); `ExhaustEffects`, engine choice, display only): the 8 nearest vehicles to the camera within 250 m.
The smoke follows the running engine (`EngineRevs`, the sound's speed and load): a density of `Idle` + (1 - `Idle`) x (0.7 x load + 0.3 x
the speed's share of its span), plus the surge (the load above its average over 0.6 s of game time: a throttle just opened) times `Puff`.
Each outlet keeps the framework's thin smoke (`meitou_exhaust_thin`), the thick one joining it from `ThickFrom` (down to 0.1 under it) and a
puff (`meitou_exhaust_puff`) while the weighted surge is past 0.12; sized from `IdleSize` to `FullSize` by the density (`EffectAnchor.Sized`,
which also scales their speed), tinted by `Tint`, lit by the scene, on tracked points renewed each frame (`EffectAnchor.Tracked`, the
systems' +Y turned to the pipe), so the smoke stays behind a moving vehicle; a vehicle no longer smoking has its effects stopped. Rising and
fading are the systems' own (`mod/meitou_exhaust.pu`, grey puffs of the base game's `kenshi_smoke1` material, read with the mod's folder);
when they are not loaded, it logs once and nothing smokes. At most 3 effects an outlet: 8 vehicles of two outlets take up to 48 of the
engine's 64 live effects, which the wrecks' fires share.

`Smoke` (`ExhaustSmoke`; null: `ExhaustSmoke.For` the engine sound's kind, so an engine option changes it):

| Kind | Smoke |
|---|---|
| `TwoStrokeTwin` | bluish, seen at idle (0.3), sizes 0.7 to 1.2, thick from 0.55, puff 0.4 |
| `Diesel` | dark (0.3, 0.28, 0.26), idle 0.2, sizes 0.9 to 1.7, thick from 0.4, puffs black (1) |
| the others | light, nearly clean (0.08), sizes 0.55 to 1, thick from 0.7, puff 0.25 |

**Observed** (2026-12-01, macOS, Metal, `vehicles_base` by day): the buggy's two stingers smoke thin wisps at idle and a dense trail
pulling away; the scout's tailpipe a faint wisp at idle and a light trail with a puff on setting off; the barge's stacks (by the user).

The example mod: the buggy two expansion chambers along its sides, their stingers up and back; the scout a tailpipe under its back through a
muffler; the barge two stacks at its cabin's back corners, their tops turned back.

## Slopes

**Observed** (macOS, 2026-11-30, the example buggy, 820 kg, driven by a squad member on a stony mud-and-dirt hillside where the save's barge
stands, the camera above): it backed down a 30° slope at a held 30 units/s (before the friction circle and the driver's braking above it ran
away to 57 under full brake), stopped at a goal on a 22° slope and held there (before it crept back 3 m at 1.3 units/s), drove up and down
an 18° slope at a steady 33 units/s and climbed 31° at about 15 units/s; a 37° stretch of Mud (grip 0.65 against tan 37° = 0.75) it could
not climb, as no tyre of that grip can.

## Crashes

Engine choice (`VehicleCrashes`, `CrashState`, `CrashDefinition` on `VehicleDefinition.Crashes`, the defaults in brackets), after each step:
the jolt is the body's average acceleration over the last 3 ticks (0.1 s, a crash pulse's length) less gravity, in g, its part along the
body's up counting `VerticalShare` (0.5: the frame, tyres and suspension take vertical loads). The bodies are rigid and stop within a tick (a
bottomed-out landing's hull on the ground, a wall): judged by the tick, a short jump's landing broke a 500-health buggy at once (**Observed**);
a real frame crumples over about 0.1 s, as crash-severity measures average over 50 ms. An impact runs while the jolt is past `MinG` (3) and
counts once when it ends, at its peak (a held, carried, broken or tilt-tested body takes none, nor the 3 ticks after it was put somewhere),
the velocity change it stands for at most twice the closing speed it began with (its own against a static, against the other vehicle's
motion when it touched one; `BounceCap`): a stop and a full rebound. A contact pushing a slow body out (a wall-like contact's recovery, up to
6 m/s) is no crash: it threw the barge crawling at 0.3 m/s at 8 m/s, counted as 8 g (**Observed** 2026-12-01).
- **The vehicle:** only when its body itself touched something during the impact (a static, another vehicle's body or plate:
  `VehicleTag.Touched`, set by the contact callbacks, read each tick by `VehiclePhysics.TakeTouch`); through the wheels alone (a drop, a bump
  the suspension takes) it takes none, while its riders still feel the jolt. Then an impact costs (excess / `BreakSpeed`)² of the damage that breaks it (0.7 of its `Health`, [Health](#health)), the excess the velocity change over the window past `MinG`'s
  (m/s; `BreakSpeed` 10), times its mass now over its design mass ([Load](#load): a vehicle laden past its design load takes more, a
  light one less; as the energy alone, a 40 t barge took six times the share of its health a buggy did from the same jolt). The damage is [Health](#health)'s. A wall at 25 km/h is about 7 g (a buggy loses
  about a seventh of its health), at 80 km/h about 23 g (it breaks); a 3 m drop onto flat ground about 4 g counted.
- **Those it carries:** past `RiderMinG` (5), with the jolt's share s of the way to `RiderFullG` (20): each rider and deck passenger is hurt
  with a chance of 0.25 + 0.75 s (certain from s = 1), by `RiderBlunt` (80) x s (on past 1 up to 3: a harder crash hurts more) x a roll of
  0.5 to 1.5 of blunt damage over two body parts (`VehicleInjuries.Hurt`, as the impacts hurt); each deck passenger is knocked down with a
  chance of s (knocked out for the deck's seconds, flung on at the speed it had before the impact once its ragdoll starts,
  `VehicleDecks.Knock`). A rider the damage downs, or one in an open seat (`SeatDefinition.Secured` false) thrown with a chance of s, is thrown
  out of its seat over the body, down for `ThrownSeconds` (5) at least (the seat lifted by the body's height: its exit,
  beside the body, lies in what a head-on hit struck), flung on the same way (`CharacterCold.Launch`). Rolls: the framework's `ModContext.RngPurpose`,
  by the character and the tick.
**Observed** (the per-tick measure before this one, the example buggy driven into the parked barge's side): at about 23 m/s it broke and its
driver was knocked out and thrown clear; at 35 m/s it broke and its driver died.

**Observed** (macOS, 2026-11-30, the example buggy, 820 kg, driven by a squad member over a bumpy stony hillside, the wheels swept and the
damage a share of health): eight runs of 40 to 160 m at up to 175 units/s (63 km/h) took no damage and logged no impact. With a sweep that
took what it started in for the ground, the same buggy, let go on the barge's deck as its ramp opened, was thrown 6 m up by the deck's fence
and broke on landing.
## Health

A definition's `Health` (1000; engine choice, gate-like) is the damage a vehicle takes (`Vehicle.Damage`; published as
`VehicleSnapshot.Health` 0..1, `Broken` and `Destroyed`). The user's rule: with 30% or more of it left the vehicle works, under 30%
(`Vehicle.BrokenAt`: damage of 0.7 of its health) it is broken, and with none left it is destroyed; a hit that takes a working vehicle
to none skips the broken phase. An air vehicle is broken under 50% (`VehicleDefinition.BreaksUnder`, null: 0.3, in the air 0.5; the user's rule: broken in the air it needs health left for its emergency landing, and there is more time to repair it). A broken vehicle with an engine burns down: it loses 0.1% of its health a second
(`Vehicle.BurnShare`, `VehicleSystem.Burn`), so one broken with 30% left blows up after 300 s unless it is repaired past 30%
first, which also makes it work again. One without an engine (a cart, a kayak) neither burns down nor explodes. What deals damage:
- **Sieges** (`VehicleSieges`, engine choice): whoever attacks someone a vehicle carries does it at the vehicle's side. A fighter does not swing at, nor count as in reach of, a target on a closed deck it is not on itself
  (`CombatSystem.OtherFloor`: as through a floor), and the body is in the navmesh, so the game's own chase of a rider ends beside it, mostly out of a swing's reach of the seat, and gives the target up (**Observed** 2026-12-05: eight attackers stood idle 3 m from a Puma's gunner). Every tick, a melee attacker (not ranged, seated, on a deck or at a door) whose target
  stands on a closed deck of a vehicle, or sits in a seat of one (not a walking seat; not of one in the air, nor of a hull afloat), takes that vehicle on while it is not broken (`VehicleSiege` as its mod state, `CharacterCold.PursuitPaused`; its chase's give-up on the target is
  forgotten, its pursuit waits): it walks to 8 out from the body's nearest side (again when that spot moved 20), within 14 of the footprint it
  faces the side and swings the gate basher's clip (`LockSystem.BashBlowLands`). What a blow lands on is the seat's protection:
  - **A held seat** (`SeatDefinition.Secured`: a cabin) or a closed deck protects: the blow is the vehicle's, the door's damage, clamp(2 x blunt + 0.5 x cut, 20,
    60) (an animal's at a quarter), shown as a building's hit.
  - **An open seat** does not, when its rider is within the attacker's reach over the side: no farther from the body's side at the attacker's feet than 14 units and half its weapon's length (`VehicleSieges.Exposed`, up or down counted too). One too deep in the body or too high on it (a gunner in the middle of a bed) is behind the vehicle as in a cabin: the blow is the vehicle's. Within reach the blow lands on the rider (`VehicleSieges.Strike`), the attacker's own packet (cut and blunt) on one body part. Nothing stops it: one who sits neither blocks nor dodges, and armour is not counted (as for the vehicles' own hits). It counts as the attacker's landed blow (`CombatSystem.ModBlow`), and the vehicle takes its collateral share (below).

  It stops when the vehicle breaks (its riders get out, [Seats](#seats)) or its deck opens, its target leaves the vehicle or
  it stops attacking. Ranged attackers shoot as before.
  **Observed** (2026-12-05, a Puma standing with a gunner at its turret, eight armed Dust Bandits sent at the gunner): with every seat taken as held they swung at the
  car, 7% of its 900 health gone in 10 s, while the gunner shot them; with the gunner's seat open, as it is, a blow reached the gunner (its worst part from 83 to 67%) before they were shot down.
  **Observed** (2026-12-05, a save with a manned Puma beside a hostile town, some twenty attackers): with every open seat struck, the gunner was knocked out within 12 s and the car lost 15% to the collateral; with the reach rule the gunner, in the middle of the bed, was out of everyone's reach and the car's 900 health was gone in about 12 s, the gunner then out of it.
- **Collateral** (`VehicleSieges.Collateral`, `ICombatHitObserver`): a blow or bolt that lands on a rider (not of a walking seat) costs
  the vehicle half the door's damage for what the hit carried, armour's share included (2 x blunt + 0.5 x cut + pierce, 60 at most, no
  least), at the next step; a blow over the side the same.
- **Water** (`VehicleSystem.Flood`, engine choice): a ground vehicle whose wheels' bottoms are on average deeper under the water than their
  average diameter takes damage every tick: 1 a second at one diameter, rising evenly to 1000 a second at ten diameters and deeper.
- **Breaking** (`VehicleSystem.Hurt`; also `DamageVehicle`, a mod's or the agent's): the goal is dropped, the speed dies away at 3 a second,
  the ramp falls (4 times as fast, whatever the speed), and the player is told. Broken, it does not drive and its ramp does not rise (the player
  is told); with the ramp down the deck opens, so the attackers walk in.
- **Destroyed** (`Vehicle.Destroyed`, `VehicleSystem.Destroy`): once no health is left it blows up ([Explosion](#explosion)) and is a
  wreck for good: the player is told ("... is destroyed and can't be repaired."), it burns for a while and is drawn sooty
  ([Wrecks](#wrecks)), its inventory is lost with it, and its menu offers neither Repair, seats nor Inventory. It stays in the world
  and in the save (its damage says so; a save from before this rule with a vehicle broken past its health loads it as a wreck).
  What still hurts a broken vehicle: its burning, the water, a crash of one that fell out of the air, another vehicle's blast and
  `DamageVehicle`; crashes of a broken ground vehicle and sieges do not.
- **Repair** (`RepairVehicleOrder`, `VehicleRepairs`; the vehicle menu's Repair row while damaged, the agent's `vehicle repair`): each selected
  character not seated walks beside the body's nearest side (one on its deck or within 16 of its footprint stays) and works there (the medic
  clip, `CharacterCold.ModClip`), mending 0.023% of the health a second per point of Engineering (`VehicleRepairs.Rate`: 2.3% at 100,
  1.15% at 50, at least 0.02%: under a minute, a minute and a half, over an hour for a whole vehicle; no materials, as a door); from 30% of its health on it is
  no longer broken. The repair runs against the burning: a repairer of Engineering 5 or more gains on it. A walker that stops elsewhere, gets another order or sits down gives up. Nobody repairs a vehicle whose tallest body box is more than half under the water (`VehicleRepairs.Submerged`; the user's rule: the Engineer job mended sunk vehicles faster than the water hurt them). Damage is saved (`damage` key); sieges and repairs
  are not.
- **The Engineer job** (`VehicleRepairs.Wanted`, `StartJob`; [PATCHES.md](PATCHES.md) "Engineer job"): a character with the game's
  Engineer job repairs vehicles by itself when the job finds no building work for it: the nearest vehicle within the job's range
  (650 m) that is damaged (by 1 or more), not destroyed, standing with nowhere to go and on no closed deck (one aboard a closed deck:
  that deck's vehicle). It gets out of a seat it may leave, walks to the body's side as the job's task (the HUD's Goal line reads
  "Repairing vehicle") and works as above, until the vehicle is whole or drives off, or anything else takes the character; a walk
  that fails is tried again after 5 s. The game's own work comes first, and the job's place in the list is the game's. The agent's
  `vehicle engineer` gives the selected the Engineer job (a test aid). **Observed** (2026-12-04, a Geep damaged by 35% beside a squad
  member given the job): the member's goal read "Repairing vehicle" within a second and the Geep was whole 16 s later.
- **Observed** (the barge, 4000 health, the lead on its closed deck, three aggressive Dust Bandits spawned beside it): they walked to its side
  and swung, about 0.4% of its health a second together; broken, it stopped, its ramp fell and the lead came down and knocked the three out. In
  another run 5000 damage at 5 m/s stopped it in about 3 m with the ramp down in a second; a squad member repaired it whole and the ramp rose
  again.

## Interface

- **Getting in:** a quick right click on the body box (a deck vehicle's other body boxes only, its cabin, [Parked deck](#parked-deck); `VehiclePicks`, a slab test, after the other right-click targets as nearest along the
  ray) boards the selected characters not in it into its free seats in their order; when all of them sit in it already, the menu opens. Held,
  the menu opens (`VehicleMenus`, the rows of a mod object's menu): "Sit: " and the name of each free seat, which sends the first selected character there
  (walking, or moving seats at once when it sits in the vehicle; with Shift held the menu gives the seats as jobs instead, [Seat jobs](#seat-jobs)), the driver's ramp row, the lights row ([Lights](#lights)), Repair while it is damaged ([Health](#health)),
  "Set mode: fly and hover" or "Set mode: fly and land" for an air vehicle ([Flight](#flight)), Recover while it lies flipped or stranded ([Recover](#recover)), Exit vehicle, Inventory for one with its own ([Inventory](#inventory)), then Vehicle
  info. Pointer `use`.
- **Vehicle info** (`VehicleInfoWindow`, `VehicleInfoLayout`, engine choice): a window captioned with its name: Condition (its health now of
  the definition's, and broken), Mass (the total, the definition's base and the load), Power (an engine's kW and mechanical hp, 745.7 W each, or pedalled; pushed when its driver's seat is a walking one), Top speed and Speed (the HUD's unit), RPM (the
  running engine's speed, [Engine sound](#engine-sound), to tens; Off while it doesn't run, None without an engine sound), Seats (taken of all) and Storage
  (the grid's size and its items, or none); a dropdown per option slot named by it, its choices by name, whose pick sends `ConfigureVehicle`
  ([Options](#options)), or for a slot of a single choice that choice's name as text; for a vehicle with attachments an Attachment dropdown, None first, whose pick sends `AttachVehicle`
  ([Attachments](#attachments)); the dropdowns it has no use for hidden. It closes when the vehicle is gone.
- **Getting out:** Exit vehicle in that menu, or in a rider's own menu (held right click on it, with the same seat rows) for the selected
  characters in its vehicle.
- **Selecting** (`VehicleMenus.Panel`, a mod object's panel, engine choice): a left click on a vehicle's body (its box and other body boxes, after the characters as
  nearest under the cursor, before the buildings) selects it as a building is (a gate): the building panels show its name, `Speed:` (km/h over
  the ground, along its heading), `RPM:` for one with an engine sound (as the info window's), for an air vehicle its `Mode:` and its `Height:` over what lies under it, the status word (Destroyed, Broken, else Normal) and a Condition bar of its health left (its number, the share as the
  bar, a tooltip of its state). Its selection is a building's under the vehicle's object key
  (`mod:VehicleFramework/vehicle <id>`), dropped when the vehicle is gone. `VehicleFrameworkMod.SelectedVehicle` gives a mod the selected
  vehicle (the one whose panel the host asked for in this frame or the last).

## Lights

A definition's `Lights` (`VehicleLight`: a place and a direction in the vehicle's space, and a colour, brightness, reach, cones and falloff
as a LIGHT record's, a car's headlamp by default) are its fixed lamps. They shine as the game's outdoor lamps do: on auto, lit only at night
(the renderer's rule for `WorldLightRule.Night`, the daylight factor at most 0.1), and only while the driver sits in the vehicle and it is not
broken. Its menu (and its riders') has "Turn lights off", or "Turn lights on" (back to auto) once off, for any selection (`VehicleLightsOrder`); the
switch is saved and in the state hash. Display only: drawn each frame at the vehicle's drawn pose (`VehicleDrawing`) as spots added to the
renderer's moving lamps through a Harmony patch (`VehicleLamps`, [PATCHES.md](PATCHES.md)); when the patch is not available, there is no
light and nothing else changes. While a lamp shines (its lights lit at night, `VehicleSnapshot.LightsShine`: the snapshot's `Night` is the
game's daylight factor, `WorldLights.DaylightFactor` at its hour, at most `NightDaylightLimit`, as the renderer and the sight map measure it)
its glass glows: `meitou_lamp_glow` (`mod/meitou_lamp.pu`), one additive point of the game's `kenshi_light_point1` on a tracked anchor at the
light's place set back into the lamp by a third of its radius (a glow on the glass stood out of it), size 2.2, tinted its colour, renewed
each frame for 0.25 s. A stopped mod effect's particles live out (the engine has no way to end them), so the glow is
many points each fading in and out over 0.25 s, emitted evenly so their sum stays steady: a single long-lived point stayed in the world when the
lights went off, and one point replaced in turn flickered (**Observed** 2026-12-01). Out, it fades within 0.25 s, its anchor renewed once more 200 units under the light first: a stopped
effect's points stay where it was, and a moving vehicle drove away from them; under the ground they fade out of sight. Unlike the game's lamps they do not count in the sight light level. Lamps on a deck vehicle's open deck
(`Node Light Mount`) are not supported: a stowed building leaves the lamps.

## Recover

A vehicle without a deck lying more than 60° off upright (`VehicleSnapshot.Recoverable`) offers Recover in its menu (`RecoverVehicle`,
`VehicleRecovery`, engine choice): it is set upright, facing its heading (its nose's yaw, its roof's when the nose points up or down), resting
on its wheels at mid travel on the nearest spot round it (rings 20 apart, out to 300; the first that is walkable, above the water and whose
footprint corners lie within 0.15 of its length of each other in height), still, its goal dropped, its riders seated. A water vehicle is set
upright where it is. Nothing happens without such a spot. A hull lying on the ground, standing with nowhere to go (`VehicleSnapshot.Stranded`:
the terrain within 1 of its body box's bottom; one that beaches on purpose too) offers Recover as well: it is put on the nearest water deep
enough for it within 200 m, and whoever stands on its deck is left where they stand. Not tried in the game yet. `RecoverVehicle.At` (a mod's recovery of a stuck or lost vehicle) moves any vehicle,
flipped or not, deck or not, the same way round that point instead: a ground one to the nearest such spot round it, a water one onto the nearest
water deep enough within 200 m; whoever stands on its deck is left where they stand. `PlaceVehicle` (a mod's teleport, the agent's `vehicle tip` test) sets a vehicle's
pose as given. **Observed** (the example buggy tipped upside down by `vehicle tip` on a desert slope): Recover set it on its wheels beside where
it lay.

## Drawing

`WorldSnapshot.Vehicles` (`VehicleSnapshot`: definition, origin, turn, each wheel's steer, roll and drop, riders, speed, goal, path points
left, held) is drawn by
`VehicleDrawing`, between the last two snapshots: each part and wheel mesh a real world object (`MovingMeshes` in `WorldObjectRenderer`, its
material from the mesh's script), lit, in every shadow mode and the traced scene, on Vulkan and Metal, with motion vectors
([render-objects](../MeitouClient/docs/render-objects.md#moving-meshes)). A wheel sits at its mount less its drop, steered about up and rolled about its x
(`Mirrored`: turned half a revolution). A `Drivetrain` draws the drive axles with them: from the centreline at its `Height` (default the body box's bottom) and
the wheel's z to that wheel's centre, so each follows its wheel's drop; each its `Mesh` (a rod of radius 1 along z from 0 to 1) at its
`Radius` (default 0.25), stretched to its length. The shaft and differentials they come from are the mod's body meshes. Without the object renderer the meshes are loose pieces (`DebrisRenderer`, no shadows). A spinning
wheel on the terrain kicks the ground's own dust (`ModContext.GroundEffect` for the point under it, played as a mod effect lit by the scene)
every 0.15 s, where the camera sees it, none on water or a floor; as a mod effect it does not go through the footsteps' 100-kick pool (four
spinning wheels filled it, and the footsteps' dust was refused). A vehicle pulling away (moving past 0.5 m/s within 1.2 s of standing still)
kicks the same dust under its driven wheels. So does a grounded wheel sliding: the ground crossing it at 2.5 m/s or more while its push uses 0.95 of its grip (a
turn taken too fast; `VehicleDrawing.Slides`). Dust is kicked only from loose ground: the wheel's contact's ground type ([Ground](#ground),
`WheelView.Ground`) Sand, Dirt, Mud or Snow (the original's dry flats and ash), never Grass, a floor, water or a vehicle's deck (Metal; the
terrain under a deck is not asked).
A mesh's script material is read as the game's objects' (`MaterialResolver.FromScript`); a pass with `diffuse vertexcolour` (Ogre's colour
tracking) multiplies the diffuse by the mesh's vertex colours (none of the game's own scripts track the diffuse: two track the emissive), so a
mod bakes its shading and tints into them over shared textures. The diffuse map's alpha is its shininess
(**Verified**, `Frame/Shaders.cs`: `gloss = base.a` for a material with no alpha source), so an RGB map draws fully shiny; **Observed** (macOS,
Metal, a desert scene by day, 2026-11-28) an RGB-only baked atlas drew the car chrome-white, and an alpha of 0.1 to 0.4 drew it matte.
**Observed** (macOS, Metal, 2026-11-28, the example mod's car on a desert save): the car and its rider cast the sun's shadow. **Observed** (same
setup, the 45 kW buggy, 700 kg, rear-wheel drive): climbs an 18 degree desert slope at 7 m/s; its driver drawn tilted with it.

## Hitting characters

A definition with `Impacts` (`CharacterImpacts`: `MinSpeed` 30, `HeavyMass` 2000 kg, `Blunt` 100, `Cut` 0, `Parts` 2, `KnockOutSeconds` 15, `Bounce` 0.6, `Lift` 0.3) meets
characters
(`VehicleCollisions`, serial, after each tick's physics step; without it the body passes through them, as a cart or bicycle may). All of it is
engine choice: the original has no vehicles.
- **Contact:** a standing character (not down, in no seat) whose footprint circle (`CombatSteering.Radius`) overlaps the body box in X/Z, and
  whose 18-unit height overlaps the box's (from 4 below its bottom); the normal is horizontal, from the box's nearest point toward it. A passenger on its deck is not met.
- **The hit's speed** (`VehicleCollisions.Push`) is the speed the body itself drives into the character at: the body's own velocity at
  the contact along the normal, less the character's own while that takes it away from the body. The character's motion toward the
  body never counts, so one that walks or runs into a vehicle (from behind one driving off, into the side of one passing, into one
  that stands) meets no force from it: nothing happens to either. Before, the two motions were summed, a character catching up with
  a slow car was knocked out by it, and the "stop" pushed the car on by the character's speed.
- **Below `MinSpeed`:** a vehicle no heavier than `HeavyMass` stops against it (that part of its motion taken out of the body); nobody is hurt. A
  driver stuck there backs off and tries round ([Driving](#driving)). A heavier one is not stopped: from 3 units/s on the character is
  run over, a hit as at `MinSpeed` (a heavy body that only drifts runs nobody over).
- **At `MinSpeed` or more**, a hit; the same vehicle does not hit the same character again within 30 ticks:
  - **Vehicle:** the momentum exchange of the two masses with a restitution of `Bounce` (the character's weight with what it carries, `VehicleWeights.Person`) is taken from the body: a 1 t car loses about a sixth of its speed to each armoured person it hits and is stopped by a crowd (under `MinSpeed` it stops against the next one), a 40 t body loses half a percent.
  - **Damage:** `Blunt` and `Cut` are the damage of a reference hit, 1000 kg closing at 10 m/s (`CharacterImpacts.ReferenceMomentum`); a hit
    deals them times mass (`HeavyMass` at most) x the hit's speed (`MinSpeed` at least) over that, shared over `Parts` body parts chosen as a blow's (blunt is mostly stun, its permanent share
    the data's `blunt permanent organ damage`; cut is permanent and bleeds). No armour. The character is knocked out for `KnockOutSeconds` when
    still up.
  - **Throw:** the character gets `CharacterCold.Strike` (`RagdollStrike`: the body box's pose and motion as it struck), whatever the ragdoll
    options. Each body of its new ragdoll takes, along the contact's horizontal normal, the box's velocity at its centre plus `Bounce` of the
    closing speed, `Lift` of the closing speed upward, and 0.3 of the box's sliding speed across the contact. A body whose shape (a sphere's or
    capsule's radius, half a box's least side) is not within 0.25 of the box takes 0.7 of that change, so the upper body over a low bonnet clears
    it and the swept legs lead into a tumble. The hit is found a tick late, with the box already into the character: a body centre within its
    footprint goes out through the side or end it came in by (back along its motion against the box), not the nearest one. One without a ragdoll
    slides off at the speed the box gives its hips (9 up).
  - **Afterwards:** each vehicle with `Impacts` or a `Deck` is a kinematic compound in the ragdoll scene (`VehicleObstacles`,
    `MovingObstacles`): its main box, its other body boxes (not one with `BodyBox.Carries` off: the square round a rotor's blades is nothing to lie on; a rider thrown from a crashed helicopter starts at that height, landed on it and froze there, in the air over the wreck) and its deck's fence, and its ramp's plate as a second one, set each tick to the
    body's pose. While ragdolls move, a set obstacle is not put there: just before each ragdoll step it is given the velocity that sweeps it
    from where its body is to where it was set over that step (`MovingObstacles.Drive`). The vehicles step in game ticks and the ragdolls in
    steps of their own (one per tick at 1x, one per 5 ticks at 5x), and a pose jumped to sank the ragdolls on a deck through it (the contact
    pushes out at a capped speed); swept, the deck carries them. The ragdoll of a character it struck passes through
    it for 12 ticks (`BodyTag.Passes`, from `RagdollStrike.Obstacle`), so its new bodies, which start inside it, are not pushed out of it (out of
    the top, onto the deck) but fly; every other ragdoll keeps touching it (the whole body switched off for those ticks let the bodies lying on
    its deck fall through it whenever it struck someone). Ragdolls land on it, slide off it and are swept by it, and nothing pushes it back. Frozen
    ragdolls are kinematic too and are passed through. A ragdoll settles by what it touches (each of its bodies notes, in the contact callback,
    whether it touched the ground or a building, a static, or a vehicle, `BodyTag.TouchedGround`, `TouchedObstacle`): on statics only, by the
    original's rule; touching a vehicle, only once that vehicle has been calm (jolt under 1 g, the crash measure's `CrashState.Last`; tilt under
    20°; its ramp still; and, when the body also touches the ground, not moving) for 1.5 s and 0.6 of its bodies are still against the deck under
    them (`MovingObstacles.Unrest`, `RagdollSystem.SettlesOnObstacle`). It then freezes onto the vehicle: each body's pose kept in the vehicle's
    space, put each tick where the vehicle's body is in the ragdoll scene (`RagdollSystem.Ride`; kept against the pose last set instead, the
    bodies lay a tick's motion off the deck, inside the hull while it rose or pitched). It wakes where it lies, at the vehicle's motion there,
    when the vehicle jolts past 1.5 g, tilts past 20°, moves its ramp under it, moves off while the body also lay on the ground, or is gone.
    A body frozen anywhere else wakes when a moving vehicle (or its moving ramp) presses into it. So a thrown body flies on until it lands on
    the ground or back on the vehicle (the original freezes a body once it lies still and has no moving ground; frozen in place on a deck, it
    hung where the vehicle had been). One getting up there that is not over a deck (`CarrierSpaces.Over`; over one it is taken aboard) stands on the ground under its root, not
    in the air.
    **Observed** (the barge standing, a squad member on its closed deck, rolled 30 degrees): 8 s later its ragdoll lay on the deck unfrozen;
    driven off then, the barge carried it 50 m, and once it stood it was aboard again.
  - **Dodging** (`VehicleHorns`): a vehicle with `Impacts` driving at 5 units/s or more, not held, sweeps a lane (from where it ended the
    tick before): the body's width plus 6 and the character's radius each side (3 more for one noticed already), from its back to 2.3 s of
    its ground speed ahead of its front (behind it while it backs), within 20 above or below. A character standing in it (not down, carried,
    seated, held, caged, in a bed or on a deck) that yields is noticed, unless it is fighting or standing at its work: under 1 unit/s with
    the task of a machine, a building site, materials, prospecting or a patient, or its package's post (a shop's counter, a guard's,
    defensive or general node, a throne, sitting around). Who yields: one of the driver's faction; else not one whose squad's
    package attacks neutrals on sight (goal 21 ATTACK_ENEMIES_AND_NEUTRALS: the wild predators, whose factions are neutral to everyone), nor
    one that the driver takes for an enemy or that takes the driver for one (`CharacterFacts.RegardsEnemy`: the squads' temporary enemies,
    else the factions' relations); everyone else does (neutral and friendly people, peaceful animals). The rest stand and are run over.
    The driver sounds the horn when it notices one (`Vehicle.HornTick`, published as `VehicleSnapshot.HornTick`): 1 s long, again only once
    it has been silent for 0.25 s, everyone noticed while it sounds hearing that one. 0.3 s after hearing it the character steps out
    sideways at its top speed, to the body's side it is on, facing that way, whatever it was doing, until it stands 15 past the lane's edge
    (or the body has passed); its path is kept. Then it stands still for 0.5 s (a hold, `CharacterCold.ModHold`, of a carrier that is not a
    vehicle), so it does not walk straight back in; stepping again, or a fight, ends the pause at once. The engine moves it:
    the framework publishes a lane of its own round each stepping character (`CarrierSpaces.SetLanes`, `MovementSystem.Dodge`). A character
    is remembered 2 s after it left the lane: back in it then, it steps out at once and is not honked at again. A vehicle without a driver, or
    with no horn (`Horn` null), is not honked from: the character steps out 0.3 s after it is noticed.
  - **Horn** (`HornDefinition`: `Pitch` 420 Hz, `Interval` 1.25, `Harmonics` 8, `VolumeDb` 0, `Reach` 1500; the default a car's twin horn):
    `VehicleHornAudio` plays a `HornSynth` at the vehicle when its `HornTick` moves on, one at a time for a vehicle (display only): two
    buzzing notes, `Pitch` and `Pitch` x `Interval` (1: one note), each the sum of `Harmonics` harmonics at 1 / k, faded in and out over
    20 ms. `tools/EngineSound horn [--pitch hz] [--interval ratio] [--harmonics n]` renders one to a WAV file.
    **Observed** (the example barge, 40 t with the buggies' impacts, driven north at 5-7 m/s): three characters stood in its path 50 m ahead
    stepped out of its lane to both sides and were not hit; three put 4 m before its front were run over, two knocked out with their worst
    limb at 19 and 60 percent and thrown about 6 m ahead.
  - **Blame:** with a driver, the hit counts as the driver's landed melee blow (`CombatSystem.ModBlow`): the crime, relation, defeat and alarm
    rules of a punch (`BlowConsequences`). A player's driver also gets the Assault an attack order gives. The victim's melee alert follows
    (`RetaliationSystem.ModBlow`): its squad tags the driver TEMP_ENEMY and the protectors of both squads replan. Each of the victim's squad mates
    within twice its sight range of it has its hearing of the driver alarmed, so it senses the driver though the victim lies out cold. A driver
    at speed drives on; one stopped is drawn into the fight and gets out ([Fights](#fights)).
- **Observed** (macOS, Metal, 2026-11-28, the example buggy, 700 kg, `Blunt` 120, `Cut` 15, before `Bounce` and `Lift`: a bounce of 0.2, no lift):
  - A squad member hit at about 9 m/s folded over the front of the frame, was carried a few metres and went under it.
  - At 13.6 m/s the hit cost the buggy 1.4 m/s and threw her 26 m.
  - A neutral Shek warrior run down: the driver was booked for Assault on the Shek Kingdom. The other warrior, spawned 20 m away in its own
    squad, attacked the driver, who got out and fought.
- **Observed** (macOS, Metal, 2026-11-29, the example buggy, defaults `Bounce` 0.6 and `Lift` 0.3): hit at 16 m/s, a squad member's hips and legs
  left at the ragdoll's 20 m/s cap and its upper body at 18 m/s, rising about 5 m/s; she landed 22 m ahead.

## Water

A `Water` vehicle (`HullDynamics`), with the same scene, driver, orders and seats:
- **Floating:** nine points of the body box's bottom (corners, edge middles, middle) each push up by a spring of depth under the water level
  (stiffness so the design mass floats at `Draft`: a heavier load sits it deeper, [Load](#load)), damped at 0.6 of critical; with no point wet only the body's collision holds it (aground).
- **Moving, afloat:** the drive along the hull is the power over the speed (0.5 m/s floor), as on wheels; the water's drag is `Drag` x speed²
  along and `SideDrag` times that across (plus half the mass, with its load, per second of the sideways speed); the driver's brake is the screw
  astern, the definition's `Braking` against the way it goes down to a stop (set it for a boat: the default is a car's 0.8 g; before, a hull
  only coasted, and a light fast one ran 40 m past its goal).
- **Turning** (engine choice, between a car and a tank, no flow simulated): the rudder turns the hull by the water that passes it,
  whichever of two is more: its own way (the turn rate that keeps its arc at `TurnLengths` body lengths, 1 by default, no more than
  `TurnRate`), or the screw's wash on the rudder while the engine pushes (`Wash` of `TurnRate`, 0.5 by default, in full from 4 % of
  throttle; a third of it astern; 0 for a hull without a screw). So a ship turns short with a kick of the engine, slowly, and
  not at all lying still with the engine idle (first the steering set the turn rate whatever the speed, and a ship turned on the spot
  like a tank; then it turned only by its way, as a car, and a 40 m barge took a minute and a half to come about). Positive steering
  swings the nose toward +x going ahead and the other way astern; the rate is followed at 3 per second. The keel holds the hull at
  its **pivot point**, a quarter of its length toward the end it moves to, so the other end swings out as a ship's stern does.
  The driver steers a hull by the angle to its aim (full rudder from 35 degrees off) and slows for a turn: its top speed up to 30
  degrees off the bow, down to 0.4 of it from 85 on. Its throttle answers the speed it lacks five times harder than a car's (full
  from 4 units/s under): on a car's gain the example barge held a third of its throttle and made 21 units/s; it makes 25. **Observed** (2026-12-03, the example barge, 126 t, 40 m, `TurnRate` 0.15): sent
  back the way it came at 21 units/s, it slowed to 10, came round 150 degrees in 40 s on an arc about 35 m across and went on (75 s
  and more before, 90 on the car's arc).
- **Keeping clear** (engine choice, `HullEvasion`): each tick a driven hull under way looks 12 s ahead, both going on as they go, for
  another hull its body would come within 12 units of. The one that gives way heads up to 45 degrees off its way (more the sooner they
  would meet; a side once chosen is kept 2.5 s) and, within 4 s of one ahead of it, slows to that one's speed along its way (a quarter
  of its top speed at least); the other stands on, and from 3 s both act. Who gives way: to a hull lying still or going nowhere,
  everyone; of two head on, both, each to its right; the one astern of another; of two crossing, the one with the other on its right;
  within a column of hulls, by its own rules ([Columns](#columns), at sea). Hulls lying still with no goal, or until their turn in a column comes, are closed water for the searches, and the chart
  vouches for no cell one lies in. Not while steered by hand. It lessens bumps; bodies that meet still collide.
- **Helm:** a hull is steered by hand as a car is ([Driving](#driving), direct control): straight at the point, whatever lies
  between (it is for laying a hull against a shore), astern toward a point behind within 10 m at half its top speed, its full
  turn from 35 degrees off its way. A hull that beaches does not end its move by touching the ground while steered so.
- **What a hull needs** (`VehiclePaths.HoldOf`): water as deep as it floats now (`Draft` x its mass with its load over its design
  mass) x 1.15 + 1, its half width + a quarter of its width + 2 clear to each side of its way, and no building's collision from its
  bottom to its top. A convoy's way is searched for its deepest and widest member.
- **The chart** (`SeaChart`): the whole heightmap read once in the background (about 0.6 s, from the first driver of a hull on) into
  cells of 8 x 8 samples (14.4 m): the water's depth over the highest and over the lowest sample of each (in quarter units, 63.75 at
  most), so a strip of land one sample wide shows (the walkability's terrain away from the loaded area, and any decimated heightmap,
  lose it), and each cell's distance from the shore (cells with less than 0.5 m of water over their highest point).
- **Paths** (`WaterPaths`): A* over the chart from start to goal, as far as it takes (a 16 km way: about 25 ms; across the whole map: 0.4 s), over the world and 40 cells (5.8 km) of sea round it: past the world's edge the water is taken as deep and clear, for the searches and for the columns' look at the water beside them (parts of the coast are reached only by going round outside); not within 4 cells of the chart's own edge (in open water an edge is as short a way as any, and the chart vouches for no cell there: a way along it was searched cell by cell for 27 s). A cell is passable
  where some of it is deep enough; it costs 1 from 150 m off the shore on, rising to 5 at the shore (squared), twice that where not all
  of it is deep enough: the way leaves the shore, runs along it about 150 m off and cuts across bays, however far the goal. Where the
  chart vouches for the hull (the cell and its eight neighbours deep enough all over) its cells are the way. Every other stretch (near
  the shore, in a channel, at both ends) is searched over 1.6 m cells within 3 chart cells of the chart's way: a cell is open where the
  terrain at full resolution lies deep enough at its middle and at four points the clearance round it, and no building collision
  triangle (exact triangle-box test) crosses the hull's band over the cell itself (the walkways' posts, piers, stilt houses: low
  walkways fence water off, as in Shark); a cell within 2 of closed water costs double. A stretch with no way through closes the
  chart across the corridor where the search ended, and the chart is asked again (40 times at most). Then stretches are replaced by
  straight lines wherever the hull passes at no more cost than the stretch (so no corner is cut nearer the shore than the search
  went), and the corners left are rounded twice. The start takes the nearest open cell within 12 cells.
- **A goal on land** (or anywhere the hull does not float) ends at the water nearest it that the hull reaches: the chart's nearest
  passable cell within 35 cells (500 m) of it, and when no way leads to that one (a pond, the far side of a spit) the nearest one
  within them the search did get to; the last stretch then ends at the open cell it reaches nearest the goal, which must lie by that
  chart cell. A goal farther from any water gets no way (a hull that beaches, too: it does not cross the sea for a shore it cannot come near). Without the heightmap: one search over 1.6 m
  cells, 400 a side at most, on the walkability's terrain. On a worker (at once when paths are synchronous); a building still being
  read counts as none.
- **Beaching** (`WaterHull.Beaches`, engine choice; the example landing craft's): the water path to a goal goes on from its last open water to
  the goal itself, and to a goal no open water leads to (past a walkway) the path is to the reached open water nearest it, then on to the
  goal. The driver never backs up to the aim (it lands bow first, turning round on the water). The move ends when the hull comes to touch
  the ground: the terrain within 1 unit of a point of the body box's bottom (corners, edge middles, middle); not while it leaves a shore it
  touched.
- **Spawning:** a `SpawnVehicle` of a water vehicle goes to the nearest point within 200 m where the hull holds with its footprint radius of
  open water round it, floating at its draft; with none it is not made (log line, and the player is told). A ground vehicle is not made where
  the ground is more than 1 m under the water (the same).
- **Observed** (macOS, Metal, 2026-11-28, the example mod's kayak, 185 W rider): paddles at 2 m/s, floats level, reaches and backs up to goals
  on open water; around Shark the low walkways close the water into pockets, and a goal beyond them gets no path.
- **Observed** (macOS, Metal, 2026-12-03, the `marine` save, six of the example hulls off the south-east coast):
  - One cod sent 16 km up the east coast: planned in 25 ms, 18 points, 150 m off the shore all the way, in at the goal.
  - All six in group speed, 3 km over open water: see [Columns](#columns), at sea.
  - A goal 40 m inland: the cod went into the cove nearest it and stopped at the last open water.
  - Orders every 0.28 s at a point behind a cod: astern at 23 units/s, slower as it neared, stopped 4 s after the last order; at a
    point on the land ahead: 43 units/s onto the beach, where it stayed.
  - Not looked at: a column through a narrow place, a search that has to close the chart, two hulls meeting head on, a goal far
    inland, the map picture (hulls have none).
- **Observed** (macOS, Metal, 2026-11-29, the example landing craft, 12 t, 150 kW, east of Port South): given a goal 80 m inland it turned and
  ran 50 m to the beach at 3.6 m/s, its move ending as the hull touched the bed in about 1 m of water; afloat, its ramp lowered to 1 m under
  the water (stretch 1.43) and a squad member on the shore swam out, climbed it and walked to the deck's middle.

### Wakes

A hull under way marks the water in two ways, both display only and both the game's own looks:
- **Foam** (`WakeEffects`, `mod/meitou_wake.pu`): for the 6 water vehicles nearest the camera within 250 m that are afloat (the body box's
  bottom under the water) and faster than 0.3 m/s, a trail from the end they leave behind (fresh churn, and residue that stays 6 to 9 s and
  spreads) and, from 0.8 m/s, a wash at the end they push ahead; backing swaps the ends. The particles are the base game's wading foam
  (its `Wade-base`, `Wade-splashes` and `Wade-residue` materials, what a swimmer leaves), flat on the water 2 cm over it, on tracked points
  so the foam stays where it was laid. Adapted to the hull: sized by its beam (the systems are drawn for a 1 m hull; 0.7 to 1 of that by
  its speed's share of its top speed), and one of three systems by rate (1, 3 or 9 particles a second) for its speed over half a patch's
  width (1.2 beams), so the patches overlap behind a slow barge and a fast skiff alike. Two effects a hull of the engine's 64.
- **Waves** (`HullWakes`, a Harmony patch, [PATCHES.md](PATCHES.md) "Hull wakes"): while the game's "Water contact foam, wakes and ripples"
  switch is on, each hull afloat within the wave field's window round the camera's target is given to the field as the characters' bodies
  are: capsules along its length at the water's level, up to 5 rows across of at most 1 m radius, each at most 10 m long, the outer rows
  ending sooner at the bow. The field does the rest: a bow wave, a hollow and a V of ripples behind, foam where the hull cuts the surface.
  Nothing with the switch off or the patch not installed.

**Observed** (2026-12-03, macOS, Metal, the switch on, the example mod's skiff at 7 m/s): a V of ripples from the bow, a white wash of the
field's foam two hull lengths behind it and a line of foam patches along its track for about 40 m; the sampan at 3.6 m/s: foam at both ends
and a faint trail. The corvette's and the barge's were not looked at; the fresh foam's brightness was set once by eye (`meitou_wake.pu`).

## Flight

Engine choice, all of it: the original has nothing that flies. An `Air` vehicle is a helicopter (`FlightDefinition` on
`VehicleDefinition.Flight`; `FlightPilot`, `FlightDynamics`, `FlightSpots`, `FlightState`), with the same scene, orders, seats, crashes
and health as the others. It stands on its `Wheels` as a ground vehicle does (at least three, none driven, brakes on: it does not taxi).
It is meant to be risky: light, knocked about by the air, broken by a hard knock, and whoever leaves it in the air falls.

- **Lift:** from its engine's `Power`, its `RotorRadius` and its mass with its load, by the momentum theory of a hovering rotor
  (`FlightDefinition.Thrust`, `HoverPower`, `Climb`; `Efficiency` 0.62 of the power becomes lift): the most it lifts is the cube root
  of 2 x the air's density x the disc's area x that power squared, and it climbs at what the power left over from hovering lifts
  its weight by, `MaxClimb` at most (80 units/s). A stronger engine or a larger rotor lifts more and climbs faster; a heavy pilot
  with a full backpack climbs slower, and one it cannot hover with by 4 % to spare or climb with at 4 units/s does not take off
  ("... is too heavy to take off."). The lift acts along the body's up at its centre of mass.
- **Flying** (`FlightDynamics`, each physics step): the rotor gives the lift that holds its weight and the rise its pilot asks
  (answered at 3 /s, within half of gravity either way, within the most it lifts). To move over the ground it leans: toward the
  speed it lacks (1.2 /s) and against the drag at the speed it has (`Drag` x speed²), no more than `MaxTilt` (0.35 rad). Its
  attitude is set by turning the body's spin toward the one that closes the lean (3 /s of the angle, 1.6 rad/s at most) and the
  heading (`TurnRate`, 1.2 rad/s), followed at 4 /s: loose enough to sway and overshoot. On its wheels with the rotor carrying
  under 0.6 of its weight the ground sets its attitude.
- **Gusts** (`Gusts`, 14 units/s² on its design mass; 0: still air): a push that wanders in strength and direction over a few
  seconds, blowing harder now and then, each vehicle's its own, tipping the body as it pushes. The pilot only answers what it has
  done, so the machine drifts a metre or two off its line, more when light, and sets down a little off its spot.
- **A flight** (`FlightPilot`, each tick; `FlightPhase`): sent somewhere while `Parked`, it runs its rotor up (`Spool`,
  `SpoolSeconds` 3), rises straight up over where it stood (`Climb`: 12 units/s at first, faster with height) to 0.6 of its
  `CruiseHeight`, then flies there (`Cruise`) at its `TopSpeed` or what its speed mode allows ([Convoys](#convoys); several
  sent together fly as a wedge, below), nose first, slowing to stop there; within 30 units and under
  40 units/s it has arrived. No search: it goes over everything. A leg heads up to 0.3 rad to one side of its goal at first (the
  side by the goal and the vehicle) and comes round to it over the last 900 units: no pilot flies a ruler's line.
- **Wedges** (`FlightWedges`, engine choice): the air vehicles one move order sends fly as a wedge pointing the way they go: the
  nearest to the point leads and goes to the point itself, the others take the rows behind it as they stand (two, then three, then
  four; a last row short of its count is centred), neighbours 3.4 radii of the largest lifting rotor apart and rows 5 (the room a
  follower needs when the one ahead brakes). Each is sent to its place of that wedge at the point, so they arrive spread as they
  flew. Nobody sets off before all are up: the leader waits at its height, a follower that is up waits where it is (off on its own
  leg it crossed the others' ways). On the way a follower flies at the velocity the leader asked for last tick (not the one it
  makes yet: it brakes with the leader, not a second after it) and toward its place off the leader (0.3 /s of what it is off, 0.3
  of its top speed at most), its nose the way the leader goes. The leader keeps to 0.85 of its slowest member's speed (the top
  speed, or a walk or run mode's cap; group speed adds nothing here), less the farther a follower is behind its place (from 150
  units, down to a stop over 600 more), eased (80 units/s² down, 25 up). All of them hold one ceiling (below), the highest any of
  them asks. One that arrives or gets another order has left; without its leader, or with one member, the wedge is over and each
  flies its own leg. One lost on the way (its pilot gone, broken, falling, held by something, stopped or ordered out, not able to
  take off, taken out of the world) stops the others where they are, hovering, as a column's does, and the player is told: "The
  flight stopped: ... is broken.", "... lost its pilot.", "... got stuck." or "... dropped out."; all of them stopped at once is
  the player's stop and tells nothing. The same ones sent again keep their places. Not saved.
- **Keeping apart** (`FlightWedges.Apart`): any two air vehicles, in a wedge or not, whose rotors' sweeps are or would in 1.5 s be
  within 0.15 of both radii and 50 units of each other, at heights within 40 m, are pushed apart over the ground (2.5 units/s per
  unit too near, 220 at most); one standing only pushes. While their sweeps overlap from above the lower one does not rise to
  within 13 m of the upper one, nor the upper one sink to within 13 m of the lower. Not over the last 2.5 m of a landing. Another
  one in the air is no ground to climb over for the looks down.
- **The search for a spot** (`FlightSpots.Find`, `Likely`; `FlightPilot.Look`): rings 25 units apart, their points 100 apart at
  most, out to 250 m round the point; the ones that came together (a wedge) all search round the order's point, so they come
  down by each other. A point is first judged by what is known without the scene (`Likely`: the ground's height, walkable, level
  under its wheels, no tree's trunk within its sweep); only round a likely one is the scene asked for (a rotor's width of it),
  the search waiting there until it is built. Before, the scene had to be built all round the search first. Another air
  vehicle hovering over a point is not what lies there (they hover all round while they look). Spots keep apart: from one still
  in the air the room two keep there and 20 units, beside one that stands both rotors' radii and 20. A spot more than 40 m from
  the point is not taken while another is still coming down by the point: it waits 3 s and looks again, and takes the place
  beside that one once it stands. Nothing in a whole round: again after 6 s, and after three rounds it stops looking, its mode
  becomes fly and hover and the player is told ("... finds no place to land within 250 m: it stays in the air, set to fly and
  hover."). `FlightDefinition.Wade` (units; 0: dry ground only) is how deep the water may be where it lands: water does an air
  vehicle no harm. With the trace on a `flight-spot` line says what a search found and why its points were refused (for the scene's refusals, the reason of the first, nearest one), and a
  `flight-spot-waits` line once a second where it waits for the scene. The looks down of the search start from over the ground
  at each point, not from the vehicle's height (a look reaches 150 m down: from a 200 m ceiling it met nothing, every spot was
  refused, and the search only worked once it hovered low). It begins on the way in (`FlightPilot.Cruise`); only one that hovers
  at the end of its leg counts rounds and gives up. One that comes down alone starts down at once, with others by it each after
  its own wait.
  **Observed** (2026-12-04, the same marsh leg): all three had their spots within 1.5 s of starting to look, 250 m out, 8 m,
  22 m and 30 m from the point; the leader started down 2 s after it arrived (before: 12 s to 40 s of hovering). A Firefly sent
  onto a tower's roof 66 m away landed on it, and its seven riders got out onto the roof.
  **Observed** (2026-12-04, a town on a small island in a marsh, three of the example mod's Fireflies): one came down on the
  point, the others first found spots 150 m off, waited, and came down 20 m and 25 m from the point beside it.
- **Coming down** (`FlightPilot.Descend`): each waits up to 4 s of its own (by its id) and then comes to its own pace over 3 s
  (0.8 to 1.15 of `FlightDefinition.DescentRate`, 90 units/s), so the ones that came together do not touch down as one. It keeps
  that pace for as long as it can still brake to its `TouchRate` by the last 1.5 m at a steady 20 units/s² (the speed for the
  height left is the touch rate and the root of 40 times it), and touches at the touch rate. Observed (the example mod's Firefly,
  touch rate 12): from 48 m in 11 s, the last 15 m in 2.7 s, no damage. Before, it slowed evenly all the way from 50 m up and the
  last 15 m took over 10 s; before that, 3.5 m/s all the way. The braking it counts on is no more than 45% of the lift it has
  over its weight (3 units/s² at least): a loaded one brakes earlier. Observed (a Firefly at 4716 kg, every attachment and
  seven riders, from 25 m onto a roof): at 20 units/s² it asked for more than its rotor gave and touched at 5.2 m/s; now at
  1.1 to 1.3 m/s.
- **Steadiness** (`FlightDefinition.Steadiness`, 0 to 1; 0 by default): a mod's word for how steadily a machine flies. By this
  share its gusts and its wandering go, and its attitude follows what the pilot asks up to four times as fast. Observed at full
  speed (the example mod's Firefly, 0.7 against 0): mean sideways lean 0.036 rad against 0.055; in a hover not measured cleanly.
- **Even speed**: what holds it back (the ground and the things ahead) lets go at 25 units/s² only, and its looks reach as far as
  the speed it means to fly needs, not the speed it has: before, a thing ahead held it back, fell out of its look as it slowed,
  let it speed up and came into its look again, its nose up and down until it had climbed enough. Observed (the jungle leg): the
  speed it asks for changes 1.7 to 2.3 m/s a second on average, against 4.5; the `flight` line's `jitter` is that sum.
- **Landing together** (`FlightSpots.Taken`): no spot is taken within both rotors' radii and 20 units of another air vehicle's:
  the spot that one found, where it stands or comes down, or the point it looks for one round. So each of a wedge lands on safe
  ground by its own place, which may be some way off it where the ground is poor. No spot has a tree's trunk within its sweep
  (`FoliagePosts.Near`: a trunk is too thin for the looks down to find).
- **Seeing** (`FlightPilot.Level`): the things that stand on the ground (walls, towers, rocks, trees) are only in the physics
  scene, built a tile at a time ahead of each vehicle, and a tree there is a thin post. So: six lines of looks down across its
  sweep that move across it from tick to tick, as far ahead as it takes it to stop; six looks straight ahead at its rotor's and its
  skids' heights (a look along its way meets a mast or a trunk long before one straight down happens on it); what they meet over
  4 m high is kept in mind for 20 s (`FlightState.Seen`) and counted every tick. One it cannot climb over in time it slows for,
  and goes round to the side it is nearer to pass on. Trees it knows without looking: `FoliagePosts` notes every post's top by
  256-unit cells, and asks the foliage for the zones up to 900 m ahead on its leg (`Scout`, one zone every 15 ticks at most; only
  zones the simulation asked for are read, so a run does not depend on what the renderer placed).
- **The survey** (`FlightSurvey`): the top of the tallest thing in each 128-unit cell, read from the triangles the engine has
  gathered for a zone's buildings and foliage (`IRagdollEnvironment.Buildings`, `Foliage`: a zone's, 460 m square, gathered once
  on a worker and kept by 32-unit cell), without building anything into the physics scene; 48 cells a tick at most, read again
  when something is built or ruined. The scene itself is built a 32-unit tile at a time, 8 tile units a tick for all vehicles (a
  tile with anything on it costs 5): under two tiles a tick over a forest, where a wedge at speed needs dozens, so a pilot that
  waits for the scene crawls. A pilot asks the survey along its leg 900 m ahead, as wide as the ones it leads fly: what stands
  as high as it flies it is 30 m over before it gets there, at the long look's easy climb (so no slowing and no bend for it);
  in the near look a surveyed thing counts as one its looks met; and its sight reaches as far as the survey knows.
  **Observed** (2026-12-04, the jungle leg below, the usual tile budget): 130 s, 19 % of it under 20 m/s, one unbroken climb
  from 900 m out to 300 m (over a single thing 265 m tall), against 183 s and 53 % without the survey.
- **The ceiling** (`FlightState.Hold`, in `Cruise`): the height it holds on a leg is an absolute one. It goes up at once to what
  the ground and the things ahead ask (its cruise height over the ground; 30 m over the top of a thing that stands within 15 m of
  its own height or higher, its clearance over a lower one; over trees 30 m over their tops' mean and its clearance over the
  tallest), and comes down only as it flies on, 100 m over 2 km. So the first tall tree or wall takes it up and it stays there:
  a forest is flown over at one height at full speed, and a valley behind a mountain is come down into gently. Before, it climbed
  for each obstacle and sank behind it, and slowed for every one.
- **Bends** (`FlightPilot.Bend`; one alone or a wedge's leader, not one flown by hand): a thing that stands as high as it flies
  (within 15 m under its own height, or higher) does not raise the ceiling by itself. Where the look along its way then allows
  under 0.8 of the speed it wants (it cannot climb over it in time), it tries the bends 0.25, 0.5 and 0.75 rad to either side,
  the smallest first: one along which the ground, the trees and what it has in mind (`Free`: no looks, what it knows) allow 0.9
  of that speed is flown, looked along as its way is, on the same side until its own way is free again; it heads for its goal
  again from where it then is, and has not gone up. No bend free (a wall, a forest, or the thing met too near), or the third
  thing bent round within 1.5 km (a forest of them): it goes up 30 m over such things, slowing for the climb, and the ceiling
  keeps it there. A wedge is one: its leader bends for all it leads (as wide as they fly, for what any of them has in mind, when
  any of them is held under its speed), they follow it round, and they go up only when it does, all of them and as high as the tall things on
  any one's way need (before, the threatened one went up alone and the others a moment later). The leader keeps to the least
  speed any of their looks allows, so they slow together rather than one falling behind. The trace has a `flight-bend`
  line when no bend is free (each bend's speed and what held it: g ground, t trees, s something in mind) and `dodge` and `raises`
  on the `flight` line.
  **Observed** (2026-12-04): on the jungle leg below one alone or leading bent in 24 of 452 samples and the leg took 150 s
  against 162 s. A wedge of three has not been seen to bend: on that leg and past a tower stacked on open ground it found no
  bend free and went up. The tower was met 46 m ahead, and three flying 40 m wide need about 85 m to step aside at 24 m/s.
- **Sight** (`FlightPilot.Sight`): it flies no faster than it stops from, at its full lean, within the scene built ahead of it
  (6 m/s at least), since a wall is in the scene only about a second before it gets there at speed; the scene is built along its
  way as far as it takes it to stop from its top speed (`VehicleSystem`, with what the tile budget gives). Once it is 15 m under
  30 m over the tallest thing it has met lately (`FlightState.Tall`, forgotten as the ceiling comes down) or higher, it flies as
  fast as it likes: what stands that high it passes over, and what stands higher is the risk it takes. One flying higher than
  its clearance over the bare ground is not frozen for a scene not built yet (it was, in mid-air, for seconds, and was run into).
  A wedge's leader sees for them all: its sight and the scene built ahead of it are as wide as they fly, its followers have no
  sight rule and no long lead of their own (one on the flank, where the scene came later, fell to 6 m/s by itself, dropped 95 m
  behind and raced back, five times on the jungle leg), and the limit lets up only gently (30 units/s²). The wide scene
  is not built as fast as three can fly on the tick's tile budget, so they are held to their sight more often: the jungle leg took
  183 s so, 53 % of it under 20 m/s, against about 160 s with each seeing for itself. Twice the budget while something flies
  brought it to 134 s; not kept (the user, 2026-12-04: it overloads the scene's building).
- **Held** (`FlightPilot.Held`): asking for 4 m/s or more and making under 0.8 for 4 s (caught in a tree), its order ends, it
  stays there and takes what holds it for 6 m higher than its rotor; alone, the player is told "... got stuck and stopped.".
- **The long look** (`FlightPilot.Ahead`, every 10 ticks): along its leg as far as its goal, 4 km at most (flown by hand: along its
  way), every 15 m under its line and 12 m to each side, the height it needs now for each point of the terrain ahead: its cruise
  height over it, less what it climbs on the way there at 0.6 of its climb (at the speed it has, 0.7 of its top speed at least).
  It keeps the most of them: so it starts up early for a mountain at an easy climb that costs it no speed, and does not sink into
  a valley with higher ground behind it. Before, it looked 3 s ahead, met a slope it could not climb in time and slowed to a crawl.
- **Height** (`FlightPilot.Level`): over the ground it is over and has ahead (3 s of its speed past two rotor radii, under the
  middle and both edges of its sweep) it keeps `CruiseHeight` (220) over the terrain or the water and `Clearance` (70) over
  whatever stands there, read off the physics scene by looks straight down (`VehiclePhysics.Top`: buildings, rocks, trees,
  other vehicles; the terrain alone where the scene has no ground yet). Where it cannot climb in time to be clear of a point by
  the time its rotor is over it, it slows (20 units/s at least). It wanders round its line and its height by `Wander` (5 units,
  two slow waves each way, none near the ground) so it never hangs still.
- **Modes** (`FlightMode`, the menu's "Set mode: fly and land" / "fly and hover", `FlightModeOrder`; saved): in **fly and land**
  (the default) it lands where it arrives; in **fly and hover** it stays in the air there (`Hover`). Set to land while it hovers
  with nowhere to go, it lands where it is; set to hover while it looks for a spot or comes down, it stays up.
- **Landing** (`FlightSpots`): on its way in, 250 m before the end of its leg, it looks for the nearest spot to the point that
  takes it and flies straight to that (`SpotAhead`; hovering over the point, when it found none by then), the point itself first,
  then rings 25 units apart out to 250, their points 100 units apart at most (250 wider on each later look, every 1.5 s, from
  the middle again; after six without one, out to 150 m, it stops looking, its mode becomes fly and hover and the player is told:
  "... finds no place to land within 150 m: it stays in the air, set to fly and hover."; set to land again it looks again). A spot is the bare terrain (dry, walkable: its pilot gets out there), **a roof a
  character can stand on** (the topmost floor of the navmesh there, 2 m or more over the terrain, the scene's top within 0.8 m
  of it: a tower's roof with a way down, not a building's bare top) or **the open deck of a vehicle whose ramp is down** ([Parked deck](#parked-deck)), ground and water carriers alike; what lies under each
  wheel is the same kind and level (within 15% of the wheels' spread: at a tenth the leaning towers' roofs, 11%, were refused), nothing rises 6 units under the body's ends, and
  nothing reaches to 8 units under the blades within the rotor's sweep and 8 units past it (a deck's fence stays under them, its
  tower and the vehicles parked on it do not). It moves over the spot, nose toward it, and comes straight down (`Descend`):
  `SinkRate` (35 units/s) from 15 m up, slower the lower, `TouchRate` (6) over the last 2.5 m. When a wheel touches, the pilot
  lets the lift go, the body settles as the ground lies, and it is `Parked`; its rotor runs down. Standing on a deck it is taken
  on when the deck closes as any vehicle is ([Vehicles on a deck](#vehicles-on-a-deck)), and let go when it takes off.
- **By hand:** move orders less than 0.5 s apart (the right button held) are flown straight at, faster the farther the point
  (its top speed from 60 m on, none within 2.5 m), never arriving. A second or more of that, then no orders: it stops where it
  is, hovers, and in fly and land lands there.
- **Stop** leaves it hovering where it comes to a stop.
- **Its pilot's other orders** (README.md "Seats", getting out): anything that takes the pilot out of its seat is held as for a
  moving vehicle; the machine first lands where it is, then the pilot gets out and carries the order out. A fight does not
  bring it down: in the air its riders stay seated whatever fights them (a gunner shoots from its seat), and get out to fight only
  once it stands on the ground ([Fights](#fights)). Before, a pilot drawn into a fight while it hovered landed whatever its mode,
  beside the enemy (**Observed** by the user 2026-12-04).
- **Exit vehicle in the air** is taken at once (its height over what lies under it more than 1.5 m): the rider leaves its seat
  clear of the frame, beside the body on its seat's side, knocked out, its ragdoll moving on as the machine moved and pushed out
  from it (`VehicleSystem.Drop`), and is hurt when its fall ends (`FlightFalls`: the engine's ragdolls take nothing from a fall,
  so the framework counts a free fall's landing speed: 12 blunt per m/s past 5, over three body parts; 22 m is about 190). A rider
  who dies or is knocked out in its seat in the air falls the same way.
- **Emergency** (`Emergency`, the user's rule; `FlightPilot.Emergency`): broken in the air with its pilot at the controls, it does
  not fall at once. Its engine's power (`FlightState.Power`, not saved) falls by 10% a second (`PowerLoss`; the lift by the
  two-thirds power of it, `FlightDefinition.Thrust`), and while 30% or more is left (`PowerLeast`: 7 s) the pilot lands it: it
  heads for where its way over the ground can be stopped at half its full lean, whatever lies there, and comes down at once, at
  its touch rate plus what the lift it will have 2 s on can still brake; one too heavy for that lift at the sink it will settle
  at (the air it sinks through adds to the rotor's lift as for a falling one: its weight's worth at 15 m/s). On its wheels it
  is parked; under 30% it falls as below. A broken one flies with no steadiness at all (`FlightDynamics.Step`: the gusts in full, its attitude followed slackly), whatever its definition's. Repaired, it has its power again. Its landing counts as a crash like any.
  **Observed** (2026-12-05, the example mod's Firefly at 4720 kg, about its lift's limit, the `air_single_full` save): broken
  17 m up at 4 m/s it was down in 6.7 s at 7 m/s and stood at 22% health; from 33 m at 20 m/s it was down in 4.3 s at 9 m/s
  with 13 m/s over the ground, 15% left, its riders thrown out; from 64 m at 47 m/s it had sunk 31 m and slowed to 21 m/s when
  the 7 s ended, fell the rest and was destroyed. Diving faster than the settling sink while high was tried and hit harder.
- **Falling** (`Falling`): broken with under 30% of its power left, or with nobody at its controls, it has no pilot's lift. As the controls are let go it lurches:
  a shove of 35 units/s some way and a tumble over that side (by the tick and the vehicle). Its rotor runs down over four spool
  times and still lifts meanwhile (up to 0.8 of its weight), and the air it sinks through keeps driving it (its whole weight's
  worth at 15 m/s of sink with the rotor at speed, 0.35 of that with it standing), so it comes down slower than a body falls,
  turning about its mast with its tail rotor's hold gone, and hits hard all the same. A broken one is not stopped in the air as
  one on the ground is, its landing counts as a crash ([Crashes](#crashes): its riders are hurt and thrown, out by their seat's
  side), and its riders stay seated until it lies still.
- **Drawing** (`VehicleDrawing.Rotors`, display only): each `RotorDefinition` of `Flight.Rotors` (a mesh, its hub's place, its
  axis, `Rpm`, `Blades`) turns about its axis by the frame's game time times the rotor's speed (0 standing to 1), no more in one
  frame than 0.38 of the angle between two blades (past half of it they seem to stand or turn backwards). Low over the ground
  (under 9 m) a turning rotor raises the ground's own dust at points under its sweep.
- **Sound** (`VehicleRotorAudio`, `RotorSynth`, display only): `Flight.Sound` (`RotorSoundDefinition`: `Blades`, `Rpm`,
  `VolumeDb`, `Reach` 2500) adds the blades' beat to the engine's sound, the four nearest: at each blade's passing a low thump (a
  damped tone of 46 to 62 Hz, lower and longer under more lift) and a slap of noise under about 700 Hz, over a rush of air that
  swells with each pass; all of it grows with the rotor's speed, which sets the beat (13 a second for three blades at 260 rpm),
  and with its lift. The engine is governed to the rotor (`EngineRevs`): its speed is the rotor's (0.85 of its span up to speed) whatever the lift, and its load follows the lift over 1.2 s (as asked tick by tick it dropped and picked up in jumps, **Observed** by the user 2026-12-04). By the numbers, not yet by ear:
  `tools/EngineSound rotor [--blades n] [--rpm n] [--name file]` renders a run-up, a hover, a pull and the run-down to `<name>.wav`
  (`rotor.wav`). What the beat is made of is the sound's `Tone` (`RotorTone`; null: the numbers above, which the user likes for a
  light machine): `ThumpLow`/`ThumpHigh` (Hz), the shares `Thump`, `Slap`, `Rush`, `SlapHz` (720: the slap's reach, higher a
  sharper crack), `Decay` (26 a second), `Punch` (the thump starts that many octaves up and falls to its tone within
  `PunchSeconds`, 0.02, as a drum's kick; 0: none) `Drive` (a soft limit: fuller and louder at the same peak; 0: none), `Knock` with `KnockHz` 160 and `KnockDecay` 60 (a second, higher note in each pass: the crack as a note instead of noise) `Rumble` (steady tones at twice and three times the beat), `Attack` (the seconds the thump takes to come in: without it a
  pass starts with a click's worth of rumble and brightness) and `Tail` with `TailHz` 55 (the tail rotor: steady notes at 6 to
  11 times its blade passes).
  **Measured** (2026-12-05, a recording of a two-bladed utility helicopter flying over, 1 to 5 s of it, approaching): a clean
  comb of the beat's harmonics (12 Hz heard), within 3 dB from 60 to 133 Hz, 9 dB down at 48 and 145 Hz, 20 down at 220, 30 down
  at 290, the beat itself 38 down; next to no noise over 1 kHz; six faint notes 61.5 Hz apart from 370 to 677 Hz (23 to 30 dB
  down: the tail rotor, 5.1 turns to the main one's). So a pass is one short pulse, not a ringing thump with noise: a tone
  about 85 Hz as heard (76 without the approach's shift) that falls an octave within 4 ms, comes in over 4 ms and dies at 150 a
  second gives those harmonics within 4 dB (`--thump-low 85 --thump-high 85 --decay 150 --attack 0.004 --punch 1
  --punch-seconds 0.004 --slap 0 --rush 0 --tail 0.005 --tail-hz 61.5` at 361.5 rpm). Nearer (3.8 to 7.5 s, the user's pick:
  the first seconds are far off) the comb reaches higher: the harmonics from 190 to 290 Hz are 12 to 18 dB down instead of 15
  to 31, the band from 200 to 320 Hz 8 dB under the whole instead of 15, still next to nothing over 700 Hz (29 dB down). A
  second, sharper note in each pass gives that (`--thump-low 78 --thump-high 78 --decay 200 --attack 0.0025 --knock 1.3
  --knock-hz 230 --knock-decay 300` with the thump at 2.5: every band within 2 dB but the lowest; the approach raises every tone, 12.05 Hz
  heard for a beat of 10.8).
  By ear the fit alone was too plain (the user, 2026-12-05): the example helicopters keep the default beat and add the
  recording's principles on top, `Pulse` (with `PulseHz` 70, `PulseDecay` 180, `PulseAttack`, `PulseSeconds`: the short clean
  pulse of each pass, falling an octave as it comes), the `Knock` as its sharper note and some `Rumble` (`--pulse`,
  `--pulse-hz`, `--pulse-decay`, `--pulse-fall`, `--pulse-seconds`). By ear again the pulse went low and long (40 to 46 Hz,
  dying at 26 to 30 a second, starting two octaves up over 12 ms: a kick), not the recording's short 70 Hz one.
  None of it was kept (the user, 2026-12-05: every variant was worse than the plain beat): both example helicopters use the
  default tone, and the settings stay for another try. The
  tool takes each as `--thump-low`, `--thump-high`, `--thump`, `--slap`, `--slap-hz`, `--rush`, `--decay`, `--punch`,
  `--punch-seconds`, `--drive`, `--knock`, `--knock-hz`, `--knock-decay`, `--rumble`, `--attack`, `--tail`, `--tail-hz`.
- **Options:** an option may change the rotor (`RotorRadius`, the drawn mesh) and anything else; the body's solid boxes are made
  when the vehicle is spawned or loaded, so a sweep box an option widens is the new one only from the next load.
- **Saving:** its mode, and whether it was flying: one saved in the air hovers where it was once its pilot is seated again.

**Observed** (macOS, Metal, 2026-12-04, the `air` save, the example mod's Fly with its stock parts, 551 kg with its pilot):
- Sent 630 units: rotor up in 3 s, straight up at about 2 m/s, off at 14 m, leaning 20° to speed up, 11 m/s reached, stopped over
  the goal, found level ground 7 m off, came down in 14 s and stood on four wheels; its rotor ran down.
- Sent 2.2 km across a bay onto the open deck of the example carrier barge: 20 m/s over the water at about 22 m, landed on the
  deck 2.5 m from the point asked, clear of the two cars parked there and the tower.
- Exit vehicle while hovering at 22 m: the pilot left by the side and lay on the ground 2 s later with a limb at -48 %; the
  machine lurched off, came down at about 7 m/s some 30 m away, broke and tumbled down the slope.
- 1000 damage in flight: it fell with its pilot, who lay knocked out beside the wreck with a limb at -17 %.
- Orders every 0.12 s at a point, then at another behind it: it flew at the first, turned and flew at the second; left alone
  (fly and land) it stopped, found a spot and landed.
- Saved while hovering and loaded: it hovered on; set to land, it landed. `meitou-tools mod-check` on that save: 300 ticks agree
  run to run and across thread counts.
- Wedges (2026-12-04): on open ground three of the example mod's Fireflies sent 2.6 km flew with the leader ahead and the two
  others behind it to each side and landed undamaged, each on its own spot; with a fully fitted Firefly and a Fly among them the
  leader waited until all were up and then kept to the Fly's pace. Three Fireflies sent 3.7 km from open desert into a jungle of
  trees up to about 135 m tall, past a wall-like structure 55 m tall: they went up in steps as tall things came into view, to
  250 m at most, held that at 30 to 37 m/s, came down about 80 m over the last 1.6 km, and landed among the trees undamaged
  (twice; once all three first reported no place to land and found one later). The leg took about 3 min of game time. Before the
  ceiling and the sight rule they flew into the wall at speed, or crawled at 6 m/s for two thirds of the way.
- Not looked at in wedges: four or more, two wedges crossing, a member lost on the way (the stop and its message), a wedge flown
  by hand.
- Not looked at: a flight over a town or a forest (the clearance over buildings and trees), a landing among obstacles, an overloaded take-off, a landing on a deck that then closes and drives off, the rotor's sound by ear.

## Saving

The framework's part of the mod sidecar file (`VehicleSystem` is the mod's `IModSaveData`, [save](../MeitouClient/docs/formats/save.md#mod-data)): a JSON
list of each vehicle's definition, pose (origin and turn), an air vehicle's mode and whether it was flying, riders (each seat's lasting id, hexadecimal; seated again at the first step once they
are in the world), the holders of its seats as jobs (the same way, [Seat jobs](#seat-jobs)), ramp, damage (its health or more: destroyed), attachment, lights switched off and its inventory's items (the engine's container format). A vehicle whose definition no loaded mod
registers is dropped with a log line.

## Agent commands

Dev console commands (the agent's `c <command>` too, `VehicleConsole`): `vehicles` lists each vehicle (id, definition, pose, speed, goal,
path, grounded and spinning wheels, riders, deck passengers, ramp, health, mass and load (kg), attachment, lights (`off`, `auto`, or `lit`: on auto with its driver in), items, and an air vehicle's flight: its phase, mode, rotor speed, lift share and height over what lies under it). `vehicle board <vehicle> [seat] | job <vehicle> <seat> | engineer | leave | ramp <vehicle>
up|down | repair <vehicle> | damage <vehicle> <amount> | break <vehicle> | attach <vehicle> [point] <id|none> | lights <vehicle> auto|off | recover <vehicle> | tip <vehicle> [degrees] | launch
<vehicle> <degrees> <m/s> [seconds] [--yaw <degrees>] | mode <vehicle> land|hover` gives the orders the menus and the info window give, for the selected characters;
`damage`, `tip`, `launch` and `engineer` (the Engineer job for the selected) are tests; `vehicle option <vehicle> <slot> <choice>` makes a choice as the info window does, and `vehicles`
lists the choices made. `vehicle sea <vehicle> [cells]` (read-only) prints the waters round it as a hull's far searches see them (`SeaChart`, 14.4 m cells: `.` open, `1`..`4` dearer near the shore, `:` not deep enough all over for it, `#` nowhere deep enough, `*` its path, `G`, `V`; north up). `vehicle ground <vehicle> [cells]` (read-only) prints the ground's costs round it as its searches see them (`.` open, `1`..`9` costlier, `#` closed, `*` its path, `G` its goal, `V` itself; north up), and `vehicles` shows a convoy member's part (`column lead|trail|rejoin|parted`) and each driver's speed cap. `vehicle wheels <vehicle>` (read-only diagnostics) prints its speed, pitch and tilt, its driver's input
and each wheel's tyre at its last step (`WheelForces`: ground, load, grip limit, drive asked, push along and across and their share of the
limit, the ground's speed under it along and across, spinning).

## Dev tools

`VehicleTools`, for every registered vehicle, as console commands and as rows in the debug menu's (F10) Mods section:
- `vehicle-spawn [vehicle]` ("Vehicles: spawn", the vehicle in its field): an empty vehicle by its id or name (any case) at the middle of the
  camera's view, facing north, with its stock parts ([Water](#water) "Spawning"); without one, or an unknown one, it lists them.
- `vehicle-recover [vehicle]` ("Vehicles: recover selected", a number in its field): the selected vehicle, or the one of that number in
  `vehicles`, moved upright to the nearest level spot round the middle of the camera's view (a boat to the nearest water), its riders seated
  (`RecoverVehicle.At`).
- Cheats (`SetVehicleCheat`, taken while paused; for the world until it is left, not saved; `VehicleViews.Cheats` publishes them):
  `vehicle-nodamage [on|off]` ("Vehicles: no damage"): `Hurt` does nothing, so no crash, siege, water or `DamageVehicle` harms a vehicle;
  `vehicle-maxgrip [on|off]` ("Vehicles: max grip"): every tyre's grip is 1.8 (`VehicleDynamics.MaxGrip`, a racing slick's on dry tarmac)
  on any ground, whatever its own and its tyres'. Without on or off they switch; the debug rows switch.

## State hash

`VehicleSystem` is `IStateHashed`: each vehicle's id, pose, speed, held flag, lights switch, wheel compressions, riders, damage, broken and destroyed, whether its engine runs and route goal, an air vehicle's mode, phase and rotor speed, the walks to seats (a job's too), how many are falling from air vehicles, how many wedges fly and the cheats on.
