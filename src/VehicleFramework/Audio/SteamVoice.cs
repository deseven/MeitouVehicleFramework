using static VehicleFramework.Audio.SoundMaths;

namespace VehicleFramework.Audio;

/// <summary>
/// What makes a <see cref="SteamVoice"/> one steam engine or another. The defaults are a small car's. The levels are factors on what it has of each
/// sound by itself (0: none of it).
/// </summary>
public sealed record SteamTone
{
    /// <summary>
    /// How big the engine is: 1 a small car's, 2.6 a six-wheeled road locomotive's. A bigger one is deeper, has more body, and its beats die away slower.
    /// </summary>
    public float Size { get; init; } = 1;
    /// <summary>
    /// The exhaust beats of a turn of its crank: two a cylinder that works both ways. They fall where the crank has turned 0, 1 / Beats, 2 / Beats and so on.
    /// </summary>
    public int Beats { get; init; } = 4;
    /// <summary>
    /// The beats: their level, the one of the low push of air under each, and the one of the sharp edge a hard one has.
    /// </summary>
    public float Chuff { get; init; } = 1;
    public float Body { get; init; } = 1;
    public float Edge { get; init; } = 1;
    /// <summary>
    /// The chimney's lowest note (Hz, at size 1).
    /// </summary>
    public float Chimney { get; init; } = 250;
    /// <summary>
    /// The seconds a beat takes to come and to die away (time constants, at size 1, full load and a crank that hardly turns: the faster the beats
    /// come, the sooner each dies away).
    /// </summary>
    public float Attack { get; init; } = 0.005f;
    public float Decay { get; init; } = 0.125f;
    /// <summary>
    /// How much the beats of a turn differ in strength, tone and time, and each one from the last of its kind.
    /// </summary>
    public float Unevenness { get; init; } = 1;
    /// <summary>
    /// The fire's crackle, the bubbles of the water, the hiss of the pressure, and the rods and their clank.
    /// </summary>
    public float Fire { get; init; } = 1;
    public float Boil { get; init; } = 1;
    public float Hiss { get; init; } = 1;
    public float Gear { get; init; } = 1;
    /// <summary>
    /// The level of it all.
    /// </summary>
    public float Gain { get; init; } = 1;
}

/// <summary>
/// A steam engine with its fire (Meitou's, by the numbers; its make is a <see cref="SteamTone"/>): the beats of its exhaust (<see cref="SteamBlast"/>),
/// strong and sharp when it pulls and soft when it rolls light, in step with the crank it is told (<see cref="CrankPhase"/>), over what its boiler
/// (<see cref="SteamBoiler"/>) and its rods (<see cref="SteamRods"/>) make. Uses nothing of the game (tools/EngineSound renders it).
/// </summary>
public sealed class SteamVoice : IEngineVoice
{
    /// <summary>
    /// The seconds the load, the heat and the fire take to be heard (time constants), and the turns a second from which it moves in full.
    /// </summary>
    const float LoadSeconds = 0.12f, HeatSeconds = 0.3f, FireSeconds = 0.5f, Moving = 0.4f;
    /// <summary>
    /// The lowest pitch let through (Hz): what is under it nobody hears, it would only take the room of the rest.
    /// </summary>
    const float Lowest = 35;

    readonly int _rate, _beats;
    readonly float _gain, _lowestShare;
    readonly CrankPhase _crank;
    readonly SteamBlast _blast;
    readonly SteamBoiler _boiler;
    readonly SteamRods _rods;
    /// <summary>
    /// What the host tells.
    /// </summary>
    float _rpm, _load, _heat = 1, _fire = 1;
    /// <summary>
    /// The load, the heat and the fire as heard, and whether anything was yet.
    /// </summary>
    float _pull, _warm, _burns;
    bool _started;
    /// <summary>
    /// What lies under <see cref="Lowest"/>.
    /// </summary>
    float _under;

    /// <summary>
    /// A voice for <paramref name="rate"/> samples a second. The same <paramref name="seed"/> gives the same engine, beat for beat; without one each
    /// voice made is another.
    /// </summary>
    public SteamVoice(int rate, SteamTone? tone = null, int? seed = null)
    {
        tone ??= new SteamTone();
        int own = seed ?? WhiteNoise.NewSeed();
        (_rate, _gain, _beats) = (rate, tone.Gain, Math.Max(1, tone.Beats));
        _lowestShare = LowPassShare(Lowest, rate);
        _crank = new CrankPhase(rate, _beats);
        _blast = new SteamBlast(rate, tone, _beats, own);
        _boiler = new SteamBoiler(rate, tone, own + 10);
        _rods = new SteamRods(rate, tone, _beats, own + 20);
    }

    public float Rpm { set => Volatile.Write(ref _rpm, value); }
    public float Load { set => Volatile.Write(ref _load, value); }
    public float Crank { set => _crank.Tell(value); }
    public float Heat { set => Volatile.Write(ref _heat, value); }
    public float Fire { set => Volatile.Write(ref _fire, value); }

    public void Read(Span<float> buffer)
    {
        if (buffer.IsEmpty) return;

        _crank.Begin(Known(MathF.Abs(Volatile.Read(ref _rpm)), float.MaxValue), buffer.Length);
        float load = Known(Volatile.Read(ref _load), 1), heat = Known(Volatile.Read(ref _heat), 1), fire = Known(Volatile.Read(ref _fire), 1);
        if (!_started) (_started, _pull, _warm, _burns) = (true, load, heat, fire);
        for (int at = 0; at < buffer.Length; at += Look)
        {
            Settle(load, heat, fire);
            foreach (ref float sample in buffer.Slice(at, Math.Min(Look, buffer.Length - at))) sample = Next();
        }
    }

    /// <summary>
    /// What changes slowly, every <see cref="Look"/> samples.
    /// </summary>
    void Settle(float load, float heat, float fire)
    {
        float seconds = Look / (float)_rate, turns = _crank.Speed, moves = MathF.Min(1, turns / Moving);
        Follow(ref _pull, load, seconds / LoadSeconds);
        Follow(ref _warm, heat, seconds / HeatSeconds);
        Follow(ref _burns, fire, seconds / FireSeconds);
        _blast.Settle(_pull, turns, _crank.Between, moves);
        _boiler.Settle(_warm, _burns, _pull);
        _rods.Settle(turns, _crank.Between, moves);
    }

    float Next()
    {
        int beat = _crank.Next();
        if (beat >= 0)
        {
            float spacing = _rate / MathF.Max(0.5f, _crank.Speed * _beats);
            _blast.Pass(beat, spacing);
            _rods.Pass(beat, spacing);
        }

        float made = _blast.Next() + _boiler.Next() + _rods.Next();
        _under += (made - _under) * _lowestShare;
        return Limit((made - _under) * _gain);
    }
}
