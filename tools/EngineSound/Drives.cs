using System.Diagnostics;
using System.Globalization;
using System.Text;
using VehicleFramework.Audio;
using static Wav;

/// <summary>
/// The drives without a combustion engine, each through a whole story: a steam engine lit cold, heated, pulling away, at speed, coasting, stopping, at
/// rest and cooling with its fire out; an electric motor pulling away, at speed, easing off, stopping and backing, or at one speed; a battery charging.
/// </summary>
static class Drives
{
    /// <summary>
    /// The frames a second the host tells a voice how its engine runs, and the samples the game's audio asks for at once.
    /// </summary>
    const int Frames = 60, Block = 4095;

    /// <summary>
    /// A part of a story: its seconds, the speed (km/h) and the heat it ends at, its load, whether the speed comes quickly at first, and how hard the fire
    /// burns (a boiler kept hot takes a little, one that works as much more as it pulls).
    /// </summary>
    readonly record struct Part(string Name, float Seconds, float Speed, float Load, float Heat = 1, bool Pulling = false, float? Fire = null)
    {
        public float Burns => Fire ?? 0.15f + 0.85f * Load;
    }

    public static int Run(string[] args)
    {
        string folder = "dist/enginesound", name = args[0];
        float wheel = 0, direct = 0, top = 0, steady = 0, heating = 0;
        int seed = 1;
        var (steam, motor, charge) = (new SteamTone(), new MotorTone(), new ChargeTone());
        for (int i = 1; i < args.Length; i += 2)
        {
            if (i + 1 == args.Length) return Unknown(args[i]);

            string value = args[i + 1];
            bool known = true;
            switch (args[i])
            {
                case "--out": folder = value; break;
                case "--name": name = value; break;
                case "--seed": seed = int.Parse(value, CultureInfo.InvariantCulture); break;
                case "--wheel": wheel = Number(value); break;
                case "--direct": direct = Number(value); break;
                case "--top": top = Number(value); break;
                case "--steady": steady = Number(value); break;
                case "--heating": heating = Number(value); break;
                default: known = Set(args[0] switch { "steam" => steam, "motor" => motor, _ => charge }, args[i], value); break;
            }

            if (!known) return Unknown(args[i]);
        }

        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name + ".wav");
        switch (args[0])
        {
            // A small car's wheel has 0.43 m, a road locomotive's 0.5.
            case "steam":
                Tell(path, new SteamVoice(Rate, steam, seed), SteamStory(Or(top, 50), Or(heating, 12)), Or(wheel, 0.39f + 0.043f * steam.Size), Or(direct, 1));
                break;
            case "motor":
                Tell(path, new MotorVoice(Rate, motor, seed), steady > 0 ? SteadyStory(steady) : MotorStory(Or(top, 80)), Or(wheel, 0.4f), Or(direct, 8));
                break;
            default:
                Charge(path, new ChargeHum(Rate, charge, seed));
                break;
        }

        return 0;

        static float Or(float given, float usual) => given > 0 ? given : usual;
    }

    static Part[] SteamStory(float top, float heating) =>
    [
        new("lit cold", 2, 0, 0, 0, Fire: 1), new("heating", heating, 0, 0, Fire: 1), new("at rest", 3, 0, 0), new("pulling away", 9, top, 1, Pulling: true), new("full speed", 2.5f, top, 1),
        new("rolling light", 2.5f, top, 0.35f), new("coasting", 3.5f, 0.6f * top, 0), new("stopping", 2.5f, 0, 0), new("at rest", 3, 0, 0),
        new("fire out", 8, 0, 0, 0.2f, Fire: 0),
    ];

    static Part[] MotorStory(float top) =>
    [
        new("standing", 0.5f, 0, 0), new("pulling away", 7, top, 1, Pulling: true), new("full speed", 3, top, 1), new("rolling light", 2, top, 0.3f),
        new("easing off", 5, 0.2f * top, 0), new("stopping", 1.5f, 0, 0), new("standing", 1, 0, 0), new("backing", 3, 15, 0.6f), new("stopping", 1, 0, 0),
        new("standing", 0.5f, 0, 0),
    ];

    static Part[] SteadyStory(float speed) =>
    [
        new("running up", 5, speed, 0.3f), new("steady", 6, speed, 0.6f), new("working", 4, speed, 1), new("steady", 4, speed, 0.6f),
        new("running down", 5, 0, 0), new("standing", 0.5f, 0, 0),
    ];

    /// <summary>
    /// A story played as the game plays it: told once a frame, read in the blocks the game's audio asks for, the crank that of a wheel of
    /// <paramref name="wheel"/> meters.
    /// </summary>
    static void Tell(string path, IEngineVoice voice, Part[] story, float wheel, float direct)
    {
        var samples = new List<float>();
        var block = new float[Block];
        var watch = new Stopwatch();
        double crank = 0;
        int frame = 0;
        float length = story.Sum(p => p.Seconds), perKmh = direct / 3.6f / (MathF.Tau * wheel);
        while (samples.Count < length * Rate)
        {
            for (; (float)frame / Frames * Rate <= samples.Count; frame++)
            {
                var (speed, load, heat, fire) = At(story, (float)frame / Frames);
                crank += speed * perKmh / Frames;
                (voice.Rpm, voice.Load, voice.Crank) = (speed * perKmh * 60, load, (float)(crank - Math.Floor(crank)));
                (voice.Heat, voice.Fire) = (heat, fire);
            }

            watch.Start();
            voice.Read(block);
            watch.Stop();
            samples.AddRange(block);
        }

        Write(path, samples, length, watch);
        float from = 0;
        foreach (var part in story)
        {
            float to = from + part.Seconds, rms = Rms(samples, from, to), peak = Peak(samples, from, to);
            Console.WriteLine($"  {from,5:0.0} {part.Name,-13} rms {rms:0.0000}, peak {peak:0.00}, to {part.Speed * perKmh * 60:0} rpm");
            from = to;
        }
    }

    /// <summary>
    /// The speed (km/h), the load, the heat and the fire <paramref name="seconds"/> into a story.
    /// </summary>
    static (float Speed, float Load, float Heat, float Fire) At(Part[] story, float seconds)
    {
        var last = story[0] with { Speed = 0 };
        foreach (var part in story)
        {
            if (seconds < part.Seconds)
            {
                float done = seconds / part.Seconds, eased = part.Pulling ? 1 - MathF.Pow(1 - done, 1.6f) : done;
                return (last.Speed + (part.Speed - last.Speed) * eased, part.Load, last.Heat + (part.Heat - last.Heat) * done, part.Burns);
            }

            seconds -= part.Seconds;
            last = part;
        }

        return (last.Speed, last.Load, last.Heat, last.Burns);
    }

    /// <summary>
    /// A charge that comes in, runs at full, at a third, and goes.
    /// </summary>
    static void Charge(string path, ChargeHum hum)
    {
        var samples = new List<float>();
        var block = new float[Block];
        var watch = new Stopwatch();
        const float Length = 16;
        while (samples.Count < Length * Rate)
        {
            float t = samples.Count / (float)Rate;
            hum.Level = t < 0.5f ? 0 : t < 8 ? 1 : t < 13 ? 0.35f : 0;
            watch.Start();
            hum.Read(block);
            watch.Stop();
            samples.AddRange(block);
        }

        Write(path, samples, Length, watch);
        Console.WriteLine($"  rms full {Rms(samples, 2, 7.5f):0.0000}, a third {Rms(samples, 9.5f, 12.5f):0.0000}, off {Rms(samples, 15, 16):0.0000}");
    }

    static void Write(string path, List<float> samples, float length, Stopwatch watch)
    {
        double made = samples.Count / (double)Rate / watch.Elapsed.TotalSeconds;
        samples.RemoveRange((int)(length * Rate), samples.Count - (int)(length * Rate));
        WriteWav(path, samples);
        Console.WriteLine($"{path}: {length:0.0} s, peak {Peak(samples, 0, length):0.000}, made {made:0}x real time ({100 / made:0.00} % of a core)");
    }

    static float Peak(List<float> samples, float from, float to)
    {
        float peak = 0;
        for (int i = (int)(from * Rate); i < Math.Min(samples.Count, (int)(to * Rate)); i++) peak = MathF.Max(peak, MathF.Abs(samples[i]));
        return peak;
    }

    /// <summary>
    /// A tone's setting by its option: --chimney 220 is its Chimney. False when it has none of that name.
    /// </summary>
    static bool Set(object tone, string option, string value)
    {
        var name = new StringBuilder();
        foreach (string word in option.TrimStart('-').Split('-')) name.Append(char.ToUpperInvariant(word[0])).Append(word[1..]);
        if (tone.GetType().GetProperty(name.ToString()) is not { CanWrite: true } setting) return false;

        setting.SetValue(tone, Convert.ChangeType(value, setting.PropertyType, CultureInfo.InvariantCulture));
        return true;
    }

    static float Number(string value) => float.Parse(value, CultureInfo.InvariantCulture);

    static int Unknown(string option)
    {
        Console.Error.WriteLine($"Unknown or without a value: '{option}'.");
        return 2;
    }
}
