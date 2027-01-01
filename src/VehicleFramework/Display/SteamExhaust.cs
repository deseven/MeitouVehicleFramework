using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The steam that leaves the pipes of a steam engine (<see cref="ExhaustPipe.Steam"/>), one a vehicle: a blow at every beat of its crank
/// (<see cref="EngineCrank.Beat"/>), the bigger the harder it works, and the wisp of a boiler with pressure in it. A blow lasts
/// <see cref="BlowSeconds"/>, so from so many beats a second on each runs into the next and they are one plume: nothing takes their place that one could see
/// change. Rolling along with the steam shut off it blows none. Display only.
/// </summary>
sealed class SteamExhaust
{
    /// <summary>
    /// How long the steam of one beat blows (seconds of game time).
    /// </summary>
    public const float BlowSeconds = 1 / 8f;
    /// <summary>
    /// The load under which the steam counts as shut off, and the size of a blow with the least steam (a share of a full one's).
    /// </summary>
    const float ShutOff = 0.02f, LeastBlow = 0.5f;
    /// <summary>
    /// The heat (<see cref="Heat"/>) from which a boiler has pressure to lose: that from which its voice hisses. And the size of the first wisp, a share of
    /// what it is with the boiler ready.
    /// </summary>
    internal const float Hisses = 0.55f;
    const float LeastWisp = 0.5f;

    /// <summary>
    /// The seconds left of the blow there is, and how big that is.
    /// </summary>
    float _left, _size;

    /// <summary>
    /// Whether <paramref name="engine"/> works, so that its steam blows.
    /// </summary>
    internal static bool Works(EngineRevs.Engine? engine) => engine is { Load: >= ShutOff };

    /// <summary>
    /// How far a boiler is from cold (0) to ready (1).
    /// </summary>
    public static float Heat(BoilerView boiler) => Math.Clamp((boiler.Temperature - SteamPlant.Ambient) / (SteamPlant.Ready - SteamPlant.Ambient), 0, 1);

    /// <summary>
    /// A frame of <paramref name="seconds"/> on: the size of the blow there is now and that of the wisp, as shares of their full ones (0: none).
    /// <paramref name="engine"/> is null while nothing turns it and its fire is out; one without a crank blows all the time, as hard as it works.
    /// </summary>
    public (float Blow, float Wisp) Step(VehicleSnapshot v, EngineRevs.Engine? engine, float seconds)
    {
        if (v.Definition.Power.Steam is not { } plant || v.Boiler is not { } boiler) return default;

        if (Works(engine) && engine!.Crank?.Beat(plant.Beats) != false) (_left, _size) = (BlowSeconds, LeastBlow + (1 - LeastBlow) * engine.Load);
        float blow = _left > 0 ? _size : 0, pressure = (Heat(boiler) - Hisses) / (1 - Hisses);
        _left -= seconds;
        return (blow, pressure > 0 ? LeastWisp + (1 - LeastWisp) * pressure : 0);
    }
}
