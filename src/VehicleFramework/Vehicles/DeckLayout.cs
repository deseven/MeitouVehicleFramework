using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A rectangle of a vehicle's space in x and z (<see cref="X0"/> to <see cref="X1"/>, <see cref="Z0"/> to <see cref="Z1"/>): the shapes the
/// levels of a deck are cut into (<see cref="StairsShape"/>, <see cref="DeckWalkMap"/>, <see cref="VehicleDeckNav"/>).
/// </summary>
internal readonly record struct Rect(float X0, float Z0, float X1, float Z1)
{
    public static Rect Of(DeckArea area) => new(area.Min.X, area.Min.Y, area.Max.X, area.Max.Y);

    public bool Empty => !(X1 > X0 && Z1 > Z0);

    /// <summary>
    /// Whether it and <paramref name="other"/> share some area (touching edges do not).
    /// </summary>
    public bool Overlaps(Rect other) => X0 < other.X1 && other.X0 < X1 && Z0 < other.Z1 && other.Z0 < Z1;

    /// <summary>
    /// Whether (x, z) lies inside it, off its edges.
    /// </summary>
    public bool Inside(float x, float z) => x > X0 && x < X1 && z > Z0 && z < Z1;

    /// <summary>
    /// The nearest point to (x, z) in it.
    /// </summary>
    public Vector2 Clamp(Vector2 at) => new(Math.Clamp(at.X, X0, X1), Math.Clamp(at.Y, Z0, Z1));

    /// <summary>
    /// It grown by <paramref name="by"/> on every side but <paramref name="open"/> (<see cref="Side"/>).
    /// </summary>
    public Rect Grow(float by, Side open = Side.None) => new(
        X0 - (open == Side.X0 ? 0 : by), Z0 - (open == Side.Z0 ? 0 : by), X1 + (open == Side.X1 ? 0 : by), Z1 + (open == Side.Z1 ? 0 : by));

    /// <summary>
    /// The pieces of it outside <paramref name="hole"/> (itself when they do not overlap): the full-length strips either side in x, then the
    /// rest either side in z.
    /// </summary>
    public IEnumerable<Rect> Less(Rect hole)
    {
        if (!Overlaps(hole))
        {
            yield return this;
            yield break;
        }

        float x0 = MathF.Max(X0, hole.X0), x1 = MathF.Min(X1, hole.X1);
        foreach (var piece in new Rect[] { new(X0, Z0, x0, Z1), new(x1, Z0, X1, Z1), new(x0, Z0, x1, hole.Z0), new(x0, hole.Z1, x1, Z1) })
            if (!piece.Empty) yield return piece;
    }

    /// <summary>
    /// Whether <paramref name="areas"/> cover it whole (each piece of it between their edges has its middle on one of them).
    /// </summary>
    public bool CoveredBy(IReadOnlyList<DeckArea> areas)
    {
        if (Empty) return false;

        var xs = Edges(areas, true, X0, X1);
        var zs = Edges(areas, false, Z0, Z1);
        for (int j = 0; j + 1 < zs.Count; j++)
            for (int i = 0; i + 1 < xs.Count; i++)
                if (!Holds(areas, (xs[i] + xs[i + 1]) / 2, (zs[j] + zs[j + 1]) / 2)) return false;

        return true;
    }

    /// <summary>
    /// The edges of <paramref name="areas"/> along x (or z) between <paramref name="from"/> and <paramref name="to"/>, with those two, in order.
    /// </summary>
    static List<float> Edges(IReadOnlyList<DeckArea> areas, bool x, float from, float to)
    {
        var edges = new SortedSet<float> { from, to };
        foreach (var a in areas)
            foreach (float e in (ReadOnlySpan<float>)[x ? a.Min.X : a.Min.Y, x ? a.Max.X : a.Max.Y])
                if (e > from && e < to) edges.Add(e);

        return [.. edges];
    }

    internal static bool Holds(IReadOnlyList<DeckArea> areas, float x, float z)
    {
        foreach (var a in areas)
            if (a.Holds(new Vector2(x, z))) return true;

        return false;
    }
}

/// <summary>
/// A side of a <see cref="Rect"/>.
/// </summary>
internal enum Side { None, X0, X1, Z0, Z1 }

/// <summary>
/// The shape of stairs (<see cref="DeckStairs"/>) in the vehicle's space: a straight slope along x or z from the middle of its foot to the middle
/// of its head, <see cref="Half"/> either side of that line. Distances "along" are from its foot toward its head, in plan.
/// </summary>
/// <param name="AlongX">Whether it runs along x (else along z).</param>
/// <param name="Sign">1 when it climbs toward greater x (or z), -1 toward less.</param>
/// <param name="Start">Its foot's x (or z).</param>
/// <param name="Middle">Its middle line's z (or x).</param>
/// <param name="Half">Half its width.</param>
/// <param name="Run">Its length in plan.</param>
/// <param name="Lower">Its lower level's height.</param>
/// <param name="Upper">Its upper level's height.</param>
internal readonly record struct StairsShape(bool AlongX, float Sign, float Start, float Middle, float Half, float Run, float Lower, float Upper)
{
    /// <summary>
    /// The shape of <paramref name="stairs"/> on <paramref name="deck"/>, or null when its ends do not lie apart along x or along z.
    /// </summary>
    public static StairsShape? Of(DeckDefinition deck, DeckStairs stairs)
    {
        float lower = deck.HeightOf(stairs.Lower) ?? deck.Height, upper = deck.HeightOf(stairs.Upper) ?? deck.Height;
        var (b, t) = (stairs.Bottom, stairs.Top);
        float half = stairs.Width / 2;
        if (b.X == t.X && b.Y != t.Y) return new(false, MathF.Sign(t.Y - b.Y), b.Y, b.X, half, MathF.Abs(t.Y - b.Y), lower, upper);
        if (b.Y == t.Y && b.X != t.X) return new(true, MathF.Sign(t.X - b.X), b.X, b.Y, half, MathF.Abs(t.X - b.X), lower, upper);

        return null;
    }

    public float Rise => Upper - Lower;

    /// <summary>
    /// Its length along the slope.
    /// </summary>
    public float Length => MathF.Sqrt(Run * Run + Rise * Rise);

    /// <summary>
    /// The way it climbs, in plan (a unit vector of x and z).
    /// </summary>
    public Vector2 Direction => AlongX ? new(Sign, 0) : new(0, Sign);

    /// <summary>
    /// How far along it (x, z) lies from its foot, and how far to the side of its middle line.
    /// </summary>
    public (float Along, float Side) Measure(Vector2 at) =>
        AlongX ? ((at.X - Start) * Sign, at.Y - Middle) : ((at.Y - Start) * Sign, at.X - Middle);

    /// <summary>
    /// The height of its slope <paramref name="along"/> from its foot (its levels' heights beyond its ends).
    /// </summary>
    public float SurfaceAt(float along) => Lower + Rise * Math.Clamp(along / Run, 0, 1);

    /// <summary>
    /// The point of plan <paramref name="along"/> from its foot and <paramref name="side"/> off its middle line.
    /// </summary>
    public Vector2 At(float along, float side) => AlongX ? new(Start + Sign * along, Middle + side) : new(Middle + side, Start + Sign * along);

    /// <summary>
    /// The rectangle from <paramref name="from"/> to <paramref name="to"/> along it, <paramref name="half"/> either side of its middle line.
    /// </summary>
    public Rect Span(float from, float to, float half)
    {
        float a = Start + Sign * from, b = Start + Sign * to;
        float lo = MathF.Min(a, b), hi = MathF.Max(a, b);
        return AlongX ? new(lo, Middle - half, hi, Middle + half) : new(Middle - half, lo, Middle + half, hi);
    }

    /// <summary>
    /// The side of a <see cref="Span"/> that lies at its <paramref name="end"/> along it: the near end (toward the foot) or the far one.
    /// </summary>
    public Side SideAt(bool far) =>
        AlongX ? (Sign > 0 == far ? Side.X1 : Side.X0) : (Sign > 0 == far ? Side.Z1 : Side.Z0);

    /// <summary>
    /// How far along the upper level's floor still has the headroom over the slope under it: the stairwell is open from there to the head.
    /// </summary>
    public float Opening => Rise > 0 ? MathF.Max(0, (Rise - DeckDefinition.FloorThickness - SlopeHeadroom) * Run / Rise) : 0;

    /// <summary>
    /// The headroom kept over the slope (units): <see cref="DeckDefinition.Headroom"/> and what the slope rises across one of the navmesh's cells
    /// (<see cref="DeckDefinition.NavCellDiagonal"/>).
    /// </summary>
    public float SlopeHeadroom => DeckDefinition.Headroom + (Run > 0 ? DeckDefinition.NavCellDiagonal * Rise / Run : 0);

    /// <summary>
    /// How far along the underside of the stairs is too low to walk under on the lower level (its slab's thickness taken upright).
    /// </summary>
    public float UnderEnd => Rise > 0 ? MathF.Min(Run, (SlopeHeadroom + DeckDefinition.FloorThickness * Length / Run) * Run / Rise) : Run;

    /// <summary>
    /// The stairs with their rails, on the lower level.
    /// </summary>
    public Rect Footprint => Span(0, Run, Half + DeckDefinition.RailThickness);

    /// <summary>
    /// The stairwell: the opening in the upper level's floor over the slope.
    /// </summary>
    public Rect Hole => Span(Opening, Run, Half);

    /// <summary>
    /// The clear landings before the foot (on the lower level) and beyond the head (on the upper one).
    /// </summary>
    public Rect LowerLanding => Span(-DeckDefinition.StairsLanding, 0, Half);
    public Rect UpperLanding => Span(Run, Run + DeckDefinition.StairsLanding, Half);
}

/// <summary>
/// What stairs take out of a level for those walking on it (<see cref="DeckWalkMap"/>): on its lower level the room under the stairs too low to
/// walk under, rails included, entered only at the foot; on its upper level the stairwell with its fence, entered only at the head. A walker's
/// footprint keeps clear of it but on its <see cref="Open"/> side, where it steps on.
/// </summary>
internal readonly record struct DeckCut(Rect Box, Side Open)
{
    /// <summary>
    /// The cuts of every stairs of <paramref name="deck"/> on level <paramref name="level"/>, in the stairs' order.
    /// </summary>
    public static List<DeckCut> On(DeckDefinition deck, int level)
    {
        var cuts = new List<DeckCut>();
        foreach (var stairs in deck.Stairs)
        {
            if (StairsShape.Of(deck, stairs) is not { } shape) continue;

            const float Rail = DeckDefinition.RailThickness;
            if (stairs.Lower == level) cuts.Add(new(shape.Span(0, shape.UnderEnd, shape.Half + Rail), shape.SideAt(far: false)));
            if (stairs.Upper == level) cuts.Add(new(shape.Span(shape.Opening - Rail, shape.Run, shape.Half + Rail), shape.SideAt(far: true)));
        }

        return cuts;
    }

    /// <summary>
    /// The landings of the stairs of <paramref name="deck"/> that lie on level <paramref name="level"/>.
    /// </summary>
    public static IEnumerable<Rect> Landings(DeckDefinition deck, int level)
    {
        foreach (var stairs in deck.Stairs)
        {
            if (StairsShape.Of(deck, stairs) is not { } shape) continue;

            if (stairs.Lower == level) yield return shape.LowerLanding;
            if (stairs.Upper == level) yield return shape.UpperLanding;
        }
    }
}

/// <summary>
/// Where the middle of a walker of one footprint radius may stand on one level of a deck of several levels, as a grid of cells each wholly free
/// or not: within the level's areas less the radius, out of the stairs' cuts (<see cref="DeckCut"/>) and of the body boxes standing on the level,
/// each grown by the radius (as a square, as the main deck keeps walkers out of body boxes). Its ways (<see cref="Route"/>) are the shortest over
/// the cells, pulled tight; a closed deck's passengers follow them (<see cref="VehicleDecks"/>). Made when a way is asked, not every tick.
/// </summary>
internal sealed class DeckWalkMap
{
    readonly float[] _xs, _zs;
    readonly bool[] _free;

    DeckWalkMap(float[] xs, float[] zs, bool[] free) => (_xs, _zs, _free) = (xs, zs, free);

    int Columns => _xs.Length - 1;

    /// <summary>
    /// The map of level <paramref name="level"/> of <paramref name="deck"/> for a walker of footprint radius <paramref name="radius"/>, with the
    /// vehicle's <paramref name="boxes"/>.
    /// </summary>
    public static DeckWalkMap Of(DeckDefinition deck, int level, IReadOnlyList<BodyBox> boxes, float radius)
    {
        float height = deck.HeightOf(level) ?? deck.Height;
        var areas = Closed(deck.AreasOf(level));
        var blocked = DeckCut.On(deck, level).Select(c => c.Box.Grow(radius, c.Open)).ToList();
        foreach (var b in boxes)
            if (MathF.Abs(b.Centre.Y - height) <= b.Size.Y / 2 + radius)
                blocked.Add(new Rect(b.Centre.X - b.Size.X / 2, b.Centre.Z - b.Size.Z / 2, b.Centre.X + b.Size.X / 2, b.Centre.Z + b.Size.Z / 2).Grow(radius));

        var xs = new SortedSet<float>();
        var zs = new SortedSet<float>();
        foreach (var a in areas)
        {
            foreach (float e in (ReadOnlySpan<float>)[a.Min.X, a.Max.X]) xs.UnionWith([e - radius, e, e + radius]);
            foreach (float e in (ReadOnlySpan<float>)[a.Min.Y, a.Max.Y]) zs.UnionWith([e - radius, e, e + radius]);
        }
        foreach (var r in blocked)
        {
            xs.UnionWith([r.X0, r.X1]);
            zs.UnionWith([r.Z0, r.Z1]);
        }

        float[] gx = [.. xs], gz = [.. zs];
        float[] rawX = [.. areas.SelectMany(a => new[] { a.Min.X, a.Max.X }).Distinct().Order()];
        float[] rawZ = [.. areas.SelectMany(a => new[] { a.Min.Y, a.Max.Y }).Distinct().Order()];
        var free = new bool[Math.Max(0, gx.Length - 1) * Math.Max(0, gz.Length - 1)];
        for (int j = 0; j + 1 < gz.Length; j++)
        {
            for (int i = 0; i + 1 < gx.Length; i++)
            {
                float cx = (gx[i] + gx[i + 1]) / 2, cz = (gz[j] + gz[j + 1]) / 2;
                free[j * (gx.Length - 1) + i] = Covered(areas, rawX, rawZ, cx, cz, radius) && !blocked.Any(r => r.Inside(cx, cz));
            }
        }

        return new DeckWalkMap(gx, gz, free);
    }

    /// <summary>
    /// <paramref name="areas"/> with the gaps between them that validation counts as touching (<see cref="DeckArea.Touch"/>) closed: each side
    /// facing another area across such a gap reaches the gap's middle (one floor to walk; the outer sides stay).
    /// </summary>
    static List<DeckArea> Closed(IReadOnlyList<DeckArea> areas)
    {
        var closed = new List<DeckArea>(areas.Count);
        foreach (var a in areas)
        {
            var (min, max) = (a.Min, a.Max);
            foreach (var o in areas)
            {
                bool acrossZ = o.Min.Y < a.Max.Y && a.Min.Y < o.Max.Y, acrossX = o.Min.X < a.Max.X && a.Min.X < o.Max.X;
                if (acrossZ && o.Min.X > a.Max.X && o.Min.X - a.Max.X <= DeckArea.Touch) max.X = MathF.Max(max.X, (a.Max.X + o.Min.X) / 2);
                if (acrossZ && o.Max.X < a.Min.X && a.Min.X - o.Max.X <= DeckArea.Touch) min.X = MathF.Min(min.X, (a.Min.X + o.Max.X) / 2);
                if (acrossX && o.Min.Y > a.Max.Y && o.Min.Y - a.Max.Y <= DeckArea.Touch) max.Y = MathF.Max(max.Y, (a.Max.Y + o.Min.Y) / 2);
                if (acrossX && o.Max.Y < a.Min.Y && a.Min.Y - o.Max.Y <= DeckArea.Touch) min.Y = MathF.Min(min.Y, (a.Min.Y + o.Max.Y) / 2);
            }

            closed.Add(new DeckArea(min, max));
        }

        return closed;
    }

    /// <summary>
    /// Whether the square of half side <paramref name="radius"/> round (x, z) lies on <paramref name="areas"/> (whose edges are
    /// <paramref name="rawX"/> and <paramref name="rawZ"/>): each piece of the areas' grid it reaches into is on one of them.
    /// </summary>
    static bool Covered(List<DeckArea> areas, float[] rawX, float[] rawZ, float x, float z, float radius)
    {
        if (rawX.Length == 0 || x - radius < rawX[0] || x + radius > rawX[^1] || z - radius < rawZ[0] || z + radius > rawZ[^1]) return false;
        if (radius <= 0) return Rect.Holds(areas, x, z);

        for (int j = 0; j + 1 < rawZ.Length; j++)
        {
            if (!(rawZ[j + 1] > z - radius && rawZ[j] < z + radius)) continue;
            for (int i = 0; i + 1 < rawX.Length; i++)
                if (rawX[i + 1] > x - radius && rawX[i] < x + radius && !Rect.Holds(areas, (rawX[i] + rawX[i + 1]) / 2, (rawZ[j] + rawZ[j + 1]) / 2))
                    return false;
        }

        return true;
    }

    Rect Cell(int k) => new(_xs[k % Columns], _zs[k / Columns], _xs[k % Columns + 1], _zs[k / Columns + 1]);

    Vector2 Middle(int k)
    {
        var c = Cell(k);
        return new((c.X0 + c.X1) / 2, (c.Z0 + c.Z1) / 2);
    }

    /// <summary>
    /// The free cell nearest (x, z) (the first in the grid's order of those as near), or -1 for none.
    /// </summary>
    int NearestCell(Vector2 at)
    {
        int best = -1;
        float nearest = float.MaxValue;
        for (int k = 0; k < _free.Length; k++)
        {
            if (!_free[k]) continue;

            float off = Vector2.DistanceSquared(Cell(k).Clamp(at), at);
            if (off < nearest) (best, nearest) = (k, off);
        }

        return best;
    }

    /// <summary>
    /// The nearest point to (x, z) where the walker may stand (itself when it may; unchanged when the level has no room at all).
    /// </summary>
    public Vector2 Nearest(Vector2 at) => NearestCell(at) is var k and >= 0 ? Cell(k).Clamp(at) : at;

    /// <summary>
    /// Whether every free cell is reached from every other (the level makes one floor for the walker).
    /// </summary>
    public bool Joined()
    {
        int start = Array.IndexOf(_free, true);
        if (start < 0) return false;

        var reached = new bool[_free.Length];
        var queue = new Queue<int>([start]);
        reached[start] = true;
        int count = 1;
        while (queue.TryDequeue(out int k))
            foreach (int n in Neighbours(k))
                if (!reached[n])
                {
                    reached[n] = true;
                    count++;
                    queue.Enqueue(n);
                }

        return count == _free.Count(f => f);
    }

    /// <summary>
    /// The free cells beside cell <paramref name="k"/> (sharing a side), in a fixed order.
    /// </summary>
    IEnumerable<int> Neighbours(int k)
    {
        int i = k % Columns, j = k / Columns, rows = _free.Length / Columns;
        if (i + 1 < Columns && _free[k + 1]) yield return k + 1;
        if (i > 0 && _free[k - 1]) yield return k - 1;
        if (j + 1 < rows && _free[k + Columns]) yield return k + Columns;
        if (j > 0 && _free[k - Columns]) yield return k - Columns;
    }

    /// <summary>
    /// The way from <paramref name="from"/> to <paramref name="to"/> (both where the walker may stand: <see cref="Nearest"/>), its points after
    /// <paramref name="from"/> to <paramref name="to"/> itself added to <paramref name="way"/>; false when no way joins them.
    /// </summary>
    public bool Route(Vector2 from, Vector2 to, List<Vector2> way)
    {
        int start = NearestCell(from), goal = NearestCell(to);
        if (start < 0 || goal < 0) return false;
        if (start == goal)
        {
            way.Add(to);
            return true;
        }

        if (Cells(start, goal) is not { } cells) return false;

        // The sides crossed, left and right as seen going on (Mononen's funnel), between the start and the goal as sides of no width.
        var portals = new List<(Vector2 Left, Vector2 Right)>(cells.Count + 1) { (from, from) };
        for (int n = 0; n + 1 < cells.Count; n++) portals.Add(Portal(cells[n], cells[n + 1]));
        portals.Add((to, to));
        Pull(portals, way);
        return true;
    }

    /// <summary>
    /// The cells of the shortest way between two (A* over the cells' middles; ties to the first found), start and goal included; null for none.
    /// </summary>
    List<int>? Cells(int start, int goal)
    {
        var cost = new float[_free.Length];
        var from = new int[_free.Length];
        var done = new bool[_free.Length];
        Array.Fill(cost, float.MaxValue);
        Array.Fill(from, -1);
        var open = new PriorityQueue<int, (float, int)>();
        var end = Middle(goal);
        cost[start] = 0;
        open.Enqueue(start, (Vector2.Distance(Middle(start), end), start));
        while (open.TryDequeue(out int k, out _))
        {
            if (done[k]) continue;
            if (k == goal) break;

            done[k] = true;
            foreach (int n in Neighbours(k))
            {
                float g = cost[k] + Vector2.Distance(Middle(k), Middle(n));
                if (done[n] || !(g < cost[n])) continue;

                (cost[n], from[n]) = (g, k);
                open.Enqueue(n, (g + Vector2.Distance(Middle(n), end), n));
            }
        }

        if (from[goal] < 0) return null;

        var cells = new List<int>();
        for (int k = goal; k >= 0; k = from[k]) cells.Add(k);
        cells.Reverse();
        return cells;
    }

    /// <summary>
    /// The side two cells beside each other share, as its left and right ends going from <paramref name="a"/> to <paramref name="b"/>.
    /// </summary>
    (Vector2 Left, Vector2 Right) Portal(int a, int b)
    {
        var (ca, cb) = (Cell(a), Cell(b));
        if (b == a + 1) return (new(ca.X1, ca.Z1), new(ca.X1, ca.Z0));         // on toward greater x: greater z on the left
        if (b == a - 1) return (new(ca.X0, ca.Z0), new(ca.X0, ca.Z1));
        if (b > a) return (new(ca.X0, ca.Z1), new(ca.X1, ca.Z1));              // on toward greater z: less x on the left
        return (new(cb.X1, cb.Z1), new(cb.X0, cb.Z1));
    }

    /// <summary>
    /// The way through <paramref name="portals"/> pulled tight (Mononen's simple stupid funnel): its corners after the start, and the goal.
    /// </summary>
    static void Pull(List<(Vector2 Left, Vector2 Right)> portals, List<Vector2> way)
    {
        var apex = portals[0].Left;
        var (left, right) = (apex, apex);
        int apexAt = 0, leftAt = 0, rightAt = 0;
        for (int i = 1; i < portals.Count; i++)
        {
            var (l, r) = portals[i];
            if (Turn(apex, right, r) <= 0)
            {
                if (apex == right || Turn(apex, left, r) > 0) (right, rightAt) = (r, i);
                else
                {
                    way.Add(left);
                    (apex, apexAt) = (left, leftAt);
                    (left, right, leftAt, rightAt) = (apex, apex, apexAt, apexAt);
                    i = apexAt;
                    continue;
                }
            }

            if (Turn(apex, left, l) >= 0)
            {
                if (apex == left || Turn(apex, right, l) < 0) (left, leftAt) = (l, i);
                else
                {
                    way.Add(right);
                    (apex, apexAt) = (right, rightAt);
                    (left, right, leftAt, rightAt) = (apex, apex, apexAt, apexAt);
                    i = apexAt;
                }
            }
        }

        var goal = portals[^1].Left;
        if (way.Count == 0 || way[^1] != goal) way.Add(goal);
    }

    /// <summary>
    /// Twice the signed area of the triangle (a, b, c) of x and z: Mononen's triarea2.
    /// </summary>
    static float Turn(Vector2 a, Vector2 b, Vector2 c) => (c.X - a.X) * (b.Y - a.Y) - (b.X - a.X) * (c.Y - a.Y);
}
