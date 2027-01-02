using System.Globalization;
using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The <c>vehicle</c> commands that give the orders a vehicle's menu and window give.
/// </summary>
static class OrderCommands
{
    /// <summary>
    /// The commands; <paramref name="open"/> opens a vehicle's window.
    /// </summary>
    internal static VehicleCommand[] All(Action<VehicleId> open) =>
    [
        new("board", "<vehicle> [seat]", "the selected characters get in", w => w.Count is 2 or 3 && w.Id is { } v
            ? w.Issue(new BoardOrder([], v) { SeatIndex = w.Number(2) is { } seat ? (int)seat : -1, Tick = w.Tick }, "board issued") : null),
        new("leave", "", "the selected characters get out", w => w.Count == 1 ? w.Issue(new LeaveVehicleOrder([]) { Tick = w.Tick }, "leave issued") : null),
        new("put", "<vehicle> <seat>", "seat whoever the selected character carries", w => w.Count == 3 && w.Id is { } v && w.Number(2) is >= 0 and var seat
            ? w.Issue(new SeatBodyOrder([], v, (int)seat) { Tick = w.Tick }, "put issued") : null),
        new("job", "<vehicle> <seat>|each", "take a seat as a job (each: everyone selected)",
            w => w.Count == 3 && w.Id is { } v && (w[2] == "each" ? SeatJobOrder.Each : w.Number(2)) is { } seat and (>= 0 or SeatJobOrder.Each)
                ? w.Issue(new SeatJobOrder([], v, (int)seat) { Tick = w.Tick }, "seat job issued") : null),
        new("crew", "<vehicle>|all", "everyone with a seat as a job gets in", w => w.Count != 2 ? null
            : w[1] == "all" ? w.Issue(new BoardCrewsOrder([.. w.Context.Snapshot.Vehicles.Select(v => v.Id)]) { Tick = w.Tick }, "crew issued")
            : w.Id is { } one ? w.Issue(new BoardCrewsOrder([one]) { Tick = w.Tick }, "crew issued") : null),
        new("engineer", "", "take the Engineer job", w => w.Count == 1 ? w.Issue(new EngineerJobOrder([]) { Tick = w.Tick }, "engineer job issued") : null),
        new("repair", "<vehicle>", "", w => w.Count == 2 && w.Id is { } v ? w.Issue(new RepairVehicleOrder([], v) { Tick = w.Tick }, "repair issued") : null),
        new("refuel", "<vehicle>", "", w => w.Count == 2 && w.Id is { } v ? w.Issue(new RefuelVehicleOrder([], v) { Tick = w.Tick }, "refuel issued") : null),
        new("refuelling", "", "take the Refuelling job", w => w.Count == 1 ? w.Issue(new RefuelJobOrder([]) { Tick = w.Tick }, "refuelling job issued") : null),
        new("refill", "<vehicle>", "its water and carbon", w => w.Count == 2 && w.Id is { } v ? w.Issue(new RefillVehicleOrder([], v) { Tick = w.Tick }, "refill issued") : null),
        new("refilling", "", "take the job Refilling boilers", w => w.Count == 1 ? w.Issue(new RefillJobOrder([]) { Tick = w.Tick }, "refilling job issued") : null),
        Switch("draw", "on", "off", "water from a lake", (v, on, tick) => new DrawWater(v, on) { Tick = tick }),
        new("stop", "<vehicle>", "end its move order", w => w.Count == 2 && w.Id is { } v ? w.Issue(new StopVehicle(v) { Tick = w.Tick }, "stop issued") : null),
        new("ramp", "<vehicle> up|down [ramp id|all]", "", w => w.Count is 3 or 4 && w.Id is { } v && w[2] is "up" or "down"
            ? w.Issue(new RampOrder(v, w[2] == "down") { Ramp = RampIndex(w), Tick = w.Tick }, "ramp " + w[2] + " issued") : null),
        new("attach", "<vehicle> [other]", "tow the nearest, or that one",
            w => w.Count is 2 or 3 && w.Id is { } v && (w.Count == 2 ? VehicleId.None : CommandWords.IdOf(w[2])) is { } towed
                ? w.Issue(new CoupleVehicle(v) { Towed = towed, Tick = w.Tick }, "attach issued") : null),
        new("detach", "<vehicle>", "from the one that tows it", w => w.Count == 2 && w.Id is { } v ? w.Issue(new UncoupleVehicle(v) { Tick = w.Tick }, "detach issued") : null),
        Switch("anchor", "drop", "weigh", "", (v, drop, tick) => new AnchorOrder(v, drop) { Tick = tick }),
        Switch("lights", "auto", "off", "", (v, auto, tick) => new VehicleLightsOrder(v, !auto) { Tick = tick }),
        Switch("steam", "on", "off", "keep steam up", (v, on, tick) => new KeepSteam(v, on) { Tick = tick }),
        Switch("plug", "on", "off", "charge its batteries where it stands", (v, on, tick) => new PlugVehicle(v, on) { Tick = tick }),
        Switch("mode", "land", "hover", "what an aircraft does at its goal", (v, land, tick) => new FlightModeOrder(v, land ? FlightMode.Land : FlightMode.Hover) { Tick = tick }),
        new("speed", "<vehicle> max|half|quarter", "speed limit", w => w.Count == 3 && w.Id is { } v && CommandWords.Named<SpeedLimit>(w[2]) is { } limit
            ? w.Issue(new SetSpeedLimit(v, limit) { Tick = w.Tick }, "speed " + w[2] + " issued") : null),
        new("height", "<vehicle> <metres>", "flying height", w => w.Count == 3 && w.Id is { } v && w.Number(2) is { } metres
            ? w.Issue(new SetFlightHeight(v, metres) { Tick = w.Tick }, "height " + w[2] + " issued") : null),
        new("stance", "<vehicle> auto|evade|off", "combat AI", w => w.Count == 3 && w.Id is { } v && CommandWords.Named<CombatStance>(w[2]) is { } stance
            ? w.Issue(new SetCombatStance(v, stance) { Tick = w.Tick }, "stance " + w[2] + " issued") : null),
        new("speeds", "vehicles|characters", "whose speed settings count", w => w.Count == 2 && w[1] is "vehicles" or "characters"
            ? w.Issue(new SetSpeedControl(w[1] == "characters") { Tick = w.Tick }, "speeds " + w[1] + " issued") : null),
        new("fire", "<vehicle> <station>[:<weapon>] armed|at-will on|off", "weapon switches", w => w.Count == 5 && w[3] is "armed" or "at-will" && w[4] is "on" or "off"
            ? Fire(w, w.Vehicle, w[2], w[3] == "armed" ? WeaponSwitch.Armed : WeaponSwitch.AtWill, w[4] == "on") : null),
        new("tap", "<vehicle> <slot> use|gives|takes on|off", "tank switches", w => w.Count == 5 && w.Id is { } v && w[3] is "use" or "gives" or "takes" && w[4] is "on" or "off"
            ? w.Issue(new SetFuelTap(v, w[2], w[3] switch { "use" => FuelSwitch.Use, "gives" => FuelSwitch.Gives, _ => FuelSwitch.Takes }, w[4] == "on") { Tick = w.Tick },
                "tap " + w[3] + " " + w[4] + " issued") : null),
        new("install", "<vehicle> <slot> <component> [ground]", "from the selected character or the ground", Install),
        new("remove", "<vehicle> <slot>", "to the selected character or the ground", w => w.Count == 3 && w.Id is { } v
            ? w.Issue(new RemoveComponent(v, w[2]) { Character = w.Context.Selected.Count > 0 ? w.Context.Selected[0] : CharacterId.None, Tick = w.Tick }, "remove issued") : null),
        new("recover", "<vehicle>", "back on its wheels", w => w.Count == 2 && w.Id is { } v ? w.Issue(new RecoverVehicle(v) { Tick = w.Tick }, "recover issued") : null),
        new("info", "<vehicle>", "open its window", w =>
        {
            if (w.Count != 2) return null;

            var v = w.Vehicle;
            if (v.Destroyed) throw new ArgumentException($"vehicle {v.Id.Value} is a wreck");

            open(v.Id);
            return "info opened";
        }),
    ];

    /// <summary>
    /// A command that sets one thing of a vehicle to one of two words; <paramref name="order"/> is given whether it is the <paramref name="first"/>, and the tick.
    /// </summary>
    static VehicleCommand Switch(string name, string first, string second, string does, Func<VehicleId, bool, long, SimCommand> order) =>
        new(name, $"<vehicle> {first}|{second}", does, w => w.Count == 3 && w.Id is { } v && (w[2] == first || w[2] == second)
            ? w.Issue(order(v, w[2] == first, w.Tick), $"{name} {w[2]} issued") : null);

    /// <summary>
    /// The ramp a <c>ramp</c> command names in its fourth word: its id among the vehicle's, <c>all</c> for every one, the first without one.
    /// </summary>
    static int RampIndex(CommandWords w)
    {
        if (w.Count < 4) return 0;
        if (w[3] == "all") return RampOrder.All;

        var ramps = w.Vehicle.Definition.Ramps;
        int index = ramps.ToList().FindIndex(r => r.Id == w[3]);
        return index >= 0 ? index : throw new ArgumentException($"no ramp '{w[3]}': {string.Join(", ", ramps.Select(r => r.Id))}");
    }

    /// <summary>
    /// <c>fire</c>: sets a switch of one weapon ("gun:1", its number in the station from 0) or of all of a station's ("gun").
    /// </summary>
    static string Fire(CommandWords w, VehicleSnapshot v, string which, WeaponSwitch of, bool on)
    {
        int colon = which.LastIndexOf(':');
        int? weapon = colon >= 0 && int.TryParse(which.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null;
        string id = weapon is null ? which : which[..colon];
        var station = v.Definition.Stations.FirstOrDefault(s => s.Id == id) ?? throw new ArgumentException("no such weapon station");
        if (station.Weapons.Count == 0 || weapon >= station.Weapons.Count) throw new ArgumentException("no such weapon");

        for (int k = weapon ?? 0; k <= (weapon ?? station.Weapons.Count - 1); k++) w.Enqueue(new SetWeaponSwitch(v.Id, id, k, of, on) { Tick = w.Tick });
        return $"fire {which} {(of == WeaponSwitch.Armed ? "armed" : "at-will")} {(on ? "on" : "off")} issued";
    }

    /// <summary>
    /// <c>install</c>: the component from the first selected character's pockets, or the one of its record lying nearest to the vehicle.
    /// </summary>
    static string? Install(CommandWords w)
    {
        var selected = w.Context.Selected;
        if (w.Count == 4 && w.Id is { } id && selected.Count > 0)
            return w.Issue(new InstallComponent(id, w[2]) { Character = selected[0], Item = w[3], Tick = w.Tick }, "install issued");
        if (w.Count == 5 && w[4] == "ground" && w.Found is { } v && Lying(w, v, w[3]) is { } lying)
            return w.Issue(new InstallComponent(v.Id, w[2]) { GroundItem = lying, Tick = w.Tick }, "install issued");

        return null;
    }

    /// <summary>
    /// The id of the item of record <paramref name="record"/> lying nearest to <paramref name="v"/> (null: none lies anywhere).
    /// </summary>
    static int? Lying(CommandWords w, VehicleSnapshot v, string record)
    {
        var items = w.Context.Snapshot.GroundItems.Where(i => i.Record == record).ToList();
        return items.Count == 0 ? null : items.MinBy(i => Vector3.DistanceSquared(i.Position, v.Position)).Id;
    }
}
