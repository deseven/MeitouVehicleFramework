using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The framework's dev tools for every registered vehicle: the <c>vehicle-</c> console commands and what they do, which their window
/// (<see cref="VehicleToolsWindow"/>) does by its buttons. Spawn puts an empty vehicle at the camera's target, recover moves one there, despawn takes one
/// out for good, and the cheats (<see cref="VehicleCheat"/>) switch on and off. What a vehicle runs on and its boiler's heat are set by the window
/// (<see cref="Fill"/>, <see cref="Heat"/>) and by the <c>vehicle</c> command's tests.
/// </summary>
sealed class VehicleTools(VehicleFrameworkMod framework, VehicleDisplay display)
{
    /// <summary>
    /// The cheats: their console commands, their names in the window, and what each does.
    /// </summary>
    internal static readonly (VehicleCheat Cheat, string Command, string Label, string Help)[] Cheats =
    [
        (VehicleCheat.NoDamage, "vehicle-nodamage", "No damage", "the vehicles take no damage"),
        (VehicleCheat.MaxGrip, "vehicle-maxgrip", "Max grip", "every tyre grips as well as any can, on any ground"),
        (VehicleCheat.FreeFuel, "vehicle-freefuel", "Free fuel", "engines use up no fuel, water, carbon or charge and need none"),
        (VehicleCheat.FreePower, "vehicle-freepower", "Free electricity", "everything aboard that draws electricity has it, from nothing"),
        (VehicleCheat.FreeAmmo, "vehicle-freeammo", "Free ammo", "the vehicles' weapons use no ammunition and fire without any"),
    ];

    /// <summary>
    /// The tools' window.
    /// </summary>
    internal VehicleToolsWindow Window => field ??= new(framework, () => display.Shown, this);

    /// <summary>
    /// Registers the commands and the window; <paramref name="settings"/> is the player's settings as the engine has them, whose switch over these
    /// tools the first command is.
    /// </summary>
    internal void Register(ModContext mod, ModSettingsGroup settings)
    {
        var allowed = settings.Settings.First(s => s.Key == nameof(PlayerSettings.DeveloperTools));
        // Nothing would be left to switch the cheats off with. A new world has none on.
        settings.Changed += changed =>
        {
            if (changed != allowed || VehicleDebug.On || display.Shown is null) return;

            foreach (var (cheat, _, _, _) in Cheats) mod.Enqueue(new SetVehicleCheat(cheat, false) { Tick = mod.Tick });
        };
        mod.AddConsoleCommand("vehicle-debug", "vehicle-debug [on|off]", "the vehicles' test tools (the test keys, their window, vehicle-spawn, "
            + "vehicle-recover, vehicle-despawn, the cheats, the vehicle command's tests) allowed or refused (off also ends the cheats); the same as "
            + "Developer tools in the mod's settings, and kept with them; without on or off it tells", c => VehicleDebug.Set(Word(c, "vehicle-debug [on|off]"), allowed));
        mod.AddConsoleCommand("vehicle-spawn", "vehicle-spawn [vehicle[:template]]", "put an empty vehicle at the middle of the camera's view, with "
            + "its stock parts or a template's (a boat on the nearest water; a ground vehicle not in water deeper than 1 m), by its id or name; "
            + "without one, lists them; vehicle: lists its templates", c => VehicleDebug.Allowed() ? Spawn(Word(c, "vehicle-spawn [vehicle[:template]]"), c.Target, c.Tick, c.Enqueue) : "");
        mod.AddConsoleCommand("vehicle-clone", "vehicle-clone [vehicle]", "put a copy of the selected vehicle (or vehicle [vehicle], its number in "
            + "vehicles) at the middle of the camera's view, with the components it has now (new ones: its tanks full), empty",
            c => VehicleDebug.Allowed() ? Clone(Word(c, "vehicle-clone [vehicle]"), c.Target, c.Tick, c.Enqueue) : "");
        mod.AddConsoleCommand("vehicle-template", "vehicle-template [template] [vehicle]", "fit the selected vehicle (or vehicle [vehicle], its "
            + "number in vehicles) with a template's components in place of all it has (the old ones are gone, the new ones' tanks full; not "
            + "under way); without a template, lists its templates", c => VehicleDebug.Allowed() ? Template(c.Arguments, c.Tick, c.Enqueue) : "");
        mod.AddConsoleCommand("vehicle-recover", "vehicle-recover [vehicle]", "move the selected vehicle (or vehicle [vehicle], its number in "
            + "vehicles) upright to the nearest level spot round the middle of the camera's view (a boat to the nearest water); its riders stay "
            + "seated", c => VehicleDebug.Allowed() ? Recover(Word(c, "vehicle-recover [vehicle]"), c.Target, c.Tick, c.Enqueue) : "");
        mod.AddConsoleCommand("vehicle-despawn", "vehicle-despawn [vehicle]", "take the selected vehicle (or vehicle [vehicle], its number in "
            + "vehicles; a wreck too) out of the world for good, with its components and its storage's items (nothing is dropped); its riders "
            + "get out beside it", c => VehicleDebug.Allowed() ? Despawn(Word(c, "vehicle-despawn [vehicle]"), c.Tick, c.Enqueue) : "");
        foreach (var (cheat, command, _, help) in Cheats)
        {
            string usage = command + " [on|off]";
            mod.AddConsoleCommand(command, usage, "cheat: " + help + "; without on or off it switches",
                c => VehicleDebug.Allowed() ? Switch(cheat, Word(c, usage), c.Tick, c.Enqueue) : "");
        }

        mod.AddConsoleCommand("vehicle-waves", "vehicle-waves", "every hull's share of the waves, the height the simulation reads under its "
            + "middle (over the water's level) against the drawn water there, its bottom's height and its screw's immersion (a test, read-only)",
            c => VehicleDebug.Allowed() ? display.Waves.Report(c) : "");
        Window.Register(mod);
    }

    /// <summary>
    /// Spawn: an empty vehicle of that id or name at <paramref name="target"/>, facing north (the simulation tells the player when it can't be
    /// put there), with its stock components or, after a colon, a template's; an empty or unknown name lists the vehicles, a colon with
    /// no template or an unknown one the vehicle's templates.
    /// </summary>
    internal string Spawn(string asked, Vector3 target, long tick, Action<SimCommand> enqueue)
    {
        var all = framework.Definitions.Values.OrderBy(d => d.Id, StringComparer.Ordinal).ToList();
        if (all.Count == 0) return "no vehicles registered";

        int colon = asked.IndexOf(':');
        string name = colon < 0 ? asked : asked[..colon];
        var found = all.FirstOrDefault(d => d.Id.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (found is null)
        {
            string list = string.Join(", ", all.Select(d => $"{d.Name} ({d.Id})"));
            return name.Length == 0 ? "vehicles: " + list : throw new ArgumentException($"no vehicle '{name}': {list}");
        }

        string template = colon < 0 ? VehicleTemplate.Stock : asked[(colon + 1)..];
        if (template.Length == 0) return Templates(found);
        var components = Components(found, template);
        bool stock = template.Equals(VehicleTemplate.Stock, StringComparison.OrdinalIgnoreCase);
        enqueue(new SpawnVehicle(found.Id, target, 0) { Components = stock ? null : components, Cargo = found.TemplateCargo(template), Tick = tick });
        return $"{found.Name} ({found.Id}){(colon < 0 ? "" : ":" + template.ToLowerInvariant())} at {Where(target)}";
    }

    /// <summary>
    /// Clone: an empty vehicle of the selected one's kind (or the one numbered <paramref name="number"/>) at <paramref name="target"/>, with
    /// new items of the components it has now; with none selected, no such vehicle or a wreck it throws.
    /// </summary>
    internal string Clone(string number, Vector3 target, long tick, Action<SimCommand> enqueue)
    {
        var vehicle = Chosen(number);
        if (vehicle.Destroyed) throw new ArgumentException($"vehicle {vehicle.Id.Value} is a wreck");

        var d = vehicle.Definition;
        enqueue(new SpawnVehicle(d.Id, target, 0) { Components = d.Installed.ToDictionary(c => c.Key, c => c.Value.Id), Tick = tick });
        return $"{d.Name} ({vehicle.Id.Value}) cloned at {Where(target)}";
    }

    /// <summary>
    /// Template: <c>[template] [number]</c>, the selected vehicle (or the one numbered) fitted with the template's components; without a
    /// template (a number alone too) its templates listed.
    /// </summary>
    internal string Template(IReadOnlyList<string> words, long tick, Action<SimCommand> enqueue)
    {
        if (words.Count > 2) throw new ArgumentException("usage: vehicle-template [template] [vehicle]");

        bool numberOnly = words.Count == 1 && int.TryParse(words[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
        var vehicle = Chosen(words.Count == 2 ? words[1] : numberOnly ? words[0] : "");
        var d = vehicle.Definition;
        if (words.Count == 0 || numberOnly && d.Template(words[0]) is null) return Templates(d);

        var components = Components(d, words[0]);
        enqueue(new RefitVehicle(vehicle.Id, components) { Tick = tick });
        return $"{d.Name} ({vehicle.Id.Value}) fitted as {words[0].ToLowerInvariant()}";
    }

    /// <summary>
    /// The components of <paramref name="d"/>'s template <paramref name="name"/>, component id by slot id; an unknown name throws with
    /// the templates it has.
    /// </summary>
    static Dictionary<string, string> Components(VehicleDefinition d, string name) =>
        d.Template(name) is { } template ? template.ToDictionary(c => c.Key, c => c.Value.Id)
        : throw new ArgumentException($"no template '{name}': {Templates(d)}");

    static string Templates(VehicleDefinition d) => $"{d.Name} templates: {string.Join(", ", d.TemplateNames)}";

    /// <summary>
    /// Recover: the selected vehicle (or the one numbered <paramref name="number"/>) moved upright to the nearest level spot round
    /// <paramref name="target"/>, a boat to the nearest water (<see cref="RecoverVehicle.At"/>); with none selected or no such vehicle it throws.
    /// </summary>
    internal string Recover(string number, Vector3 target, long tick, Action<SimCommand> enqueue)
    {
        var vehicle = Chosen(number);
        enqueue(new RecoverVehicle(vehicle.Id) { At = target, Tick = tick });
        return $"{vehicle.Definition.Name} ({vehicle.Id.Value}) to {Where(target)}";
    }

    /// <summary>
    /// Despawn: the selected vehicle (or the one numbered <paramref name="number"/>) taken out of the world for good (<see cref="RemoveVehicle"/>:
    /// its components and storage go with it); with none selected or no such vehicle it throws.
    /// </summary>
    internal string Despawn(string number, long tick, Action<SimCommand> enqueue)
    {
        var vehicle = Chosen(number);
        enqueue(new RemoveVehicle(vehicle.Id) { Tick = tick });
        return $"{vehicle.Definition.Name} ({vehicle.Id.Value}) despawned";
    }

    /// <summary>
    /// Everything the selected vehicle runs on filled (its tanks, bunkers and batteries: <see cref="FillVehicle"/>), or what it has of it used up; with none
    /// selected it throws.
    /// </summary>
    internal string Fill(bool full, long tick, Action<SimCommand> enqueue)
    {
        var vehicle = Chosen("");
        if (full) enqueue(new FillVehicle(vehicle.Id) { Tick = tick });
        else
            foreach (var pool in vehicle.Tanks.Select(t => t.Pool).Where(p => p != FuelPool.Cargo).Distinct()) enqueue(new SetVehicleFuel(vehicle.Id, 0) { Pool = pool, Tick = tick });
        return $"{vehicle.Definition.Name} ({vehicle.Id.Value}) {(full ? "filled" : "emptied")}";
    }

    /// <summary>
    /// The boiler of the selected vehicle under full steam at once, or cold; with none selected it throws.
    /// </summary>
    internal string Heat(bool hot, long tick, Action<SimCommand> enqueue)
    {
        var vehicle = Chosen("");
        enqueue(new SetBoiler(vehicle.Id, hot ? SteamPlant.Working : SteamPlant.Ambient) { Tick = tick });
        return $"{vehicle.Definition.Name} ({vehicle.Id.Value}): its boiler is {(hot ? "under steam" : "cold")}";
    }

    /// <summary>
    /// The selected vehicle (empty <paramref name="number"/>) or the one of that number, as the last shown snapshot has it; throws when there is none.
    /// </summary>
    VehicleSnapshot Chosen(string number)
    {
        VehicleId id;
        if (number.Length == 0) id = framework.SelectedVehicle ?? throw new ArgumentException("no vehicle selected: select one, or give its number (vehicles)");
        else if (int.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) id = new VehicleId(n);
        else throw new ArgumentException($"not a vehicle number: {number}");

        return display.Shown?.Vehicles.FirstOrDefault(v => v.Id == id) ?? throw new ArgumentException($"no vehicle {id.Value}");
    }

    /// <summary>
    /// A cheat switched on (<c>on</c>), off (<c>off</c>) or over (empty), as the last shown snapshot has it.
    /// </summary>
    internal string Switch(VehicleCheat cheat, string word, long tick, Action<SimCommand> enqueue)
    {
        bool on = word.ToLowerInvariant() switch
        {
            "on" => true,
            "off" => false,
            "" => !(display.Shown?.VehicleCheatOn(cheat) ?? false),
            _ => throw new ArgumentException("on or off, or nothing to switch"),
        };

        enqueue(new SetVehicleCheat(cheat, on) { Tick = tick });
        var (_, command, _, help) = Cheats.First(c => c.Cheat == cheat);
        return on ? $"{command} on: {help}" : $"{command} off";
    }

    /// <summary>
    /// A command's one optional word ("" for none); more throw its usage.
    /// </summary>
    static string Word(ConsoleCommandContext c, string usage) => c.Arguments.Count switch
    {
        0 => "",
        1 => c.Arguments[0],
        _ => throw new ArgumentException("usage: " + usage),
    };

    static string Where(Vector3 p) =>
        p.X.ToString("0", CultureInfo.InvariantCulture) + ", " + p.Z.ToString("0", CultureInfo.InvariantCulture);
}
