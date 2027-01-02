using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The ways a ground vehicle drives about on a carrier's deck pose by pose (<see cref="VehicleDeckRoutes"/>), so that it parks facing a ramp and
/// leaves nose first wherever the deck has room to turn it round, in points where a loop does not fit: a search from one pose (where its middle
/// stands and the way it faces) over arcs of its turning circle with room to spare (<see cref="Wide"/>), each turning it by one of
/// <see cref="Headings"/> steps, and straight stretches as long, ahead and backing (backing only straight). Backing and every change of way cost more, so it drives ahead where it
/// can. Its body is a row of discs along its length kept <see cref="Gap"/> clear of everything solid on the deck (<see cref="DeckWays.Room"/>)
/// on one floor (<see cref="DeckWays.Level"/>). Made for one plan: not kept, saved or hashed.
/// </summary>
internal sealed class DeckTurns
{
    /// <summary>
    /// The ways a pose may face (a whole turn's steps, from the start's).
    /// </summary>
    internal const int Headings = 24;
    /// <summary>
    /// The side of a cell poses are told apart by (units).
    /// </summary>
    const float Key = 5;
    /// <summary>
    /// The arcs' radius over the vehicle's tightest turn: the driver follows them at a crawl with some lock to spare.
    /// </summary>
    const float Wide = 1.3f;
    /// <summary>
    /// The clearance kept round the body (units): it never follows the arcs exactly.
    /// </summary>
    const float Gap = 3;
    /// <summary>
    /// What a stretch backing costs over one ahead, a change of way (body lengths) and a turn (a share of the stretch).
    /// </summary>
    const float BackCost = 2, CuspLengths = 2, TurnCost = 0.1f;

    readonly DeckWays _ways;
    readonly float _step, _length, _disc, _heading;
    readonly float[] _offsets;
    readonly Vector2 _min;
    readonly int _nx, _nz;
    readonly float[] _cost;
    readonly int[] _from;
    readonly Vector2[] _at;
    readonly sbyte[] _way;

    /// <summary>
    /// A stretch of the way driven one way (1 ahead, -1 backing): its points, the first where the one before ended, and the way the body faces
    /// there.
    /// </summary>
    internal readonly record struct Segment(List<Vector2> Points, sbyte Way, Vector2 Facing);

    /// <summary>
    /// The search from <paramref name="at"/> facing <paramref name="facing"/> (a unit vector, the carrier's x and z), coming there driving
    /// <paramref name="way"/> (0: standing).
    /// </summary>
    public DeckTurns(DeckWays ways, VehicleDefinition d, Vector2 at, Vector2 facing, sbyte way)
    {
        _ways = ways;
        float radius = MathF.Max(VehicleDriver.TurningCircle(d), d.HalfWidth) * Wide;
        _step = radius * MathF.Tau / Headings;
        _length = d.Size.Z;
        _heading = MathF.Atan2(facing.X, facing.Y);
        // Discs along the body, as many as keep the sides within a little of its width.
        int discs = Math.Max(1, (int)MathF.Ceiling(2 * d.Size.Z / MathF.Max(2 * d.HalfWidth, 1)));
        float span = d.Size.Z / discs;
        _disc = MathF.Sqrt(d.HalfWidth * d.HalfWidth + span * span / 4) + Gap;
        _offsets = [.. Enumerable.Range(0, discs).Select(k => -d.Size.Z / 2 + span * (k + 0.5f))];

        var (min, max) = ways.Extent;
        _min = min;
        (_nx, _nz) = (Math.Max(1, (int)MathF.Ceiling((max.X - min.X) / Key)), Math.Max(1, (int)MathF.Ceiling((max.Y - min.Y) / Key)));
        int count = _nx * _nz * Headings;
        (_cost, _from, _at, _way) = (new float[count], new int[count], new Vector2[count], new sbyte[count]);
        Array.Fill(_cost, float.MaxValue);
        Array.Fill(_from, -1);
        Search(at, way);
    }

    /// <summary>
    /// The poses there are (reached or not).
    /// </summary>
    public int Count => _cost.Length;

    public bool Reached(int pose) => _cost[pose] < float.MaxValue;

    public float Cost(int pose) => _cost[pose];

    public Vector2 At(int pose) => _at[pose];

    public Vector2 Facing(int pose) => Along(Angle(pose % Headings));

    /// <summary>
    /// The way from the start to <paramref name="pose"/>, stretch by stretch (none when it is the start).
    /// </summary>
    public List<Segment> Way(int pose)
    {
        var chain = new List<int> { pose };
        while (_from[chain[^1]] >= 0) chain.Add(_from[chain[^1]]);
        chain.Reverse();

        var segments = new List<Segment>();
        for (int k = 1; k < chain.Count; k++)
        {
            sbyte way = _way[chain[k]];
            if (segments.Count == 0 || segments[^1].Way != way) segments.Add(new Segment([_at[chain[k - 1]]], way, Facing(chain[k - 1])));
            segments[^1].Points.Add(_at[chain[k]]);
        }

        return segments;
    }

    void Search(Vector2 at, sbyte way)
    {
        int start = Index(at, 0);
        if (start < 0) return;

        (_cost[start], _at[start], _way[start]) = (0, at, way);
        var queue = new PriorityQueue<int, float>();
        queue.Enqueue(start, 0);
        float delta = MathF.Tau / Headings;
        while (queue.TryDequeue(out int pose, out float cost))
        {
            if (cost > _cost[pose]) continue;

            int k = pose % Headings;
            var p = _at[pose];
            float a = Angle(k);
            foreach (sbyte go in (ReadOnlySpan<sbyte>)[1, -1])
            {
                // Backing only straight: a car backing round an arc on a crawl drifted far off it.
                for (int turn = go < 0 ? 0 : -1; turn <= (go < 0 ? 0 : 1); turn++)
                {
                    float s = go * _step;
                    var mid = Arc(p, a, turn * delta / 2, s / 2);
                    var end = Arc(p, a, turn * delta, s);
                    if (!Fits(mid, a + turn * delta / 2) || !Fits(end, a + turn * delta)) continue;

                    int next = Index(end, ((k + turn) % Headings + Headings) % Headings);
                    if (next < 0) continue;

                    float c = cost + _step * (go < 0 ? BackCost : 1) + (turn != 0 ? TurnCost * _step : 0)
                        + (_way[pose] != 0 && _way[pose] != go ? CuspLengths * _length : 0);
                    if (c >= _cost[next]) continue;

                    (_cost[next], _from[next], _at[next], _way[next]) = (c, pose, end, go);
                    queue.Enqueue(next, c);
                }
            }
        }
    }

    /// <summary>
    /// Where a stretch of signed length <paramref name="s"/> from <paramref name="p"/> facing <paramref name="a"/> ends, turning the body by
    /// <paramref name="turn"/> (radians; 0: straight).
    /// </summary>
    static Vector2 Arc(Vector2 p, float a, float turn, float s)
    {
        if (turn == 0) return p + Along(a) * s;

        float r = s / turn, b = a + turn;
        return p + r * new Vector2(MathF.Cos(a) - MathF.Cos(b), MathF.Sin(b) - MathF.Sin(a));
    }

    /// <summary>
    /// Whether the body at <paramref name="p"/> facing <paramref name="a"/> has room: each disc clear and on its middle's floor.
    /// </summary>
    bool Fits(Vector2 p, float a)
    {
        var along = Along(a);
        foreach (float o in _offsets)
        {
            var at = p + along * o;
            if (!_ways.Room(at, _disc) || !_ways.Level(p, at)) return false;
        }

        return true;
    }

    float Angle(int k) => _heading + k * MathF.Tau / Headings;

    static Vector2 Along(float a) => new(MathF.Sin(a), MathF.Cos(a));

    int Index(Vector2 p, int k)
    {
        int x = (int)MathF.Floor((p.X - _min.X) / Key), z = (int)MathF.Floor((p.Y - _min.Y) / Key);
        return x < 0 || z < 0 || x >= _nx || z >= _nz ? -1 : (z * _nx + x) * Headings + k;
    }
}
