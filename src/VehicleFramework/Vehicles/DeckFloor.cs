using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A closed deck's floor as its passengers walk it: a grid of the vehicle's x and z over the deck, its pockets and its levels, in layers where
/// hollow levels lie over other floors (a cell for each floor over a square), a cell free where one may stand (on the deck, clear of the body
/// boxes standing on it, of the buildings it carries and of a hollow level's floor overhead) with its floor's height, and the ways round what
/// stands on it, from cell to cell only within the deck's step (up a slope, never off a raised level's edge). Derived from
/// the definition and the cargo, made again when either changes (<see cref="Of"/>): not saved.
/// </summary>
internal sealed class DeckFloor
{
    /// <summary>
    /// A cell's side, and how far a free cell's middle keeps from the deck's edge and from what stands on it (units: a person's footprint).
    /// </summary>
    const float Cell = 2.5f, Margin = 3;
    /// <summary>
    /// How many cells of its way a walker looks ahead for the farthest one it sees (it walks straight at that one), and the ticks between looks
    /// for a carried building's footprint the host did not know yet.
    /// </summary>
    const int Ahead = 16, RetryTicks = 30;
    /// <summary>
    /// The most ways kept (one per goal cell) before they are dropped, a straight and a diagonal step's cost, and a cell no way reaches.
    /// </summary>
    const int MostWays = 32, Straight = 10, Diagonal = 14, NoWay = int.MaxValue;
    /// <summary>
    /// The room a walker needs over a floor (units: a person's height): a hollow level's floor lower than this over a cell's closes it.
    /// </summary>
    internal const float Headroom = 18;

    readonly VehicleDefinition _definition;
    readonly int _cargo;
    readonly bool _pending;
    readonly Vector2 _origin;
    /// <summary>
    /// The grid's squares across and along, how many squares a layer has, and how many layers (the most floors over one square).
    /// </summary>
    readonly int _width, _length, _squares, _layers;
    readonly bool[] _free;
    /// <summary>
    /// Each cell's floor height (the deck's levels; the deck's height without them; NaN for a layer its square has no floor in), and the most two
    /// neighbouring cells may differ by.
    /// </summary>
    readonly float[] _floor;
    readonly float _step;
    readonly Dictionary<int, int[]> _ways = [];
    readonly List<Site> _sites;
    /// <summary>
    /// How far each cell's middle is from the nearest building carried (units; NaN: not asked yet), for <see cref="Built"/>.
    /// </summary>
    readonly float[] _gap;

    DeckFloor(World world, Vehicle v, DeckDefinition deck, int cargo)
    {
        (_definition, _cargo) = (v.Definition, cargo);
        var (min, max) = deck.Bounds();

        _origin = min;
        _width = Math.Max(1, (int)MathF.Ceiling((max.X - min.X) / Cell));
        _length = Math.Max(1, (int)MathF.Ceiling((max.Y - min.Y) / Cell));
        _squares = _width * _length;
        var floors = new List<float>[_squares];
        for (int i = 0; i < _squares; i++) floors[i] = deck.FloorsAt(Square(i));

        _layers = Math.Max(1, floors.Max(f => f.Count));
        _free = new bool[_squares * _layers];
        _floor = new float[_free.Length];
        _step = deck.Step;
        _sites = Sites(world, v, out _pending);
        _gap = new float[_free.Length];
        Array.Fill(_gap, float.NaN);
        // Every floor before any is asked whether it is free: that reads the floors over and under it too (Built).
        for (int i = 0; i < _floor.Length; i++)
        {
            var list = floors[i % _squares];
            int layer = i / _squares;
            _floor[i] = layer < list.Count ? list[layer] : list.Count == 0 && layer == 0 ? deck.Height : float.NaN;
        }

        for (int i = 0; i < _free.Length; i++)
        {
            var (at, list) = (Square(i % _squares), floors[i % _squares]);
            int layer = i / _squares;
            _free[i] = layer < list.Count && OnDeck(deck, at, _floor[i]) && !Overhead(deck, at, _floor[i]) && !InBox(v.Definition, _floor[i], at)
                && !Built(at, _floor[i]);
        }
    }

    /// <summary>
    /// Whether the point (x, z) of the vehicle's space at the floor's <paramref name="height"/> lies within <see cref="Margin"/> of a building
    /// it carries. Read from its cell's distance where that settles it: it changes by no more than the point is off the cell's middle. One plan
    /// over a deck asks for it 100,000 times and more (<see cref="DeckWays"/>), and asked of every building each it took 0.1 s.
    /// </summary>
    public bool Built(Vector2 at, float height)
    {
        if (_sites.Count == 0) return false;
        var point = new Vector3(at.X, height, at.Y);
        if (CellAt(point) is not int cell || float.IsNaN(_floor[cell])) return Gap(at, height) < Margin;

        var middle = Middle(cell);
        if (float.IsNaN(_gap[cell])) _gap[cell] = Gap(new Vector2(middle.X, middle.Z), middle.Y);
        float off = Vector3.Distance(point, middle);
        if (_gap[cell] - off >= Margin) return false;

        return _gap[cell] + off < Margin || Gap(at, height) < Margin;
    }

    /// <summary>
    /// How far the point (x, z) at the floor's <paramref name="height"/> is from the nearest building carried (units; 0 on one).
    /// </summary>
    float Gap(Vector2 at, float height)
    {
        float least = float.MaxValue;
        foreach (var site in _sites) least = MathF.Min(least, site.From(at, height));
        return least;
    }

    #region Making

    /// <summary>
    /// <paramref name="v"/>'s floor as its deck and cargo are now: the one it has, or a new one when its definition or its cargo changed, or
    /// when a building's footprint was not known yet (asked again now and then).
    /// </summary>
    public static DeckFloor Of(World world, Vehicle v, DeckDefinition deck)
    {
        int cargo = v.Cargo.Count;
        foreach (string id in v.Cargo) cargo = HashCode.Combine(cargo, id);

        if (v.Floor is { } floor && floor._definition == v.Definition && floor._cargo == cargo && !(floor._pending && world.Tick % RetryTicks == 0))
            return floor;

        return v.Floor = new DeckFloor(world, v, deck, cargo);
    }

    /// <summary>
    /// A carried building as the floor has it: the engine's site, asked for its footprint where it stands in the world.
    /// </summary>
    readonly record struct Site(Construction.BuildSite Building, Meitou.Simulation.Carriers.CarriedSite Mount, Func<Construction.BuildSite, Vector2, float?> Gap)
    {
        /// <summary>
        /// How far the point (x, z) of the vehicle's space at the deck's <paramref name="height"/> is from the building's footprint (units; 0 on
        /// it). The point goes by the building's own place, so it does not matter where the vehicle is.
        /// </summary>
        public float From(Vector2 at, float height)
        {
            var own = Vector3.Transform(new Vector3(at.X, height, at.Y) - Mount.Local, Quaternion.Conjugate(Mount.Turn));
            var world = Building.Position + Vector3.Transform(own, Building.Rotation);
            return Gap(Building, new Vector2(world.X, world.Z)) ?? float.MaxValue;
        }
    }

    /// <summary>
    /// The buildings <paramref name="v"/> carries whose footprints the host knows; <paramref name="pending"/> when one's is not known yet.
    /// </summary>
    static List<Site> Sites(World world, Vehicle v, out bool pending)
    {
        var sites = new List<Site>();
        pending = false;
        if (world.SystemOf<Construction.ConstructionSystem>()?.Settings.EdgeGap is not { } gap) return sites;

        foreach (string id in v.Cargo)
        {
            if (world.Buildings.Find(id) is not { Carried: { } mount, Destroyed: false } site) continue;

            if (gap(site, new Vector2(site.Position.X, site.Position.Z)) is null) pending = true;
            else sites.Add(new Site(site, mount, gap));
        }

        return sites;
    }

    /// <summary>
    /// Whether (x, z) is on the deck with <see cref="Margin"/> to its edge: in its rectangle, or in a pocket reached from the rectangle's side; on
    /// a deck with levels, wherever the floor reaches <see cref="Margin"/> round it within the deck's step (no nearer an edge or a drop).
    /// </summary>
    static bool OnDeck(DeckDefinition deck, Vector2 at, float floor)
    {
        if (deck.Levels.Count > 0) return WithinStep(deck, at, floor);
        if (Inside(deck.Min, deck.Max, at)) return true;

        foreach (var pocket in deck.Pockets)
        {
            int side = deck.SideOf(pocket);
            var min = side > 0 ? pocket.Min with { X = pocket.Min.X - 2 * Margin } : pocket.Min;
            var max = side < 0 ? pocket.Max with { X = pocket.Max.X + 2 * Margin } : pocket.Max;
            if (Inside(min, max, at)) return true;
        }

        return false;
    }

    /// <summary>
    /// Whether the floor at <paramref name="here"/> over (x, z) goes on at <see cref="Margin"/> from it every way, all within the deck's step of it.
    /// </summary>
    static bool WithinStep(DeckDefinition deck, Vector2 at, float here)
    {
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (deck.FloorAt(at + new Vector2(dx, dz) * Margin, here) is not { } there || MathF.Abs(there - here) > deck.Step) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether a hollow level's floor over (x, z) hangs lower than <see cref="Headroom"/> over the floor at <paramref name="floor"/> (one more than
    /// the deck's step over it: a slope that starts there is walked onto).
    /// </summary>
    static bool Overhead(DeckDefinition deck, Vector2 at, float floor)
    {
        foreach (var level in deck.Levels)
        {
            if (!level.Hollow || !level.Contains(at)) continue;

            float top = level.HeightAt(at.Y);
            if (top > floor + deck.Step && top - level.Thickness < floor + Headroom) return true;
        }

        return false;
    }

    static bool Inside(Vector2 min, Vector2 max, Vector2 at) =>
        at.X >= min.X + Margin && at.X <= max.X - Margin && at.Y >= min.Y + Margin && at.Y <= max.Y - Margin;

    /// <summary>
    /// Whether (x, z) is within <see cref="Margin"/> of a body box standing on the deck's floor there (<paramref name="floor"/>).
    /// </summary>
    static bool InBox(VehicleDefinition d, float floor, Vector2 at)
    {
        foreach (var box in d.Boxes)
        {
            var half = box.Size / 2 + new Vector3(Margin);
            if (MathF.Abs(box.Centre.Y - floor) <= half.Y && MathF.Abs(at.X - box.Centre.X) < half.X && MathF.Abs(at.Y - box.Centre.Z) < half.Z)
                return true;
        }

        return false;
    }

    #endregion

    #region Walking

    /// <summary>
    /// Whether one may stand at <paramref name="at"/> (the vehicle's space; its height picks the floor).
    /// </summary>
    public bool Free(Vector3 at) => CellAt(at) is int cell && _free[cell];

    /// <summary>
    /// The free place nearest <paramref name="at"/>: itself when one may stand there, else the middle of the nearest free cell on its floor
    /// (itself on a deck with none).
    /// </summary>
    public Vector3 Near(Vector3 at) => Free(at) || Nearest(at) is not int cell ? at : Middle(cell);

    /// <summary>
    /// Where one at <paramref name="from"/> walks now on its way to <paramref name="goal"/>: straight at the goal when nothing stands between,
    /// else at the farthest cell of the way round it sees; out of what it stands in first, and into what the goal lies in last (a seat, a bed,
    /// a turret's place). Null when no way leads there.
    /// </summary>
    public Vector3? Toward(Vector3 from, Vector3 goal)
    {
        if (Nearest(from) is not int at || Nearest(goal) is not int end) return goal;
        if (at == end) return goal;
        if (!Free(from)) return Middle(at);
        if (Clear(from, goal)) return goal;

        int[] way = Way(end);
        if (way[at] == NoWay) return null;

        int next = Down(way, at);
        var toward = Middle(next);
        for (int k = 1; k < Ahead && next != end; k++)
        {
            next = Down(way, next);
            if (!Clear(from, Middle(next))) break;

            toward = Middle(next);
        }

        return toward;
    }

    /// <summary>
    /// The neighbour of <paramref name="cell"/> nearest the way's goal (the first of equals; itself at the goal).
    /// </summary>
    int Down(int[] way, int cell)
    {
        int best = cell;
        foreach (var (next, _) in Steps(cell))
            if (way[next] < way[best]) best = next;

        return best;
    }

    /// <summary>
    /// Every cell's cost to <paramref name="goal"/> over the free cells (<see cref="NoWay"/> where none leads), kept for later walkers.
    /// </summary>
    int[] Way(int goal)
    {
        if (_ways.TryGetValue(goal, out int[]? known)) return known;
        if (_ways.Count >= MostWays) _ways.Clear();

        int[] way = new int[_free.Length];
        Array.Fill(way, NoWay);
        way[goal] = 0;
        var open = new PriorityQueue<int, int>();
        open.Enqueue(goal, 0);
        while (open.TryDequeue(out int cell, out int cost))
        {
            if (cost > way[cell]) continue;

            foreach (var (next, step) in Steps(cell))
            {
                if (cost + step >= way[next]) continue;

                way[next] = cost + step;
                open.Enqueue(next, cost + step);
            }
        }

        return _ways[goal] = way;
    }

    /// <summary>
    /// The free cells next to <paramref name="cell"/> (a diagonal one only with both squares beside it free there), on a floor within the deck's
    /// step of its own, and each step's cost.
    /// </summary>
    IEnumerable<(int Cell, int Cost)> Steps(int cell)
    {
        int square = cell % _squares, x = square % _width, z = square / _width;
        float floor = _floor[cell];
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0) continue;
                if (dx != 0 && dz != 0 && (!FreeAt(x + dx, z, floor).Any() || !FreeAt(x, z + dz, floor).Any())) continue;

                foreach (int next in FreeAt(x + dx, z + dz, floor)) yield return (next, dx != 0 && dz != 0 ? Diagonal : Straight);
            }
        }
    }

    /// <summary>
    /// Whether the straight line from <paramref name="from"/> to <paramref name="to"/> stays on free cells, each within the deck's step of the
    /// last, and ends on the goal's floor.
    /// </summary>
    bool Clear(Vector3 from, Vector3 to)
    {
        var (a, b) = (new Vector2(from.X, from.Z), new Vector2(to.X, to.Z));
        int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(a, b) / (Cell / 2)));
        float last = from.Y;
        int? cell = null;
        for (int k = 0; k <= steps; k++)
        {
            var at = Vector2.Lerp(a, b, (float)k / steps);
            cell = CellAt(new Vector3(at.X, last, at.Y));
            if (cell is not int c || !_free[c] || MathF.Abs(_floor[c] - last) > _step) return false;

            last = _floor[c];
        }

        return cell == CellAt(to);
    }

    /// <summary>
    /// The free cell at <paramref name="at"/>, else the nearest free one (by the floors' heights too); null on a deck with none.
    /// </summary>
    int? Nearest(Vector3 at)
    {
        if (CellAt(at) is int own && _free[own]) return own;

        int? best = null;
        float least = float.MaxValue;
        for (int i = 0; i < _free.Length; i++)
        {
            if (!_free[i] || Vector3.DistanceSquared(Middle(i), at) is var d && d >= least) continue;

            (best, least) = (i, d);
        }

        return best;
    }

    /// <summary>
    /// The free cells over the square (x, z) whose floors are within the deck's step of <paramref name="floor"/> (where a slope leaves a floor, both).
    /// </summary>
    IEnumerable<int> FreeAt(int x, int z, float floor)
    {
        if (x < 0 || z < 0 || x >= _width || z >= _length) yield break;

        for (int layer = 0; layer < _layers; layer++)
        {
            int cell = layer * _squares + z * _width + x;
            if (_free[cell] && MathF.Abs(_floor[cell] - floor) <= _step) yield return cell;
        }
    }

    /// <summary>
    /// The cell holding <paramref name="at"/>: over its square, the free floor within the deck's step of its height nearest it (where a slope
    /// meets a floor, the one it can stand on), else the highest floor no more than the step over it, else the lowest (as
    /// <see cref="DeckDefinition.FloorAt(Vector2, float)"/>); null off the grid.
    /// </summary>
    int? CellAt(Vector3 at)
    {
        int x = (int)MathF.Floor((at.X - _origin.X) / Cell), z = (int)MathF.Floor((at.Z - _origin.Y) / Cell);
        if (x < 0 || z < 0 || x >= _width || z >= _length) return null;

        int square = z * _width + x;
        int? free = null;
        foreach (int cell in FreeAt(x, z, at.Y))
            if (free is not int f || MathF.Abs(_floor[cell] - at.Y) < MathF.Abs(_floor[f] - at.Y)) free = cell;
        if (free is int found) return found;

        int? best = null, lowest = null;
        for (int layer = 0; layer < _layers; layer++)
        {
            int cell = layer * _squares + square;
            float floor = _floor[cell];
            if (float.IsNaN(floor)) continue;
            if (floor <= at.Y + _step && (best is not int b || floor > _floor[b])) best = cell;
            if (lowest is not int l || floor < _floor[l]) lowest = cell;
        }

        return best ?? lowest ?? square;
    }

    /// <summary>
    /// The middle of a square of the grid (x, z).
    /// </summary>
    Vector2 Square(int square) => _origin + new Vector2(square % _width + 0.5f, square / _width + 0.5f) * Cell;

    /// <summary>
    /// The middle of a cell on its floor.
    /// </summary>
    Vector3 Middle(int cell)
    {
        var at = Square(cell % _squares);
        return new Vector3(at.X, float.IsNaN(_floor[cell]) ? 0 : _floor[cell], at.Y);
    }

    #endregion
}
