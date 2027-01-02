using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The planners' maps round a vehicle as the console prints them, a letter a cell, north (+z) up: what each cell costs, and over that <c>*</c> its
/// path, <c>G</c> its goal, <c>V</c> itself.
/// </summary>
static class PathMaps
{
    const int MinCells = 8, MaxCells = 120;

    /// <summary>
    /// Sea cells with a coast cost under this show as open water.
    /// </summary>
    const float OpenCoast = 1.5f;

    /// <summary>
    /// The ground's costs as its searches see them (<see cref="GroundMap"/>), <paramref name="cells"/> each way: <c>.</c> open, <c>1</c>..<c>9</c>
    /// costlier, <c>#</c> closed.
    /// </summary>
    internal static string Ground(VehicleSnapshot v, int cells)
    {
        if (GroundMap.Latest is not { } map) return "no ground search yet";

        cells = Math.Clamp(cells, MinCells, MaxCells);
        int side = 2 * cells + 1, x0 = GroundMap.CellOf(v.Position.X) - cells, z0 = GroundMap.CellOf(v.Position.Z) - cells;
        var costs = new byte[side * side];
        map.Read(x0, z0, side, costs);
        return Draw(v, v.PathAhead, cells, GroundMap.Cell, static p => (GroundMap.CellOf(p.X), GroundMap.CellOf(p.Z)), (x, z) =>
        {
            byte cost = costs[(z - z0) * side + x - x0];
            return cost == GroundMap.Closed ? '#' : cost <= GroundMap.Unit ? '.' : Digit((int)(cost / GroundMap.Unit));
        });
    }

    /// <summary>
    /// The waters as its far searches see them (<see cref="SeaChart"/>, 14.4 m cells), <paramref name="cells"/> each way: <c>.</c> open water,
    /// <c>1</c>..<c>4</c> dearer for the shore's nearness, <c>:</c> not deep enough all over for its hull, <c>#</c> nowhere deep enough.
    /// </summary>
    internal static string Sea(VehicleSnapshot v, int cells)
    {
        if (SeaChart.Latest is not { } chart) return "no sea chart yet";

        float depth = HullPassage.HoldOf(v.Definition, 0).Depth;
        return Draw(v, v.PathAhead, Math.Clamp(cells, MinCells, MaxCells), SeaChart.Cell, p => (chart.CellOf(p.X, p.Z) % chart.Size, chart.CellOf(p.X, p.Z) / chart.Size), (x, z) =>
        {
            int cell = z * chart.Size + x;
            bool inside = x >= 0 && z >= 0 && x < chart.Size && z < chart.Size;
            return !inside || !chart.Passable(cell, depth) ? '#' : !chart.Deep(cell, depth) ? ':'
                : chart.Coast(cell) < OpenCoast ? '.' : Digit((int)MathF.Round(chart.Coast(cell)) - 1);
        });
    }

    /// <summary>
    /// The terrain's coarse costs (<see cref="CoarsePaths"/>, 5 m cells), <paramref name="cells"/> each way, and its way far ahead: <c>.</c> open,
    /// <c>1</c>..<c>9</c> costlier, <c>#</c> closed.
    /// </summary>
    internal static string Far(VehicleSnapshot v, int cells)
    {
        if (CoarsePaths.Latest is not { } map || CoarsePaths.LatestFine is not { } fine) return "no far search yet";

        return Draw(v, v.FarAhead, Math.Clamp(cells, MinCells, MaxCells), CoarsePaths.Cell,
            static p => ((int)MathF.Floor(p.X / CoarsePaths.Cell), (int)MathF.Floor(p.Z / CoarsePaths.Cell)), (x, z) =>
            {
                float cost = fine.Far.TryGetValue((x, z), out float refined) ? refined : Cost(map.At(x, z));
                return float.IsPositiveInfinity(cost) ? '#' : cost <= 1 ? '.' : Digit((int)cost);
            });
    }

    static char Digit(int cost) => (char)('0' + Math.Min(9, cost));

    /// <summary>
    /// A map byte as a cost (infinite: closed).
    /// </summary>
    static float Cost(byte cost) => cost == GroundMap.Closed ? float.PositiveInfinity : cost / GroundMap.Unit;

    /// <summary>
    /// The map of <paramref name="cells"/> each way round the vehicle: a cell as <paramref name="at"/> has it, over them the
    /// <paramref name="path"/> (<paramref name="cellOf"/>: the cell a point is in, <paramref name="cell"/> units wide), the goal and the vehicle.
    /// </summary>
    static string Draw(VehicleSnapshot v, IReadOnlyList<Vector3> path, int cells, float cell, Func<Vector3, (int X, int Z)> cellOf, Func<int, int, char> at)
    {
        int side = 2 * cells + 1;
        var middle = cellOf(v.Position);
        int x0 = middle.X - cells, z0 = middle.Z - cells;
        var rows = new char[side][];
        for (int z = 0; z < side; z++)
        {
            rows[z] = new char[side];
            for (int x = 0; x < side; x++) rows[z][x] = at(x0 + x, z0 + z);
        }

        void Mark(Vector3 p, char mark)
        {
            var (x, z) = cellOf(p);
            (x, z) = (x - x0, z - z0);
            if (x >= 0 && z >= 0 && x < side && z < side) rows[z][x] = mark;
        }

        var from = v.Position;
        foreach (var point in path)
        {
            int steps = Math.Max(1, (int)(Vector3.Distance(from, point) / (cell / 2)));
            for (int i = 1; i <= steps; i++) Mark(Vector3.Lerp(from, point, i / (float)steps), '*');

            from = point;
        }

        if (v.Goal is { } goal) Mark(goal, 'G');
        Mark(v.Position, 'V');
        return string.Join('\n', rows.Reverse().Select(r => new string(r)));
    }
}
