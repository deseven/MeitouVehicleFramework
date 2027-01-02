using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What stands on the ground, for what flies: the top of the tallest thing in each
/// <see cref="Cell"/>-unit cell, read from the triangles the engine has gathered for a zone's buildings and foliage
/// (<see cref="Ragdolls.IRagdollEnvironment.Buildings"/>, <see cref="Ragdolls.IRagdollEnvironment.Foliage"/>) without building any of it into the
/// physics scene. The scene is built a 32-unit tile at a time on a small budget, about a second ahead of a helicopter at speed; a
/// zone's triangles are gathered once, 460 m of them, and a cell's top is a look through a few hundred of them. With the
/// <paramref name="trees"/>, or for what flies through them without (<see cref="FoliageFaces"/>). The simulation's thread only.
/// </summary>
internal sealed class FlightSurvey(Ragdolls.IRagdollEnvironment environment, bool trees)
{
    /// <summary>
    /// A cell's edge (units): four of the scene's tiles.
    /// </summary>
    public const float Cell = 128;
    /// <summary>
    /// How many cells are read in one tick at most (the rest are not known yet and asked again).
    /// </summary>
    const int EachTick = 48;

    /// <summary>
    /// Each read cell's top (float.MinValue: nothing stands there).
    /// </summary>
    readonly Dictionary<(int, int), float> _tops = [];
    readonly List<Vector3> _gathered = [];
    /// <summary>
    /// The environment's generation the tops were read at, the tick of the last reads and how many there were in it.
    /// </summary>
    int _generation = int.MinValue;
    long _tick = long.MinValue;
    int _read;

    /// <summary>
    /// The top of the tallest thing in the cell of (<paramref name="x"/>, <paramref name="z"/>): its height, float.MinValue where
    /// nothing stands, or null while it is not known (its zone's triangles are still being gathered, or this tick has read its
    /// share). Asking starts the zone's gather.
    /// </summary>
    public float? Top(float x, float z, long tick)
    {
        if (environment.Generation != _generation)
        {
            // Something was built or ruined: read again.
            _tops.Clear();
            _generation = environment.Generation;
        }

        var cell = ((int)MathF.Floor(x / Cell), (int)MathF.Floor(z / Cell));
        if (_tops.TryGetValue(cell, out float known)) return known;

        if (tick != _tick) (_tick, _read) = (tick, 0);
        if (_read >= EachTick) return null;

        _read++;
        _gathered.Clear();
        Vector3 min = new(cell.Item1 * Cell, 0, cell.Item2 * Cell), max = min + new Vector3(Cell, 0, Cell);
        bool ready = environment.Buildings(min, max, _gathered);
        ready &= environment.Foliage(min, max, _gathered, trees);
        if (!ready) return null;

        float top = float.MinValue;
        foreach (var point in _gathered) top = MathF.Max(top, point.Y);

        return _tops[cell] = top;
    }
}
