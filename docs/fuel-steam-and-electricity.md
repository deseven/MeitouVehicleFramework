# Fuel, steam and electricity
What an engine runs on: fuel, steam or batteries. The chassis' `Power` says which; a component only adds watts to it, never a boiler or an electric drive. All of it is optional: an engine that is given none of the three runs on nothing, and a vehicle without a generator simply has no electricity.

How each kind looks and sounds is in [Looks and sound](looks-and-sound.md#steam-engines-and-motors).

## Fuel
```csharp
static readonly ComponentDefinition Diesel = new("mycars-engine-diesel")
{
    Name = "Diesel", Kind = "engine", Width = 4, Height = 4, Weight = 300, Value = 4000, Mesh = "mycars_engine_diesel.mesh",
    Watts = 60000,
    Burn = 14,                                                      // litres an hour at full power, as a real engine's
    Generates = 6,                                                  // the game's power units, while the engine runs
    Sound = new EngineSoundDefinition(650, 2600) { Kind = EngineKind.Diesel },
};

static readonly ComponentDefinition Tank = new("mycars-tank")
{
    Name = "Fuel tank", Kind = "tank", Width = 3, Height = 3, Weight = 15, Value = 400, Mesh = "mycars_tank.mesh",
    Fuel = 40,
};

static VehicleDefinition Fuelled(VehicleDefinition truck) => truck with
{
    Power = VehiclePower.Engine(0),
    Resistance = 0.2f,
    FuelCapacity = 60,                                              // the chassis' own tanks
    BuiltInTanks = [new BuiltInTank("Left tank", 30, new Vector3(8, -2, 0)), new BuiltInTank("Right tank", 30, new Vector3(-8, -2, 0))],
    Slots =
    [
        new SlotDefinition("engine") { Name = "Engine", Kind = "engine", Width = 4, Height = 4, Required = true, Stock = Diesel, Mount = new Vector3(0, 2, 20) },
        new SlotDefinition("tank") { Name = "Spare tank", Kind = "tank", Width = 3, Height = 3, Mount = new Vector3(0, 0, -22) },
    ],
    Lights = [new VehicleLight(new Vector3(0, 0, 25), new Vector3(0, -0.1f, 1)) { Draw = 1 }],
};
```

| Field | What it does |
|---|---|
| `Burn` | The litres an hour an engine burns at full power, on the component or on the chassis. |
| `FuelUse` | A factor on what the engine uses, for the whole chassis, whatever it runs on. |
| `Fuel` | The litres a tank component holds. |
| `FuelCargo` | The same for a transport tank: a load to deliver, never burnt by the vehicle itself. |
| `FuelCapacity`, `FuelCargoCapacity` | The chassis' own tanks. |
| `BuiltInTanks` | Names the chassis' own tanks one by one; their litres add up to `FuelCapacity`. |
| `FuelUsed`, `FuelGives`, `FuelTakes` | How a tank's three switches in the window stand at first. |
| `FuelShared` | Lets several characters work at the tank at once, each twice as fast as at a regular one. On the chassis it counts for its own tanks, `FuelCargoShared` for its transport tank. |

- **The hour is the one of km/h**: 3600 seconds of game time, not an hour of the game's clock. So a real engine's figure gives real litres per 100 km.
- **An engine burns by the power it uses**, not by its throttle: a tenth of `Burn` idling, all of it at full load. A vehicle held at its gearbox's top speed uses only what its weight and drag take there, and a helicopter takes less to hover than for its top speed.
- **A tank component keeps its fuel** wherever its item goes: taken out, carried or fitted to another vehicle.
- **Characters refuel** from the game's Fuel item, a litre each, or from [a fuel of yours](extending.md#supplies). A character carries about six litres at a time, so size the tanks by the trips it takes to fill them, or give the vehicle room for fuel in its storage.
- **Fuel weighs** 0.8 kg a litre. The springs and the top speed already count full tanks, so leave that out of `DesignLoad`; a transport tank's fuel is ordinary load.
- **A new vehicle** comes with full tanks, its transport tanks empty.

## Steam
A steam engine needs water, carbon and a hot boiler.

```csharp
static readonly ComponentDefinition WaterTank = new("mycars-water-tank")
{
    Name = "Water tank", Kind = "water", Width = 3, Height = 3, Weight = 30, Value = 300, Mesh = "mycars_water_tank.mesh",
    Water = 200,                                                    // litres
};

static readonly ComponentDefinition Bunker = new("mycars-bunker")
{
    Name = "Bunker", Kind = "bunker", Width = 3, Height = 3, Weight = 25, Value = 250, Mesh = "mycars_bunker.mesh",
    Carbon = 120,                                                   // kilograms
};

static VehicleDefinition Steamed(VehicleDefinition truck) => truck with
{
    Power = VehiclePower.Engine(60000) with { Steam = new SteamPlant { HeatSeconds = 160 }, Generates = 8 },
    Gearing = new Gearing { TopSpeed = 50 / 0.36f, PullSpeed = 7, Gears = 1 },      // no gearbox: as fast as it turns, a hard pull from rest
    Resistance = 0.2f,
    Slots =
    [
        new SlotDefinition("water") { Name = "Water tank", Kind = "water", Width = 3, Height = 3, Stock = WaterTank, Mount = new Vector3(6, 0, -22) },
        new SlotDefinition("bunker") { Name = "Bunker", Kind = "bunker", Width = 3, Height = 3, Stock = Bunker, Mount = new Vector3(-6, 0, -22) },
    ],
};
```

| Field | What it does |
|---|---|
| `VehiclePower.Steam` | Makes the vehicle's engine a steam engine. The defaults of its `SteamPlant` are those of a good one. |
| `SteamPlant.Water`, `Carbon` | The litres and the kilograms it takes for a kilowatt hour at the wheels. |
| `SteamPlant.WaterIdle`, `CarbonIdle` | The share of its full use it takes at rest, under steam. |
| `SteamPlant.HeatSeconds`, `CoolSeconds` | How long a cold boiler takes until the engine works, and how slowly it cools once the fire is out. |
| `SteamPlant.DrawRate` | The litres a second it draws from open water. |
| `Water`, `Carbon` | The litres a tank component holds, or the kilograms a bunker does. `FuelUsed`, `FuelGives`, `FuelTakes` and `FuelShared` go for them too. On a vehicle without a boiler they are for others, as a transport tank's fuel is. |

- **A cold boiler makes the player wait.** The driver lights the fire on getting in. An order is taken at once, but the vehicle sets off only when the boiler is hot, and the others it was sent with wait for it. An hour of the game's clock is 109 seconds, so the 160 above are an hour and a half of it. The driver gone, the fire goes out, unless the player has it kept up.
- **Water goes fastest**: with the default figures, some four litres for each kilogram of carbon. Size the tanks by the way from one lake to the next, the bunkers by the way from one shop to the next.
- **Water and carbon are held by components only**, not by the chassis. A tank that belongs to the vehicle is a slot with a `Kind` of its own.
- **Nobody in the game sells carbon.** Add it to the shops' goods in your mod's data phase, as MadBeep does.
- **Characters fill the stores** from the game's Water (10 litres each) and Carbon (2 kilograms), or from [items of yours](extending.md#supplies). The driver can also draw water from a lake or a river: a ground vehicle with a boiler that is sent there goes on into the shallows, up to half a metre deep, where any other stops on dry ground.
- **Full stores weigh**: a kilogram a litre of water, and the carbon itself. Like fuel, they are counted already, so leave them out of `DesignLoad`.
- **A new vehicle** has full stores and a cold boiler.

## Motors and batteries
An electric vehicle has motors instead of an engine. Each can drive an axle of its own, so the player chooses between rear-wheel, front-wheel and four-wheel drive by where they put one.

```csharp
static readonly ComponentDefinition Motor = new("mycars-motor")
{
    Name = "Electric motor", Kind = "motor", Width = 3, Height = 2, Weight = 120, Value = 3000, Mesh = "mycars_motor.mesh",
    Watts = 50000,
};

static readonly ComponentDefinition Battery = new("mycars-battery")
{
    Name = "Battery", Kind = "battery", Width = 3, Height = 3, Weight = 260, Value = 3500, Mesh = "mycars_battery.mesh",
    Battery = 45,                                                   // kilowatt hours
    ChargeRate = 180,                                               // the game's power units
};

// The slot of the motor of one axle: of the two slots with this OneOf at least one must be filled.
static SlotDefinition Axle(string id, string name, float z, bool steers) => new(id)
{
    Name = name, Kind = "motor", Width = 3, Height = 2, OneOf = "motor", Mount = new Vector3(0, -3, z),
    Fit = (d, motor) => d with { Wheels = [.. d.Wheels.Select(w => w.Steers == steers ? w with { Driven = true, Watts = motor.Watts / 2 } : w)] },
};

static VehicleDefinition Electric(VehicleDefinition truck) => truck with
{
    Power = VehiclePower.Engine(0) with { Electric = new ElectricDrive() },
    Resistance = 0.2f,
    Wheels = [.. truck.Wheels.Select(w => w with { Driven = false })],              // only the motors drive them
    Slots =
    [
        Axle("motor-rear", "Rear motor", z: -20, steers: false) with { Stock = Motor },
        Axle("motor-front", "Front motor", z: 20, steers: true),
        new SlotDefinition("battery") { Name = "Battery", Kind = "battery", Width = 3, Height = 3, Stock = Battery, Mount = new Vector3(0, 2, -5) },
    ],
};
```

| Field | What it does |
|---|---|
| `VehiclePower.Electric` | Makes the vehicle's engine an electric drive. `ElectricDrive.Efficiency` is the share of the charge that reaches the wheels. |
| `Battery` | The kilowatt hours a battery component holds. |
| `ChargeRate` | The most it charges with. At 0 it can't be charged on the vehicle. |
| `WheelDefinition.Watts`, `SlotDefinition.OneOf` | How a slot's motor drives its own axle: see [Wheels](ground-vehicles.md#wheels) and [A slot's fields](components.md#a-slots-fields). |

- **How long a charge takes**, in hours of the game's clock: 33 times `Battery` divided by `ChargeRate`, some 8 hours for the one above. That is at best: a town or a carrier gives only what it has left over, shared among the vehicles plugged in there.
- **Characters can't fill a battery.** It charges while the vehicle is plugged in: in a town or an outpost with a generator, or on the deck of a vehicle that has one. Taken out it keeps its charge, as a tank keeps its fuel.
- **An electric vehicle has no generator**, so leave `Generates` at 0. Its batteries supply all that draws electricity aboard, standing or driving.
- **A charge weighs nothing**, a battery a lot: that goes into its `Weight`.

## Electricity aboard
One unit is the game's own power unit, the one its buildings are given in: a kilowatt (`VehiclePower.UnitWatts`), which the generator takes off the engine's drive.

- **What makes it:** `Generates` on an engine component, or on the chassis' `Power`, while the engine runs; with steam, once the boiler is hot. An electric vehicle's batteries give it at any time. Generators and batteries built on a [deck](decks-and-ramps.md) help.
- **What draws on it**, first to last: the lamps at night (`VehicleLight.Draw`), the [weapons](weapons.md) somebody works (`WeaponDefinition.Draw`), the powered buildings on the deck, the batteries of the vehicles plugged in there.
- **When it runs short**, the last in that order go without. The window says which.
- **With nothing that makes it** only lamps and weapons that draw nothing work, so leave `Draw` at 0 for a lantern or a hand-worked turret.
- Worked weapons and the deck's buildings keep a parked vehicle's engine running or its fire lit, and so using up its stores. While a driver is aboard, lamps and batteries still charging do too.
