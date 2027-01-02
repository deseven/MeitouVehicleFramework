using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The framework's dev console commands (the agent channel runs them too): <c>vehicles</c> lists every vehicle (<see cref="VehicleListing"/>),
/// <c>vehicle</c> gives the orders a vehicle's menu and window give (<see cref="OrderCommands"/>), reports on one (<see cref="ReportCommands"/>) and
/// tests it (<see cref="TestCommands"/>).
/// </summary>
sealed class VehicleConsole(Action<VehicleId> open)
{
    readonly VehicleCommand[] _orders = OrderCommands.All(open);

    internal static void Register(ModContext mod, VehicleWindow info)
    {
        mod.AddConsoleCommand("vehicles", "vehicles", "list every vehicle with its number and state", List);
        mod.AddConsoleCommand("vehicle", "vehicle <command> [...]", "order, inspect or test a vehicle; vehicle alone lists the commands", new VehicleConsole(info.Open).Run);
    }

    static string List(ConsoleCommandContext c)
    {
        var vehicles = c.Snapshot.Vehicles;
        return vehicles.Count == 0 ? "no vehicles" : string.Join('\n', vehicles.Select(VehicleListing.Line));
    }

    /// <summary>
    /// Runs <c>vehicle</c>'s command; a usage error throws (shown as the console's error line).
    /// </summary>
    internal string Run(ConsoleCommandContext c)
    {
        var words = new CommandWords(c);
        if (words.Count == 0) return Commands();

        var command = _orders.Concat(ReportCommands.All).Concat(TestCommands.All).FirstOrDefault(o => o.Name == words[0])
            ?? throw new ArgumentException($"no command '{words[0]}': vehicle alone lists them");
        return command.Run(words) ?? throw new ArgumentException("usage: vehicle " + command.Usage);
    }

    /// <summary>
    /// <c>vehicle</c> alone: a line a command.
    /// </summary>
    string Commands()
    {
        static IEnumerable<string> Lines(VehicleCommand[] commands) => commands.Select(o => "  " + o.Usage + (o.Does.Length > 0 ? "  -  " + o.Does : ""));
        return string.Join('\n', ["vehicle ... (<vehicle>: its number in vehicles)", .. Lines(_orders), "reports:", .. Lines(ReportCommands.All),
            "tests (with vehicle-debug on):", .. Lines(TestCommands.All)]);
    }
}
