using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A vehicle that goes as <paramref name="script"/> says (by the seconds of game time), told tick by tick and drawn frame by frame between the last two, as
/// the game does: what its engine's display (<see cref="EngineRevs"/>) has to do with.
/// </summary>
sealed class DrawnDrive(Func<float, VehicleSnapshot> script)
{
    public const float Tick = 1 / 30f;

    WorldSnapshot _before = Told(script, 0), _now = Told(script, 1);

    public EngineRevs Revs { get; } = new();
    public int World { get; set; } = 1;
    /// <summary>
    /// How many ticks the two told ones are apart.
    /// </summary>
    public int Apart { get; init; } = 1;

    /// <summary>
    /// The last it was told of the vehicle, and its engine.
    /// </summary>
    public VehicleSnapshot Vehicle => _now.Vehicles[0];
    public EngineRevs.Engine Engine => Revs.Direct(Vehicle.Id)!;

    /// <summary>
    /// The game time the last frame was drawn at, and of the two ticks it was drawn between, with the share of the way from one to the other.
    /// </summary>
    public double Time { get; private set; }
    public float Before => _before.Tick * Tick;
    public float Now => _now.Tick * Tick;
    public float Alpha { get; private set; }

    static WorldSnapshot Told(Func<float, VehicleSnapshot> script, long tick) => new(tick, []) { Extras = [new VehicleViews([script(tick * Tick)])] };

    /// <summary>
    /// A frame <paramref name="seconds"/> of game time after the last.
    /// </summary>
    public void Frame(float seconds)
    {
        Time += seconds;
        while (Time > Now) (_before, _now) = (_now, Told(script, _now.Tick + Apart));
        Alpha = (float)((Time - Before) / (Now - Before));
        Revs.Update(_now, _before, Alpha, seconds, World);
    }

    /// <summary>
    /// A frame while the game is paused: both ticks are the last one.
    /// </summary>
    public void Pause() => Revs.Update(_now, _now, Alpha, 0, World);

    /// <summary>
    /// <paramref name="d"/> with its driver, at <paramref name="speed"/>, wheel by wheel rolled as far as <paramref name="rolled"/> says (radians in all; a
    /// wheel tells only how far into its turn it is).
    /// </summary>
    public static VehicleSnapshot Shown(VehicleDefinition d, float speed = 0, Func<int, double>? rolled = null) =>
        new(new VehicleId(1), d, Vector3.Zero, Quaternion.Identity,
            [.. d.Wheels.Select((_, w) => new WheelView(0, (float)((rolled?.Invoke(w) ?? 0) % Math.Tau), 0) { Grounded = true })], new CharacterId[d.Seats.Count])
        {
            Speed = speed, EngineOn = true, EngineAge = 100,
        };

    /// <summary>
    /// <paramref name="v"/>'s driven wheels driven with <paramref name="share"/> of the engine's power between them (negative: backwards), as far as its
    /// gearing pulls.
    /// </summary>
    public static VehicleSnapshot Pulled(VehicleSnapshot v, float share)
    {
        var d = v.Definition;
        float each = share * d.Power.Watts * VehicleDynamics.UnitsPerWatt / d.Wheels.Count(w => w.Driven) / MathF.Max(MathF.Abs(v.Speed), TopSpeeds.PullSpeed(d));
        return v with
        {
            Throttle = share,
            Wheels = [.. v.Wheels.Select((w, i) => w with { Forces = new WheelForces(0, 0, d.Wheels[i].Driven ? each : 0, 0, 0, v.Speed, 0) })],
        };
    }
}
