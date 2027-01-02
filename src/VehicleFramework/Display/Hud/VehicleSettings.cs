using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// What the player's next click makes of a vehicle's settings, on the toolbar (<see cref="ToolbarButtons"/>) and in its menu
/// (<see cref="VehicleMenuRows"/>) alike.
/// </summary>
static class VehicleSettings
{
    const float UnitsPerMetre = 10;

    /// <summary>
    /// The value after <paramref name="value"/> in its type's order (<paramref name="back"/>: before it), the first again after the last.
    /// </summary>
    internal static T Next<T>(T value, bool back = false) where T : struct, Enum
    {
        var all = Enum.GetValues<T>();
        return all[Turned(Array.IndexOf(all, value), all.Length, back)];
    }

    /// <summary>
    /// The height the player is offered (metres) nearest to <paramref name="cruise"/> (units).
    /// </summary>
    internal static float NearestHeight(float cruise) => FlightHeights.Steps[NearestStep(cruise)];

    /// <summary>
    /// The height offered after the nearest to <paramref name="cruise"/> (<paramref name="back"/>: before it), in metres, the lowest again after
    /// the highest.
    /// </summary>
    internal static float NextHeight(float cruise, bool back = false) =>
        FlightHeights.Steps[Turned(NearestStep(cruise), FlightHeights.Steps.Count, back)];

    /// <summary>
    /// A height of <paramref name="cruise"/> units in whole metres, as it is shown.
    /// </summary>
    internal static int Metres(float cruise) => (int)MathF.Round(cruise / UnitsPerMetre);

    /// <summary>
    /// Whether the next order for a hull's anchors drops them: none is let go. While any is (waiting, falling or down) it weighs them, one falling
    /// hauled back, as the simulation's own rule has it (<see cref="VehicleAnchors.Weighs"/>).
    /// </summary>
    internal static bool DropsAnchor(VehicleSnapshot v) => !v.Anchors.Any(a => VehicleAnchors.Released(a.Phase));

    static int NearestStep(float cruise) =>
        Enumerable.Range(0, FlightHeights.Steps.Count).MinBy(i => MathF.Abs(FlightHeights.Steps[i] * UnitsPerMetre - cruise));

    static int Turned(int index, int count, bool back) => (index + (back ? count - 1 : 1)) % count;
}
