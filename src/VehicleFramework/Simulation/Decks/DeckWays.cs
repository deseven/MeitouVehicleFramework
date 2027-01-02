using System.Numerics;
using static VehicleFramework.Vehicles.BodySpace;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A carrier's deck as one ground vehicle drives it (<see cref="VehicleDeckRoutes"/>): a grid of the carrier's x and z over the deck, its pockets
/// and its levels. A cell is solid where there is no floor, a body box or a rail along a level's edge stands over its square within the vehicle's height over
/// the floor (a box high enough to pass under is no obstacle), a carried building stands, or another vehicle's footprint lies (those on the
/// deck and the places others are driving to). A cell is open for the vehicle's middle where no solid cell's middle is within its half width
/// and <see cref="SideGap"/>; from cell to cell the floor changes by no more than the deck's <see cref="DeckDefinition.Step"/>, so a slope is
/// driven up and a level's edge never. Made for one plan: not kept, saved or hashed.
/// </summary>
internal sealed class DeckWays
{
    /// <summary>
    /// A cell's side (units).
    /// </summary>
    internal const float Cell = 2.5f;
    /// <summary>
    /// The clearance kept round the body while it drives (units).
    /// </summary>
    internal const float SideGap = 2;
    /// <summary>
    /// How much a footprint's floor may rise or fall per unit of distance from its middle besides the deck's step: a slope's grade is well
    /// under it, a level's edge far over.
    /// </summary>
    const float Grade = 0.3f;
    /// <summary>
    /// How much higher than the vehicle a body box must stand for it to pass under (units).
    /// </summary>
    const float HeadRoom = 2;
    /// <summary>
    /// A straight and a diagonal step's cost (tenths of a cell), and a cell no way reaches.
    /// </summary>
    const int Straight = 10, Diagonal = 14;
    internal const int NoWay = int.MaxValue;

    /// <summary>
    /// A footprint in the carrier's space: its middle, the way its length lies (a unit vector) and its half width and half length.
    /// </summary>
    internal readonly record struct Footprint(Vector2 Centre, Vector2 Along, Vector2 Half)
    {
        public bool Holds(Vector2 at)
        {
            var d = at - Centre;
            return MathF.Abs(Vector2.Dot(d, new Vector2(Along.Y, -Along.X))) <= Half.X && MathF.Abs(Vector2.Dot(d, Along)) <= Half.Y;
        }
    }

    readonly DeckDefinition _deck;
    readonly VehicleDefinition _carrier;
    readonly DeckFloor _floors;
    readonly IReadOnlyList<Footprint> _others;
    readonly BodyBox[] _boxes;
    readonly float _height;
    readonly Vector2 _origin;
    readonly int _width, _length;
    readonly float[] _floor;
    readonly bool[] _solid, _open;
    float[]? _clear;

    /// <summary>
    /// The clearance round the vehicle's middle a cell needs (units): its half width and <see cref="SideGap"/>.
    /// </summary>
    public float Reach { get; }

    public DeckWays(World world, Vehicle carrier, VehicleDefinition v, IReadOnlyList<Footprint> others)
    {
        _deck = carrier.Definition.Deck!;
        _carrier = carrier.Definition;
        _floors = DeckFloor.Of(world, carrier, _deck);
        _others = others;
        _boxes = [.. _carrier.Boxes, .. VehicleDeckNav.Fence(_carrier)];
        _height = v.Size.Y;
        Reach = v.HalfWidth + SideGap;

        var (min, max) = _deck.Bounds();
        _origin = min;
        _width = Math.Max(1, (int)MathF.Ceiling((max.X - min.X) / Cell));
        _length = Math.Max(1, (int)MathF.Ceiling((max.Y - min.Y) / Cell));
        int count = _width * _length;
        (_floor, _solid, _open) = (new float[count], new bool[count], new bool[count]);
        for (int i = 0; i < count; i++)
        {
            var at = Middle(i);
            _floor[i] = _deck.FloorAt(at) ?? float.NaN;
            _solid[i] = float.IsNaN(_floor[i]) || Solid(at, _floor[i]);
        }

        int r = (int)MathF.Ceiling(Reach / Cell);
        var round = new List<(int Dx, int Dz)>();
        for (int dz = -r; dz <= r; dz++)
            for (int dx = -r; dx <= r; dx++)
                if (MathF.Sqrt(dx * dx + dz * dz) * Cell <= Reach) round.Add((dx, dz));

        for (int i = 0; i < count; i++)
        {
            if (_solid[i]) continue;

            int x = i % _width, z = i / _width;
            bool open = true;
            foreach (var (dx, dz) in round)
            {
                int nx = x + dx, nz = z + dz;
                if (nx < 0 || nz < 0 || nx >= _width || nz >= _length || _solid[nz * _width + nx])
                {
                    open = false;
                    break;
                }
            }

            _open[i] = open;
        }
    }

    /// <summary>
    /// <paramref name="carrier"/>'s deck as <paramref name="v"/> drives it now: the other vehicles on it and the places those driving there go to
    /// are solid.
    /// </summary>
    public static DeckWays Of(World world, VehicleSystem system, Vehicle v, Vehicle carrier)
    {
        var others = new List<Footprint>();
        foreach (var o in system.All)
        {
            if (o == v || o == carrier || o.Aloft) continue;

            if (VehicleLoads.OnDeck(o, carrier))
                others.Add(new Footprint(Flat(Local(carrier, o.Position)), Facing(carrier, o), new Vector2(o.Definition.HalfWidth, o.Definition.Size.Z / 2)));

            if (o.Route.Trip is { Driving: true, Kind: not DeckTripKind.Leave } t && t.Carrier == carrier.Id) others.Add(t.Spot);
        }

        return new DeckWays(world, carrier, v.Definition, others);
    }

    /// <summary>
    /// Whether something stands at (x, z) over the floor there (<paramref name="floor"/>): a body box or a rail within the vehicle's height, a
    /// carried building, another vehicle's footprint.
    /// </summary>
    bool Solid(Vector2 at, float floor)
    {
        foreach (var box in _boxes)
        {
            // Any box over the cell's square: a rail thinner than a cell stood between the cells' middles and was driven up.
            var half = box.Size / 2 + new Vector3(Cell / 2);
            if (MathF.Abs(at.X - box.Centre.X) > half.X || MathF.Abs(at.Y - box.Centre.Z) > half.Z) continue;
            half = box.Size / 2;
            if (box.Centre.Y + half.Y > floor + 0.5f && box.Centre.Y - half.Y < floor + _height + HeadRoom) return true;
        }

        foreach (var other in _others)
            if (other.Holds(at)) return true;

        return _floors.Built(at, floor);
    }

    /// <summary>
    /// Whether a footprint lies wholly on the floor with no solid cell under it and its floor nowhere off its middle's by more than the deck's
    /// step and a slope's rise (read every cell).
    /// </summary>
    public bool Fits(Footprint print)
    {
        if (CellAt(print.Centre) is not int centre || _solid[centre]) return false;

        var side = new Vector2(print.Along.Y, -print.Along.X);
        int nx = (int)MathF.Ceiling(2 * print.Half.X / Cell), nz = (int)MathF.Ceiling(2 * print.Half.Y / Cell);
        for (int i = 0; i <= nx; i++)
        {
            for (int k = 0; k <= nz; k++)
            {
                var at = print.Centre + side * (print.Half.X * (2f * i / nx - 1)) + print.Along * (print.Half.Y * (2f * k / nz - 1));
                if (CellAt(at) is not int cell || _solid[cell]
                    || MathF.Abs(_floor[cell] - _floor[centre]) > _deck.Step + Vector2.Distance(at, print.Centre) * Grade) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether the band <paramref name="half"/> each side of the line from <paramref name="a"/> to <paramref name="b"/> has floor and nothing
    /// solid (the way over the hinge onto the deck, which the open cells keep away from).
    /// </summary>
    public bool Band(Vector2 a, Vector2 b, float half)
    {
        var along = b - a;
        float length = along.Length();
        if (length < 1e-3f) return true;

        var side = new Vector2(along.Y, -along.X) / length;
        int steps = (int)MathF.Ceiling(length / (Cell / 2)), lanes = Math.Max(1, (int)MathF.Ceiling(half / (Cell / 2)));
        for (int i = 0; i <= steps; i++)
        {
            for (int s = -lanes; s <= lanes; s++)
            {
                var at = a + along * ((float)i / steps) + side * (half * s / lanes);
                if (_deck.FloorAt(at) is not { } floor || Solid(at, floor)) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The floor's height at (x, z) (the deck's off it).
    /// </summary>
    public float FloorOr(Vector2 at) => _deck.FloorOr(at);

    /// <summary>
    /// A way over the grid as points of the carrier's space on its floor.
    /// </summary>
    public IEnumerable<Vector3> OnFloor(IEnumerable<Vector2> way) => way.Select(p => new Vector3(p.X, FloorOr(p), p.Y));

    /// <summary>
    /// The cell at (x, z) when it is open, else null.
    /// </summary>
    public int? OpenAt(Vector2 at) => CellAt(at) is int cell && _open[cell] ? cell : null;

    /// <summary>
    /// The open cell nearest (x, z) within <paramref name="within"/> (the first of equals), or null.
    /// </summary>
    public int? NearestOpen(Vector2 at, float within)
    {
        if (OpenAt(at) is int own) return own;

        int? best = null;
        float least = within * within;
        for (int i = 0; i < _open.Length; i++)
        {
            if (!_open[i] || Vector2.DistanceSquared(Middle(i), at) is var d && d > least) continue;

            (best, least) = (i, d);
        }

        return best;
    }

    /// <summary>
    /// Each open cell's cost from the nearest of <paramref name="seeds"/> (<see cref="NoWay"/>: none reaches it) and the cell it is reached from.
    /// </summary>
    public (int[] Cost, int[] From) Spread(IEnumerable<int> seeds)
    {
        var cost = new int[_open.Length];
        var from = new int[_open.Length];
        Array.Fill(cost, NoWay);
        Array.Fill(from, -1);
        var queue = new PriorityQueue<int, int>();
        foreach (int seed in seeds)
        {
            if (!_open[seed] || cost[seed] == 0) continue;

            cost[seed] = 0;
            queue.Enqueue(seed, 0);
        }

        while (queue.TryDequeue(out int cell, out int at))
        {
            if (at > cost[cell]) continue;

            int x = cell % _width, z = cell / _width;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0 || !IsOpen(x + dx, z + dz)) continue;
                    if (dx != 0 && dz != 0 && !(IsOpen(x + dx, z) && IsOpen(x, z + dz))) continue;

                    int next = (z + dz) * _width + x + dx;
                    if (MathF.Abs(_floor[next] - _floor[cell]) > _deck.Step) continue;

                    int step = at + (dx != 0 && dz != 0 ? Diagonal : Straight);
                    if (step >= cost[next]) continue;

                    (cost[next], from[next]) = (step, cell);
                    queue.Enqueue(next, step);
                }
            }
        }

        return (cost, from);
    }

    /// <summary>
    /// A cost of <see cref="Spread"/> in units.
    /// </summary>
    public static float Units(int cost) => cost * Cell / Straight;

    /// <summary>
    /// The way from the seed <paramref name="end"/> is reached from (<see cref="Spread"/>) to <paramref name="end"/>'s middle: the seed's middle
    /// first, each point the farthest of the cells' chain seen in a straight line from the one before.
    /// </summary>
    public List<Vector2> Way(int[] from, int end)
    {
        var chain = new List<int> { end };
        while (from[chain[^1]] >= 0) chain.Add(from[chain[^1]]);
        chain.Reverse();

        var way = new List<Vector2> { Middle(chain[0]) };
        int at = 0;
        while (at < chain.Count - 1)
        {
            int next = at + 1;
            for (int k = chain.Count - 1; k > at + 1; k--)
            {
                if (!Clear(Middle(chain[at]), Middle(chain[k]))) continue;

                next = k;
                break;
            }

            way.Add(Middle(chain[next]));
            at = next;
        }

        return way;
    }

    /// <summary>
    /// The middle of <paramref name="cell"/>.
    /// </summary>
    public Vector2 Middle(int cell) => _origin + new Vector2(cell % _width + 0.5f, cell / _width + 0.5f) * Cell;

    /// <summary>
    /// The cells there are.
    /// </summary>
    public int Count => _open.Length;

    public bool Open(int cell) => _open[cell];

    /// <summary>
    /// Whether the straight line between two points crosses open cells only, none of whose floor differs from the one before by more than the
    /// deck's step.
    /// </summary>
    public bool Clear(Vector2 a, Vector2 b)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(a, b) / (Cell / 2)));
        float last = float.NaN;
        for (int k = 0; k <= steps; k++)
        {
            if (CellAt(Vector2.Lerp(a, b, (float)k / steps)) is not int cell || !_open[cell]) return false;
            if (MathF.Abs(_floor[cell] - last) > _deck.Step) return false;

            last = _floor[cell];
        }

        return true;
    }

    /// <summary>
    /// The grid's corners (the carrier's x and z).
    /// </summary>
    public (Vector2 Min, Vector2 Max) Extent => (_origin, _origin + new Vector2(_width, _length) * Cell);

    /// <summary>
    /// Whether a disc of <paramref name="radius"/> round (x, z) has floor and nothing solid in it (<see cref="DeckTurns"/>' body): read from its
    /// cell's distance to the nearest solid cell or the grid's edge, less the most a point lies off its cell's middle.
    /// </summary>
    public bool Room(Vector2 at, float radius)
    {
        if (CellAt(at) is not int cell) return false;

        _clear ??= Clearances();
        return _clear[cell] - Cell * 0.71f >= radius;
    }

    /// <summary>
    /// Whether the floor at <paramref name="b"/> is one with <paramref name="a"/>'s under one body: both on the deck and apart in height by no
    /// more than the deck's step and a slope's rise over their distance.
    /// </summary>
    public bool Level(Vector2 a, Vector2 b) =>
        CellAt(a) is int i && CellAt(b) is int k && !float.IsNaN(_floor[i]) && !float.IsNaN(_floor[k])
        && MathF.Abs(_floor[i] - _floor[k]) <= _deck.Step + Vector2.Distance(a, b) * Grade;

    /// <summary>
    /// Each cell's distance from its middle to the nearest solid cell's middle or the grid's edge (units; two chamfer passes).
    /// </summary>
    float[] Clearances()
    {
        float diagonal = Cell * MathF.Sqrt(2);
        var d = new float[_solid.Length];
        for (int i = 0; i < d.Length; i++)
        {
            int x = i % _width, z = i / _width;
            d[i] = _solid[i] ? 0 : Cell * (Math.Min(Math.Min(x, _width - 1 - x), Math.Min(z, _length - 1 - z)) + 0.5f);
        }

        for (int z = 0; z < _length; z++)
            for (int x = 0; x < _width; x++)
            {
                int i = z * _width + x;
                if (x > 0) d[i] = MathF.Min(d[i], d[i - 1] + Cell);
                if (z > 0) d[i] = MathF.Min(d[i], d[i - _width] + Cell);
                if (x > 0 && z > 0) d[i] = MathF.Min(d[i], d[i - _width - 1] + diagonal);
                if (x < _width - 1 && z > 0) d[i] = MathF.Min(d[i], d[i - _width + 1] + diagonal);
            }

        for (int z = _length - 1; z >= 0; z--)
            for (int x = _width - 1; x >= 0; x--)
            {
                int i = z * _width + x;
                if (x < _width - 1) d[i] = MathF.Min(d[i], d[i + 1] + Cell);
                if (z < _length - 1) d[i] = MathF.Min(d[i], d[i + _width] + Cell);
                if (x < _width - 1 && z < _length - 1) d[i] = MathF.Min(d[i], d[i + _width + 1] + diagonal);
                if (x > 0 && z < _length - 1) d[i] = MathF.Min(d[i], d[i + _width - 1] + diagonal);
            }

        return d;
    }

    bool IsOpen(int x, int z) => x >= 0 && z >= 0 && x < _width && z < _length && _open[z * _width + x];

    int? CellAt(Vector2 at)
    {
        int x = (int)MathF.Floor((at.X - _origin.X) / Cell), z = (int)MathF.Floor((at.Y - _origin.Y) / Cell);
        return x >= 0 && z >= 0 && x < _width && z < _length ? z * _width + x : null;
    }
}
