# Extending
How your own code hears about vehicles, acts on them, drives them and reads their state. To replace how a weapon behaves, see [Weapons of your own](own-weapons.md); for sounds, [Looks and sound](looks-and-sound.md).

The engine splits a mod in two, and so does everything here:
- **The simulation** runs in ticks and must give the same result everywhere: no clock, no `Random`, nothing from the screen. Event listeners are part of it.
- **The display** draws frames and takes the player's input. It reads snapshots and changes the world only by commands.

## Events
```csharp
// A rented buggy is taken back when it breaks down.
sealed class RentalOffice : IVehicleListener
{
    public void Broke(World world, VehicleSystem vehicles, VehicleId vehicle)
    {
        if (vehicles.View(world, vehicle) is { Definition.Id: "mycars-buggy" }) vehicles.Remove(world, vehicle);
    }
}

static void Register(VehicleFrameworkMod vehicles) => vehicles.AddListener(new RentalOffice());
```

`IVehicleListener` has `Spawned`, `Removed`, `Boarded`, `Left`, `Damaging`, `Damaged`, `Broke`, `Repaired` and `Destroyed`, and for [trailers](trailers.md#for-your-own-code) `Coupled` and `Uncoupled`; implement the ones you need. Loading a save raises none of them.

`Damaging` comes before the damage and may change how much of it the vehicle takes: armour, a shield, a weak spot. It tells what does it, who, and where it strikes in the vehicle's own space, if anywhere (a fire burns all of it).

```csharp
// Plates on the front of the buggy stop half of what strikes there.
sealed class FrontPlates : IVehicleListener
{
    public void Damaging(World world, VehicleSystem vehicles, VehicleId vehicle, ref PendingDamage damage)
    {
        if (damage.At is { Z: > 10 } && vehicles.View(world, vehicle) is { Definition.Id: "mycars-buggy" }) damage.Amount /= 2;
    }
}
```

- A listener that remembers something must save it and add it to the state hash: MeitouClient's `docs/modding.md` shows how for a system.
- A vehicle spawned or removed in a listener comes or goes right after the vehicles' step. `Spawn` returns its id at once, but its state is there only from its `Spawned` event on.

## Commands
Anything that acts on a vehicle from outside is a command, sent with `ModContext.Enqueue`:

```csharp
static void SpawnTestDrive(ModContext context, Vector3 at) => context.Enqueue(new SpawnVehicle("mycars-buggy", at, 0)
{
    Components = new Dictionary<string, string> { ["engine"] = "mycars-engine-v8", ["tyres"] = "mycars-tyres-road" },
    Tick = context.Tick,
});
```

| Command | What it does |
|---|---|
| `SpawnVehicle`, `RemoveVehicle` | Put a vehicle in the world, take one out. |
| `BoardOrder`, `LeaveVehicleOrder`, `SeatJobOrder` | Send characters into a vehicle, out of it, or to a seat for good. |
| `BoardCrewsOrder` | Send everyone who has a seat of these vehicles for good back to it. |
| `RepairVehicleOrder`, `RefuelVehicleOrder`, `RefillVehicleOrder` | Send characters to work on it: to fill its fuel tanks, or its water and carbon. |
| `InstallComponent`, `RemoveComponent`, `RefitVehicle` | Change its parts, one or all. |
| `RampOrder`, `AnchorOrder`, `VehicleLightsOrder` | Work its gear. |
| `CoupleVehicle`, `UncoupleVehicle` | Attach a [trailer](trailers.md#for-your-own-code) to it, detach one. |
| `KeepSteam`, `DrawWater`, `PlugVehicle` | Keep its boiler's fire lit, draw water, plug it in. |
| `SetSpeedLimit`, `SetFlightHeight`, `SetCombatStance`, `FlightModeOrder`, `SetWeaponSwitch`, `SetFuelTap` | The player's settings of a vehicle. |
| `DamageVehicle`, `ShoveVehicle`, `PlaceVehicle` | An explosion's damage, a blow, a teleport. |
| `StopVehicle`, `RecoverVehicle` | End its move order, stand it up again. |
| `FlightSteerOrder` | Fly an aircraft by hand: send it every frame while the player steers. |

All of them are in `Simulation/Orders/`. A move order is the engine's own, given to the driver: one is planned and driven a moment later, one sent every tick for half a second is direct control for as long as it is sent, and then the vehicle stops.

## Reading state
- **On the display side** a world snapshot has `Vehicles`, a `VehicleSnapshot` each: place, speed, health, what it runs on, riders, slots, weapons and settings. A character's snapshot has `Riding`, the vehicle it is in.
- **In the simulation** `world.SystemOf<VehicleSystem>()` gives the system and its `View(world, id)` the same snapshot of one vehicle, as it is now.
- **The player's pick** is `VehicleFrameworkMod.SelectedVehicle`.

```csharp
// How many characters ride in vehicles that can't go on.
static int Stranded(WorldSnapshot snapshot) =>
    snapshot.Vehicles.Where(v => v.Broken || !v.Operable).Sum(v => v.Riders.Count(rider => !rider.IsNone));
```

A vehicle's inventories are ordinary containers of the engine. Their keys are `VehicleInventories.Key(id)` for the storage, `VehicleAmmo.Key(id)` for the ammo store and `VehicleComponents.Key(id)` for the installed parts.

## Driving a vehicle yourself
A mod can take the wheel: to line a vehicle up with something, run a bus line, bring a wreck home. A system of its own claims the vehicle and says where it goes; a driver has to sit in it.

```csharp
// The player's order, given by a row of the vehicle's menu.
sealed record BackToWall(VehicleId Vehicle) : SimCommand;

// Backs a vehicle up to the wall behind it.
sealed class WallParking : ITickSystem
{
    const float Look = 150, Gap = 10, Speed = 20;       // units and units per second
    readonly List<VehicleClaim> _backing = [];

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        var vehicles = world.SystemOf<VehicleSystem>()!;
        foreach (var order in commands.OfType<BackToWall>())
            if (vehicles.Claim(world, order.Vehicle, ordered: true) is { } claim) _backing.Add(claim);
        _backing.RemoveAll(claim => !Back(world, vehicles, claim));
    }

    // One tick of it: false once it is over.
    static bool Back(World world, VehicleSystem vehicles, VehicleClaim claim)
    {
        if (claim.Ended != ClaimEnd.None || vehicles.View(world, claim.Vehicle) is not { } vehicle) return false;

        var back = Vector3.Transform(-Vector3.UnitZ, vehicle.Rotation);
        var tail = vehicle.Position + back * vehicle.Definition.Size.Z / 2;
        if (!vehicles.SceneReady(world, tail, Look)) return claim.Stop();
        if (vehicles.Raycast(tail, back, Look, except: vehicle.Id) is { Building: true, Distance: > Gap })
            return claim.Steer(tail + back * Look, Speed, reverse: true);

        claim.Release();
        return false;
    }
}

sealed class WallParkingRow : IUiExtension
{
    public string Id => "wall-parking";

    public void Register(UiRegistration registration) => registration.AddMenuVerbs(menu => VehicleFrameworkMod.MenuVehicle(menu.Target) is { } vehicle
        ? [new UiMenuVerb("Back up to the wall", () => menu.Enqueue(new BackToWall(vehicle) { Tick = menu.Tick }))]
        : []);
}

static void AddWallParking(ModContext context)
{
    context.AddSystem("wall-parking", _ => new WallParking(), SystemAnchor.End);
    context.AddUi(new WallParkingRow());
}
```

Systems, commands and menu rows are the engine's: its `docs/modding.md` describes them. What the framework adds is the claim:
- **The player comes first**, then a mod, then the combat AI. Any order of the player's ends the claim; every call returns whether you still have the vehicle, and `Ended` says why not.
- **`ordered: true` is only for what the player told your mod to do.** Without it `Claim` gives no vehicle that has an order of the player's or had one in the last ten seconds, so a mod that acts by itself doesn't get in their way.
- **`Steer` goes straight at a point** and is called every tick. It avoids other vehicles, but looks for no way round a wall or a rock. **`DriveTo` finds its way** like a click of the player's and is called once; `Driving` is true until the vehicle is there or gave up.
- **Call `Stop` while you wait.** A claim that isn't used for a second ends by itself, so a mod that failed doesn't keep the vehicle.
- **It drives as on an order**: only with a driver, a working engine and what that runs on, with its crew staying aboard, its gunners still fighting, and no faster than the player's speed limit.

## Seeing what stands around a vehicle
`VehicleSystem.Raycast` finds the first thing in a direction that a vehicle would collide with: the ground, a building with its battlements, a rock, a trunk or another vehicle, but no character. For the height of a wall's top, look straight down from above it.

This scene is built only around the vehicles, a little each tick. Before every look ask `SceneReady`, which builds it where you need it, and wait until it says yes: where nothing is built a ray meets nothing.

## Remembering a vehicle
A vehicle keeps its `VehicleId` when the game is saved and loaded, and no other vehicle ever gets it: save what your mod knows of a vehicle by that id. A claim is not saved, as no move order is, so take the vehicle again after a load.

## Explosions of your own
`AddBlastEffect` takes a function that is called for each vehicle's explosion and each shell's burst. Return true to replace the framework's fire and smoke, false to add to them; the sound and the flying debris stay.

```csharp
static void AddBlasts(ModContext context, VehicleFrameworkMod vehicles) => vehicles.AddBlastEffect(blast =>
{
    if (blast.Underwater || blast.Vehicle is not { Definition.Id: "mycars-buggy" }) return false;

    return context.PlayEffect("mycars_buggy_fireball", blast.Point, seconds: 1.5f);
});
```

## Supplies
`vehicles.AddFuel("mycars-biofuel", 20)` in `Initialize` makes an item count as fuel, 20 litres each. `vehicles.AddSupply(Supply.Water, "mycars-canister", 5)` does the same for the water of steam engines, and `Supply.Carbon` for their carbon, in kilograms. An item is poured whole, whatever charges it has, so a tank with less room than that doesn't take it. The game's own are known already: Fuel is a litre, Water ten, Carbon two kilograms.
