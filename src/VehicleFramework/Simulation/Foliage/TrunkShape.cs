using System.Numerics;
using System.Runtime.InteropServices;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What of a plant or a stone stops a vehicle, worked out from its drawn mesh and kept as rough as it can be, for there are thousands of them: a
/// stone or a clump is one column round it, a plant its trunk without boughs, leaves and root tips, and one of leaves alone a box. A trunk ends
/// where it forks in the upper half; one that forks or is lost lower goes on as a post, since a stub would let vehicles over. At most
/// <see cref="Most"/> triangles, mostly ten to eighteen; the engine's post it stands in for has 32. A few shapes are poor, which is accepted (user):
/// add no rule for a single plant. The mesh is cut level at <see cref="Levels"/> heights; each closed outline of a cut becomes a ring, joined to the
/// one it stands on below, and a column keeps the first, the last and at most one between. A few tenths of a millisecond a mesh. Plain arithmetic
/// on the mesh alone: the same shape on every machine.
/// </summary>
static class TrunkShape
{
    /// <summary>
    /// The most triangles a shape has: a stone's column with a bend.
    /// </summary>
    public const int Most = 28;

    /// <summary>
    /// The heights a mesh is cut at (closer together near the ground, where vehicles are), how many directions an outline is measured in, and the
    /// sides of a stone's column and of a trunk's, whose few corners stand out by <see cref="TrunkGrown"/> to make up for its flat sides.
    /// </summary>
    const int Levels = 20, Rays = 24, LumpSides = 6, TrunkSides = 4;
    const float TrunkGrown = 1.2f;

    /// <summary>
    /// A mesh that fills this share of the box round it is a lump; so is one of more stems than <see cref="Stems"/>.
    /// </summary>
    const float LumpShare = 0.3f;
    const int Stems = 2;

    /// <summary>
    /// The shares of the height the trunk's thickness is the middling one between: over its foot's flare, under the crown.
    /// </summary>
    const float TrunkFrom = 0.05f, TrunkTo = 0.35f;

    /// <summary>
    /// The share of the height up to which a trunk is followed over its forks, and the one it goes straight on to when it is lost before.
    /// </summary>
    const float LeastShare = 0.5f, PostShare = 0.75f;

    /// <summary>
    /// A mesh with less than this share of it over its origin isn't one that stands there with its roots in the ground: it is all looked at.
    /// </summary>
    const float OverShare = 0.25f;

    /// <summary>
    /// How high the lowest ring of what stands on the ground may be, as a share of the height: a bough that hangs over it doesn't.
    /// </summary>
    const float GroundShare = 0.05f;

    /// <summary>
    /// The share of the trunk's thickness a stem has at least, and what it may thin out to: it goes on until it forks, where what else stands on
    /// the same ring is <see cref="RivalShare"/> as thick or more. The arms of a low fork are together while they reach <see cref="Spread"/> as far as
    /// the trunk under them or less, and what reaches <see cref="Crown"/> times as far is no trunk any more but its crown. A stem may be missing
    /// from <see cref="Gap"/> cuts in a row, between two parts of a mesh.
    /// </summary>
    const int Gap = 2;
    const float StemShare = 0.4f, TipShare = 0.12f, RivalShare = 0.5f, Spread = 1.4f, Crown = 4;

    /// <summary>
    /// A ring this many times as long as thick, or more, is a leaf.
    /// </summary>
    const float LeafShare = 10;

    /// <summary>
    /// How far a stone's or a trunk's outline may lie off the straight line from its foot to its top, in its thicknesses, before it gets a bend
    /// (one of two trunks never does), and how far a trunk goes on under the ground (a slope's lower side), in thicknesses of the trunk.
    /// </summary>
    const float LumpTolerance = 0.3f, TrunkTolerance = 0.8f, FootDepth = 2;

    /// <summary>
    /// How wide the box of a plant without any trunk is, as a share of the plant.
    /// </summary>
    const float CoreShare = 0.25f;

    /// <summary>
    /// The directions an outline is measured in, 15° apart. Literals: a sine may differ in its last bit between
    /// machines.
    /// </summary>
    static readonly Vector2[] Directions = Circle([new(1, 0), new(0.9659258f, 0.25881904f), new(0.8660254f, 0.5f), new(0.70710677f, 0.70710677f), new(0.5f, 0.8660254f), new(0.25881904f, 0.9659258f)]);

    static Vector2[] Circle(Vector2[] quarter) =>
        [.. quarter, .. quarter.Select(d => new Vector2(-d.Y, d.X)), .. quarter.Select(d => -d), .. quarter.Select(d => new Vector2(d.Y, -d.X))];

    /// <summary>
    /// An outline of a cut: its height, its middle, how far it reaches from there in each direction (the middling of a ray and its neighbours,
    /// which leaves out a root's tip or a twig the cut meets), the ground it covers, and its segments.
    /// </summary>
    sealed class Ring(float y, Vector2 middle, float[] reach, float area, (Vector2 From, Vector2 To)[] segments)
    {
        public float Y => y;
        public Vector2 Middle => middle;
        public float[] Reach => reach;
        public float Area => area;
        public (Vector2 From, Vector2 To)[] Segments => segments;

        /// <summary>
        /// The least width across the middle, and the farthest corner.
        /// </summary>
        public readonly float Thickness = Enumerable.Range(0, Rays / 2).Min(k => reach[k] + reach[k + Rays / 2]);
        public readonly float Farthest = reach.Max();

        public Vector3 At(int ray, float grown = 1) => new(middle.X + Directions[ray].X * reach[ray] * grown, y, middle.Y + Directions[ray].Y * reach[ray] * grown);
        public Ring To(float height) => new(height, middle, reach, area, segments);
    }

    /// <summary>
    /// The shape of a mesh's <paramref name="corners"/>, both three points a triangle in the mesh's space, its origin on the ground and y up; none
    /// for a mesh without any height. A stone lower than <paramref name="lowStone"/> is a plain box.
    /// </summary>
    public static Vector3[] Build(Vector3[] corners, float lowStone = 0)
    {
        if (corners.Length < 3) return [];

        float bottom = corners.Min(c => c.Y), top = corners.Max(c => c.Y), foot = top < OverShare * (top - bottom) ? bottom : MathF.Max(bottom, 0), height = top - foot;
        if (!(height > 0)) return [];

        var points = Welded(corners);
        var levels = new List<Ring>[Levels];
        for (int i = 0; i < Levels; i++) levels[i] = Cut(corners, points, foot + height * Share(i + 0.5f));

        if (Volume(levels, height) > LumpShare * Footprint(corners) * height) return Lump(levels, bottom, foot, foot, plain: height < lowStone);

        var thick = levels.Where(l => l.Count > 0).Select(l => (l[0].Y, Thickness: l.Max(r => r.Thickness))).ToList();
        var middling = thick.Where(l => l.Y >= foot + TrunkFrom * height && l.Y <= foot + TrunkTo * height).Select(l => l.Thickness).Order().ToList();
        if (middling.Count == 0) return Core(corners, bottom);

        float trunk = middling[middling.Count / 2];
        float low = MathF.Min(bottom, foot - FootDepth * trunk), least = foot + LeastShare * height, post = foot + PostShare * height;
        var stems = Standing(levels, trunk, foot + GroundShare * height, least);
        if (stems.Count == 0) stems = Standing(levels, trunk, least, least);
        if (stems.Count == 0) return Core(corners, bottom);

        return stems.Count > Stems ? Lump(stems.SelectMany(s => s).GroupBy(r => r.Y), low, least, post)
            : [.. stems.SelectMany(s => Walls(Bent(Column(s, low, least, post), stems.Count > 1 ? float.MaxValue : TrunkTolerance), TrunkSides, TrunkGrown))];
    }

    /// <summary>
    /// The share of the height <paramref name="level"/> of <see cref="Levels"/> is at: its share of them to the power of 1.5.
    /// </summary>
    static float Share(float level) => level / Levels * MathF.Sqrt(level / Levels);

    /// <summary>
    /// The number of each corner's point: corners at the same place are one.
    /// </summary>
    static int[] Welded(Vector3[] corners)
    {
        var known = new Dictionary<Vector3, int>();
        var points = new int[corners.Length];
        for (int i = 0; i < corners.Length; i++)
        {
            ref int id = ref CollectionsMarshal.GetValueRefOrAddDefault(known, corners[i], out bool there);
            if (!there) id = known.Count - 1;
            points[i] = id;
        }

        return points;
    }

    /// <summary>
    /// The ground under the mesh: the smallest of the boxes round it turned to the directions of a quarter circle.
    /// </summary>
    static float Footprint(Vector3[] corners)
    {
        float least = float.MaxValue;
        for (int k = 0; k < Rays / 4; k++)
        {
            Vector2 along = Directions[k], across = Directions[k + Rays / 4], min = new(float.MaxValue), max = new(float.MinValue);
            foreach (var c in corners)
            {
                var at = new Vector2(c.X * along.X + c.Z * along.Y, c.X * across.X + c.Z * across.Y);
                (min, max) = (Vector2.Min(min, at), Vector2.Max(max, at));
            }

            least = MathF.Min(least, (max.X - min.X) * (max.Y - min.Y));
        }

        return least;
    }

    /// <summary>
    /// The volume in the biggest outline of each cut, up to half way to its neighbours.
    /// </summary>
    static float Volume(List<Ring>[] levels, float height)
    {
        float volume = 0;
        for (int i = 0; i < Levels; i++)
            volume += levels[i].Select(r => r.Area).DefaultIfEmpty(0).Max() * (Share(i + 1) - Share(i)) * height;

        return volume;
    }

    /// <summary>
    /// The outlines the mesh is cut in at height <paramref name="y"/>: the crossed triangles' segments, those that share a crossed edge one outline.
    /// </summary>
    static List<Ring> Cut(Vector3[] corners, int[] points, float y)
    {
        var crossings = new Dictionary<(int, int), int>();
        var places = new List<Vector2>();
        var outline = new List<int>();
        var segments = new List<(int From, int To)>();

        int Crossing(int a, int b)
        {
            // From the lower number to the higher, so that both of an edge's triangles find the very same place.
            if (points[a] > points[b]) (a, b) = (b, a);
            ref int id = ref CollectionsMarshal.GetValueRefOrAddDefault(crossings, (points[a], points[b]), out bool there);
            if (there) return id;

            Vector3 p = corners[a], q = corners[b];
            float share = (y - p.Y) / (q.Y - p.Y);
            id = places.Count;
            places.Add(new Vector2(p.X + (q.X - p.X) * share, p.Z + (q.Z - p.Z) * share));
            outline.Add(id);
            return id;
        }

        int Root(int i)
        {
            while (outline[i] != i) i = outline[i] = outline[outline[i]];
            return i;
        }

        Span<int> met = stackalloc int[3];
        for (int t = 0; t + 2 < corners.Length; t += 3)
        {
            int count = 0;
            for (int e = 0; e < 3; e++)
            {
                int a = t + e, b = t + (e + 1) % 3;
                if (corners[a].Y >= y != corners[b].Y >= y) met[count++] = Crossing(a, b);
            }

            if (count != 2) continue;

            segments.Add((met[0], met[1]));
            outline[Root(met[1])] = Root(met[0]);
        }

        return [.. segments.GroupBy(s => Root(s.From)).Select(g => RingOf([.. g.Select(s => (places[s.From], places[s.To]))], y, leaves: false)).OfType<Ring>()];
    }

    /// <summary>
    /// The ring of an outline, or round several; null for one of no length and, unless <paramref name="leaves"/> count, for a leaf's.
    /// </summary>
    static Ring? RingOf((Vector2 From, Vector2 To)[] segments, float y, bool leaves)
    {
        var sum = Vector2.Zero;
        float length = 0;
        foreach (var (from, to) in segments)
        {
            float l = (to - from).Length();
            sum += (from + to) / 2 * l;
            length += l;
        }

        if (!(length > 0)) return null;

        var middle = sum / length;
        Span<float> rays = stackalloc float[Rays];
        rays.Clear();
        float tip = 0;
        foreach (var (from, to) in segments)
        {
            Vector2 a = from - middle, along = to - from;
            tip = MathF.Max(tip, a.Length());
            for (int k = 0; k < Rays; k++)
            {
                var d = Directions[k];
                float cross = d.X * along.Y - d.Y * along.X;
                if (cross == 0) continue;

                float share = (a.X * d.Y - a.Y * d.X) / cross, far = (a.X * along.Y - a.Y * along.X) / cross;
                if (share >= 0 && share <= 1 && far > rays[k]) rays[k] = far;
            }
        }

        var reach = new float[Rays];
        float area = 0;
        for (int k = 0; k < Rays; k++)
        {
            float a = rays[(k + Rays - 1) % Rays], b = rays[k], c = rays[(k + 1) % Rays];
            reach[k] = MathF.Max(MathF.Min(a, b), MathF.Min(MathF.Max(a, b), c));
            area += b * c * Directions[1].Y / 2;
        }

        var ring = new Ring(y, middle, reach, area, segments);
        return leaves || ring.Thickness * LeafShare > 2 * tip ? ring : null;
    }

    /// <summary>
    /// The stems that stand on the ground (their lowest ring under <paramref name="low"/>), thick enough beside a trunk of
    /// <paramref name="trunk"/>, each ring by ring up to where it ends or forks. A fork under <paramref name="least"/> is one of a trunk's foot: the
    /// rings go round all its arms as long as those stay together, then on with the one over the foot. A stem of a single ring, a root's, only where there is no other.
    /// </summary>
    static List<List<Ring>> Standing(List<Ring>[] levels, float trunk, float low, float least)
    {
        var all = new List<List<Ring>>();
        var growing = new List<(List<Ring> Stem, List<Ring> Arms, int Missed)>();
        foreach (var level in levels)
        {
            List<Ring> under = [.. growing.SelectMany(g => g.Arms)];
            var on = level.ToLookup(ring => Nearest(under, ring));
            var loose = on[null].ToList();
            var grown = new List<(List<Ring> Stem, List<Ring> Arms, int Missed)>();
            foreach (var (stem, arms, missed) in growing)
            {
                var heirs = arms.SelectMany(a => on[a]).Where(r => r.Thickness >= TipShare * trunk).OrderByDescending(r => r.Thickness).ToList();
                if (Leaning(loose, stem, MathF.Max(TipShare * trunk, heirs.Count > 0 ? heirs[0].Thickness : 0)) is { } leaning)
                {
                    loose.Remove(leaning);
                    heirs.Insert(0, leaning);
                }

                if (heirs.Count == 0)
                {
                    if (missed < Gap) grown.Add((stem, arms, missed + 1));
                    continue;
                }

                heirs = [.. heirs.TakeWhile(r => r.Thickness >= RivalShare * heirs[0].Thickness)];
                if (heirs.Count > 1 && heirs[0].Y >= least) continue;

                var next = Round(heirs);
                if (heirs.Count > 1 && (next is null || next.Farthest > Spread * stem.Max(r => r.Farthest)))
                {
                    next = heirs.MinBy(r => Vector2.Distance(r.Middle, stem[0].Middle))!;
                    heirs = [next];
                    if (Vector2.Distance(next.Middle, stem[0].Middle) > stem[0].Farthest) continue;
                }

                if (next is null || next.Farthest > Crown * stem.Max(r => r.Farthest)) continue;

                stem.Add(next);
                grown.Add((stem, heirs, 0));
            }

            foreach (var ring in loose.Where(r => r.Y <= low && r.Thickness >= StemShare * trunk))
            {
                List<Ring> stem = [ring];
                all.Add(stem);
                grown.Add((stem, [ring], 0));
            }

            growing = grown;
        }

        return all.Exists(s => s.Count > 1) ? all.FindAll(s => s.Count > 1) : all;
    }

    /// <summary>
    /// The ring of <paramref name="under"/> that <paramref name="ring"/> stands on: the nearest it is over or touches.
    /// </summary>
    static Ring? Nearest(List<Ring> under, Ring ring)
    {
        Ring? nearest = null;
        float least = float.MaxValue;
        foreach (var below in under)
        {
            float apart = Vector2.Distance(below.Middle, ring.Middle);
            if (apart < least && apart <= below.Farthest + ring.Farthest) (least, nearest) = (apart, below);
        }

        return nearest;
    }

    /// <summary>
    /// Of the rings that stand on none, the nearest one thicker than <paramref name="thickness"/> that the <paramref name="stem"/> comes to by
    /// leaning no more than 45° (a thin stem moves on by more than its thickness from one cut to the next), or that is over its foot (the trunk,
    /// where the stem went on with a shoot of the root's).
    /// </summary>
    static Ring? Leaning(List<Ring> loose, List<Ring> stem, float thickness)
    {
        Ring foot = stem[0], below = stem[^1];
        float Apart(Ring ring, Ring from) => Vector2.Distance(ring.Middle, from.Middle) - ring.Farthest - from.Farthest;
        return loose.Where(r => r.Thickness > thickness && (Apart(r, below) <= r.Y - below.Y || Apart(r, foot) <= 0)).MinBy(r => Vector2.Distance(r.Middle, below.Middle));
    }

    /// <summary>
    /// One column round everything in each of the <paramref name="levels"/>, from <paramref name="bottom"/> up, to <paramref name="post"/> where it
    /// would end under <paramref name="least"/>; a <paramref name="plain"/> one is a box as wide as the widest of them.
    /// </summary>
    static Vector3[] Lump(IEnumerable<IEnumerable<Ring>> levels, float bottom, float least, float post, bool plain = false)
    {
        var round = levels.Select(l => l.ToList()).Where(l => l.Count > 0).Select(Round).OfType<Ring>().ToList();
        if (round.Count == 0) return [];

        if (plain && round.MaxBy(r => r.Area) is { } widest) return [.. Walls([widest.To(bottom), widest.To(round[^1].Y)], TrunkSides, TrunkGrown)];

        return [.. Walls(Bent(Column(round, bottom, least, post), LumpTolerance), LumpSides, 1)];
    }

    /// <summary>
    /// The ring round all the <paramref name="rings"/> of a level.
    /// </summary>
    static Ring? Round(List<Ring> rings) =>
        rings.Count == 1 ? rings[0] : RingOf(Hull([.. rings.SelectMany(r => r.Segments).Select(s => s.From)]), rings[0].Y, leaves: true);

    /// <summary>
    /// The <paramref name="rings"/> with a foot at <paramref name="low"/>, and gone on straight up to <paramref name="post"/> where they end under
    /// <paramref name="least"/>.
    /// </summary>
    static List<Ring> Column(List<Ring> rings, float low, float least, float post)
    {
        List<Ring> column = [rings[0].To(MathF.Min(low, rings[0].Y)), .. rings];
        if (rings[^1].Y < least) column.Add(rings[^1].To(post));
        return column;
    }

    /// <summary>
    /// The outline pulled tight round all the <paramref name="points"/>: between stems that stand apart it closes the gaps.
    /// </summary>
    static (Vector2 From, Vector2 To)[] Hull(Vector2[] points)
    {
        List<Vector2> sorted = [.. points.OrderBy(p => p.X).ThenBy(p => p.Y)], hull = [];
        for (int side = 0; side < 2; side++, sorted.Reverse())
        {
            int first = hull.Count;
            foreach (var p in sorted)
            {
                while (hull.Count >= first + 2 && (hull[^1].X - hull[^2].X) * (p.Y - hull[^2].Y) <= (hull[^1].Y - hull[^2].Y) * (p.X - hull[^2].X)) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }

            hull.RemoveAt(hull.Count - 1);
        }

        return [.. hull.Select((p, i) => (p, hull[(i + 1) % hull.Count]))];
    }

    /// <summary>
    /// The first and the last ring of a <paramref name="column"/>, and between them the one farthest off the straight line from one to the other,
    /// where that is more than <paramref name="tolerance"/> of its thickness.
    /// </summary>
    static List<Ring> Bent(List<Ring> column, float tolerance)
    {
        Ring foot = column[0], top = column[^1];
        Ring? bend = null;
        float most = column.Average(r => r.Thickness) * tolerance;
        for (int i = 1; i < column.Count - 1; i++)
        {
            var ring = column[i];
            float share = (ring.Y - foot.Y) / (top.Y - foot.Y), off = 0;
            for (int k = 0; k < Rays; k++) off = MathF.Max(off, Vector3.Distance(ring.At(k), Vector3.Lerp(foot.At(k), top.At(k), share)));
            if (off > most) (most, bend) = (off, ring);
        }

        return bend is null ? [foot, top] : [foot, bend, top];
    }

    /// <summary>
    /// The column's walls of so many <paramref name="sides"/> and its top; its corners, moved out by <paramref name="grown"/>, in the directions
    /// that take in the most.
    /// </summary>
    static List<Vector3> Walls(List<Ring> column, int sides, float grown)
    {
        int step = Rays / sides, turn = Enumerable.Range(0, step).MaxBy(t => column.Sum(r => Enumerable.Range(0, sides).Sum(k => r.Reach[t + k * step] * r.Reach[t + (k + 1) % sides * step])));
        Vector3 Corner(Ring ring, int k) => ring.At(turn + k % sides * step, grown);

        var triangles = new List<Vector3>();
        for (int i = 0; i + 1 < column.Count; i++)
        {
            Ring low = column[i], high = column[i + 1];
            for (int k = 0; k < sides; k++)
                triangles.AddRange([Corner(low, k), Corner(high, k), Corner(high, k + 1), Corner(low, k), Corner(high, k + 1), Corner(low, k + 1)]);
        }

        for (int k = 1; k + 1 < sides; k++) triangles.AddRange([Corner(column[^1], 0), Corner(column[^1], k + 1), Corner(column[^1], k)]);
        return triangles;
    }

    /// <summary>
    /// A box round the middle of a mesh that is leaves alone: <see cref="CoreShare"/> as wide, its walls and top.
    /// </summary>
    static Vector3[] Core(Vector3[] corners, float low)
    {
        Vector3 min = corners.Aggregate(Vector3.Min), max = corners.Aggregate(Vector3.Max), middle = (min + max) / 2, half = (max - min) / 2 * CoreShare;
        Vector3 At(int k, float y) => new(middle.X + ((k & 3) is 1 or 2 ? half.X : -half.X), y, middle.Z + ((k & 3) >= 2 ? half.Z : -half.Z));

        var triangles = new List<Vector3>();
        for (int k = 0; k < 4; k++) triangles.AddRange([At(k, low), At(k, max.Y), At(k + 1, max.Y), At(k, low), At(k + 1, max.Y), At(k + 1, low)]);
        triangles.AddRange([At(0, max.Y), At(2, max.Y), At(1, max.Y), At(0, max.Y), At(3, max.Y), At(2, max.Y)]);
        return [.. triangles];
    }
}
