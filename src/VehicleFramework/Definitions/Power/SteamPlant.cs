namespace VehicleFramework.Vehicles;

/// <summary>
/// A steam engine's boiler and what it uses (<see cref="VehiclePower.Steam"/>; how it heats and cools: <see cref="VehicleBoiler"/>). Its water
/// and its carbon lie in stores that are components (<see cref="ComponentDefinition.Water"/>, <see cref="ComponentDefinition.Carbon"/>). Between
/// its idle share and its full use it uses both by the power it gives, as an engine burns its fuel (<see cref="VehicleFuel"/>). The defaults
/// are a good portable engine's; a real wagon's took twice the water.
/// </summary>
public sealed record SteamPlant
{
    /// <summary>
    /// The temperatures (degrees C) it cools to, its engine works from, and its fire keeps it at.
    /// </summary>
    public const float Ambient = 20, Ready = 180, Working = 200;

    /// <summary>
    /// The litres of water and the kilograms of carbon it uses for a kilowatt hour at the wheels.
    /// </summary>
    public float Water { get; init; } = 6;
    public float Carbon { get; init; } = 1.4f;
    /// <summary>
    /// The shares of their full use it uses standing under steam (0 to 1). A boiler that is not at its working temperature burns all the carbon
    /// its fire takes, whatever the engine gives.
    /// </summary>
    public float WaterIdle { get; init; } = 0.02f;
    public float CarbonIdle { get; init; } = 0.15f;
    /// <summary>
    /// The seconds of game time its fire takes from cold (<see cref="Ambient"/>) until the engine works (<see cref="Ready"/>).
    /// </summary>
    public float HeatSeconds { get; init; } = 220;
    /// <summary>
    /// The time constant it cools by with its fire out (seconds of game time; the default is 8 of the game's hours): after that long it has lost
    /// 63% of what it was over <see cref="Ambient"/>.
    /// </summary>
    public float CoolSeconds { get; init; } = 873;
    /// <summary>
    /// The litres a second it draws from open water.
    /// </summary>
    public float DrawRate { get; init; } = 3;
    /// <summary>
    /// The exhaust beats a turn of its crank (heard and seen).
    /// </summary>
    public int Beats { get; init; } = 4;

    internal string? Problem() => Positive(Water) && Positive(Carbon) && WaterIdle is >= 0 and <= 1 && CarbonIdle is >= 0 and <= 1
            && Positive(HeatSeconds) && Positive(CoolSeconds) && Positive(DrawRate) && Beats >= 1
        ? null
        : "A steam plant needs a positive use of water and carbon, idle shares from 0 to 1, positive heating and cooling times, a positive draw rate and a beat.";

    static bool Positive(float figure) => figure > 0 && float.IsFinite(figure);
}
