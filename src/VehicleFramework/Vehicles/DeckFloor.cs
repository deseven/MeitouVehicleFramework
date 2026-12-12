using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A closed deck's floor as its passengers walk it: a grid of the vehicle's x and z over the deck and its pockets, a cell free where one may
/// stand (on the deck, clear of the body boxes standing on it and of the buildings it carries), and the ways round what stands on it. Derived from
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

    readonly VehicleDefinition _definition;
    readonly int _cargo;
    readonly bool _pending;
    readonly Vector2 _origin;
    readonly int _width, _length;
    readonly bool[] _free;
    readonly Dictionary<int, int[]> _ways = [];

    DeckFloor(World world, Vehicle v, DeckDefinition deck, int cargo)
    {
        (_definition, _cargo) = (v.Definition, cargo);
        var min = deck.Min;
        var max = deck.Max;
        foreach (var p in deck.Pockets) (min, max) = (Vector2.Min(min, p.Min), Vector2.Max(max, p.Max));

        _origin = min;
        _width = Math.Max(1, (int)MathF.Ceiling((max.X - min.X) / Cell));
        _length = Math.Max(1, (int)MathF.Ceiling((max.Y - min.Y) / Cell));
        _free = new bool[_width * _length];
        var sites = Sites(world, v, out _pending);
        for (int i = 0; i < _free.Length; i++)
            _free[i] = OnDeck(deck, Middle(i)) && !InBox(v.Definition, deck, Middle(i)) && !sites.Any(s => s.Holds(Middle(i), deck.Height));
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
        /// Whether the point (x, z) of the vehicle's space at the deck's <paramref name="height"/> lies within <see cref="Margin"/> of the
        /// building's footprint. The point goes by the building's own place, so it does not matter where the vehicle is.
        /// </summary>
        public bool Holds(Vector2 at, float height)
        {
            var own = Vector3.Transform(new Vector3(at.X, height, at.Y) - Mount.Local, Quaternion.Conjugate(Mount.Turn));
            var world = Building.Position + Vector3.Transform(own, Building.Rotation);
            return Gap(Building, new Vector2(world.X, world.Z)) is { } gap && gap < Margin;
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
    /// Whether (x, z) is on the deck with <see cref="Margin"/> to its edge: in its rectangle, or in a pocket reached from the rectangle's side.
    /// </summary>
    static bool OnDeck(DeckDefinition deck, Vector2 at)
    {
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

    static bool Inside(Vector2 min, Vector2 max, Vector2 at) =>
        at.X >= min.X + Margin && at.X <= max.X - Margin && at.Y >= min.Y + Margin && at.Y <= max.Y - Margin;

    /// <summary>
    /// Whether (x, z) is within <see cref="Margin"/> of a body box standing on the deck.
    /// </summary>
    static bool InBox(VehicleDefinition d, DeckDefinition deck, Vector2 at)
    {
        foreach (var box in d.Boxes)
        {
            var half = box.Size / 2 + new Vector3(Margin);
            if (MathF.Abs(box.Centre.Y - deck.Height) <= half.Y && MathF.Abs(at.X - box.Centre.X) < half.X && MathF.Abs(at.Y - box.Centre.Z) < half.Z)
                return true;
        }

        return false;
    }

    #endregion

    #region Walking

    /// <summary>
    /// Whether one may stand at (x, z).
    /// </summary>
    public bool Free(Vector2 at) => CellAt(at) is int cell && _free[cell];

    /// <summary>
    /// The free place nearest (x, z): itself when one may stand there, else the middle of the nearest free cell (itself on a deck with none).
    /// </summary>
    public Vector2 Near(Vector2 at) => Free(at) || Nearest(at) is not int cell ? at : Middle(cell);

    /// <summary>
    /// Where one at <paramref name="from"/> walks now on its way to <paramref name="goal"/>: straight at the goal when nothing stands between,
    /// else at the farthest cell of the way round it sees; out of what it stands in first, and into what the goal lies in last (a seat, a bed,
    /// a turret's place). Null when no way leads there.
    /// </summary>
    public Vector2? Toward(Vector2 from, Vector2 goal)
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
    /// Each free cell's distance to <paramref name="goal"/> over free cells, kept per goal.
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
    /// The free cells one step from <paramref name="cell"/> with the step's cost: the four beside it and the diagonals whose both sides are free
    /// (no corner is cut).
    /// </summary>
    IEnumerable<(int Cell, int Cost)> Steps(int cell)
    {
        int x = cell % _width, z = cell / _width;
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0 || !IsFree(x + dx, z + dz)) continue;
                if (dx != 0 && dz != 0 && !(IsFree(x + dx, z) && IsFree(x, z + dz))) continue;

                yield return ((z + dz) * _width + x + dx, dx != 0 && dz != 0 ? Diagonal : Straight);
            }
        }
    }

    /// <summary>
    /// Whether the straight line between two points crosses free cells only.
    /// </summary>
    bool Clear(Vector2 from, Vector2 to)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(from, to) / (Cell / 2)));
        for (int k = 0; k <= steps; k++)
            if (!Free(Vector2.Lerp(from, to, (float)k / steps))) return false;

        return true;
    }

    /// <summary>
    /// The free cell nearest (x, z) by its middle (the first of equals), or null on a deck with none.
    /// </summary>
    int? Nearest(Vector2 at)
    {
        if (CellAt(at) is int own && _free[own]) return own;

        int? best = null;
        float least = float.MaxValue;
        for (int i = 0; i < _free.Length; i++)
        {
            if (!_free[i] || Vector2.DistanceSquared(Middle(i), at) is var d && d >= least) continue;

            (best, least) = (i, d);
        }

        return best;
    }

    bool IsFree(int x, int z) => x >= 0 && z >= 0 && x < _width && z < _length && _free[z * _width + x];

    int? CellAt(Vector2 at)
    {
        int x = (int)MathF.Floor((at.X - _origin.X) / Cell), z = (int)MathF.Floor((at.Y - _origin.Y) / Cell);
        return x >= 0 && z >= 0 && x < _width && z < _length ? z * _width + x : null;
    }

    Vector2 Middle(int cell) => _origin + new Vector2(cell % _width + 0.5f, cell / _width + 0.5f) * Cell;

    #endregion
}
