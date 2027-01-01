# Weapons
A gun on a vehicle has three parts to it:
- the **station**: a place with one operator and one aim (`WeaponStationDefinition`);
- the **weapon** on it: built in, or a [component](components.md) in a slot (`WeaponDefinition`);
- the **ammunition**, from the vehicle's ammo store.

The framework finds the operator, chooses a target as the game's turrets do, turns the gun and fires. Every shot is the operator's: its Turrets skill, its experience, its crimes.

```csharp
const string Rounds = "mycars-rounds";

// A rack for the bed of any truck: a gunner's seat, a mount and room for ammunition.
static readonly ComponentDefinition GunRack = new("mycars-gunrack")
{
    Name = "Gun rack", Kind = "bed", Width = 6, Height = 4, Weight = 90, Value = 1200, Mesh = "mycars_gunrack.mesh",
    Slots = [new SlotDefinition("gun") { Name = "Gun", Kind = "gun", Width = 4, Height = 2 }],
    Seats = [new SeatDefinition(new Vector3(0, 0, 9)) { Name = "Gunner", Secured = false, Yaw = MathF.PI, LoadsWeapons = true }],
    Weapons = [WeaponStationDefinition.Mount("gun", "gun", new Vector3(0, 10, 0), MathF.PI, WeaponOperator.Seat(0))],
    AmmoStore = new AmmoStoreDefinition(6, 4),
};

// The framework's gun with numbers of your own, on a pintle that turns all round.
static readonly ComponentDefinition MachineGun = new("mycars-machinegun")
{
    Name = "Machine gun", Kind = "gun", Width = 4, Height = 2, Weight = 38, Value = 9000, Mesh = "mycars_mg.mesh",
    Weapon = GunWeapon.Of(new GunDefinition { Range = 1200, Interval = 0.2f, DamageMin = 80, DamageMax = 110, Ammo = [Rounds] }) with
    {
        Carriage = new CarriageDefinition { Down = 0.3f, Up = 0.8f, TurnRate = 2, Fixed = [new VehiclePart("mycars_mg_pintle.mesh")] },
        Parts = [new VehiclePart("mycars_mg.mesh")],               // the gun, +z along its barrel
        Muzzle = new Vector3(0, 0, 12),
        Sound = new ShotSoundDefinition { Calibre = 0.8f },
        Flash = "mycars_muzzle_flash",
        Recoil = new RecoilDefinition { Kick = 0.01f },
    },
};

// The game's own mounted crossbow, for the same slot. It needs no ammunition unless you name some.
static readonly ComponentDefinition Crossbow = new("mycars-crossbow")
{
    Name = "Mounted crossbow", Kind = "gun", Width = 4, Height = 2, Weight = 45, Value = 3000, Mesh = "mycars_crossbow.mesh",
    Weapon = TurretWeapon.Of("2881-gamedata.base") with { Ammo = [TurretWeapon.HeavyBolts] },
};
```

## Stations
| Field | What it does |
|---|---|
| `Position`, `Yaw` | Where it stands and which way it faces at rest. |
| `Operator` | `WeaponOperator.Driver`, or `WeaponOperator.Seat(i)`: a seat of the vehicle or component that defines the station. |
| `Places` | Where its weapons go, each a `Slot` or a built-in `Weapon`. |
| `Carriage` | For an arm that aims several weapons together. Without one, the single weapon turns on its own carriage. |
| `Name` | What the window calls it. |

A vehicle's own stations go into `VehicleDefinition.Weapons`; a component's are placed by its slot's `Mount`, as its seats are.

A `CarriageDefinition` is a turret: it turns at its `Pivot`, then tilts at its `Elbow`, within `Left`, `Right`, `Down` and `Up` (radians). A target outside these limits is not shot at, so they are also the gun's dead zones. Its `Fixed`, `Turning` and `Tilting` parts are drawn with those joints.

## Guns
| Field | What it does |
|---|---|
| `Range`, `ShotSpeed`, `Interval` | How far, how fast a shot flies, seconds between shots. |
| `DamageMin`, `DamageMax` | Pierce damage of a shot. |
| `Spread`, `Deviation` | The gun's own spread, and what an unskilled operator adds (degrees). |
| `Ammo` | The items it uses, in the order it takes them. |
| `SpinUp`, `SpinDown` | For a gun whose barrels must spin before it fires. |

On the `WeaponDefinition` around it: `Draw` (electricity), `Parts`, `Muzzle`, `Sound`, `Flash`, `Recoil`, and for a spinning gun `Spinning`, `SpinAxis`, `SpinRate` and `SpinSound`.

## Ammunition
A vehicle with a weapon station has an ammo store, a grid of its own beside the storage. Each component with stations adds its `AmmoStore` to it, and so does the chassis. It takes only ammunition: what a registered weapon names, and the game's crossbow bolts.

An ammunition item is an ordinary record with `charges`, the rounds in it. Add it in the data phase, or in your `.mod` file:

```csharp
static void AddRounds(ModDataContext data)
{
    var box = data.Add(Rounds, FcsRecordType.Item, "Machine gun rounds");
    box.Floats["weight kg"] = 15;
    box.Floats["charges"] = 100;
    box.Ints["inventory footprint width"] = 2;
    box.Ints["inventory footprint height"] = 2;
    box.Ints["value"] = 400;
    box.Ints["stackable"] = 1;
    box.Bools["auto icon image"] = true;
    box.Filenames["mesh"] = "mycars_rounds.mesh";
    box.Filenames["ground mesh"] = "mycars_rounds.mesh";
}
```

## Pitfalls
- **The default damage stops at armour.** Plate takes up to about 90 off a shot's pierce, so the default 20 to 30 hurts only the unarmoured. The game's harpoon turrets do about 56 to 93.
- **`LoadsWeapons` is the seat's**: with it the gunner uses the rounds it carries before the store's. Leave it off a seat that fires from afar, such as a pilot's.
- **One target for each operator.** Give two guns to one seat only when they cover the same side; two gunners choose for themselves.
- **A game turret stands on a plain mount only**, not on a station with a `Carriage`: there it is left out.
- **A flash emits for `FlashSeconds`.** For one burst a shot, give its emitter a `duration`; its particles live out by themselves.
- **To test**, `vehicle weapons <number>` tells what keeps each gun from firing, and `vehicle stow <number> <item id> [count]` fills the store.

For shells, or a gun that behaves in its own way, see [Weapons of your own](own-weapons.md).
