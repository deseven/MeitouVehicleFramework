using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The surface a shell of the framework's comes down on (<see cref="VehicleShells"/>) in one tick: the walkability's ground (the terrain, a
/// floor, the water's level), and over open water the waves as drawn wherever there is something to read through the hulls' seam
/// (<see cref="IHullWaves"/>: the shell's own patch round where it comes down, else the patch of a hull that covers the point, in the
/// vehicles' order), never under the bed. The drawn water in full, not a hull's eased share of it: a shell bursts where the player sees the
/// water. No waves to read: exactly the walkability's ground. Serial phases.
/// </summary>
/// <param name="hulls">The hulls whose water may cover a point (none: only the shells' own patches).</param>
internal readonly struct ShellWater(IWalkability walk, IHullWaves? waves, IReadOnlyList<VehicleId> hulls, long tick)
{
    /// <summary>
    /// How far over the water's level the walkability's ground may lie and still be the water's surface (units): over that it is a floor over
    /// the water (a pier, a bridge).
    /// </summary>
    const float OnWater = 1;

    /// <summary>
    /// The surface under (<paramref name="x"/>, <paramref name="z"/>) for shell number <paramref name="shell"/>, <paramref name="share"/> of the
    /// way through the tick.
    /// </summary>
    public float Height(int shell, float x, float z, float share)
    {
        float ground = walk.GroundHeight(x, z);
        if (waves is null || Drawn(shell, x, z, tick + (double)share) is not { } water || !OverWater(x, z, ground)) return ground;

        return MathF.Max(water, walk.TerrainHeight(x, z));
    }

    /// <summary>
    /// Whether (<paramref name="x"/>, <paramref name="z"/>) lies over water: what a shell coming down there bursts on is the water.
    /// </summary>
    public bool Wet(float x, float z) => OverWater(x, z, walk.GroundHeight(x, z));

    bool OverWater(float x, float z, float ground) => ground <= WorldWater.Height + OnWater && walk.TerrainHeight(x, z) < WorldWater.Height;

    float? Drawn(int shell, float x, float z, double ticks)
    {
        if (waves!.ForShell(shell, x, z, ticks) is { } own) return own;

        foreach (var hull in hulls)
            if (waves.At(hull, x, z, ticks) is { } wave) return wave.Height;

        return null;
    }
}
