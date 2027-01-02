namespace VehicleFramework.Vehicles;

/// <summary>
/// What differs a little from one driver of a column to the next, by the vehicle's id, so that no two move alike: the gap a follower keeps, how
/// hard it closes up, the line it drives beside the trail, and how a hull's distances sway.
/// </summary>
internal static class DriverHabits
{
    /// <summary>
    /// The seconds of its own speed a follower keeps behind the vehicle ahead (<see cref="Headway"/>).
    /// </summary>
    const float HeadwayLeast = 0.8f, HeadwayMost = 1.2f;

    /// <summary>
    /// How hard a follower is willing to brake when it closes up (<see cref="Ease"/>; units per second squared).
    /// </summary>
    internal const float EaseLeast = 8;
    const float EaseMost = 14;

    /// <summary>
    /// How far a follower keeps off the trail where the ground lets it (units): its own offset at most, and a slow drift about it, and the
    /// drift's wavelength (units of the way, by vehicle: up to twice this): a line of its own that bends too gently to slow it.
    /// </summary>
    const float OwnOffset = 8, Drift = 10, DriftWave = 1500;

    /// <summary>
    /// A <see cref="Wave"/>'s two sines: their weights, and the least seconds of their periods (the most: twice that).
    /// </summary>
    const float WaveMain = 0.6f, WaveSecond = 0.4f, WaveLong = 60, WaveShort = 25;

    /// <summary>
    /// A share between 0 and 1 that is the vehicle's own (by its id), for what differs a little from one driver to the next;
    /// <paramref name="salt"/> tells one habit from another.
    /// </summary>
    static float Own(Vehicle v, uint salt)
    {
        uint h = (uint)v.Id.Value * 2654435761u ^ salt * 40503u;
        h ^= h >> 15;
        h *= 2246822519u;
        h ^= h >> 13;
        return (h & 0xFFFF) / 65535f;
    }

    internal static float Headway(Vehicle v) => HeadwayLeast + (HeadwayMost - HeadwayLeast) * Own(v, 1);

    /// <summary>
    /// How hard it brakes when it closes up: it closes no faster than it could lose on that over the gap left, so it arrives without overshooting.
    /// </summary>
    internal static float Ease(Vehicle v) => EaseLeast + (EaseMost - EaseLeast) * Own(v, 2);

    /// <summary>
    /// How far off the trail a follower would drive <paramref name="arc"/> along it (units, to the trail's right): its own offset, and a slow
    /// drift of its own wavelength and phase about it, so no two drive the same line.
    /// </summary>
    internal static float Offset(Vehicle v, float arc)
    {
        float own = (Own(v, 3) * 2 - 1) * OwnOffset;
        return own + Drift * MathF.Sin(MathF.Tau * (arc / (DriftWave * (1 + Own(v, 4))) + Own(v, 5)));
    }

    /// <summary>
    /// A slow wave between -1 and 1 that is the hull's own (two sines of its own periods and phases): what its distances in a
    /// column of hulls sway by, so the formation breathes and no two hulls move alike.
    /// </summary>
    internal static float Wave(Vehicle v, uint salt, float seconds) =>
        WaveMain * MathF.Sin(MathF.Tau * (seconds / (WaveLong * (1 + Own(v, salt))) + Own(v, salt + 1)))
        + WaveSecond * MathF.Sin(MathF.Tau * (seconds / (WaveShort * (1 + Own(v, salt + 2))) + Own(v, salt + 3)));
}
