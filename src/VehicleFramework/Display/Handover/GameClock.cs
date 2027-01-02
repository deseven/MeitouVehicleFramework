using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The game's speed told to the simulation (<see cref="SetClockSpeed"/>), which knows only game time: as a world is entered, where it is not the
/// one it has, and as the speed changes. As <see cref="SpeedControl"/>, never again because the world still differs.
/// </summary>
sealed class GameClock
{
    int? _world;
    /// <summary>
    /// The speed last told or found right in this world (null: none yet).
    /// </summary>
    float? _told;

    /// <summary>
    /// The speed to tell the simulation now (null: nothing to tell), at the game's <paramref name="speed"/>.
    /// </summary>
    internal float? Ask(int worldNumber, WorldSnapshot shown, double speed)
    {
        if (worldNumber != _world) (_world, _told) = (worldNumber, null);
        if (shown.Vehicles.Count == 0 || !(speed > 0) || _told == (float)speed) return null;

        bool entered = _told is null;
        _told = (float)speed;
        return entered && shown.VehicleClockSpeed == _told ? null : _told;
    }
}
