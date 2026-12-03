using System.Diagnostics;
using VehicleFramework.Audio;
using VehicleFramework.Vehicles;

// Renders engine sounds to 16-bit mono WAV files: a run of idle, a pull to the top at full throttle, a hold there, the throttle closed and
// the fall back to idle. Usage: EngineSound [kind...|all|horn] [--turbo] [--idle rpm] [--max rpm] [--seconds pull] [--out folder].
// "horn" renders a horn (horn.wav) instead: [--pitch hz] [--interval ratio] [--harmonics n], the defaults a car's.
// "rotor" renders a helicopter's rotor (rotor.wav): its run-up, a hover, a pull at full lift and its run-down: [--blades n] [--rpm n].
const int Rate = 48000, Block = Rate / 60;

var kinds = new List<EngineKind>();
string folder = "dist/enginesound";
float? idle = null, max = null;
float pull = 5;
bool turbo = false, horn = false, rotor = false;
int blades = 3;
float rotorRpm = 260;
float pitch = 420, interval = 1.25f;
int harmonics = 8;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--turbo": turbo = true; break;
        case "--idle": idle = float.Parse(args[++i]); break;
        case "--max": max = float.Parse(args[++i]); break;
        case "--seconds": pull = float.Parse(args[++i]); break;
        case "--out": folder = args[++i]; break;
        case "horn": horn = true; break;
        case "rotor": rotor = true; break;
        case "--blades": blades = int.Parse(args[++i]); break;
        case "--rpm": rotorRpm = float.Parse(args[++i]); break;
        case "--pitch": pitch = float.Parse(args[++i]); break;
        case "--interval": interval = float.Parse(args[++i]); break;
        case "--harmonics": harmonics = int.Parse(args[++i]); break;
        case "all": kinds.AddRange(Enum.GetValues<EngineKind>()); break;
        default:
            if (!Enum.TryParse<EngineKind>(args[i], true, out var kind))
            {
                Console.Error.WriteLine($"Unknown engine '{args[i]}'. Known: all, {string.Join(", ", Enum.GetNames<EngineKind>())}.");
                return 2;
            }

            kinds.Add(kind);
            break;
    }
}

Directory.CreateDirectory(folder);
if (horn)
{
    var beep = new float[(int)((HornSynth.Seconds + 0.2f) * Rate)];
    new HornSynth(Rate, pitch, interval, harmonics).Read(beep);
    WriteWav(Path.Combine(folder, "horn.wav"), [.. beep]);
    Console.WriteLine($"{Path.Combine(folder, "horn.wav")}: {HornSynth.Seconds:0.0} s, peak {beep.Max(MathF.Abs):0.000}");
    if (kinds.Count == 0) return 0;
}

if (rotor)
{
    var synth = new RotorSynth(Rate, blades, rotorRpm);
    // (seconds, the rotor's speed at its end, its lift).
    (float Seconds, float Speed, float Lift)[] parts = [(3, 1, 0.1f), (4, 1, 0.85f), (3, 1, 1), (2, 1, 0.85f), (6, 0, 0)];
    var samples = new List<float>();
    var block = new float[Block];
    float speed = 0;
    foreach (var (seconds, target, lift) in parts)
    {
        int blocks = (int)(seconds * Rate / Block);
        float from = speed;
        for (int b = 0; b < blocks; b++)
        {
            speed = from + (target - from) * (b + 1) / blocks;
            (synth.Speed, synth.Lift) = (speed, lift);
            synth.Read(block);
            samples.AddRange(block);
        }
    }

    string path = Path.Combine(folder, "rotor.wav");
    WriteWav(path, samples);
    float peak = samples.Max(MathF.Abs);
    Console.WriteLine($"{path}: {blades} blades at {rotorRpm:0} rpm, {samples.Count / (double)Rate:0.0} s, peak {peak:0.000}{(peak > 1 ? " (clipped)" : "")}, "
        + $"rms hover {Rms(samples, 4, 7):0.0000} pull {Rms(samples, 7.5f, 10):0.0000}");
    if (kinds.Count == 0) return 0;
}

if (kinds.Count == 0) kinds.AddRange(Enum.GetValues<EngineKind>());
foreach (var kind in kinds)
{
    var (defaultIdle, defaultMax) = kind switch
    {
        EngineKind.Diesel => (300f, 1800f),
        EngineKind.TwoStrokeTwin => (1500f, 8500f),
        EngineKind.V8 => (700f, 6000f),
        EngineKind.V10 or EngineKind.V12 => (1000f, 8500f),
        _ => (900f, 7000f),
    };
    Render(kind, idle ?? defaultIdle, max ?? defaultMax);
}

return 0;

void Render(EngineKind kind, float idleRpm, float maxRpm)
{
    var tone = EngineTone.For(kind);
    var synth = new EngineSynth(Rate, tone, idleRpm, maxRpm, turbo);
    // (seconds, rpm at its end, load): the speed moves evenly through each part.
    (float Seconds, float Rpm, float Load)[] parts = [(2, idleRpm, 0), (pull, maxRpm, 1), (2, maxRpm, 1), (pull * 0.6f, idleRpm, 0), (1.5f, idleRpm, 0)];
    var samples = new List<float>();
    var block = new float[Block];
    float rpm = idleRpm;
    var watch = Stopwatch.StartNew();
    foreach (var (seconds, target, load) in parts)
    {
        int blocks = (int)(seconds * Rate / Block);
        float from = rpm;
        for (int b = 0; b < blocks; b++)
        {
            rpm = from + (target - from) * (b + 1) / blocks;
            (synth.Rpm, synth.Load) = (rpm, load);
            synth.Read(block);
            samples.AddRange(block);
        }
    }

    watch.Stop();
    string path = Path.Combine(folder, $"{kind}{(turbo ? "-turbo" : "")}.wav");
    WriteWav(path, samples);
    float peak = samples.Max(MathF.Abs);
    double audio = samples.Count / (double)Rate;
    Console.WriteLine($"{path}: {idleRpm:0}-{maxRpm:0} rpm, {audio:0.0} s, peak {peak:0.000}{(peak > 1 ? " (clipped)" : "")}, rms idle "
        + $"{Rms(samples, 0.5f, 2):0.0000} top {Rms(samples, 2 + pull + 0.5f, 2 + pull + 2):0.0000}, made {audio / watch.Elapsed.TotalSeconds:0}x real time");
}

// The root mean square of the samples between two times (seconds).
float Rms(List<float> samples, float from, float to)
{
    double sum = 0;
    int a = (int)(from * Rate), b = Math.Min(samples.Count, (int)(to * Rate));
    for (int i = a; i < b; i++) sum += samples[i] * samples[i];
    return (float)Math.Sqrt(sum / Math.Max(1, b - a));
}

void WriteWav(string path, List<float> samples)
{
    using var w = new BinaryWriter(File.Create(path));
    int bytes = samples.Count * 2;
    w.Write("RIFF"u8);
    w.Write(36 + bytes);
    w.Write("WAVEfmt "u8);
    w.Write(16);
    w.Write((short)1);
    w.Write((short)1);
    w.Write(Rate);
    w.Write(Rate * 2);
    w.Write((short)2);
    w.Write((short)16);
    w.Write("data"u8);
    w.Write(bytes);
    foreach (float s in samples) w.Write((short)MathF.Round(Math.Clamp(s, -1, 1) * 32767));
}
