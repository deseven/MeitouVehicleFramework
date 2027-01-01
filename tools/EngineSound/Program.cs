using System.Diagnostics;
using VehicleFramework.Audio;
using VehicleFramework.Vehicles;
using static Wav;

// Renders engine sounds to 16-bit mono WAV files: a run of idle, a pull to the top at full throttle, a hold there, the throttle closed and
// the fall back to idle. Usage: EngineSound [kind...|all|horn] [--turbo] [--idle rpm] [--max rpm] [--seconds pull] [--out folder].
// "horn" renders a horn (horn.wav) instead: [--pitch hz] [--interval ratio] [--harmonics n], the defaults a car's.
// "break" and "explosion" render a vehicle breaking down and blowing up (break-<seed>.wav, explosion-<seed>.wav): [--seed n] [--size x]
// [--count n], n of them from the seed on. "step" renders a walker's footstep the same way (step-<seed>.wav), with [--hard 0..1] for its speed. "shot" renders a gun's shot (shot-<seed>.wav), --size its calibre;
// "rocket" a rocket's launch (rocket-<seed>.wav), --size its calibre; "load" a round loaded (load-<seed>.wav), --size its size.
// "spin" renders a rotary gun (spin.wav): its spin-up, a burst at full spin and its run-down: [--motor hz] [--fire shots a second] [--size calibre].
// "rotor" renders a helicopter's rotor (rotor.wav): its run-up, a hover, a pull at full lift and its run-down: [--blades n] [--rpm n]
// [--name file] and its tone (RotorTone): [--thump-low hz] [--thump-high hz] [--thump x] [--slap x] [--slap-hz hz] [--rush x] [--decay x] [--punch octaves]
// [--punch-seconds s] [--drive x] [--knock x] [--knock-hz hz] [--knock-decay x] [--rumble x] [--tail x] [--tail-hz hz] [--attack s] [--pulse x] [--pulse-hz hz] [--pulse-decay x] [--pulse-fall octaves] [--pulse-seconds s].
// "steam", "motor" and "charge", as the first word, render a steam engine (steam.wav: lit cold, heated, pulling away, at speed, coasting, stopping, cooling
// with its fire out), an electric motor (motor.wav: pulling away, at speed, easing off, stopping, backing) and a battery that charges (charge.wav):
// [--name file] [--seed n] [--out folder], for the first two [--wheel radius in m] [--direct turns for one of the wheel] [--top km/h], for steam
// [--heating seconds], for a motor [--steady km/h] (that speed all along), and each setting of their tones by its name (SteamTone, MotorTone, ChargeTone):
// --size 2.6 --chimney 220.
const int Block = Rate / 60;

if (args is ["steam" or "motor" or "charge", ..]) return Drives.Run(args);

var kinds = new List<EngineKind>();
string folder = "dist/enginesound";
float? idle = null, max = null;
float pull = 5;
bool turbo = false, horn = false, rotor = false, breaking = false, explosion = false, step = false, shot = false, rocket = false, spin = false, load = false;
float motor = 220, fire = 20;
float hard = 0.5f;
int seed = 1, count = 1;
float size = 1;
int blades = 3;
float rotorRpm = 260;
string rotorName = "rotor";
var tone = new RotorTone();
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
        case "break": breaking = true; break;
        case "explosion": explosion = true; break;
        case "step": step = true; break;
        case "shot": shot = true; break;
        case "rocket": rocket = true; break;
        case "load": load = true; break;
        case "spin": spin = true; break;
        case "--motor": motor = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--fire": fire = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--hard": hard = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--seed": seed = int.Parse(args[++i]); break;
        case "--count": count = int.Parse(args[++i]); break;
        case "--size": size = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--blades": blades = int.Parse(args[++i]); break;
        case "--rpm": rotorRpm = float.Parse(args[++i]); break;
        case "--name": rotorName = args[++i]; break;
        case "--thump-low": tone = tone with { ThumpLow = float.Parse(args[++i]) }; break;
        case "--thump-high": tone = tone with { ThumpHigh = float.Parse(args[++i]) }; break;
        case "--thump": tone = tone with { Thump = float.Parse(args[++i]) }; break;
        case "--slap": tone = tone with { Slap = float.Parse(args[++i]) }; break;
        case "--slap-hz": tone = tone with { SlapHz = float.Parse(args[++i]) }; break;
        case "--rush": tone = tone with { Rush = float.Parse(args[++i]) }; break;
        case "--decay": tone = tone with { Decay = float.Parse(args[++i]) }; break;
        case "--punch": tone = tone with { Punch = float.Parse(args[++i]) }; break;
        case "--punch-seconds": tone = tone with { PunchSeconds = float.Parse(args[++i]) }; break;
        case "--drive": tone = tone with { Drive = float.Parse(args[++i]) }; break;
        case "--knock": tone = tone with { Knock = float.Parse(args[++i]) }; break;
        case "--knock-hz": tone = tone with { KnockHz = float.Parse(args[++i]) }; break;
        case "--knock-decay": tone = tone with { KnockDecay = float.Parse(args[++i]) }; break;
        case "--rumble": tone = tone with { Rumble = float.Parse(args[++i]) }; break;
        case "--attack": tone = tone with { Attack = float.Parse(args[++i]) }; break;
        case "--pulse": tone = tone with { Pulse = float.Parse(args[++i]) }; break;
        case "--pulse-hz": tone = tone with { PulseHz = float.Parse(args[++i]) }; break;
        case "--pulse-decay": tone = tone with { PulseDecay = float.Parse(args[++i]) }; break;
        case "--pulse-fall": tone = tone with { PulseFall = float.Parse(args[++i]) }; break;
        case "--pulse-seconds": tone = tone with { PulseSeconds = float.Parse(args[++i]) }; break;
        case "--tail": tone = tone with { Tail = float.Parse(args[++i]) }; break;
        case "--tail-hz": tone = tone with { TailHz = float.Parse(args[++i]) }; break;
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

if (spin)
{
    var synth = new SpinGunSynth(Rate, motor, size, seed);
    // (seconds, the spin at its end, firing): up, a burst at full spin, a pause, a second burst, down.
    (float Seconds, float Spin, bool Fire)[] parts = [(1.5f, 1, false), (2, 1, true), (0.5f, 1, false), (1, 1, true), (3, 0, false)];
    var samples = new List<float>();
    var block = new float[Block];
    float now = 0;
    foreach (var (seconds, target, firing) in parts)
    {
        int blocks = (int)(seconds * Rate / Block);
        float from = now;
        for (int b = 0; b < blocks; b++)
        {
            now = from + (target - from) * (b + 1) / blocks;
            (synth.Spin, synth.Rate) = (now, firing ? fire : 0);
            synth.Read(block);
            samples.AddRange(block);
        }
    }

    string path = Path.Combine(folder, "spin.wav");
    WriteWav(path, samples);
    Console.WriteLine($"{path}: {motor:0} Hz, {fire:0} shots a second, {samples.Count / (double)Rate:0.0} s, peak {samples.Max(MathF.Abs):0.000}, "
        + $"rms up {Rms(samples, 0, 1.5f):0.0000} firing {Rms(samples, 1.5f, 3.5f):0.0000} down {Rms(samples, 5, 8):0.0000}");
    if (kinds.Count == 0 && !rotor && !(breaking || explosion || step || shot || rocket || load)) return 0;
}

if (load)
{
    // The mechanism's motor with it (servo.wav): two seconds running, then let go.
    var servo = new ServoSynth(Rate, motor) { Run = 1 };
    var samples = new List<float>();
    var block = new float[Block];
    for (int b = 0; b < 3 * Rate / Block; b++)
    {
        if (b == 2 * Rate / Block) servo.Run = 0;
        servo.Read(block);
        samples.AddRange(block);
    }

    WriteWav(Path.Combine(folder, "servo.wav"), samples);
}

if (breaking || explosion || step || shot || rocket || load)
{
    for (int n = seed; n < seed + count; n++)
    {
        if (breaking) Shot("break", n, BreakSynth.Seconds, new BreakSynth(Rate, n, size).Read);
        if (explosion) Shot("explosion", n, ExplosionSynth.Seconds, new ExplosionSynth(Rate, n, size).Read);
        if (step) Shot("step", n, StepSynth.Seconds, new StepSynth(Rate, n, size, hard).Read);
        if (shot) Shot("shot", n, GunShotSynth.Lasts(size), new GunShotSynth(Rate, n, size).Read);
        if (rocket) Shot("rocket", n, WhooshSynth.Lasts(size), new WhooshSynth(Rate, n, size).Read);
        if (load) Shot("load", n, LoadSynth.Lasts(size), new LoadSynth(Rate, n, size).Read);
    }

    if (kinds.Count == 0 && !rotor) return 0;
}

if (rotor)
{
    var synth = new RotorSynth(Rate, blades, rotorRpm, tone);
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

    string path = Path.Combine(folder, rotorName + ".wav");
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
        EngineKind.DieselV6 or EngineKind.DieselV8 or EngineKind.DieselV10 or EngineKind.DieselV12 => (600f, 2800f),
        EngineKind.TwoStrokeTwin => (1500f, 8500f),
        EngineKind.V8 => (700f, 6000f),
        EngineKind.V10 or EngineKind.V12 => (1000f, 8500f),
        EngineKind.Single or EngineKind.ParallelTwin or EngineKind.VTwin => (1200f, 7500f),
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

void Shot(string name, int n, float seconds, ReadSamples read)
{
    var samples = new float[(int)((seconds + 0.2f) * Rate)];
    read(samples);
    string path = Path.Combine(folder, $"{name}-{n}{(size != 1 ? FormattableString.Invariant($"-size{size}") : "")}.wav");
    WriteWav(path, [.. samples]);
    Console.WriteLine($"{path}: {seconds:0.0} s, peak {samples.Max(MathF.Abs):0.000}, rms 0-0.3 s {Rms([.. samples], 0, 0.3f):0.000} 0.3-1 s "
        + $"{Rms([.. samples], 0.3f, 1):0.000} 1-2 s {Rms([.. samples], 1, 2):0.000}");
}

delegate void ReadSamples(Span<float> buffer);
