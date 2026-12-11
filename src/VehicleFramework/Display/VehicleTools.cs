using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The framework's dev tools for every registered vehicle: the <c>vehicle-</c> console commands and their rows in the
/// debug menu's Mods section. Spawn puts an empty vehicle at the camera's target, recover moves one there, despawn takes one out for good, and the cheats
/// (<see cref="VehicleCheat"/>) switch on and off.
/// </summary>
sealed class VehicleTools(VehicleFrameworkMod framework, VehicleDisplay display)
{
    /// <summary>
    /// The console's names and the debug rows' labels of the cheats.
    /// </summary>
    static readonly (VehicleCheat Cheat, string Command, string Label, string Help)[] Cheats =
    [
        (VehicleCheat.NoDamage, "vehicle-nodamage", "Vehicles: no damage", "the vehicles take no damage"),
        (VehicleCheat.MaxGrip, "vehicle-maxgrip", "Vehicles: max grip", "every tyre grips as well as any can, on any ground"),
    ];

    internal void Register(ModContext mod)
    {
        mod.AddConsoleCommand("vehicle-debug", "vehicle-debug [on|off]", "the vehicles' test tools (the test keys, vehicle-spawn, "
            + "vehicle-recover, vehicle-despawn, the cheats, the vehicle command's damage, tip and launch) allowed or refused (off also ends the cheats); on at every start; "
            + "without on or off it tells", c =>
            {
                string told = VehicleDebug.Set(Word(c, "vehicle-debug [on|off]"));
                if (!VehicleDebug.On)
                    foreach (var (cheat, _, _, _) in Cheats) c.Enqueue(new SetVehicleCheat(cheat, false) { Tick = c.Tick });

                return told;
            });
        mod.AddConsoleCommand("vehicle-spawn", "vehicle-spawn [vehicle]", "put an empty vehicle at the middle of the camera's view, with its "
            + "stock parts (a boat on the nearest water; a ground vehicle not in water deeper than 1 m), by its id or name; without one, "
            + "lists them", c => VehicleDebug.Allowed() ? Spawn(Word(c, "vehicle-spawn [vehicle]"), c.Target, c.Tick, c.Enqueue) : "");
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

        mod.AddDebugCommand("Vehicles: spawn (id or name)", c => VehicleDebug.Allowed() ? Spawn(c.Field.Trim(), c.Target, c.Tick, c.Enqueue) : "", hasField: true);
        mod.AddDebugCommand("Vehicles: recover selected (or number)", c => VehicleDebug.Allowed() ? Recover(c.Field.Trim(), c.Target, c.Tick, c.Enqueue) : "", hasField: true);
        mod.AddDebugCommand("Vehicles: despawn selected (or number)", c => VehicleDebug.Allowed() ? Despawn(c.Field.Trim(), c.Tick, c.Enqueue) : "", hasField: true);
        foreach (var (cheat, _, label, _) in Cheats) mod.AddDebugCommand(label, c => VehicleDebug.Allowed() ? Switch(cheat, c.Field.Trim(), c.Tick, c.Enqueue) : "");
    }

    /// <summary>
    /// Spawn: an empty vehicle of that id or name at <paramref name="target"/>, facing north (the simulation tells the player when it can't be
    /// put there); an empty or unknown name lists the vehicles.
    /// </summary>
    string Spawn(string name, Vector3 target, long tick, Action<SimCommand> enqueue)
    {
        var all = framework.Definitions.Values.OrderBy(d => d.Id, StringComparer.Ordinal).ToList();
        if (all.Count == 0) return "no vehicles registered";

        var found = all.FirstOrDefault(d => d.Id.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (found is null)
        {
            string list = string.Join(", ", all.Select(d => $"{d.Name} ({d.Id})"));
            return name.Length == 0 ? "vehicles: " + list : throw new ArgumentException($"no vehicle '{name}': {list}");
        }

        enqueue(new SpawnVehicle(found.Id, target, 0) { Tick = tick });
        return $"{found.Name} ({found.Id}) at {Where(target)}";
    }

    /// <summary>
    /// Recover: the selected vehicle (or the one numbered <paramref name="number"/>) moved upright to the nearest level spot round
    /// <paramref name="target"/>, a boat to the nearest water (<see cref="RecoverVehicle.At"/>); with none selected or no such vehicle it throws.
    /// </summary>
    string Recover(string number, Vector3 target, long tick, Action<SimCommand> enqueue)
    {
        var vehicle = Chosen(number);
        enqueue(new RecoverVehicle(vehicle.Id) { At = target, Tick = tick });
        return $"{vehicle.Definition.Name} ({vehicle.Id.Value}) to {Where(target)}";
    }

    /// <summary>
    /// Despawn: the selected vehicle (or the one numbered <paramref name="number"/>) taken out of the world for good (<see cref="RemoveVehicle"/>:
    /// its components and storage go with it); with none selected or no such vehicle it throws.
    /// </summary>
    string Despawn(string number, long tick, Action<SimCommand> enqueue)
    {
        var vehicle = Chosen(number);
        enqueue(new RemoveVehicle(vehicle.Id) { Tick = tick });
        return $"{vehicle.Definition.Name} ({vehicle.Id.Value}) despawned";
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
    string Switch(VehicleCheat cheat, string word, long tick, Action<SimCommand> enqueue)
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
