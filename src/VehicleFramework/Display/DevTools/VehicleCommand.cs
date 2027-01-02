using System.Globalization;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A command after the console's <c>vehicle</c>: its name, what it takes and, where that doesn't say it, what it does, and what it answers
/// (<paramref name="Run"/>; null: the words are not what it takes). The console wraps lines and keeps few, so the help is as short as can be: what a
/// command's output means is at its method.
/// </summary>
sealed record VehicleCommand(string Name, string Takes, string Does, Func<CommandWords, string?> Run)
{
    internal string Usage => Takes.Length > 0 ? Name + " " + Takes : Name;
}

/// <summary>
/// What was typed after <c>vehicle</c>, the command's name the first word: mostly a vehicle's number next, then what the command wants of it.
/// </summary>
sealed class CommandWords(ConsoleCommandContext context)
{
    internal ConsoleCommandContext Context => context;
    internal long Tick => context.Tick;
    internal int Count => context.Arguments.Count;
    internal string this[int i] => context.Arguments[i];

    /// <summary>
    /// The number of the second word (null: it is none), whether there is such a vehicle or not: an order for none is the simulation's to refuse.
    /// </summary>
    internal VehicleId? Id => IdOf(this[1]);

    internal static VehicleId? IdOf(string word) => int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? new VehicleId(value) : null;

    /// <summary>
    /// The vehicle of the second word (null: there is none such).
    /// </summary>
    internal VehicleSnapshot? Found => Find(this[1]);

    internal VehicleSnapshot? Find(string word) => IdOf(word) is { } id ? context.Snapshot.Vehicles.FirstOrDefault(v => v.Id == id) : null;

    /// <summary>
    /// The vehicle of the second word; an error when there is none such.
    /// </summary>
    internal VehicleSnapshot Vehicle => Found ?? throw new ArgumentException("no such vehicle");

    /// <summary>
    /// Word <paramref name="i"/> as a number (null: it is none, or there is no such word).
    /// </summary>
    internal float? Number(int i) => i < Count ? Number(this[i]) : null;

    internal static float? Number(string word) => float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : null;

    /// <summary>
    /// Gives the simulation <paramref name="command"/>; <paramref name="done"/> is the answer.
    /// </summary>
    internal string Issue(SimCommand command, string done)
    {
        Enqueue(command);
        return done;
    }

    internal void Enqueue(SimCommand command) => context.Enqueue(command);

    /// <summary>
    /// The word for <paramref name="value"/>, and the value a word names (null: none).
    /// </summary>
    internal static string Of<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    internal static T? Named<T>(string word) where T : struct, Enum =>
        Enum.GetValues<T>().Where(value => Of(value) == word).Select(value => (T?)value).FirstOrDefault();
}
