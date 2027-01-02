using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// Whose speeds the vehicles should go by as this interface has it (<see cref="SetSpeedControl"/>): their own limits where the toolbar that sets
/// them is shown, else the characters'. Asked for as a world is entered, where it differs, and as the wish changes, never again because the
/// world still differs: in a shared game two players' interfaces would undo each other's every frame.
/// </summary>
sealed class SpeedControl
{
    int? _world;
    /// <summary>
    /// What was last asked for or found right in this world (null: nothing yet).
    /// </summary>
    bool? _characters;

    /// <summary>
    /// What to ask of the simulation now (<see cref="SetSpeedControl.Characters"/>; null: nothing). Nothing in a world without vehicles, which
    /// is also how one just made or loaded looks until it publishes what its save holds.
    /// </summary>
    internal bool? Ask(int worldNumber, WorldSnapshot shown, bool toolbar)
    {
        if (worldNumber != _world) (_world, _characters) = (worldNumber, null);
        if (shown.Vehicles.Count == 0 || _characters == !toolbar) return null;

        bool entered = _characters is null;
        _characters = !toolbar;
        return entered && shown.VehicleCharacterSpeeds == !toolbar ? null : !toolbar;
    }
}
