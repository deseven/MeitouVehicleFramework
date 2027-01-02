namespace VehicleFramework.Vehicles;

/// <summary>
/// The room for ammunition a weapon attachment brings to its vehicle (<see cref="ComponentDefinition.AmmoStore"/>; a chassis' own stations',
/// <see cref="VehicleDefinition.AmmoStore"/>): <paramref name="Width"/> by <paramref name="Height"/> cells. A vehicle's ammo store is one grid
/// however many bring room to it (<see cref="VehicleDefinition.AmmoGrid"/>): as wide as the widest of them, their heights added.
/// </summary>
/// <param name="Width">Its width (cells).</param>
/// <param name="Height">Its height (cells).</param>
public sealed record AmmoStoreDefinition(int Width, int Height)
{
    /// <summary>
    /// The widest and the highest one attachment's room is (cells): a grid that fits on a screen.
    /// </summary>
    public const int MostSide = 20;

    /// <summary>
    /// The room of what has weapon stations and says none of its own: 4 by 4 cells.
    /// </summary>
    public static AmmoStoreDefinition Default { get; } = new(4, 4);

    /// <summary>
    /// The room a definer with <paramref name="stations"/> brings: <paramref name="given"/>, else <see cref="Default"/> when it has stations,
    /// else none.
    /// </summary>
    internal static AmmoStoreDefinition? Of(AmmoStoreDefinition? given, IReadOnlyList<WeaponStationDefinition> stations) =>
        given ?? (stations.Count > 0 ? Default : null);

    /// <summary>
    /// <paramref name="a"/> and <paramref name="b"/> as one grid: as wide as the wider, their heights added (null: neither).
    /// </summary>
    internal static AmmoStoreDefinition? Join(AmmoStoreDefinition? a, AmmoStoreDefinition? b) =>
        a is null ? b : b is null ? a : new AmmoStoreDefinition(Math.Max(a.Width, b.Width), a.Height + b.Height);

    internal string? Problem() =>
        Width is >= 1 and <= MostSide && Height is >= 1 and <= MostSide ? null : $"An ammo store is 1 to {MostSide} cells wide and high.";
}
