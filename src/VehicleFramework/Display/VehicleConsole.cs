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

    /// <summary>
    /// What follows <c>vehicle</c>: each command's name, what it takes and, where that doesn't say it, what it does. The console wraps lines and
    /// keeps few, so as short as can be: what a command's output means is at its method.
    /// </summary>
    static readonly (string Name, string Takes, string Does)[] Orders =
    [
        ("board", "<vehicle> [seat]", "the selected characters get in"),
        ("leave", "", "the selected characters get out"),
        ("put", "<vehicle> <seat>", "seat whoever the selected character carries"),
        ("job", "<vehicle> <seat>|each", "take a seat as a job (each: everyone selected)"),
        ("crew", "<vehicle>|all", "everyone with a seat as a job gets in"),
        ("engineer", "", "take the Engineer job"),
        ("repair", "<vehicle>", ""),
        ("refuel", "<vehicle>", ""),
        ("refuelling", "", "take the Refuelling job"),
        ("refill", "<vehicle>", "its water and carbon"),
        ("refilling", "", "take the job Refilling boilers"),
        ("draw", "<vehicle> on|off", "water from a lake"),
        ("stop", "<vehicle>", "end its move order"),
        ("ramp", "<vehicle> up|down [ramp id|all]", ""),
        ("anchor", "<vehicle> drop|weigh", ""),
        ("lights", "<vehicle> auto|off", ""),
        ("steam", "<vehicle> on|off", "keep steam up"),
        ("plug", "<vehicle> on|off", "charge its batteries where it stands"),
        ("mode", "<vehicle> land|hover", "what an aircraft does at its goal"),
        ("speed", "<vehicle> max|half|quarter", "speed limit"),
        ("height", "<vehicle> <metres>", "flying height"),
        ("stance", "<vehicle> auto|evade|off", "combat AI"),
        ("speeds", "vehicles|characters", "whose speed settings count"),
        ("fire", "<vehicle> <station>[:<weapon>] armed|at-will on|off", "weapon switches"),
        ("tap", "<vehicle> <slot> use|gives|takes on|off", "tank switches"),
        ("install", "<vehicle> <slot> <component> [ground]", "from the selected character or the ground"),
        ("remove", "<vehicle> <slot>", "to the selected character or the ground"),
        ("recover", "<vehicle>", "back on its wheels"),
        ("info", "<vehicle>", "open its window"),
    ];
    static readonly (string Name, string Takes, string Does)[] Reports =
    [
        ("settings", "<vehicle>", ""),
        ("slots", "<vehicle>", ""),
        ("weapons", "<vehicle>", ""),
        ("wheels", "<vehicle>", "tyre forces"),
        ("ground", "<vehicle> [cells]", "map of path costs"),
        ("far", "<vehicle> [cells]", "the same, coarser"),
        ("sea", "<vehicle> [cells]", "the same on water"),
    ];
    static readonly (string Name, string Takes, string Does)[] Tests =
    [
        ("fuel", "<vehicle> <amount> [transport|water|carbon|battery|<slot>]", "l, kg, kWh"),
        ("fill", "<vehicle>", "all it runs on"),
        ("boiler", "<vehicle> <degrees>", ""),
        ("stow", "<vehicle> <item record> [count]", "put items in"),
        ("damage", "<vehicle> <amount>", ""),
        ("break", "<vehicle>", ""),
        ("tip", "<vehicle> [degrees]", "roll it over"),
        ("launch", "<vehicle> <degrees> <m/s> [seconds] [--yaw <degrees>]", "throw it, pitched"),
        ("shove", "<vehicle> <m/s> [degrees]", ""),
        ("combat", "<vehicle> auto|off|ground_assault|ground_range|ground_avoid|mech_armed|mech_avoid|air_assault|air_range|air_avoid", ""),
    ];

    internal static void Register(ModContext mod, VehicleWindow info)
    {
        mod.AddConsoleCommand("vehicles", "vehicles", "list every vehicle with its number and state", List);
        mod.AddConsoleCommand("vehicle", "vehicle <command> [...]", "order, inspect or test a vehicle; vehicle alone lists the commands", c => Order(c, info));
    }

    /// <summary>
    /// <c>vehicle</c> alone: a line a command.
    /// </summary>
    static string Commands()
    {
        static IEnumerable<string> Lines((string Name, string Takes, string Does)[] commands) =>
            commands.Select(o => "  " + Usage(o) + (o.Does.Length > 0 ? "  -  " + o.Does : ""));
        return string.Join('\n', ["vehicle ... (<vehicle>: its number in vehicles)", .. Lines(Orders), "reports:", .. Lines(Reports), "tests (with vehicle-debug on):", .. Lines(Tests)]);
    }

    static string Usage((string Name, string Takes, string Does) command) => command.Takes.Length > 0 ? command.Name + " " + command.Takes : command.Name;

    static string List(ConsoleCommandContext c)
    {
        var vehicles = c.Snapshot.Vehicles;
        return vehicles.Count == 0 ? "no vehicles" : string.Join('\n', vehicles.Select(Line));
    }

    /// <summary>
    /// A vehicle's line in the listing. Not plain from the words: wheels on the ground of all of them; riders by seat, ~ after one who does nothing
    /// from it (an animal, one who is down); aboard, how many stand on its closed deck; mass and load in kg; the fuel in litres, its burn in litres an
    /// hour, dry when its engine's tanks are empty; horn, the tick it last sounded. Of a steam engine and an electric drive in the same way what they
    /// run on, "water 180/200 burn 12.3 per-100-km 31" (litres, kilograms, kilowatt hours, and of each what those it uses hold), dry and what of it is
    /// out. A setting of the player's is there only when it is not as it comes.
    /// </summary>
    static string Line(VehicleSnapshot v)
    {
        string goal = v.Goal is { } g ? string.Create(CultureInfo.InvariantCulture, $"{g.X:0},{g.Z:0}") : "none";
        if (v.Column is not null) goal += " column " + v.Column;
        if (v.SpeedCap < 1e6f) goal += string.Create(CultureInfo.InvariantCulture, $" cap {v.SpeedCap:0}");
        string riders = string.Join(' ', v.Riders.Select((r, s) => r.IsNone ? "-" : $"c:{r.Slot}.{r.Generation}{(s < v.Passive.Length && v.Passive[s] ? "~" : "")}"));
        int grounded = v.Wheels.Count(w => w.Grounded);
        int spinning = v.Wheels.Count(w => w.Spinning);
        string ramp = Ramps(v) + Anchors(v) + Set(v);
        string health = string.Create(CultureInfo.InvariantCulture, $" health {v.Health:0.00}{(v.Destroyed ? " destroyed" : v.Broken ? " broken" : "")}{(v.Down ? " down" : "")}{(v.Recoverable ? " recoverable" : "")}");
        if (v.Stranded) health += " stranded";
        if (v.Definition.EngineSound is not null) health += " engine " + (!v.EngineOn ? "off" : v.EngineAge < VehicleEngines.StartFor(v.Definition) ? "starting" : "on");
        var up = Vector3.Transform(Vector3.UnitY, v.Rotation);
        health += string.Create(CultureInfo.InvariantCulture, $" up {up.X:0.00},{up.Y:0.00},{up.Z:0.00}");
        health += string.Create(CultureInfo.InvariantCulture, $" mass {v.Definition.Mass + v.Load:0} load {v.Load:0}");
        if (v.Slots.Count > 0) health += " components " + string.Join(',', v.Slots.Select(s => s.Slot.Id + "=" + (s.Component?.Id ?? "-")));
        if (!v.Operable) health += " inoperable";
        if (v.Definition.Powerless) health += " powerless";
        if (v.Definition.Fuelled) health += string.Create(CultureInfo.InvariantCulture, $" fuel {v.Fuel:0.#} burn {v.FuelBurn:0.##}{(v.Dry ? " dry" : "")}");
        if (v.Definition.Fuelled && v.FuelPer100Km >= 0) health += string.Create(CultureInfo.InvariantCulture, $" per-100-km {v.FuelPer100Km:0.#}");
        if (!v.Definition.Fuelled) health += string.Concat(v.Feeds.Select(Feed)) + (v.Lacking is { } lacking ? " dry " + Word(lacking) : "");
        if (v.Boiler is { } boiler) health += Boiler(v, boiler);
        if (v.Tanks.Length > 0) health += " tanks " + string.Join(',', v.Tanks.Select(t => Tank(v.Definition, t)));
        if (v.DrawsWater) health += " draws-water";
        if (v.Definition.Power.Generates > 0 || v.ElectricAsked > 0 || v.DeckMakes > 0)
            health += string.Create(CultureInfo.InvariantCulture, $" electricity {v.ElectricLoad:0.#}/{v.Definition.Power.Generates + v.DeckMakes:0.#} asked {v.ElectricAsked:0.#} batteries {v.DeckFlow:+0.#;-0.#;0}");
        if (v.Charging is { } charging) health += Plug(charging, v.BatteryFlow);
        if (v.FedLoad > 0) health += string.Create(CultureInfo.InvariantCulture, $" charges others {v.FedLoad:0.#}");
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
    /// <c>settings</c>: every setting of the player's as it is, "speed max height 30 mode land stance auto ordered 0 claimed 0 ammo 0.50 speeds vehicles"
    /// (height and mode an air vehicle's only, and steam, whether it is kept up, a steam one's; ammo -: no weapon fitted needs any).
    /// </summary>
    static string Settings(ConsoleCommandContext c, VehicleSnapshot v) => $"speed {Word(v.SpeedLimit)}"
        + (v.Flight is { } flight ? $" height {Metres(flight.CruiseHeight)} mode {Word(flight.Mode)}" : "")
        + (v.Boiler is { } boiler ? $" steam {(boiler.Keep ? "on" : "off")}" : "")
        + $" stance {Word(v.CombatStance)} ordered {(v.Ordered ? 1 : 0)} claimed {(v.Claimed ? 1 : 0)} ammo {v.AmmoFill?.ToString("0.00", CultureInfo.InvariantCulture) ?? "-"}"
        + $" speeds {(c.Snapshot.VehicleCharacterSpeeds ? "characters" : "vehicles")}";

    static string Metres(float units) => (units / UnitsPerMetre).ToString("0.#", CultureInfo.InvariantCulture);

    static string Word<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    /// <summary>
    /// The value of <typeparamref name="T"/> a word names (<see cref="Word"/>; null: none).
    /// </summary>
    static T? Named<T>(string word) where T : struct, Enum =>
        Enum.GetValues<T>().Where(value => Word(value) == word).Select(value => (T?)value).FirstOrDefault();

    /// <summary>
    /// One thing a steam engine or an electric drive runs on in the listing (<see cref="Line"/>).
    /// </summary>
    static string Feed(FeedView feed) => string.Create(CultureInfo.InvariantCulture,
        $" {Word(feed.Pool)} {feed.Amount:0.#}/{feed.Capacity:0.#} burn {feed.Burn:0.##}{(feed.Per100Km >= 0 ? $" per-100-km {feed.Per100Km.ToString("0.#", CultureInfo.InvariantCulture)}" : "")}");

    /// <summary>
    /// A steam vehicle's boiler in the listing, " boiler 93 lit ready-in 80 keeps-steam awaits-steam": its degrees C, its fire lit or out, the seconds
    /// until its engine works (0: it does; -: its fire is out), whether the player has steam kept up, and whether its order waits for steam, its
    /// own or that of another one sent with it.
    /// </summary>
    static string Boiler(VehicleSnapshot v, BoilerView boiler) => string.Create(CultureInfo.InvariantCulture,
        $" boiler {boiler.Temperature:0} {(v.EngineOn ? "lit" : "out")} ready-in {(boiler.Ready ? "0" : v.EngineOn ? boiler.SecondsLeft.ToString("0", CultureInfo.InvariantCulture) : "-")}{(boiler.Keep ? " keeps-steam" : "")}{(v.Awaits ? " awaits-steam" : "")}");

    /// <summary>
    /// A tank in the listing: its slot (chassis, chassis-cargo: the chassis' own), its litres of what it holds and its switches (u used, g gives,
    /// t takes, - none): "rack=62/100:ut".
    /// </summary>
    static string Tank(VehicleDefinition d, TankView t)
    {
        string name = SlotOf(d, t) ?? (t.Transport ? "chassis-cargo" : "chassis");
        string taps = (t.Tap.Use ? "u" : "") + (t.Tap.Gives ? "g" : "") + (t.Tap.Takes ? "t" : "");
        return string.Create(CultureInfo.InvariantCulture, $"{name}={t.Litres:0.#}/{t.Capacity:0.#}:{(taps.Length > 0 ? taps : "-")}");
    }

    /// <summary>
    /// The slot's id or the key a command names the tank <paramref name="t"/> of <paramref name="d"/> by (null: the chassis' own, which has none).
    /// </summary>
    static string? SlotOf(VehicleDefinition d, TankView t) =>
        t.Slot >= 0 ? d.FuelSlots[t.Slot].Slot : t.Slot <= FuelTank.BuiltInSlot(0) ? FuelTanks.BuiltInKey(-3 - t.Slot) : null;

    /// <summary>
    /// An electric vehicle's plug in the listing, " plug in 150.2/186 full 870 flow +147.2 at Heng": whether it is plugged in, what it gets of what it
    /// asks for (-: not known yet), what the place's own batteries take before it (+99.5, where they do), the seconds until it is full (-: never),
    /// what goes into its batteries (kW) and where it is, or would be, plugged in (nowhere: it can't be).
    /// </summary>
    static string Plug(ChargeView plug, float flow) => string.Create(CultureInfo.InvariantCulture,
        $" plug {(plug.Plugged ? "in" : "out")} {plug.Got?.ToString("0.#", CultureInfo.InvariantCulture) ?? "-"}/{plug.Asked:0.#}{(plug.OwnBatteries > 0 ? $"+{plug.OwnBatteries.ToString("0.#", CultureInfo.InvariantCulture)}" : "")} full {plug.SecondsLeft?.ToString("0", CultureInfo.InvariantCulture) ?? "-"} flow {flow:+0.#;-0.#;0} at {(plug.Refusal is null ? plug.Place : null) ?? "nowhere"}");

    /// <summary>
    /// A usage error throws (shown as the console's error line). Only a listed command runs.
    /// </summary>
    static string Order(ConsoleCommandContext c, VehicleWindow info)
    {
        var a = c.Arguments;
        if (a.Count == 0) return Commands();

        string sub = a[0];
        var known = Orders.Concat(Reports).Concat(Tests).FirstOrDefault(o => o.Name == sub);
        if (known.Name is null) throw new ArgumentException($"no command '{sub}': vehicle alone lists them");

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
            "anchor" when a.Count == 3 && Id(a, 1) is { } v && a[2] is "drop" or "weigh" =>
                (new AnchorOrder(v, a[2] == "drop") { Tick = c.Tick }, "anchor " + a[2] + " issued"),
            "job" when a.Count == 3 && Id(a, 1) is { } v && (a[2] == "each" ? SeatJobOrder.Each : Num(a[2])) is { } seat and (>= 0 or SeatJobOrder.Each) =>
                (new SeatJobOrder([], v, (int)seat) { Tick = c.Tick }, "seat job issued"),
            "crew" when a.Count == 2 && a[1] == "all" => (new BoardCrewsOrder([.. c.Snapshot.Vehicles.Select(v => v.Id)]) { Tick = c.Tick }, "crew issued"),
            "crew" when a.Count == 2 && Id(a, 1) is { } v => (new BoardCrewsOrder([v]) { Tick = c.Tick }, "crew issued"),
            "put" when a.Count == 3 && Id(a, 1) is { } v && Num(a[2]) is >= 0 and var seat =>
                (new SeatBodyOrder([], v, (int)seat) { Tick = c.Tick }, "put issued"),
            "engineer" when a.Count == 1 => (new EngineerJobOrder([]) { Tick = c.Tick }, "engineer job issued"),
            "repair" when a.Count == 2 && Id(a, 1) is { } v => (new RepairVehicleOrder([], v) { Tick = c.Tick }, "repair issued"),
            "refuel" when a.Count == 2 && Id(a, 1) is { } v => (new RefuelVehicleOrder([], v) { Tick = c.Tick }, "refuel issued"),
            "refuelling" when a.Count == 1 => (new RefuelJobOrder([]) { Tick = c.Tick }, "refuelling job issued"),
            "refill" when a.Count == 2 && Id(a, 1) is { } v => (new RefillVehicleOrder([], v) { Tick = c.Tick }, "refill issued"),
            "refilling" when a.Count == 1 => (new RefillJobOrder([]) { Tick = c.Tick }, "refilling job issued"),
            "draw" when a.Count == 3 && Id(a, 1) is { } v && a[2] is "on" or "off" => (new DrawWater(v, a[2] == "on") { Tick = c.Tick }, "draw " + a[2] + " issued"),
            "tap" when a.Count == 5 && Id(a, 1) is { } v && a[3] is "use" or "gives" or "takes" && a[4] is "on" or "off" =>
                (new SetFuelTap(v, a[2], a[3] switch { "use" => FuelSwitch.Use, "gives" => FuelSwitch.Gives, _ => FuelSwitch.Takes }, a[4] == "on") { Tick = c.Tick },
                    "tap " + a[3] + " " + a[4] + " issued"),
            "fuel" when VehicleDebug.Allowed() && a.Count is 3 or 4 && Find(c, a) is { } v && Num(a[2]) is >= 0 and var amount && Store(v, a.Count == 4 ? a[3] : null) is var (pool, slot) =>
                (new SetVehicleFuel(v.Id, amount) { Pool = pool, Slot = slot, Tick = c.Tick }, "fuel issued"),
            "fill" when VehicleDebug.Allowed() && a.Count == 2 && Id(a, 1) is { } v => (new FillVehicle(v) { Tick = c.Tick }, "fill issued"),
            "boiler" when VehicleDebug.Allowed() && a.Count == 3 && Id(a, 1) is { } v && Num(a[2]) is { } hot => (new SetBoiler(v, hot) { Tick = c.Tick }, "boiler issued"),
            "stow" when VehicleDebug.Allowed() && a.Count is 3 or 4 && Id(a, 1) is { } v && (a.Count == 3 ? 1 : Num(a[3])) is >= 1 and var count =>
                (new StowVehicleItems(v, a[2], (int)count) { Tick = c.Tick }, "stow issued"),
            "damage" when VehicleDebug.Allowed() && a.Count == 3 && Id(a, 1) is { } v && Num(a[2]) is > 0 and var amount =>
                (new DamageVehicle(v, amount) { Tick = c.Tick }, "damage issued"),
            "break" when VehicleDebug.Allowed() && a.Count == 2 && Find(c, a) is { } v && VehicleDisplay.Hit(v, destroy: false, c.Tick) is { } hit =>
                (hit, "break issued"),
            "lights" when a.Count == 3 && Id(a, 1) is { } v && a[2] is "auto" or "off" =>
                (new VehicleLightsOrder(v, a[2] == "off") { Tick = c.Tick }, "lights " + a[2] + " issued"),
            "steam" when a.Count == 3 && Id(a, 1) is { } v && a[2] is "on" or "off" => (new KeepSteam(v, a[2] == "on") { Tick = c.Tick }, "steam " + a[2] + " issued"),
            "plug" when a.Count == 3 && Id(a, 1) is { } v && a[2] is "on" or "off" =>
                (new PlugVehicle(v, a[2] == "on") { Tick = c.Tick }, "plug " + a[2] + " issued"),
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

        if (command is null) throw new ArgumentException("usage: vehicle " + Usage(known));

        c.Enqueue(command);
        return done;
    }

    /// <summary>
    /// The stores of <paramref name="v"/> that <c>fuel</c> sets: all of the kind <paramref name="named"/>, filled in their order, or the one in that
    /// slot. A kind's word counts before a slot's id. Without one its tanks, or the only kind it has; with none such it throws and says which there are.
    /// </summary>
    internal static (FuelPool Pool, string? Slot) Store(VehicleSnapshot v, string? named)
    {
        static string Kind(FuelPool pool) => pool switch { FuelPool.Tanks => "fuel", FuelPool.Cargo => "transport", _ => Word(pool) };
        FuelPool[] kinds = [.. v.Tanks.Select(t => t.Pool).Distinct()];
        if (kinds.Length == 0) throw new ArgumentException("it has no stores");
        if (named is null && kinds.Contains(FuelPool.Tanks)) return (FuelPool.Tanks, null);
        if (named is null && kinds.Length == 1) return (kinds[0], null);

        foreach (var pool in kinds)
            if (named == Kind(pool)) return (pool, null);
        string[] slots = [.. v.Tanks.Select(t => SlotOf(v.Definition, t)).OfType<string>()];
        return named is not null && slots.Contains(named) ? (default, named)
            : throw new ArgumentException((named is null ? "which store: " : $"no store '{named}': ") + string.Join(", ", kinds.Select(Kind).Concat(slots).Distinct()));
    }

    /// <summary>
    /// <c>slots</c>: a line per slot (id, kind, size, required or not, its component's id or empty), then whether the vehicle works.
    /// </summary>
    static string Slots(VehicleSnapshot v)
    {
        var lines = v.Slots.Select(s =>
            $"{s.Slot.Id} {s.Slot.Kind} {s.Slot.Width}x{s.Slot.Height}{(s.Slot.Required ? " required" : s.Slot.OneOf is { } several ? $" one of {several} required" : "")}: {s.Component?.Id ?? "empty"}").ToList();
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
