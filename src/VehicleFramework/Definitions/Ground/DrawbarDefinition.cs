using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The arm a vehicle on wheels is towed by: from its <paramref name="Pivot"/> on the body straight ahead to its <paramref name="Eye"/>, which goes onto
/// another vehicle's <see cref="HitchDefinition"/>; both in the vehicle's space, as the arm is modelled and as it lies while nothing tows the vehicle.
/// It finds the hitch's height by itself: a trailer's goes onto hitches that stand higher or lower. A vehicle being towed is a trailer, whatever it is
/// otherwise: nobody drives or steers it, its wheels roll, and it brakes with the one that tows it.
/// </summary>
public sealed record DrawbarDefinition(Vector3 Pivot, Vector3 Eye)
{
    /// <summary>
    /// The smallest hitch that takes it.
    /// </summary>
    public CouplingSize Size { get; init; } = CouplingSize.Medium;
    /// <summary>
    /// Whether it pulls a front axle round: it swings freely up and down, carries nothing of the vehicle's weight, and the wheels that steer
    /// (<see cref="WheelDefinition.Steers"/>) turn with it about its pivot, as one axle on a turntable, by the vehicle's
    /// <see cref="VehicleDefinition.MaxSteer"/> at most. Else it is part of the body while it is coupled, held where both vehicles stand level: a trailer
    /// with one axle hangs its nose on the hitch by it, and wheels that steer turn by themselves the way they are pulled.
    /// </summary>
    public bool Steers { get; init; }

    /// <summary>
    /// From the pivot to the eye (units).
    /// </summary>
    internal float Length => Vector3.Distance(Pivot, Eye);

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() =>
        !float.IsFinite(Pivot.LengthSquared()) || !float.IsFinite(Eye.LengthSquared()) || !(Eye.Z > Pivot.Z) || Eye.X != Pivot.X
            ? "A drawbar's eye must lie straight ahead of its pivot, both at finite points." : null;
}
