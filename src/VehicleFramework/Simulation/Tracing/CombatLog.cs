using System.Globalization;
using System.Text;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The file behind <see cref="CombatTrace"/>: one JSON object a line, written to what the environment's <c>VEHICLE_COMBAT_TRACE</c> names. A line
/// is begun (<see cref="Begin"/>), given its fields in order and ended.
/// </summary>
internal static class CombatLog
{
    const int ErrorsShown = 20;

    static readonly string? s_path = Environment.GetEnvironmentVariable("VEHICLE_COMBAT_TRACE");
    static readonly Lock s_lock = new();
    [ThreadStatic] static StringBuilder? t_line;
    static StreamWriter? s_out;
    static bool s_dirty, s_failed;
    static int s_errors;

    /// <summary>
    /// Whether a log was asked for.
    /// </summary>
    public static bool On => s_path is { Length: > 0 };

    /// <summary>
    /// Whether there is a log and it can still be written.
    /// </summary>
    public static bool Ready => On && !s_failed;

    public static Line Begin(long tick, string ev)
    {
        var line = t_line ??= new StringBuilder();
        line.Clear();
        line.Append("{\"tick\":").Append(tick.ToString(CultureInfo.InvariantCulture)).Append(",\"ev\":\"").Append(ev).Append('"');
        return new Line(line);
    }

    /// <summary>
    /// One line being written: the fields in order, then <see cref="End"/>.
    /// </summary>
    public readonly struct Line(StringBuilder b)
    {
        public Line N(string key, float value)
        {
            Key(key);
            if (float.IsFinite(value)) b.Append((MathF.Round(value, 3) + 0f).ToString("0.###", CultureInfo.InvariantCulture));
            else b.Append("null");
            return this;
        }

        /// <summary>
        /// A coordinate in world units, to the unit.
        /// </summary>
        public Line X(string key, float value)
        {
            Key(key);
            if (float.IsFinite(value)) b.Append((MathF.Round(value) + 0f).ToString("0", CultureInfo.InvariantCulture));
            else b.Append("null");
            return this;
        }

        public Line I(string key, long value)
        {
            Key(key);
            b.Append(value.ToString(CultureInfo.InvariantCulture));
            return this;
        }

        public Line B(string key, bool value)
        {
            Key(key);
            b.Append(value ? "true" : "false");
            return this;
        }

        public Line C(string key, CharacterId id) => id.IsNone ? S(key, null) : S(key, Id(id));

        public Line S(string key, string? value)
        {
            Key(key);
            if (value is null)
            {
                b.Append("null");
                return this;
            }

            b.Append('"');
            foreach (char c in value)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else b.Append(c);
            }

            b.Append('"');
            return this;
        }

        void Key(string key) => b.Append(",\"").Append(key).Append("\":");

        public void End()
        {
            b.Append("}\n");
            Emit(b);
        }
    }

    /// <summary>
    /// An enum value as the log names it: lower case, words joined by hyphens (<c>SeatJob</c>: <c>seat-job</c>).
    /// </summary>
    public static string Name<T>(T value) where T : struct, Enum
    {
        string text = value.ToString();
        var name = new StringBuilder(text.Length + 4);
        for (int k = 0; k < text.Length; k++)
        {
            if (char.IsUpper(text[k]) && k > 0) name.Append('-');
            name.Append(char.ToLowerInvariant(text[k]));
        }

        return name.ToString();
    }

    public static string Id(CharacterId id) => string.Create(CultureInfo.InvariantCulture, $"c:{id.Slot}.{id.Generation}");

    public static void Emit(StringBuilder line)
    {
        lock (s_lock)
        {
            try
            {
                if (s_out is null)
                {
                    s_out = new StreamWriter(new FileStream(s_path!, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false));
                    AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
                }

                s_out.Write(line);
                s_dirty = true;
            }
            catch (IOException e)
            {
                // A log that cannot be written is left off for the rest of the run.
                Console.Error.WriteLine($"vehicles  combat trace off: {e.Message}");
                s_failed = true;
            }
        }
    }

    public static void Flush()
    {
        lock (s_lock)
        {
            if (!s_dirty || s_out is null) return;

            try
            {
                s_out.Flush();
            }
            catch (IOException)
            {
                s_failed = true;
            }

            s_dirty = false;
        }
    }

    public static void Fault(World world, Exception e)
    {
        if (s_errors++ >= ErrorsShown) return;

        Console.Error.WriteLine($"vehicles  combat trace: {e}");
        try
        {
            Begin(world.Tick, "error").S("what", e.GetType().Name + ": " + e.Message).End();
        }
        catch (Exception)
        {
            // Nothing more to tell.
        }
    }
}
