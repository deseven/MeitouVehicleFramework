using System.Diagnostics;
using System.Numerics;
using Meitou.Data.World;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The dust vehicles raise from loose ground (<see cref="ModContext.GroundEffect"/>): where a wheel spins, slides or pulls away, and under a low
/// rotor. By the wall clock: so many kicks a second whatever the game's speed. Display only.
/// </summary>
sealed class DustEffects(ModContext mod)
{
    /// <summary>
    /// The seconds between two dust kicks of a wheel.
    /// </summary>
    const double KickEvery = 0.15;
    const float KickSeconds = 0.25f;

    /// <summary>
    /// The speed (units/s) under which a vehicle counts as standing, and the seconds after it moves off during which its driven wheels kick dust.
    /// </summary>
    const float StillSpeed = 5;
    const double PullAwaySeconds = 1.2;

    /// <summary>
    /// How fast the ground slides across a wheel (units per second) before it kicks dust, and the share of its grip it must be using: a tyre
    /// at its limit, sliding sideways (a turn taken too fast), not one cornering on its grip.
    /// </summary>
    const float SlideSpeed = 25, SlideGrip = 0.95f;

    /// <summary>
    /// How fast a skid-steered vehicle's turn drags a wheel across the ground (units per second) before it kicks dust: turning on the spot,
    /// the wheels toward its ends do.
    /// </summary>
    const float ScrubSpeed = 5;

    /// <summary>
    /// The ground types a wheel kicks dust from: loose and dry ones (the original's Mud is mostly dry flats, its Snow ash); not grass, a floor,
    /// a vehicle's deck (Metal) or water.
    /// </summary>
    static readonly HashSet<GroundType> Dusty = [GroundType.Sand, GroundType.Dirt, GroundType.Mud, GroundType.Snow];

    /// <summary>
    /// The height (units) under which a turning rotor raises the ground's dust, the seconds between two puffs, and the rotor speed from
    /// which it does.
    /// </summary>
    const float WashHeight = 90, WashSpeed = 0.6f;
    const double WashEvery = 0.12;

    /// <summary>
    /// When each wheel may kick again (real seconds).
    /// </summary>
    readonly Dictionary<(int Vehicle, int Wheel), double> _kicks = [];
    /// <summary>
    /// When each vehicle last stood (real seconds).
    /// </summary>
    readonly Dictionary<VehicleId, double> _stillAt = [];
    /// <summary>
    /// When each vehicle's rotor may raise the next puff (real seconds).
    /// </summary>
    readonly Dictionary<VehicleId, double> _washed = [];
    readonly Random _random = new(7);

    /// <summary>
    /// The real seconds, as this frame began.
    /// </summary>
    double _clock;

    /// <summary>
    /// Once a frame, before the vehicles are offered.
    /// </summary>
    internal void NewFrame() => _clock = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>
    /// The dust of <paramref name="v"/>, drawn at <paramref name="position"/>.
    /// </summary>
    internal void Offer(ModFrame frame, VehicleSnapshot v, Vector3 position)
    {
        Kick(frame, v, _clock);
        Wash(frame, v, position, _clock);
    }

    /// <summary>
    /// Dust where a grounded wheel spins or slides (<see cref="Slides"/>), where a skid-steered vehicle's turn drags it across the ground
    /// (<see cref="ScrubSpeed"/>), or where a driven one pulls the vehicle away from standing, every
    /// <see cref="KickEvery"/> per wheel;
    /// only on loose ground (<see cref="Dusty"/>), the ground's own dust.
    /// </summary>
    void Kick(ModFrame frame, VehicleSnapshot v, double clock)
    {
        var definition = v.Definition;
        bool pulling = PullsAway(v, clock);
        for (int w = 0; w < v.Wheels.Length; w++)
        {
            var view = v.Wheels[w];
            bool scrubs = definition.Skid is not null && MathF.Abs(view.Forces.Sideways) >= ScrubSpeed;
            bool kicks = view.Spinning || Slides(view) || scrubs || pulling && definition.Wheels[w].Driven;
            if (!kicks || !view.Grounded || !Dusty.Contains(view.Ground)) continue;
            if (_kicks.TryGetValue((v.Id.Value, w), out double next) && clock < next) continue;

            _kicks[(v.Id.Value, w)] = clock + KickEvery;
            var wheel = definition.Wheels[w];
            var foot = v.World(definition.MountOf(wheel, view.Steer) - new Vector3(0, view.Drop + wheel.Radius, 0));
            if (frame.Shows(foot) && mod.GroundEffect(foot) is { } dust) mod.PlayEffect(dust, EffectAnchor.At(foot).Lit(), KickSeconds);
        }
    }

    /// <summary>
    /// Whether the wheel slides sideways: the ground crossing it at <see cref="SlideSpeed"/> or more while its push uses
    /// <see cref="SlideGrip"/> of its grip.
    /// </summary>
    static bool Slides(WheelView view)
    {
        var f = view.Forces;
        float used = MathF.Sqrt(f.Along * f.Along + f.Across * f.Across);
        return MathF.Abs(f.Sideways) >= SlideSpeed && f.Limit > 0 && used >= SlideGrip * f.Limit;
    }

    /// <summary>
    /// Whether the vehicle moved off from standing within the last <see cref="PullAwaySeconds"/>.
    /// </summary>
    bool PullsAway(VehicleSnapshot v, double clock)
    {
        if (v.Held || MathF.Abs(v.Speed) < StillSpeed)
        {
            _stillAt[v.Id] = clock;
            return false;
        }

        return _stillAt.TryGetValue(v.Id, out double still) && clock - still < PullAwaySeconds;
    }

    /// <summary>
    /// The rotor's wash: low over loose ground, the ground's own dust at points round under its sweep.
    /// </summary>
    void Wash(ModFrame frame, VehicleSnapshot v, Vector3 position, double clock)
    {
        if (v.Flight is not { Rotor: >= WashSpeed, Above: < WashHeight } state || v.Definition.Flight is not { Gas: null } flight) return;
        if (_washed.TryGetValue(v.Id, out double next) && clock < next) return;

        _washed[v.Id] = clock + WashEvery;
        float angle = (float)(_random.NextDouble() * Math.Tau), far = flight.RotorRadius * (0.5f + 0.5f * (float)_random.NextDouble());
        var under = position + Vector3.Transform(flight.Hub with { Y = 0 }, v.Rotation);
        var foot = new Vector3(under.X + MathF.Cos(angle) * far, position.Y + FlightSpots.Bottom(v.Definition) - state.Above, under.Z + MathF.Sin(angle) * far);
        if (frame.Shows(foot) && mod.GroundEffect(foot) is { } dust) mod.PlayEffect(dust, EffectAnchor.At(foot).Lit(), KickSeconds);
    }

    internal void Forget(IReadOnlySet<int> present)
    {
        _stillAt.KeepOnly(present, static k => k.Value);
        _kicks.KeepOnly(present, static k => k.Vehicle);
        _washed.KeepOnly(present, static k => k.Value);
    }
}
