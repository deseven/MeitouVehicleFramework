using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The search of one that gets round every bend of its way in one go (<see cref="Ask.InOneGo"/>): over the same steps at the same costs, but from cell to
/// cell by the way each is reached heading. It goes a step straight on, or round an eighth of a turn with as much way before the bend and after it as the
/// arc there takes. The other search bends wherever the cells do: it went up slopes too steep to be driven straight in hairpins, which a train ran out of
/// and stood with its nose uphill.
/// </summary>
internal static partial class GroundPaths
{
    /// <summary>
    /// The ways a step goes, each an eighth of a turn on from the last, and the angle between two (radians).
    /// </summary>
    static readonly (int X, int Z)[] s_ways = [(0, 1), (1, 1), (1, 0), (1, -1), (0, -1), (-1, -1), (-1, 0), (-1, 1)];
    const float WayAngle = MathF.PI / 4;
    /// <summary>
    /// What a bend costs more (cells): of ways as long the one with the fewest is taken.
    /// </summary>
    const float BendCost = 2;
    /// <summary>
    /// How much of its turning circle a bend must have (the steps give its arc a little less than it takes), how much more than an eighth of a turn it may be
    /// at one point, and how far from where the vehicle heads its way may set off (as far as the nearest of the eight ways lies, and a little; radians).
    /// </summary>
    const float RoundSlack = 0.85f, BendSlack = 0.1f, SetOff = WayAngle / 2 + 0.05f;
    /// <summary>
    /// How far from the middle of the way's last cell the goal may lie and be its end (units).
    /// </summary>
    const float GoalWithin = 1.5f * GroundMap.Cell;

    /// <summary>
    /// <see cref="Search"/> for one that heads <paramref name="forward"/> and turns no tighter than <paramref name="radius"/> (units).
    /// </summary>
    static (List<int> Cells, bool Reached, bool Worth) Round(Scratch s, int start, int target, Vector2 forward, float radius)
    {
        int ways = s_ways.Length, goal = Roomy(s, target) ? target : Nearest(s, target) ?? -1, toward = goal >= 0 ? goal : target;
        // What an arc of an eighth of a turn takes of the way before it and after it.
        float arc = radius * MathF.Tan(WayAngle / 2) / GroundMap.Cell;
        int Steps(int way) => Math.Max(1, (int)MathF.Ceiling((way % 2 == 0 ? arc : arc / DiagonalStep) - 0.25f));

        float[] run = s.RoundRun ??= new float[Side * Side * ways];
        int[] from = s.RoundFrom ??= new int[Side * Side * ways];
        Array.Fill(run, float.MaxValue);
        s.Queue.Clear();
        int first = start * ways + ((int)MathF.Round(MathF.Atan2(forward.X, forward.Y) / WayAngle) + ways) % ways, best = first;
        (run[first], from[first]) = (0, -1);
        s.Queue.Enqueue(first, Heuristic(start, toward));
        while (s.Queue.TryDequeue(out int state, out float priority))
        {
            var (cell, way) = Math.DivRem(state, ways);
            if (cell == goal) return (Cells(state), true, true);
            if (priority > run[state] + Heuristic(cell, toward) + StaleSlack) continue;
            if (Heuristic(cell, toward) < Heuristic(best / ways, toward)) best = state;

            for (int turn = -1; turn <= 1; turn++)
            {
                int to = (way + turn + ways) % ways, before = turn == 0 ? 1 : Steps(way), steps = turn == 0 ? 1 : before + Steps(to), at = cell;
                float cost = run[state] + (turn == 0 ? 0 : BendCost);
                for (int i = 1; i <= steps; i++)
                {
                    int heads = i <= before ? way : to;
                    var (dx, dz) = s_ways[heads];
                    cost += Step(s, at, dx, dz);
                    if (!(cost < float.MaxValue)) break;

                    at += dz * Side + dx;
                    // The goal may lie in the middle of a bend.
                    if (i < steps && at != goal) continue;

                    int next = at * ways + heads;
                    if (cost < run[next])
                    {
                        (run[next], from[next]) = (cost, state);
                        s.Queue.Enqueue(next, cost + Heuristic(at, toward));
                    }

                    break;
                }
            }
        }

        float left = Heuristic(best / ways, target);
        return (Cells(best), left <= NearEnough && best != first, Heuristic(start, target) - left >= Gain);

        // Every cell of the way to a state: from each state before it on as that one heads, and round after as many steps as a bend has before it.
        List<int> Cells(int end)
        {
            var states = new List<int>();
            for (int state = end; state >= 0; state = from[state]) states.Add(state);

            states.Reverse();
            var cells = new List<int> { start };
            for (int k = 1; k < states.Count; k++)
            {
                int way = states[k - 1] % ways, to = states[k] % ways;
                for (int i = 1; cells[^1] != states[k] / ways; i++)
                {
                    var (dx, dz) = s_ways[way == to || i <= Steps(way) ? way : to];
                    cells.Add(cells[^1] + dz * Side + dx);
                }
            }

            return cells;
        }
    }

    /// <summary>
    /// <see cref="Smooth"/> for the way of <see cref="Round"/>: from bend to bend, those dropped that a straight line can skip as long as the bends it makes
    /// at its ends are ones the vehicle gets round too.
    /// </summary>
    static Found Eased(GroundMap map, Scratch s, List<int> cells, Vector3 start, Vector2 forward, float radius, Vector3? end, bool final)
    {
        var bends = new List<int> { 0 };
        for (int k = 1; k < cells.Count; k++)
            if (k + 1 == cells.Count || cells[k + 1] - cells[k] != cells[k] - cells[k - 1]) bends.Add(k);

        // The goal itself ends the way when it lies where the cells end, never as a last bend of its own.
        var last = Point(s, cells[^1]);
        if (end is { } goal && Vector2.Distance(Flat(goal), last) <= GoalWithin) last = Flat(goal);

        Vector2 At(int bend) => bend == 0 ? Flat(start) : bend == bends.Count - 1 ? last : Point(s, cells[bends[bend]]);

        var points = new List<Vector3> { start };
        var costs = new List<float> { 1 };
        for (int at = 0, far; at + 1 < bends.Count; at = far)
        {
            far = at + 1;
            float worst = 0, ground = 1, kept = 1;
            for (int k = at + 1; k < bends.Count; k++)
            {
                for (int c = bends[k - 1]; c <= bends[k]; c++) (worst, ground) = (MathF.Max(worst, s.Cost[cells[c]]), MathF.Max(ground, GroundCost(s, cells[c])));

                Vector2? next = k + 1 < bends.Count ? At(k + 1) : null;
                if (k == at + 1) kept = ground;
                else if (Rounds(points, forward, At(k), next, radius) && Clear(s, At(at), At(k), worst)) (far, kept) = (k, ground);
            }

            var p = At(far);
            points.Add(new Vector3(p.X, map.Height(p.X, p.Y), p.Y));
            costs.Add(kept);
        }

        return new Found(points, final, costs);
    }

    /// <summary>
    /// Whether one that turns no tighter than <paramref name="radius"/> gets round both ends of a straight line in one go that goes on from the last of
    /// <paramref name="points"/> to <paramref name="to"/> and there on to <paramref name="next"/> (null: the way's end); at the way's start it heads
    /// <paramref name="forward"/>. A longer bend keeps a point for each eighth of a turn: at a single sharp corner a train swung wide, into a street's wall.
    /// </summary>
    internal static bool Rounds(List<Vector3> points, Vector2 forward, Vector2 to, Vector2? next, float radius)
    {
        var at = Flat(points[^1]);
        bool Bends(Vector2 a, Vector2 b, Vector2 c) =>
            SpeedAhead.BendRadius(a, b, c, float.PositiveInfinity) is not { } bend || bend >= radius * RoundSlack && SpeedAhead.Bend(b - a, c - b) <= WayAngle + BendSlack;

        return (points.Count > 1 ? Bends(Flat(points[^2]), at, to) : SpeedAhead.Bend(forward, to - at) <= SetOff) && (next is not { } on || Bends(at, to, on));
    }
}
