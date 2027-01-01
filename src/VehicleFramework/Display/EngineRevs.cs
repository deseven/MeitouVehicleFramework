using Meitou.Modding;
using VehicleFramework.Audio;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The running engines' speed and load, what the sound and the exhaust both follow: an engine runs while its
/// vehicle has an engine sound and the simulation has it on (<see cref="VehicleSnapshot.EngineOn"/>). A start turns it over slowly and then catches up to idle
/// (<see cref="Start"/>; no starter's noise). Its speed heads for <see cref="TargetRpm"/> at its kind's pace, a ground
/// vehicle's through a gearbox heard only (<see cref="Shift"/>); its load is the throttle; its surge is how far the load is above its
/// recent average (a throttle just opened). A hull's engine follows its way only as far as its screw works (none at idle). A hull whose
/// screw is out of the water (<see cref="VehicleSnapshot.Immersion"/>, thrown off a crest) runs unloaded: its load goes, its speed runs
/// up with its throttle, and the load comes back as a surge as it lands. Display only, by the frame.
/// <para>An engine that turns only with what it drives (<see cref="EngineSoundDefinition.Direct"/>) has none of that: no start, idle, gears, slip or lag. It
/// has a crank (<see cref="EngineCrank"/>), its speed is the crank's, and it turns with the vehicle whether it is on or not; its load is the power it gives
/// (<see cref="Gives"/>).</para>
/// </summary>
sealed class EngineRevs
{
    /// <summary>
    /// The seconds the load's average follows it over (how long a surge lasts).
    /// </summary>
    const float SurgeSeconds = 0.6f;

    /// <summary>
    /// An air vehicle's engine: the share of its span it runs at with its rotor up to speed, and the seconds its load follows the
    /// lift over.
    /// </summary>
    const float RotorShare = 0.85f, FlightLoadSeconds = 1.2f;
    /// <summary>
    /// How much of an airship's engine its small turning propeller takes at its most, as a share of what the pushing one does.
    /// </summary>
    const float TurnShare = 0.35f;

    /// <summary>
    /// A start: the share of <see cref="VehicleEngines.StartSeconds"/> the engine is
    /// cranked for, the share of the idle speed it turns at then, and the load and the surge (a puff of smoke) as it catches.
    /// </summary>
    const float CrankShare = 0.55f, CrankRpm = 0.3f, CatchLoad = 0.35f, CatchSurge = 0.5f;

    /// <summary>
    /// How far over its top speed an engine with its screw out of the water runs at full throttle (a share of its span), and how many times
    /// faster it runs up then.
    /// </summary>
    const float OverRev = 0.12f, FreeRevPace = 2;

    /// <summary>
    /// The speed's share of the span a throttle asks for at least, and the share it adds on top.
    /// </summary>
    const float PullShare = 0.4f, PullBoost = 0.1f;

    /// <summary>
    /// The throttle from which a hull's screw takes the hull's way in full (<see cref="TargetRpm"/>): under it the engine follows the way
    /// less, at idle not at all (its gear is shifted at idle, <see cref="Vehicle.ScrewShare"/>).
    /// </summary>
    const float ScrewEngaged = 0.25f;

    /// <summary>
    /// The heard gearbox: each gear's top as a share of the vehicle's top speed, for four gears (others are spread along the same
    /// curve, <see cref="GearTop"/>);
    /// the share of a gear's span it shifts up at with the throttle shut and how much later at full; the share of the lower gear's span it
    /// shifts down under, the same way; how long a shift takes (the load off, the speed falling <see cref="ShiftFall"/> times as fast),
    /// the least time between two, how long the throttle is averaged over for them, and how far the clutch's slip lets a pulling
    /// engine rev in first gear.
    /// </summary>
    static readonly float[] GearTops = [0.28f, 0.5f, 0.75f, 1];
    const float UpAt = 0.55f, UpThrottle = 0.4f, DownAt = 0.3f, DownThrottle = 0.4f;
    const float ShiftSeconds = 0.25f, ShiftFall = 4, ShiftGap = 0.7f, DemandSeconds = 2, Slip = 0.35f;

    /// <summary>
    /// The seconds a direct engine's load follows the power it gives over, those it does at the limit of its drive (<see cref="AtLimit"/>), and the load
    /// under which it is none.
    /// </summary>
    const float GivesSeconds = 0.15f, LimitSeconds = 2, NoLoad = 0.01f;
    /// <summary>
    /// The share of its limit from which a drive counts as there: in a curve the outer wheels reach it before the vehicle does.
    /// </summary>
    const float NearLimit = 0.9f;

    /// <summary>
    /// Gear <paramref name="gear"/>'s top as a share of the top speed, of <paramref name="gears"/> (the vehicle's gearing's, else 4):
    /// <see cref="GearTops"/> as a curve over the gears' places, straight to none under first.
    /// </summary>
    static float GearTop(int gear, int gears)
    {
        float at = (gear + 1f) / gears * GearTops.Length - 1;
        if (at <= 0) return GearTops[0] * (at + 1);
        int low = Math.Min((int)at, GearTops.Length - 2);
        return float.Lerp(GearTops[low], GearTops[low + 1], at - low);
    }

    static int Gears(VehicleSnapshot v) => v.Definition.Gearing?.Gears ?? GearTops.Length;

    /// <summary>
    /// A running engine: the sound it runs as, its speed (rpm), load (0 to 1), average load and surge (0 to 1).
    /// </summary>
    internal sealed class Engine(EngineSoundDefinition sound)
    {
        public EngineSoundDefinition Sound = sound;
        public float Rpm = sound.IdleRpm, Load, AverageLoad, Surge;
        /// <summary>
        /// The gear it is in, the seconds left of its shift and since its last one, and the throttle averaged for its shifts.
        /// </summary>
        public float Shifting, SinceShift = float.MaxValue, Demand;
        public int Gear;
        /// <summary>
        /// Whether the simulation has it on (<see cref="VehicleSnapshot.EngineOn"/>), and a direct engine's crank (null: any other's).
        /// </summary>
        public bool On = true;
        public EngineCrank? Crank;

        public float RpmShare => Math.Clamp((Rpm - Sound.IdleRpm) / (Sound.MaxRpm - Sound.IdleRpm), 0, 1);
    }

    readonly Dictionary<VehicleId, Engine> _engines = [];
    /// <summary>
    /// The vehicles seen running this frame (reused).
    /// </summary>
    readonly HashSet<VehicleId> _seen = [];
    /// <summary>
    /// The kinds' rev pace (seconds over the span up and down), read once.
    /// </summary>
    readonly Dictionary<EngineKind, (float Up, float Down)> _pace = [];
    int _world = -1;
    /// <summary>
    /// When the last frame was drawn (ticks of the world; none yet: not a number).
    /// </summary>
    double _drawn = double.NaN;

    /// <summary>
    /// The engine <paramref name="id"/> has running (null: none, or it is off).
    /// </summary>
    internal Engine? Of(VehicleId id) => _engines.GetValueOrDefault(id) is { On: true } e ? e : null;

    /// <summary>
    /// The engine of <paramref name="id"/> that turns with what it drives, on or off (null: it has none such).
    /// </summary>
    internal Engine? Direct(VehicleId id) => _engines.GetValueOrDefault(id) is { Crank: not null } e ? e : null;

    /// <summary>
    /// Once a frame, before anything that reads it.
    /// </summary>
    internal void Update(ModFrame frame) =>
        Update(frame.Snapshot, frame.PreviousSnapshot, frame.Alpha, (float)(frame.Seconds * frame.Speed), frame.WorldNumber);

    /// <summary>
    /// The engines that run start (at idle) or follow their vehicle by the frame's game time, <paramref name="seconds"/>; the others stop. The direct ones
    /// follow it by how far on it is drawn, between <paramref name="before"/> and <paramref name="now"/> by <paramref name="alpha"/>.
    /// </summary>
    internal void Update(WorldSnapshot now, WorldSnapshot before, float alpha, float seconds, int world)
    {
        if (_world != world)
        {
            _engines.Clear();
            (_world, _drawn) = (world, double.NaN);
        }

        long ticks = Math.Max(0, now.Tick - before.Tick);
        double drawn = now.Tick - ticks * (1 - (double)alpha);
        var time = new DrawnTime(alpha, ticks * now.Clock.TickSeconds, double.IsNaN(_drawn) ? 0 : (float)((drawn - _drawn) * now.Clock.TickSeconds));
        _drawn = drawn;
        _seen.Clear();
        foreach (var v in now.Vehicles)
        {
            if (v.Definition.EngineSound is not { } sound) continue;

            bool direct = sound.Direct > 0;
            if (direct ? v.Destroyed : !v.EngineOn) continue;

            var had = _engines.GetValueOrDefault(v.Id);
            var e = had is not null && SameEngine(had.Sound, sound) ? had : _engines[v.Id] = new Engine(sound) { Crank = had?.Crank };
            (e.Sound, e.On) = (sound, v.EngineOn);
            float screw = v.Definition.Medium == VehicleMedium.Water && v.Flight is null ? v.Immersion : 1;
            if (direct) Turn(e, v, Was(before, v.Id), time, screw);
            else Follow(e, v, seconds, screw);
            _seen.Add(v.Id);
        }

        if (_seen.Count != _engines.Count)
            foreach (var id in _engines.Keys.Where(id => !_seen.Contains(id)).ToArray()) _engines.Remove(id);
    }

    static VehicleSnapshot? Was(WorldSnapshot before, VehicleId id)
    {
        foreach (var v in before.Vehicles)
            if (v.Id == id) return v;

        return null;
    }

    /// <summary>
    /// Whether two sounds are the same engine (the loudness and the reach apart): the same kind, tone and voice.
    /// </summary>
    internal static bool SameEngine(EngineSoundDefinition a, EngineSoundDefinition b) =>
        a.Kind == b.Kind && a.Turbo == b.Turbo && a.IdleRpm == b.IdleRpm && a.MaxRpm == b.MaxRpm && Equals(a.Tone, b.Tone) && a.Voice == b.Voice;

    internal void Follow(Engine e, VehicleSnapshot v, float seconds, float screw)
    {
        var sound = e.Sound;
        if (!_pace.TryGetValue(sound.Kind, out var pace)) _pace[sound.Kind] = pace = EngineTone.For(sound.Kind).RevSeconds;
        if (sound.Tone is { } tone) pace = tone.RevSeconds;

        if (v.Flight is null && v.EngineAge < VehicleEngines.StartSeconds)
        {
            Start(e, v.EngineAge / VehicleEngines.StartSeconds);
            return;
        }

        float span = sound.MaxRpm - sound.IdleRpm;
        float target = TargetRpm(e, v, sound, seconds);
        if (screw < 1) target = sound.IdleRpm + (sound.MaxRpm - sound.IdleRpm) * Unloaded((target - sound.IdleRpm) / (sound.MaxRpm - sound.IdleRpm), v.Throttle, screw);
        e.Shifting = MathF.Max(0, e.Shifting - seconds);
        float step = span * seconds / (target > e.Rpm ? pace.Up : pace.Down / (e.Shifting > 0 ? ShiftFall : 1));
        if (screw < 1 && target > e.Rpm) step *= 1 + FreeRevPace * (1 - screw);
        e.Rpm = target > e.Rpm ? MathF.Min(target, e.Rpm + step) : MathF.Max(target, e.Rpm - step);

        // A pilot moves the lift lever smoothly, and the engine's load follows it: heard as it was asked, tick by tick, the engine
        // dropped and picked up in jumps. The throttle is shut for a shift.
        float load = e.Shifting > 0 ? 0 : Math.Clamp(MathF.Abs(v.Throttle), 0, 1);
        if (screw < 1) load *= screw;
        e.Load = v.Flight is null ? load : e.Load + (load - e.Load) * MathF.Min(1, seconds / FlightLoadSeconds);
        e.AverageLoad += (e.Load - e.AverageLoad) * MathF.Min(1, seconds / SurgeSeconds);
        e.Surge = MathF.Max(0, e.Load - e.AverageLoad);
    }

    /// <summary>
    /// One frame of a direct engine (<see cref="EngineSoundDefinition.Direct"/>).
    /// </summary>
    void Turn(Engine e, VehicleSnapshot v, VehicleSnapshot? before, DrawnTime time, float screw)
    {
        var (sound, crank) = (e.Sound, e.Crank ??= new EngineCrank());
        if (v.Definition.Medium == VehicleMedium.Ground && v.Definition.Wheels.Any(static w => w.Driven)) crank.Roll(v, before, time, sound.Direct);
        else crank.Run(Geared(e, v, time.Seconds, screw), time.Seconds);

        e.Rpm = MathF.Abs(crank.Speed) * 60;
        float gives = v.EngineOn ? Gives(v) * screw : 0, over = v.Flight is not null ? FlightLoadSeconds : AtLimit(v) ? LimitSeconds : GivesSeconds;
        e.Load += (gives - e.Load) * Math.Clamp(time.Seconds / over, 0, 1);
        if (gives == 0 && e.Load < NoLoad) e.Load = 0;
    }

    /// <summary>
    /// Whether <paramref name="v"/> is driven as fast as its drive goes (<see cref="TopSpeeds.DriveLimit"/>). The drive goes on and off there from step to step
    /// to hold that speed, by chance as it is seen: what it gives is the average of it.
    /// </summary>
    static bool AtLimit(VehicleSnapshot v) =>
        v.Throttle != 0 && v.Speed * MathF.Sign(v.Throttle) > NearLimit * (v.Throttle < 0 ? TopSpeeds.Astern(v.Definition) : TopSpeeds.DriveLimit(v.Definition));

    /// <summary>
    /// How fast a direct engine turns (turns a second, negative astern) that drives no wheels: with a helicopter's rotor; else, as what it drives has no speed
    /// of its own, its top speed's share that any engine heads for with an airship's propellers or a hull's screw (<see cref="TargetRpm"/>), or that
    /// legs walk at.
    /// </summary>
    static float Geared(Engine e, VehicleSnapshot v, float seconds, float screw)
    {
        var (sound, flight) = (e.Sound, v.Definition.Flight);
        if (v.Flight is { } flies && flight is { Gas: null })
            foreach (var rotor in flight.Rotors)
                if (rotor.Drive == RotorDrive.Lift) return rotor.Rpm / 60 * flies.Rotor * sound.Direct;

        float top = sound.MaxRpm / 60;
        if (v.Definition.Medium == VehicleMedium.Ground) return v.Definition.TopSpeed > 0 ? top * Math.Clamp(v.Speed / v.Definition.TopSpeed, -1, 1) : 0;

        float share = (TargetRpm(e, v, sound, seconds) - sound.IdleRpm) / (sound.MaxRpm - sound.IdleRpm);
        if (screw < 1) share = Unloaded(share, v.Throttle, screw);
        return (v.Flight?.Thrust ?? v.Throttle) < 0 ? -top * share : top * share;
    }

    /// <summary>
    /// The power a direct engine gives now as a share of the most it has (0 to 1), which is its load: 0 as it rolls along or brakes. Under the speed at which
    /// wheels are pulled the hardest (<see cref="TopSpeeds.PullSpeed"/>) it is how hard they are: no power is given at a standstill, but that is where a
    /// steam engine beats the hardest.
    /// </summary>
    internal static float Gives(VehicleSnapshot v)
    {
        var d = v.Definition;
        if (v.Flight is { } flies) return d.Flight is { Gas: not null } ? MathF.Min(1, MathF.Abs(flies.Thrust)) : MathF.Pow(Math.Clamp(flies.Lift, 0, 1), 1.5f);

        float most = d.Power.Watts * VehicleDynamics.UnitsPerWatt, least = TopSpeeds.PullSpeed(d), gives = 0;
        if (d.Medium != VehicleMedium.Ground || !(most > 0) || !d.Wheels.Any(static w => w.Driven)) return Math.Clamp(MathF.Abs(v.Throttle), 0, 1);

        foreach (var wheel in v.Wheels)
        {
            var (drive, forward) = (wheel.Forces.Drive, wheel.Forces.Forward);
            // One that turns against its drive brakes.
            if (drive * forward < 0 && MathF.Abs(forward) > least) continue;

            gives += MathF.Abs(drive) * MathF.Max(MathF.Abs(forward), least);
        }

        return Math.Clamp(gives / most, 0, 1);
    }

    /// <summary>
    /// The speed an engine heads for: its idle, plus its span times the larger of the vehicle's share of its top speed and <see cref="PullShare"/> of the throttle,
    /// and <see cref="PullBoost"/> of the throttle on top (it revs above the road speed while pulling); a ground vehicle's by its gear instead (<see cref="Shift"/>).
    /// </summary>
    static float TargetRpm(Engine e, VehicleSnapshot v, EngineSoundDefinition engine, float seconds)
    {
        // An air vehicle's engine is governed to its rotor: its speed is the rotor's, whatever the lift asked of it.
        // An airship's works only as hard as its propellers are asked to.
        if (v.Flight is { } floats && v.Definition.Flight is { Gas: not null })
            return engine.IdleRpm + (engine.MaxRpm - engine.IdleRpm) * Math.Clamp(MathF.Max(MathF.Abs(floats.Thrust), TurnShare * MathF.Abs(floats.Turn)), 0, 1) * floats.Rotor;
        if (v.Flight is { } flight) return engine.IdleRpm + (engine.MaxRpm - engine.IdleRpm) * Math.Clamp(RotorShare * flight.Rotor, 0, 1);

        float throttle = Math.Clamp(MathF.Abs(v.Throttle), 0, 1);
        float speed = v.Definition.TopSpeed > 0 ? Math.Clamp(MathF.Abs(v.Speed) / v.Definition.TopSpeed, 0, 1) : 0;
        // An idling hull's engine turns no screw: heard by its way, it revved with every surge of the waves and while drifting to a stop.
        if (v.Definition.Medium == VehicleMedium.Water) speed *= Math.Clamp(throttle / ScrewEngaged, 0, 1);
        float share = Math.Clamp(MathF.Max(speed, PullShare * throttle) + PullBoost * throttle, 0, 1);
        if (v.Definition.Medium == VehicleMedium.Ground)
        {
            // Through the gears: the speed's share of the gear's span, and in first the clutch's slip while it pulls away. Backwards there is only
            // one gear, but for legs, whose gait runs the same either way.
            if (v.Speed < 0 && v.Definition.Walker is null)
            {
                e.Gear = 0;
                speed = MathF.Abs(v.Speed) / MathF.Max(TopSpeeds.Astern(v.Definition), 1);
            }
            else
            {
                int gears = Gears(v);
                Shift(e, speed, throttle, seconds, gears);
                speed /= GearTop(e.Gear, gears);
            }

            share = Math.Clamp(MathF.Max(speed, e.Gear == 0 ? Slip * throttle : 0), 0, 1);
        }

        return engine.IdleRpm + (engine.MaxRpm - engine.IdleRpm) * share;
    }

    /// <summary>
    /// The share of its span an engine runs at whose screw is only <paramref name="screw"/> in the water, from the <paramref name="share"/> it
    /// runs at loaded: out of the water nothing holds it back, and it runs up to what its <paramref name="throttle"/> asks.
    /// </summary>
    internal static float Unloaded(float share, float throttle, float screw)
    {
        float free = Math.Clamp(MathF.Abs(throttle), 0, 1) * (1 + OverRev);
        return Math.Clamp(free + (share - free) * Math.Clamp(screw, 0, 1), 0, 1 + OverRev);
    }

    /// <summary>
    /// A start at <paramref name="progress"/> (0 to 1) of its time: the engine turns over at a share of its idle speed, then catches
    /// and runs up to idle with a puff of smoke.
    /// </summary>
    static void Start(Engine e, float progress)
    {
        bool cranking = progress < CrankShare;
        float caught = cranking ? 0 : (progress - CrankShare) / (1 - CrankShare);
        e.Rpm = e.Sound.IdleRpm * (CrankRpm + (1 - CrankRpm) * caught);
        e.Load = cranking ? 0 : CatchLoad * (1 - caught);
        e.AverageLoad = 0;
        e.Surge = cranking ? 0 : CatchSurge * (1 - caught);
        (e.Gear, e.Shifting, e.Demand) = (0, 0, 0);
    }

    /// <summary>
    /// The gear for <paramref name="speed"/> (its share of the top speed) and the throttle, averaged so that a driver dabbing at it does
    /// not shift back and forth: up once the speed is past the gear's shift point (later the more throttle), down once it would be under
    /// the lower gear's (a kick-down at full throttle). A shift takes <see cref="ShiftSeconds"/>.
    /// </summary>
    static void Shift(Engine e, float speed, float throttle, float seconds, int gears)
    {
        // A gearbox with fewer gears may have come in.
        e.Gear = Math.Min(e.Gear, gears - 1);
        e.Demand += (throttle - e.Demand) * MathF.Min(1, seconds / DemandSeconds);
        e.SinceShift = MathF.Min(e.SinceShift + seconds, float.MaxValue / 2);
        if (e.SinceShift < ShiftGap) return;

        int gear = e.Gear;
        if (gear < gears - 1 && speed / GearTop(gear, gears) >= UpAt + UpThrottle * e.Demand) gear++;
        else if (gear > 0 && speed / GearTop(gear - 1, gears) <= DownAt + DownThrottle * e.Demand) gear--;
        if (gear == e.Gear) return;

        (e.Gear, e.Shifting, e.SinceShift) = (gear, ShiftSeconds, 0);
    }
}
