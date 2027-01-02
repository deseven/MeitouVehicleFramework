using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How big a coupling is: a hitch takes the drawbars of its own size and of the smaller ones. One scale for every mod, so that one mod's trailers go
/// behind another's vehicles.
/// </summary>
public enum CouplingSize : byte
{
    /// <summary>
    /// A car's ball, for trailers of a ton or two laden.
    /// </summary>
    Light,
    /// <summary>
    /// A lorry's jaw, for trailers of five to ten tons.
    /// </summary>
    Medium,
    /// <summary>
    /// What only the biggest haulers have.
    /// </summary>
    Heavy,
}

/// <summary>
/// Where a vehicle on wheels tows another one: the ball behind its tail that the eye of the other's <see cref="DrawbarDefinition"/> goes onto, at
/// <paramref name="Position"/> in the vehicle's space. A vehicle has one at most, so those towed one behind the other are a chain.
/// </summary>
public sealed record HitchDefinition(Vector3 Position)
{
    /// <summary>
    /// The biggest drawbar it takes.
    /// </summary>
    public CouplingSize Size { get; init; } = CouplingSize.Medium;

    /// <summary>
    /// Whether <paramref name="drawbar"/> goes onto it.
    /// </summary>
    public bool Takes(DrawbarDefinition drawbar) => drawbar.Size <= Size;
}
