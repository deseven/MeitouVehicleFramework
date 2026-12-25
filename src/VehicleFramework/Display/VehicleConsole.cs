using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The framework's dev console commands (the agent channel runs them too): <c>vehicles</c> lists every vehicle, <c>vehicle</c> gives the orders
/// and tests a vehicle's menu and window give.
/// </summary>
static class VehicleConsole
{
    const int DefaultGroundCells = 60, DefaultFarCells = 60, DefaultSeaCells = 40;
    const int MinCells = 8, MaxCells = 120;
    const float DefaultTipDegrees = 180, DefaultLaunchSeconds = 1.5f;

    /// <summary>
    /// Sea cells with a coast cost under this show as open water.
    /// </summary>
    const float OpenCoast = 1.5f;

    /// <summary>
    /// How far over the vehicle <c>tip</c> puts it (units).
    /// </summary>
    const float TipLift = 10, UnitsPerMetre = 10;

    const string Usage = "vehicle board <vehicle> [seat] | vehicle put <vehicle> <seat> | vehicle job <vehicle> <seat> | vehicle engineer | vehicle leave | vehicle ramp <vehicle> up|down [ramp id|all] | vehicle brace <vehicle> up|down | vehicle dock <vehicle> <x> <z> | vehicle anchor <vehicle> drop|weigh | vehicle repair <vehicle> | vehicle refuel <vehicle> | vehicle refuelling | vehicle tap <vehicle> <slot> use|gives|takes on|off | vehicle fuel <vehicle> <litres> [slot] | vehicle stow <vehicle> <item record> [count] | vehicle "
        + "damage <vehicle> <amount> | vehicle plate <vehicle> <plate> <damage> | vehicle break <vehicle> | vehicle slots <vehicle> | vehicle install <vehicle> <slot> <component> [ground] | vehicle remove <vehicle> <slot> | vehicle lights <vehicle> auto|off | vehicle mode <vehicle> land|hover | vehicle speed <vehicle> max|half|quarter | vehicle height <vehicle> <metres> | vehicle stance <vehicle> auto|evade|off | vehicle stop <vehicle> | vehicle settings <vehicle> | vehicle speeds vehicles|characters | vehicle weapons <vehicle> | vehicle fire <vehicle> <station>[:<weapon>] armed|at-will on|off | vehicle recover <vehicle> | vehicle tip <vehicle> [degrees] | vehicle "
        + "launch <vehicle> <degrees> <m/s> [seconds] [--yaw <degrees>] | vehicle shove <vehicle> <m/s> [degrees] | vehicle combat <vehicle> auto|off|ground_assault|ground_range|ground_avoid|mech_armed|mech_avoid|air_assault|air_range|air_avoid | vehicle wheels <vehicle> | vehicle ground <vehicle> [cells] | vehicle far <vehicle> [cells] | vehicle sea <vehicle> [cells] | vehicle info <vehicle>";

    internal static void Register(ModContext mod, VehicleWindow info)
    {
        mod.AddConsoleCommand("vehicles", "vehicles", "every vehicle: id, definition, position, speed, held, goal and the path points ahead, its "
            + "wheels on the ground of all and how many spin, its riders (~: one who does nothing from its seat, an animal or one who is down), how many stand on its closed deck, its ramp (down or up, how far lowered, its stretch; with several, each by its id: up, down or lowering, and how far), a hull's anchors (each stowed, waiting, falling, down or hauling, with the chain paid out in metres and how taut it is), "
            + "the player's settings that are not as they come (limit half or quarter, height in metres, stance evade or off), health (0..1, broken, down, flipped), its up, its mass and load (kg), its components by slot (and whether it is inoperable), its fuel (litres in the tanks its engine uses and its burn now in litres an hour, dry: none left there), each tank's litres of what it holds and its switches (tanks: by slot, chassis and chassis-cargo the chassis' own; u its engine uses it, g it gives fuel, t it takes fuel, - none), its inventory's items and size, its ammo store's items, rounds and size and the tick its horn last sounded (read-only)", List);
        mod.AddConsoleCommand("vehicle", Usage, "board: the selected characters walk to vehicle <vehicle> (its number in vehicles) and get in, the "
            + "first to seat [seat] (from 0) when given, as a right click on it does; put: the first selected character that carries somebody puts it in "
            + "that seat, as its menu row does; job: the first selected character holds that seat as a job, as the seat picked with Shift held does; engineer: "
            + "the selected characters take the Engineer job, as Repair chosen with Shift does; leave: the selected characters get out; ramp: the ramp goes "
            + "down or up, as its driver's menu row does (the first one; [ramp id] that one, all every one); anchor: a hull's anchors are let go or weighed, as its driver's menu row does; repair: the selected characters repair it, as its Repair row does; refuel: the selected characters refuel its tanks and then its transport tank, as its Refuel row does; refuelling: the selected characters take the Refuelling job, as Refuel chosen with Shift does; tap: switches the tank in that slot being used (its engine burns it; a regular tank's only), giving fuel (workers may take its fuel for other tanks) or taking fuel (workers refuel it) on or off, as its tick buttons on the window's Fuel tab do; fuel (a test): the tank in that slot holds that many litres (no more than it takes), without a slot its regular tanks in their order, the chassis' own first; stow (a test): that many items of that record go into its ammo store when they are ammunition and it has one, else into its storage, as put there by hand; damage (a test): it "
            + "takes that damage; break (a test): it takes the damage that breaks it; slots (read-only): its slots with their kind, size and component, and what it lacks to work; install: the component of that id goes from the first selected character's inventory (with ground: the nearest such item lying on the ground) into that slot; remove: the slot's component goes to the first selected character's inventory, or beside the vehicle; lights: its lights on auto or off, as its menu row does; mode: what an air vehicle does where it is sent, as its menu row does; speed: the share of what it makes that its move orders take it at (max all, half, quarter); height: the height over the ground an air vehicle flies at (10 to 50 m); stance: what its combat AI does: its own choice (auto), always keep out of the way (evade) or never drive (off); stop: ends its move order, as a stop to its driver does; settings (read-only): its speed limit, height, stance, flight mode, whether a move order is under way, how full its ammo store is (0..1, - no weapon needs one) and whose speeds the vehicles go by; speeds: every vehicle goes by its own limit (vehicles) or by its driver's walk, run or group setting (characters); weapons (read-only): a line per weapon station: its id, operator (op), worked, unpowered, target, the target it was ordered onto, whether a weapon bears, its carriage's angles (radians), and for each weapon in turn the shots it has fired, its switches (armed, at-will), its status and the shots for it in the ammo store and on an operator who loads it (- none needed or carried), then its ammo store (items, rounds, size); fire: a switch of that station's weapon (its number in the station from 0; without one all of them): armed (off: out of use) or at-will (off: only at the target it is ordered onto), as its tick boxes on the window's Weapons tab do; recover: a flipped one back on its "
            + "wheels; tip (a test): rolled about its length (180: upside down) a metre up; launch (a test): pitched and thrown ahead; shove (a test): a blow that changes its speed by that much, ahead or [degrees] to the right of its heading; combat (a test): its combat AI by its stance (auto), never (off) or always in that mode while it fights, whatever its stance; wheels "
            + "(read-only): its speed, slope, driver's input and each wheel's tyre forces; info: opens its window, as its menu row does", c => Order(c, info));
    }

    static string List(ConsoleCommandContext c)
    {
        var vehicles = c.Snapshot.Vehicles;
        return vehicles.Count == 0 ? "no vehicles" : string.Join('\n', vehicles.Select(Line));
    }

    static string Line(VehicleSnapshot v)
    {
        string goal = v.Goal is { } g ? string.Create(CultureInfo.InvariantCulture, $"{g.X:0},{g.Z:0}") : "none";
        if (v.Column is not null) goal += " column " + v.Column;
        if (v.SpeedCap < 1e6f) goal += string.Create(CultureInfo.InvariantCulture, $" cap {v.SpeedCap:0}");
        string riders = string.Join(' ', v.Riders.Select((r, s) => r.IsNone ? "-" : $"c:{r.Slot}.{r.Generation}{(s < v.Passive.Length && v.Passive[s] ? "~" : "")}"));
        int grounded = v.Wheels.Count(w => w.Grounded);
        int spinning = v.Wheels.Count(w => w.Spinning);
        string ramp = Ramps(v) + Braces(v) + Anchors(v) + Set(v);
        string health = string.Create(CultureInfo.InvariantCulture, $" health {v.Health:0.00}{(v.Destroyed ? " destroyed" : v.Broken ? " broken" : "")}{(v.Down ? " down" : "")}{(v.Recoverable ? " recoverable" : "")}");
        if (v.Plates.Length > 0) health += $" plates {v.Plates.Count(p => p > 0)}/{v.Plates.Length}";
        if (v.Stranded) health += " stranded";
        if (v.Definition.EngineSound is not null) health += " engine " + (!v.EngineOn ? "off" : v.EngineAge < VehicleEngines.StartFor(v.Definition) ? "starting" : "on");
        var up = Vector3.Transform(Vector3.UnitY, v.Rotation);
        health += string.Create(CultureInfo.InvariantCulture, $" up {up.X:0.00},{up.Y:0.00},{up.Z:0.00}");
        health += string.Create(CultureInfo.InvariantCulture, $" mass {v.Definition.Mass + v.Load:0} load {v.Load:0}");
        if (v.Slots.Count > 0) health += " components " + string.Join(',', v.Slots.Select(s => s.Slot.Id + "=" + (s.Component?.Id ?? "-")));
        if (!v.Operable) health += " inoperable";
        if (v.Definition.Powerless) health += " powerless";
        if (v.Definition.Fuelled) health += string.Create(CultureInfo.InvariantCulture, $" fuel {v.Fuel:0.#} burn {v.FuelBurn:0.##}{(v.Dry ? " dry" : "")}");
        if (v.Tanks.Length > 0) health += " tanks " + string.Join(',', v.Tanks.Select(t => Tank(v.Definition, t)));
        if (v.Definition.Power.Generates > 0 || v.ElectricAsked > 0 || v.DeckMakes > 0)
            health += string.Create(CultureInfo.InvariantCulture, $" electricity {v.ElectricLoad:0.#}/{v.Definition.Power.Generates + v.DeckMakes:0.#} asked {v.ElectricAsked:0.#} batteries {v.DeckFlow:+0.#;-0.#;0}");
        if (v.Definition.Lights.Count > 0) health += " lights " + (v.LightsOff ? "off" : v.LightsLit ? "lit" : "auto");
        if (v.Definition.Inventory is { } grid) health += $" items {v.Items} in {(grid.Count > 1 ? $"{grid.Count}x" : "")}{grid.Width}x{grid.Height}";
        if (Ammo(v) is { } ammo) health += " " + ammo;
        if (v.HornTick >= 0) health += $" horn {v.HornTick}";
        if (v.Flight is { } flight)
            health += string.Create(CultureInfo.InvariantCulture, $" flight {flight.Phase} mode {flight.Mode} rotor {flight.Rotor:0.00} lift {flight.Lift:0.00} above {flight.Above:0}");
        var p = v.Position;
        return string.Create(CultureInfo.InvariantCulture, $"{v.Id.Value} {v.Definition.Id} at {p.X:0.0},{p.Y:0.0},{p.Z:0.0} "
            + $"speed {v.Speed:0.0} held {v.Held} goal {goal} path {v.PathLeft} wheels {grounded}/{v.Wheels.Length} spinning {spinning} riders {riders} "
            + $"aboard {v.Aboard.Length}{ramp}{health}");
    }

    /// <summary>
    /// The player's settings of it that are not as they come, " limit half height 10 stance evade" (metres; empty: none).
    /// </summary>
    static string Set(VehicleSnapshot v) => (v.SpeedLimit == SpeedLimit.Max ? "" : " limit " + Word(v.SpeedLimit))
        + (v.Flight is { } flight && flight.CruiseHeight != v.Definition.Flight?.CruiseHeight ? " height " + Metres(flight.CruiseHeight) : "")
        + (v.CombatStance == CombatStance.Auto ? "" : " stance " + Word(v.CombatStance));

    /// <summary>
    /// <c>settings</c>: every setting of the player's as it is, "speed max height 30 mode land stance auto ordered 0 ammo 0.50 speeds vehicles"
    /// (height and mode an air vehicle's only; ammo -: no weapon fitted needs any).
    /// </summary>
    static string Settings(ConsoleCommandContext c, VehicleSnapshot v) => $"speed {Word(v.SpeedLimit)}"
        + (v.Flight is { } flight ? $" height {Metres(flight.CruiseHeight)} mode {Word(flight.Mode)}" : "")
        + $" stance {Word(v.CombatStance)} ordered {(v.Ordered ? 1 : 0)} ammo {v.AmmoFill?.ToString("0.00", CultureInfo.InvariantCulture) ?? "-"}"
        + $" speeds {(c.Snapshot.VehicleCharacterSpeeds ? "characters" : "vehicles")}";

    static string Metres(float units) => (units / UnitsPerMetre).ToString("0.#", CultureInfo.InvariantCulture);

    static string Word<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    /// <summary>
    /// The value of <typeparamref name="T"/> a word names (<see cref="Word"/>; null: none).
    /// </summary>
    static T? Named<T>(string word) where T : struct, Enum =>
        Enum.GetValues<T>().Where(value => Word(value) == word).Select(value => (T?)value).FirstOrDefault();

    /// <summary>
    /// A tank in the listing: its slot (chassis, chassis-cargo: the chassis' own), its litres of what it holds and its switches (u used, g gives,
    /// t takes, - none): "rack=62/100:ut".
    /// </summary>
    static string Tank(VehicleDefinition d, TankView t)
    {
        string name = t.Slot >= 0 ? d.FuelSlots[t.Slot].Slot : t.Slot <= FuelTank.BuiltInSlot(0) ? FuelTanks.BuiltInKey(-3 - t.Slot)
            : t.Transport ? "chassis-cargo" : "chassis";
        string taps = (t.Tap.Use ? "u" : "") + (t.Tap.Gives ? "g" : "") + (t.Tap.Takes ? "t" : "");
        return string.Create(CultureInfo.InvariantCulture, $"{name}={t.Litres:0.#}/{t.Capacity:0.#}:{(taps.Length > 0 ? taps : "-")}");
    }

    /// <summary>
    /// A usage error throws (shown as the console's error line).
    /// </summary>
    static string Order(ConsoleCommandContext c, VehicleWindow info)
    {
        var a = c.Arguments;
        string sub = a.Count > 0 ? a[0] : "";
        if (sub == "info" && a.Count == 2)
        {
            var asked = Find(c, a) ?? throw new ArgumentException("no such vehicle");
            if (asked.Destroyed) throw new ArgumentException($"vehicle {asked.Id.Value} is a wreck");

            info.Open(asked.Id);
            return "info opened";
        }

        if (sub == "far" && a.Count is 2 or 3) return Find(c, a) is { } seen ? Far(seen, a.Count == 3 ? (int)(Num(a[2]) ?? DefaultFarCells) : DefaultFarCells) : throw new ArgumentException("no such vehicle");
        if (sub == "sea" && a.Count is 2 or 3) return Find(c, a) is { } afloat ? Sea(afloat, a.Count == 3 ? (int)(Num(a[2]) ?? DefaultSeaCells) : DefaultSeaCells) : throw new ArgumentException("no such vehicle");
        if (sub == "ground" && a.Count is 2 or 3) return Find(c, a) is { } on ? Ground(on, a.Count == 3 ? (int)(Num(a[2]) ?? DefaultGroundCells) : DefaultGroundCells) : throw new ArgumentException("no such vehicle");
        if (sub == "wheels" && a.Count == 2) return Find(c, a) is { } shown ? Wheels(shown) : throw new ArgumentException("no such vehicle");
        if (sub == "slots" && a.Count == 2) return Find(c, a) is { } fitted ? Slots(fitted) : throw new ArgumentException("no such vehicle");
        if (sub == "weapons" && a.Count == 2) return Find(c, a) is { } armed ? Weapons(armed) : throw new ArgumentException("no such vehicle");
        if (sub == "settings" && a.Count == 2) return Settings(c, Find(c, a) ?? throw new ArgumentException("no such vehicle"));
        if (sub == "fire" && a.Count == 5 && a[3] is "armed" or "at-will" && a[4] is "on" or "off")
            return Fire(c, Find(c, a) ?? throw new ArgumentException("no such vehicle"), a[2], a[3] == "armed" ? WeaponSwitch.Armed : WeaponSwitch.AtWill, a[4] == "on");

        var (command, done) = sub switch
        {
            "board" when a.Count is 2 or 3 && Id(a, 1) is { } v => (Board(v, a, c.Tick), "board issued"),
            "leave" when a.Count == 1 => (new LeaveVehicleOrder([]) { Tick = c.Tick }, "leave issued"),
            "ramp" when a.Count is 3 or 4 && Id(a, 1) is { } v && a[2] is "up" or "down" =>
                (new RampOrder(v, a[2] == "down") { Ramp = RampIndex(c, a), Tick = c.Tick }, "ramp " + a[2] + " issued"),
            "brace" when a.Count == 3 && Id(a, 1) is { } v && a[2] is "up" or "down" =>
                (new BraceOrder(v, a[2] == "down") { Tick = c.Tick }, "brace " + a[2] + " issued"),
            "dock" when a.Count == 4 && Id(a, 1) is { } v && Num(a[2]) is { } x && Num(a[3]) is { } z =>
                (new DockOrder(v, new Vector3(x, Find(c, a)?.Position.Y ?? 0, z)) { Tick = c.Tick }, "dock issued"),
            "anchor" when a.Count == 3 && Id(a, 1) is { } v && a[2] is "drop" or "weigh" =>
                (new AnchorOrder(v, a[2] == "drop") { Tick = c.Tick }, "anchor " + a[2] + " issued"),
            "job" when a.Count == 3 && Id(a, 1) is { } v && Num(a[2]) is >= 0 and var seat =>
                (new SeatJobOrder([], v, (int)seat) { Tick = c.Tick }, "seat job issued"),
            "put" when a.Count == 3 && Id(a, 1) is { } v && Num(a[2]) is >= 0 and var seat =>
                (new SeatBodyOrder([], v, (int)seat) { Tick = c.Tick }, "put issued"),
            "engineer" when a.Count == 1 => (new EngineerJobOrder([]) { Tick = c.Tick }, "engineer job issued"),
            "repair" when a.Count == 2 && Id(a, 1) is { } v => (new RepairVehicleOrder([], v) { Tick = c.Tick }, "repair issued"),
            "refuel" when a.Count == 2 && Id(a, 1) is { } v => (new RefuelVehicleOrder([], v) { Tick = c.Tick }, "refuel issued"),
            "refuelling" when a.Count == 1 => (new RefuelJobOrder([]) { Tick = c.Tick }, "refuelling job issued"),
            "tap" when a.Count == 5 && Id(a, 1) is { } v && a[3] is "use" or "gives" or "takes" && a[4] is "on" or "off" =>
                (new SetFuelTap(v, a[2], a[3] switch { "use" => FuelSwitch.Use, "gives" => FuelSwitch.Gives, _ => FuelSwitch.Takes }, a[4] == "on") { Tick = c.Tick },
                    "tap " + a[3] + " " + a[4] + " issued"),
            "fuel" when VehicleDebug.Allowed() && a.Count is 3 or 4 && Id(a, 1) is { } v && Num(a[2]) is >= 0 and var litres =>
                (new SetVehicleFuel(v, litres) { Slot = a.Count == 4 ? a[3] : null, Tick = c.Tick }, "fuel issued"),
            "stow" when VehicleDebug.Allowed() && a.Count is 3 or 4 && Id(a, 1) is { } v && (a.Count == 3 ? 1 : Num(a[3])) is >= 1 and var count =>
                (new StowVehicleItems(v, a[2], (int)count) { Tick = c.Tick }, "stow issued"),
            "damage" when VehicleDebug.Allowed() && a.Count == 3 && Id(a, 1) is { } v && Num(a[2]) is > 0 and var amount =>
                (new DamageVehicle(v, amount) { Tick = c.Tick }, "damage issued"),
            "plate" when VehicleDebug.Allowed() && a.Count == 4 && Id(a, 1) is { } v && Num(a[2]) is >= 0 and var plate && Num(a[3]) is > 0 and var struck =>
                (new DamagePlate(v, (int)plate, struck) { Tick = c.Tick }, "plate damage issued"),
            "break" when VehicleDebug.Allowed() && a.Count == 2 && Find(c, a) is { } v && VehicleDisplay.Hit(v, destroy: false, c.Tick) is { } hit =>
                (hit, "break issued"),
            "lights" when a.Count == 3 && Id(a, 1) is { } v && a[2] is "auto" or "off" =>
                (new VehicleLightsOrder(v, a[2] == "off") { Tick = c.Tick }, "lights " + a[2] + " issued"),
            "mode" when a.Count == 3 && Id(a, 1) is { } v && a[2] is "land" or "hover" =>
                (new FlightModeOrder(v, a[2] == "hover" ? FlightMode.Hover : FlightMode.Land) { Tick = c.Tick }, "mode " + a[2] + " issued"),
            "speed" when a.Count == 3 && Id(a, 1) is { } v && Named<SpeedLimit>(a[2]) is { } limit =>
                (new SetSpeedLimit(v, limit) { Tick = c.Tick }, "speed " + a[2] + " issued"),
            "height" when a.Count == 3 && Id(a, 1) is { } v && Num(a[2]) is { } metres =>
                (new SetFlightHeight(v, metres) { Tick = c.Tick }, "height " + a[2] + " issued"),
            "stance" when a.Count == 3 && Id(a, 1) is { } v && Named<CombatStance>(a[2]) is { } stance =>
                (new SetCombatStance(v, stance) { Tick = c.Tick }, "stance " + a[2] + " issued"),
            "stop" when a.Count == 2 && Id(a, 1) is { } v => (new StopVehicle(v) { Tick = c.Tick }, "stop issued"),
            "speeds" when a.Count == 2 && a[1] is "vehicles" or "characters" =>
                (new SetSpeedControl(a[1] == "characters") { Tick = c.Tick }, "speeds " + a[1] + " issued"),
            "install" when a.Count == 4 && Id(a, 1) is { } v && c.Selected.Count > 0 =>
                (new InstallComponent(v, a[2]) { Character = c.Selected[0], Item = a[3], Tick = c.Tick }, "install issued"),
            "install" when a.Count == 5 && a[4] == "ground" && Find(c, a) is { } v && Lying(c, v, a[3]) is { } lying =>
                (new InstallComponent(v.Id, a[2]) { GroundItem = lying, Tick = c.Tick }, "install issued"),
            "remove" when a.Count == 3 && Id(a, 1) is { } v =>
                (new RemoveComponent(v, a[2]) { Character = c.Selected.Count > 0 ? c.Selected[0] : CharacterId.None, Tick = c.Tick }, "remove issued"),
            "recover" when a.Count == 2 && Id(a, 1) is { } v => (new RecoverVehicle(v) { Tick = c.Tick }, "recover issued"),
            "tip" when VehicleDebug.Allowed() && a.Count is 2 or 3 && Find(c, a) is { } v => (Tip(v, a.Count == 3 ? Num(a[2]) ?? DefaultTipDegrees : DefaultTipDegrees, c.Tick), "tip issued"),
            "launch" when VehicleDebug.Allowed() && Launch(c, a) is { } tilt => (tilt, "launch issued"),
            "combat" when VehicleDebug.Allowed() && a.Count == 3 && Id(a, 1) is { } v && CombatSetting.Parse(a[2]) is not null =>
                (new SetVehicleCombat(v, a[2]) { Tick = c.Tick }, "combat " + a[2] + " issued"),
            "shove" when VehicleDebug.Allowed() && a.Count is 3 or 4 && Find(c, a) is { } v && Num(a[2]) is { } speed && (a.Count == 3 ? 0 : Num(a[3])) is { } degrees =>
                (Shove(v, speed, degrees, c.Tick), "shove issued"),
            _ => ((SimCommand?)null, ""),
        };

        if (command is null) throw new ArgumentException("usage: " + Usage);

        c.Enqueue(command);
        return done;
    }

    /// <summary>
    /// <c>slots</c>: a line per slot (id, kind, size, required or not, its component's id or empty), then whether the vehicle works.
    /// </summary>
    static string Slots(VehicleSnapshot v)
    {
        var lines = v.Slots.Select(s =>
            $"{s.Slot.Id} {s.Slot.Kind} {s.Slot.Width}x{s.Slot.Height}{(s.Slot.Required ? " required" : "")}: {s.Component?.Id ?? "empty"}").ToList();
        lines.Add(v.Slots.Count == 0 ? "no slots" : v.Destroyed ? "a wreck" : !v.Operable ? "inoperable, missing: " + string.Join(", ", v.Missing.Select(s => s.Id))
            : v.Definition.Powerless ? "powerless: no top speed as fitted" : "operable");
        return string.Join('\n', lines);
    }

    /// <summary>
    /// <c>fire</c>: sets a switch of one weapon ("gun:1", its number in the station from 0) or of all of a station's ("gun").
    /// </summary>
    static string Fire(ConsoleCommandContext c, VehicleSnapshot v, string which, WeaponSwitch of, bool on)
    {
        int colon = which.LastIndexOf(':');
        int? weapon = colon >= 0 && int.TryParse(which.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null;
        string id = weapon is null ? which : which[..colon];
        var station = v.Definition.Stations.FirstOrDefault(s => s.Id == id) ?? throw new ArgumentException("no such weapon station");
        if (station.Weapons.Count == 0 || weapon >= station.Weapons.Count) throw new ArgumentException("no such weapon");

        for (int k = weapon ?? 0; k <= (weapon ?? station.Weapons.Count - 1); k++) c.Enqueue(new SetWeaponSwitch(v.Id, id, k, of, on) { Tick = c.Tick });
        return $"fire {which} {(of == WeaponSwitch.Armed ? "armed" : "at-will")} {(on ? "on" : "off")} issued";
    }

    /// <summary>
    /// <c>weapons</c>: a line per weapon station, "gun op=c:3.1 worked=1 unpowered=0 target=c:5.1 ordered=- bears=1 angles=0.120,-0.030
    /// shots=3,0 armed=1,0 at-will=1,1 status=ready,disarmed stored=40,40 carried=12,12" (- for nobody and none; from shots on, a figure for each
    /// weapon), then its ammo store's line (<see cref="Ammo"/>, or "no ammo store"); without stations that line, or "no weapon stations".
    /// </summary>
    static string Weapons(VehicleSnapshot v)
    {
        var stations = v.Definition.Stations;
        if (stations.Count == 0 || v.Stations.Length != stations.Count) return Ammo(v) ?? "no weapon stations";

        static string Who(CharacterId id) => id.IsNone ? "-" : $"c:{id.Slot}.{id.Generation}";
        static int Flag(bool on) => on ? 1 : 0;
        return string.Join('\n', stations.Select((station, i) =>
        {
            var s = v.Stations[i];
            string angles = s.Angles.Length == 0 ? "-" : string.Join(',', s.Angles.Select(x => x.ToString("0.000", CultureInfo.InvariantCulture)));
            string Each(Func<WeaponView, object> of) => s.Weapons.Length == 0 ? "-" : string.Join(',', s.Weapons.Select(of));
            static object Shots(int count) => count < 0 ? "-" : count;
            string shots = s.Shots.Length == 0 ? "-" : string.Join(',', s.Shots);
            return $"{station.Id} op={Who(s.Operator)} worked={Flag(s.Worked)} unpowered={Flag(s.Unpowered)} target={Who(s.Target)} ordered={Who(s.Ordered)} "
                + $"bears={Flag(s.Bears)} angles={angles} shots={shots} armed={Each(w => Flag(w.Armed))} at-will={Each(w => Flag(w.AtWill))} "
                + $"status={Each(w => StatusWord(w.Status))} stored={Each(w => Shots(w.Stored))} carried={Each(w => Shots(w.Carried))}";
        }).Append(Ammo(v) ?? "no ammo store"));
    }

    /// <summary>
    /// Its ammo store, "ammo 2 items 1100 rounds in 8x8" (null: none).
    /// </summary>
    static string? Ammo(VehicleSnapshot v) =>
        v.Definition.AmmoGrid is { } grid && !v.Destroyed ? $"ammo {v.AmmoItems} items {v.AmmoRounds} rounds in {grid.Width}x{grid.Height}" : null;

    static string StatusWord(WeaponStatus status) => status switch
    {
        WeaponStatus.Reloading => "reloading",
        WeaponStatus.Disarmed => "disarmed",
        WeaponStatus.NoOperator => "no-operator",
        WeaponStatus.OperatorDown => "operator-down",
        WeaponStatus.NoPower => "no-power",
        WeaponStatus.NoAmmo => "no-ammo",
        _ => "ready",
    };

    /// <summary>
    /// The id of the item of record <paramref name="record"/> lying nearest to <paramref name="v"/> (null: none lies anywhere).
    /// </summary>
    static int? Lying(ConsoleCommandContext c, VehicleSnapshot v, string record)
    {
        var items = c.Snapshot.GroundItems.Where(i => i.Record == record).ToList();
        return items.Count == 0 ? null : items.MinBy(i => Vector3.DistanceSquared(i.Position, v.Position)).Id;
    }

    /// <summary>
    /// <c>wheels</c>: the vehicle's speed, its nose's and its roof's tilt, its driver's input, then a line per wheel: grounded, ground, load, grip
    /// limit, drive asked, the push along and across (and their share of the limit) and the ground's speed under it along and across.
    /// </summary>
    static string Wheels(VehicleSnapshot v)
    {
        var forward = Vector3.Transform(Vector3.UnitZ, v.Rotation);
        var up = Vector3.Transform(Vector3.UnitY, v.Rotation);
        float pitch = MathF.Asin(Math.Clamp(forward.Y, -1, 1)) * 180 / MathF.PI;
        float tilt = MathF.Acos(Math.Clamp(up.Y, -1, 1)) * 180 / MathF.PI;
        var lines = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture,
                $"{v.Id.Value} speed {v.Speed:0.0} pitch {pitch:0.0} tilt {tilt:0.0} throttle {v.Throttle:0.00} brake {v.Brake:0.00} steer {v.Steer:0.00}"),
        };
        for (int w = 0; w < v.Wheels.Length; w++)
        {
            var view = v.Wheels[w];
            var f = view.Forces;
            float used = f.Limit > 0 ? MathF.Sqrt(f.Along * f.Along + f.Across * f.Across) / f.Limit : 0;
            string ground = view.Grounded ? view.Ground.ToString() : "air";
            string push = string.Create(CultureInfo.InvariantCulture, $"along {f.Along:0} across {f.Across:0} used {used:0.00}");
            string speeds = string.Create(CultureInfo.InvariantCulture, $"fwd {f.Forward:0.0} side {f.Sideways:0.0}{(view.Spinning ? " spin" : "")}");
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"  w{w} {ground} load {f.Load:0} limit {f.Limit:0} drive {f.Drive:0} {push} {speeds}"));
        }

        return string.Join('\n', lines);
    }

    /// <summary>
    /// <c>ground</c>: the ground's costs round the vehicle as its searches see them (<see cref="GroundMap"/>), <paramref name="cells"/> each
    /// way, north (+z) up: <c>.</c> open, <c>1</c>..<c>9</c> costlier, <c>#</c> closed, <c>*</c> its path, <c>G</c> its goal, <c>V</c> itself.
    /// </summary>
    static string Ground(VehicleSnapshot v, int cells)
    {
        if (GroundMap.Latest is not { } map) return "no ground search yet";

        cells = Math.Clamp(cells, MinCells, MaxCells);
        int side = 2 * cells + 1, x0 = GroundMap.CellOf(v.Position.X) - cells, z0 = GroundMap.CellOf(v.Position.Z) - cells;
        var costs = new byte[side * side];
        map.Read(x0, z0, side, costs);
        var rows = new char[side][];
        for (int z = 0; z < side; z++)
        {
            rows[z] = new char[side];
            for (int x = 0; x < side; x++)
            {
                byte cost = costs[z * side + x];
                rows[z][x] = cost == GroundMap.Closed ? '#' : cost <= GroundMap.Unit ? '.' : (char)('0' + Math.Min(9, (int)(cost / GroundMap.Unit)));
            }
        }

        void Mark(Vector3 p, char mark)
        {
            int x = GroundMap.CellOf(p.X) - x0, z = GroundMap.CellOf(p.Z) - z0;
            if (x >= 0 && z >= 0 && x < side && z < side) rows[z][x] = mark;
        }

        var from = v.Position;
        foreach (var point in v.PathAhead)
        {
            int steps = Math.Max(1, (int)(Vector3.Distance(from, point) / (GroundMap.Cell / 2)));
            for (int i = 1; i <= steps; i++) Mark(Vector3.Lerp(from, point, i / (float)steps), '*');

            from = point;
        }

        if (v.Goal is { } goal) Mark(goal, 'G');
        Mark(v.Position, 'V');
        return string.Join('\n', rows.Reverse().Select(r => new string(r)));
    }

    /// <summary>
    /// <c>sea</c>: the waters round the vehicle as its far searches see them (<see cref="SeaChart"/>, 14.4 m cells), <paramref name="cells"/>
    /// each way, north up: <c>.</c> open water, <c>1</c>..<c>4</c> dearer for the shore's nearness, <c>:</c> not deep enough all over for
    /// its hull, <c>#</c> nowhere deep enough, <c>*</c> its path, <c>G</c> its goal, <c>V</c> itself.
    /// </summary>
    static string Sea(VehicleSnapshot v, int cells)
    {
        if (SeaChart.Latest is not { } chart) return "no sea chart yet";

        cells = Math.Clamp(cells, MinCells, MaxCells);
        int side = 2 * cells + 1, middle = chart.CellOf(v.Position.X, v.Position.Z);
        int x0 = middle % chart.Size - cells, z0 = middle / chart.Size - cells;
        float depth = VehiclePaths.HoldOf(v.Definition, 0).Depth;
        var rows = new char[side][];
        for (int z = 0; z < side; z++)
        {
            rows[z] = new char[side];
            for (int x = 0; x < side; x++)
            {
                int cx = x0 + x, cz = z0 + z, cell = cz * chart.Size + cx;
                bool inside = cx >= 0 && cz >= 0 && cx < chart.Size && cz < chart.Size;
                rows[z][x] = !inside || !chart.Passable(cell, depth) ? '#' : !chart.Deep(cell, depth) ? ':'
                    : chart.Coast(cell) < OpenCoast ? '.' : (char)('0' + Math.Min(9, (int)MathF.Round(chart.Coast(cell)) - 1));
            }
        }

        void Mark(Vector3 p, char mark)
        {
            int cell = chart.CellOf(p.X, p.Z), x = cell % chart.Size - x0, z = cell / chart.Size - z0;
            if (x >= 0 && z >= 0 && x < side && z < side) rows[z][x] = mark;
        }

        var from = v.Position;
        foreach (var point in v.PathAhead)
        {
            int steps = Math.Max(1, (int)(Vector3.Distance(from, point) / (SeaChart.Cell / 2)));
            for (int i = 1; i <= steps; i++) Mark(Vector3.Lerp(from, point, i / (float)steps), '*');

            from = point;
        }

        if (v.Goal is { } goal) Mark(goal, 'G');
        Mark(v.Position, 'V');
        return string.Join('\n', rows.Reverse().Select(r => new string(r)));
    }

    /// <summary>
    /// <c>far</c>: the terrain's coarse costs round the vehicle (<see cref="CoarsePaths"/>, 5 m cells), <paramref name="cells"/> each way, north
    /// up: <c>.</c> open, <c>1</c>..<c>9</c> costlier, <c>#</c> closed, <c>*</c> its way far ahead, <c>G</c> its goal, <c>V</c> itself.
    /// </summary>
    static string Far(VehicleSnapshot v, int cells)
    {
        if (CoarsePaths.Latest is not { } map || CoarsePaths.LatestFine is not { } fine) return "no far search yet";

        cells = Math.Clamp(cells, MinCells, MaxCells);
        int side = 2 * cells + 1;
        int x0 = (int)MathF.Floor(v.Position.X / CoarsePaths.Cell) - cells, z0 = (int)MathF.Floor(v.Position.Z / CoarsePaths.Cell) - cells;
        var rows = new char[side][];
        for (int z = 0; z < side; z++)
        {
            rows[z] = new char[side];
            for (int x = 0; x < side; x++)
            {
                float cost = fine.Far.TryGetValue((x0 + x, z0 + z), out float refined) ? refined : Cost(map.At(x0 + x, z0 + z));
                rows[z][x] = float.IsPositiveInfinity(cost) ? '#' : cost <= 1 ? '.' : (char)('0' + Math.Min(9, (int)cost));
            }
        }

        void Mark(Vector3 p, char mark)
        {
            int x = (int)MathF.Floor(p.X / CoarsePaths.Cell) - x0, z = (int)MathF.Floor(p.Z / CoarsePaths.Cell) - z0;
            if (x >= 0 && z >= 0 && x < side && z < side) rows[z][x] = mark;
        }

        var from = v.Position;
        foreach (var point in v.FarAhead)
        {
            int steps = Math.Max(1, (int)(Vector3.Distance(from, point) / (CoarsePaths.Cell / 2)));
            for (int i = 1; i <= steps; i++) Mark(Vector3.Lerp(from, point, i / (float)steps), '*');

            from = point;
        }

        if (v.Goal is { } goal) Mark(goal, 'G');
        Mark(v.Position, 'V');
        return string.Join('\n', rows.Reverse().Select(r => new string(r)));
    }

    /// <summary>
    /// A map byte as a cost (infinite: closed).
    /// </summary>
    static float Cost(byte cost) => cost == GroundMap.Closed ? float.PositiveInfinity : cost / GroundMap.Unit;

    static BoardOrder Board(VehicleId v, IReadOnlyList<string> a, long tick) =>
        new([], v) { SeatIndex = a.Count == 3 && Num(a[2]) is { } seat ? (int)seat : -1, Tick = tick };

    /// <summary>
    /// <c>tip</c>'s placing: the vehicle rolled about its length by <paramref name="degrees"/> a metre over where it is.
    /// </summary>
    static PlaceVehicle Tip(VehicleSnapshot v, float degrees, long tick)
    {
        var over = Quaternion.Normalize(v.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees * MathF.PI / 180));
        return new PlaceVehicle(v.Id, v.Position + new Vector3(0, TipLift, 0), over) { Tick = tick };
    }

    /// <summary>
    /// <c>shove</c>'s blow: <paramref name="speed"/> metres per second, <paramref name="degrees"/> to the right of the vehicle's heading.
    /// </summary>
    static ShoveVehicle Shove(VehicleSnapshot v, float speed, float degrees, long tick)
    {
        var forward = Vector3.Transform(Vector3.UnitZ, v.Rotation) with { Y = 0 };
        forward = forward.LengthSquared() > 1e-6f ? Vector3.Normalize(forward) : Vector3.UnitZ;
        var way = Vector3.Transform(forward, Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180));
        return new ShoveVehicle(v.Id, way * (speed * UnitsPerMetre)) { Tick = tick };
    }

    /// <summary>
    /// <c>launch &lt;vehicle&gt; &lt;degrees&gt; &lt;m/s&gt; [seconds] [--yaw &lt;degrees&gt;]</c>'s tilt test (<see cref="TiltVehicle"/>); null for
    /// bad words or no such vehicle.
    /// </summary>
    static TiltVehicle? Launch(ConsoleCommandContext c, IReadOnlyList<string> args)
    {
        var words = args.ToList();
        float? yaw = null;
        int at = words.IndexOf("--yaw");
        if (at >= 0)
        {
            if (at + 1 >= words.Count || Num(words[at + 1]) is not { } deg) return null;

            yaw = deg * MathF.PI / 180;
            words.RemoveRange(at, 2);
        }

        if (words.Count is not (4 or 5) || Find(c, words) is not { } v || Num(words[2]) is not { } pitch || Num(words[3]) is not { } speed) return null;

        float seconds = words.Count == 5 && Num(words[4]) is { } over ? over : DefaultLaunchSeconds;
        return new TiltVehicle(v.Id, pitch, seconds, speed) { Yaw = yaw, Tick = c.Tick };
    }

    /// <summary>
    /// The braces of a vehicle's line in the listing: down or up, and how far on their way.
    /// </summary>
    static string Braces(VehicleSnapshot v) =>
        v.Braces is { } b ? string.Create(CultureInfo.InvariantCulture, $" braces {(b.Down ? "down" : "up")} {b.Share:0.00}") : "";

    /// <summary>
    /// The ramps of a vehicle's line in the listing: one ramp as down or up, how far lowered and its stretch; several each by its id, up, down or
    /// lowering (on its way either way) and how far.
    /// </summary>
    static string Ramps(VehicleSnapshot v)
    {
        var ramps = v.Definition.Ramps;
        if (ramps.Count == 0) return "";
        if (ramps.Count == 1) return string.Create(CultureInfo.InvariantCulture, $" ramp {(v.RampDown ? "down" : "up")} {v.RampLowered:0.00} x{v.RampFit:0.00}");

        var parts = ramps.Select((r, i) => i < v.Ramps.Count ? v.Ramps[i] : default).Select((s, i) =>
            string.Create(CultureInfo.InvariantCulture, $"{ramps[i].Id}:{(s.Open ? "down" : s.Lowered <= 0 && !s.Down ? "up" : "lowering")} {s.Lowered:0.00}"));
        return " ramps " + string.Join(' ', parts);
    }

    /// <summary>
    /// A hull's anchors in the listing: each stowed, waiting, falling, down or hauling, the chain paid out (metres) and how taut it is.
    /// </summary>
    static string Anchors(VehicleSnapshot v) => v.Anchors.Count == 0 ? ""
        : " anchors " + string.Join(' ', v.Anchors.Select(a => string.Create(CultureInfo.InvariantCulture, $"{a.Phase.ToString().ToLowerInvariant()}:{a.Chain / UnitsPerMetre:0.0}m/{a.Tension:0.00}")));

    /// <summary>
    /// The ramp a <c>vehicle ramp</c> command names in its fourth word: its id among the vehicle's, <c>all</c> for every one, the first without
    /// one.
    /// </summary>
    static int RampIndex(ConsoleCommandContext c, IReadOnlyList<string> a)
    {
        if (a.Count < 4) return 0;
        if (a[3] == "all") return RampOrder.All;

        var ramps = Find(c, a)?.Definition.Ramps ?? throw new ArgumentException("no such vehicle");
        int index = ramps.ToList().FindIndex(r => r.Id == a[3]);
        return index >= 0 ? index : throw new ArgumentException($"no ramp '{a[3]}': {string.Join(", ", ramps.Select(r => r.Id))}");
    }

    /// <summary>
    /// The vehicle of the second word in the snapshot, or null.
    /// </summary>
    static VehicleSnapshot? Find(ConsoleCommandContext c, IReadOnlyList<string> a) =>
        Id(a, 1) is { } id ? c.Snapshot.Vehicles.FirstOrDefault(v => v.Id == id) : null;

    static VehicleId? Id(IReadOnlyList<string> a, int i) =>
        int.TryParse(a[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? new VehicleId(value) : null;

    static float? Num(string text) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : null;
}
