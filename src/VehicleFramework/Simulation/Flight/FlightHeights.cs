namespace VehicleFramework.Vehicles;

/// <summary>
/// The heights over the ground an air vehicle may be set to fly at (<see cref="SetFlightHeight"/>, <see cref="Vehicle.CruiseHeight"/>); until it is
/// set, it flies at its definition's (<see cref="FlightDefinition.CruiseHeight"/>).
/// </summary>
public static class FlightHeights
{
    const float UnitsPerMetre = 10;

    /// <summary>
    /// The heights the player is offered, in metres, the lowest first.
    /// </summary>
    public static IReadOnlyList<float> Steps { get; } = [10, 20, 30, 40, 50];

    /// <summary>
    /// Sets <paramref name="v"/>'s height, kept between the lowest and the highest step. The ceiling it held on its way is let go, and those it
    /// flies with (<paramref name="wedge"/>) let go of theirs, which is one for all of them: it is lowered only slowly as they fly on, and a new
    /// height is gone to at once.
    /// </summary>
    internal static void Set(Vehicle v, float metres, FlightWedge? wedge)
    {
        if (!float.IsFinite(metres)) return;

        float height = Math.Clamp(metres, Steps[0], Steps[^1]) * UnitsPerMetre;
        if (height == v.CruiseHeight) return;

        v.CruiseHeight = height;
        foreach (var flown in wedge?.Members ?? [v])
            if (flown.Flight is { } f) (f.Hold, f.Far) = (float.MinValue, float.MinValue);
    }
}
