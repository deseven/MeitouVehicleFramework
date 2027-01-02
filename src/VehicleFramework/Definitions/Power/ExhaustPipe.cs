using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// An exhaust outlet: where its pipe ends in the vehicle's space and the way it points there (any length).
/// </summary>
/// <param name="Position">The pipe's end (its space).</param>
/// <param name="Direction">The way the smoke leaves it (its space).</param>
public sealed record ExhaustPipe(Vector3 Position, Vector3 Direction)
{
    /// <summary>
    /// A factor on its smoke's size and speed, on top of the engine's <see cref="ExhaustSmoke"/>: 1 suits a car's tailpipe (under a unit
    /// across), a ship's funnel takes several.
    /// </summary>
    public float Scale { get; init; } = 1;
    /// <summary>
    /// Whether a steam engine's used steam leaves here, a puff a beat (<see cref="SteamPlant.Beats"/>) and wisps at rest; else the smoke of the
    /// engine or of the boiler's fire.
    /// </summary>
    public bool Steam { get; init; }
}

/// <summary>
/// How an engine's exhaust smokes: its colour, the smoke's size from idle to flat out, how dense it is at idle, how much
/// opening the throttle puffs, and from what density the thick smoke joins the thin.
/// </summary>
public sealed record ExhaustSmoke
{
    /// <summary>
    /// The smoke's colour, a factor on the systems' grey (1 the full channel, up to 4).
    /// </summary>
    public Vector3 Tint { get; init; } = Vector3.One;
    /// <summary>
    /// The smoke's size at no density and at full (a factor on the systems' own).
    /// </summary>
    public float IdleSize { get; init; } = 0.7f;
    public float FullSize { get; init; } = 1.2f;
    /// <summary>
    /// The density at idle (0 to 1).
    /// </summary>
    public float Idle { get; init; } = 0.15f;
    /// <summary>
    /// How much a sudden opening of the throttle adds to the density, and how strongly it puffs (0: none).
    /// </summary>
    public float Puff { get; init; } = 0.3f;
    /// <summary>
    /// The density from which the thick smoke joins the thin (above 1: never).
    /// </summary>
    public float ThickFrom { get; init; } = 0.5f;

    /// <summary>
    /// The smoke of an engine of <paramref name="kind"/>: a two-stroke's bluish and visible even at idle, a petrol engine's light and nearly clean
    /// cruising, a diesel's dark, thick under load and puffing black when the throttle opens.
    /// </summary>
    public static ExhaustSmoke For(EngineKind kind) => kind switch
    {
        EngineKind.TwoStrokeTwin => new()
        {
            Tint = new Vector3(0.85f, 0.9f, 1.05f), IdleSize = 0.7f, FullSize = 1.2f, Idle = 0.3f, Puff = 0.4f, ThickFrom = 0.55f,
        },
        EngineKind.Diesel or EngineKind.DieselV6 or EngineKind.DieselV8 or EngineKind.DieselV10 or EngineKind.DieselV12 => new()
        {
            Tint = new Vector3(0.3f, 0.28f, 0.26f), IdleSize = 0.9f, FullSize = 1.7f, Idle = 0.2f, Puff = 1, ThickFrom = 0.4f,
        },
        _ => new() { Tint = new Vector3(1.05f), IdleSize = 0.55f, FullSize = 1.0f, Idle = 0.08f, Puff = 0.25f, ThickFrom = 0.7f },
    };
}
