# Extending
How your own code hears about vehicles, acts on them and reads their state. To replace how a weapon behaves, see [Weapons of your own](own-weapons.md); for sounds, [Looks and sound](looks-and-sound.md).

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

`IVehicleListener` has `Spawned`, `Removed`, `Boarded`, `Left`, `Damaged`, `Broke`, `Repaired` and `Destroyed`; implement the ones you need. Loading a save raises none of them.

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
| `RepairVehicleOrder`, `RefuelVehicleOrder` | Send characters to work on it. |
| `InstallComponent`, `RemoveComponent`, `RefitVehicle` | Change its parts, one or all. |
| `RampOrder`, `AnchorOrder`, `VehicleLightsOrder` | Work its gear. |
| `SetSpeedLimit`, `SetFlightHeight`, `SetCombatStance`, `FlightModeOrder`, `SetWeaponSwitch`, `SetFuelTap` | The player's settings of a vehicle. |
| `DamageVehicle`, `ShoveVehicle`, `PlaceVehicle` | An explosion's damage, a blow, a teleport. |
| `StopVehicle`, `RecoverVehicle` | End its move order, stand it up again. |
| `FlightSteerOrder` | Fly an aircraft by hand: send it every frame while the player steers. |

All of them are in `VehicleCommands.cs`. A move order is the engine's own, given to the driver: one is planned and driven a moment later, one sent every tick for half a second is direct control for as long as it is sent, and then the vehicle stops.

## Reading state
- **On the display side** a world snapshot has `Vehicles`, a `VehicleSnapshot` each: place, speed, health, fuel, riders, slots, weapons and settings. A character's snapshot has `Riding`, the vehicle it is in.
- **In the simulation** `world.SystemOf<VehicleSystem>()` gives the system and its `View(world, id)` the same snapshot of one vehicle, as it is now.
- **The player's pick** is `VehicleFrameworkMod.SelectedVehicle`.

```csharp
// How many characters ride in vehicles that can't go on.
static int Stranded(WorldSnapshot snapshot) =>
    snapshot.Vehicles.Where(v => v.Broken || !v.Operable).Sum(v => v.Riders.Count(rider => !rider.IsNone));
```

A vehicle's inventories are ordinary containers of the engine. Their keys are `VehicleInventories.Key(id)` for the storage, `VehicleAmmo.Key(id)` for the ammo store and `VehicleComponents.Key(id)` for the installed parts.

## Explosions of your own
`AddBlastEffect` takes a function that is called for each vehicle's explosion and each shell's burst. Return true to replace the framework's fire and smoke, false to add to them; the sound and the flying debris stay.

```csharp
static void AddBlasts(ModContext context, VehicleFrameworkMod vehicles) => vehicles.AddBlastEffect(blast =>
{
    if (blast.Underwater || blast.Vehicle is not { Definition.Id: "mycars-buggy" }) return false;

    return context.PlayEffect("mycars_buggy_fireball", blast.Point, seconds: 1.5f);
});
```

## Fuels
`vehicles.AddFuel("mycars-biofuel", 20)` in `Initialize` makes an item count as fuel, 20 litres each. An item is poured whole, whatever charges it has, so a tank with less room than that doesn't take it. The game's own Fuel item is known already, a litre each.
