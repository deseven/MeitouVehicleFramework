using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What the ground costs a ground vehicle to cross, in cells of <see cref="Cell"/> units worked out a block at a time and
/// kept: a cell is closed where the ground (the terrain at full resolution) is steeper than 30°, a ridge would lift a body's wheels off it, the
/// water over it is too deep, or the collision stands in the band a body passes through above it (any face of a rock's or a wreck's, a
/// building's wall but not its floor); open ground costs more the steeper it is past 15° and the deeper its water. A walker's goes by what its
/// feet take instead (<see cref="Reach.Feet"/>): the slope of the ground its stance spans, not a cell's edges and bends, which its legs take up,
/// and the height of what stands there. Pure reads of the ground and the collision, safe on any thread; a block whose collision is still being
/// read is worked out without it, at least <see cref="UnknownCost"/> a cell, and not kept.
/// </summary>
internal sealed class GroundMap(FullTerrain terrain, Ragdolls.IRagdollEnvironment? statics, GroundKinds? types = null, GroundMap.Reach? reach = null)
{
    /// <summary>
    /// What a vehicle's wheels and body get over and under: the most a cell's ground may rise across it (units: a step its wheels climb),
    /// how high a ridge may stand under its body (units) and the half span it is measured over (cells: half its wheelbase), and how high
    /// over the ground the collision it drives into reaches (units: its body's top). The least, every vehicle's, is a 30° slope,
    /// <see cref="LeastClearance"/> over <see cref="RidgeSpan"/> and <see cref="Top"/>; a big one gets over more and stands taller
    /// (<see cref="Of"/>), and has a map of its own. Depth is the water it goes through (units; a walker's reaches to its hips). Its
    /// clearance over a short span alone sent a 39 t truck with 24 m between its axles onto a bank its belly wedged on, and the least top
    /// let a 7 m tall one under a tree's crown.
    /// </summary>
    public readonly record struct Reach(float Step, float Clearance, int Span, float Height, float Depth)
    {
        /// <summary>
        /// What a walker's feet take of the ground, its <see cref="Step"/> then how high a thing they step on or over (null: a vehicle on wheels or
        /// tracks, or a convoy with one in it, whose rules are the stricter).
        /// </summary>
        public WalkerFooting? Feet { get; init; }

        /// <summary>
        /// Whether it goes through the trees (<see cref="VehicleDefinition.TreeCollisions"/>).
        /// </summary>
        public bool ThroughTrees { get; init; }

        public static readonly Reach Least = new(Steep * Cell, LeastClearance, RidgeSpan, Top, Deep);

        /// <summary>
        /// The share of its biggest wheel's radius a vehicle climbs as a step, and the step the reaches are rounded to (units: few maps).
        /// </summary>
        const float StepShare = 0.6f, Round = 1;

        /// <summary>
        /// What <paramref name="d"/> gets over, and through.
        /// </summary>
        public static Reach Of(VehicleDefinition d) => (d.Walker is { } walker ? Walking(d, walker) : Rolling(d)) with { ThroughTrees = !d.TreeCollisions };

        /// <summary>
        /// What one on wheels gets over: a step of <see cref="StepShare"/> of its biggest wheel's radius and a ridge as high as its body stands over
        /// its wheels' contact, no less than <see cref="Least"/>.
        /// </summary>
        static Reach Rolling(VehicleDefinition d)
        {
            if (d.Wheels.Count == 0) return Least;

            float radius = d.Wheels.Max(w => w.Radius), contact = d.Wheels.Min(w => w.Mount.Y - w.Radius - w.Travel * w.Rest);
            float step = MathF.Floor(StepShare * radius / Round) * Round, clearance = MathF.Floor((-d.Size.Y / 2 - contact) / Round) * Round;
            float wheelbase = d.Wheels.Max(w => w.Mount.Z) - d.Wheels.Min(w => w.Mount.Z);
            float top = d.Boxes.Select(b => b.Centre.Y + b.Size.Y / 2).Append(d.Size.Y / 2).Max();
            float height = MathF.Max(Least.Height, MathF.Ceiling((top - contact) / Round) * Round);
            var reach = Least with { Step = MathF.Max(Least.Step, step), Height = height };
            if (clearance <= Least.Clearance) return reach;

            return reach with { Clearance = clearance, Span = Math.Max(RidgeSpan, (int)(wheelbase / 2 / Cell)) };
        }

        /// <summary>
        /// What a walker gets over: what its feet take (<see cref="WalkerFooting"/>), and a ridge over half its stride as high as its body stands
        /// over its soles.
        /// </summary>
        static Reach Walking(VehicleDefinition d, WalkerDefinition walker)
        {
            float contact = walker.Legs.Min(l => l.Hip.Y - walker.HipHeight(l));
            float clearance = MathF.Floor((-d.Size.Y / 2 - contact) / Round) * Round;
            float top = d.Boxes.Select(b => b.Centre.Y + b.Size.Y / 2).Append(d.Size.Y / 2).Max();
            float height = MathF.Max(Least.Height, MathF.Ceiling((top - contact) / Round) * Round);
            var feet = WalkerFooting.Of(d);
            var reach = Least with { Step = MathF.Max(Least.Step, feet.Step), Height = height, Depth = Wading(d), Feet = feet };
            if (clearance <= Least.Clearance) return reach;

            return reach with { Clearance = clearance, Span = Math.Max(RidgeSpan, (int)(walker.Legs.Min(walker.Stride) / Cell)) };
        }

        /// <summary>
        /// What both get over.
        /// </summary>
        public Reach With(Reach other) =>
            new(MathF.Min(Step, other.Step), MathF.Min(Clearance, other.Clearance), Math.Max(Span, other.Span), MathF.Max(Height, other.Height),
                MathF.Min(Depth, other.Depth)) { Feet = other.Feet is { } theirs ? Feet?.With(theirs) : null, ThroughTrees = ThroughTrees && other.ThroughTrees };
    }

    readonly Reach _reach = reach ?? Reach.Least;

    public float Depth => _reach.Depth;
    public WalkerFooting? Feet => _reach.Feet;

    /// <summary>
    /// A cell's edge (units).
    /// </summary>
    public const float Cell = 10;
    public const byte Closed = 255;
    /// <summary>
    /// Open flat ground's cost (a cell's cost is its byte over this).
    /// </summary>
    public const float Unit = 8;

    /// <summary>
    /// Cells along a block's side (a power of two: <see cref="Shift"/>).
    /// </summary>
    const int Side = 16, Shift = 4;
    /// <summary>
    /// The slope every vehicle takes freely and the steepest any takes (rise over run: 15° and 30°), and what the steepest costs.
    /// </summary>
    const float Easy = 0.268f, SteepCost = 30;
    internal const float Steep = 0.577f;
    /// <summary>
    /// The band above the ground a body passes through (units): what is lower is driven over, what is higher is driven under.
    /// </summary>
    const float Step = 4, Top = 25;
    /// <summary>
    /// The least up of a collision face's normal that is a floor to drive on, not a wall (cos 30°).
    /// </summary>
    const float FloorUp = 0.866f;
    /// <summary>
    /// How far over and under a cell what stands beside it counts (units): however high.
    /// </summary>
    const float Upright = 1e4f;
    /// <summary>
    /// The length of a collision face's normal (twice its area) under which the face is degenerate and skipped.
    /// </summary>
    const float DegenerateFace = 1e-6f;
    /// <summary>
    /// The water's depths that cost a little and much (units), their costs, and the depth that closes a cell.
    /// </summary>
    internal const float Wade = 5, Deep = 12, ShallowCost = 2, WadeCost = 6;

    /// <summary>
    /// How deep the water a ground vehicle of <paramref name="d"/> goes through may be (units): a walker's up to its hips (the
    /// lowest of them standing), any other's <see cref="Deep"/>. Deeper, the cells are closed to its plans.
    /// </summary>
    internal static float Wading(VehicleDefinition d) =>
        d.Walker is { Legs.Count: > 0 } walker ? MathF.Max(Deep, MathF.Floor(walker.Legs.Min(walker.HipHeight))) : Deep;
    /// <summary>
    /// The ground's bend: the half span it is measured over (cells; about a wheelbase), the pull a crest may take off a
    /// body before it leaves the ground and a dip may put on its springs (shares of gravity), and the speed its cost is counted against (units
    /// per second, above any vehicle's top: a cell's cost is that over its safe speed, squared, so the driver's top over the cost's root is no
    /// more than that safe speed). A maxed car took a dune crest at 97 km/h, flew and landed on its roof.
    /// </summary>
    const int BendSpan = 4;
    const float CrestPull = 1, DipPull = 2, BendSpeed = 300;
    /// <summary>
    /// A ridge a body would sit on with its wheels off the ground: the half span between the wheels it is measured over (cells; a short
    /// wheelbase) and how far its top may stand above the line between the ground there (units; a clearance under the body). Higher closes the
    /// cell: a car took a gap between rocks onto a ridge and hung on it with its rear wheels in the air.
    /// </summary>
    const int RidgeSpan = 2;
    const float LeastClearance = 5;
    /// <summary>
    /// What open ground costs while its collision is still being read (<see cref="Unit"/>s): searches prefer ground they know, and a vehicle
    /// crosses it slowly until the rocks and wrecks there are known (a car planned through a scrap field at speed before it was read).
    /// </summary>
    const float UnknownCost = 6;
    /// <summary>
    /// The blocks kept before all are dropped (1.5 KB each; a far way checked ahead takes a couple of thousand).
    /// </summary>
    const int Kept = 16384;

    /// <summary>
    /// What was worked out from one state of the collision. Whatever is worked out goes into the one that was there as its work began: a plan's
    /// worker still at a block as the collision changes puts it into the old one, which nobody reads any more.
    /// </summary>
    sealed class Worked(int generation)
    {
        public readonly int Generation = generation;
        public readonly ConcurrentDictionary<(int X, int Z), Block> Blocks = new();
        public readonly ConcurrentDictionary<(int X, int Z), float> Far = new();
    }

    volatile Worked _worked = new(statics?.Generation ?? 0);

    /// <summary>
    /// The far searches' cells checked against this map (<see cref="CoarsePaths"/>), by cell: the ground's own cost there (infinite: closed),
    /// with nothing of the search that checked it (its crowding, climb and bog are laid over it anew by each). Here and not on the far map,
    /// which is common to every reach: what a tall truck can't pass is open to a car. Another one once the collision changed
    /// (<see cref="Worked"/>): what checks a cell takes it before it reads the cell's ground.
    /// </summary>
    internal ConcurrentDictionary<(int X, int Z), float> Far => _worked.Far;

    /// <summary>
    /// A block's cells: each one's cost, its ground's height and its ground's type (<see cref="GroundType"/>; what a search's climb is
    /// measured by, <see cref="ClimbLimits"/>), and on a walker's map whether it is closed only for its feet (<see cref="CellAt"/>).
    /// </summary>
    sealed record Block(byte[] Costs, float[] Heights, byte[] Types, bool[]? Sheer);

    /// <summary>
    /// The map of the last ground search (the dev console's ground view; null before the first).
    /// </summary>
    internal static GroundMap? Latest;

    /// <summary>
    /// Whether this thread waits for collision still being read when it works a block out (a plan's worker; never the simulation's
    /// thread), and how many milliseconds at most.
    /// </summary>
    [ThreadStatic] internal static bool Patient;

    /// <summary>
    /// The collision kept for the plans' workers (null until one asks), and dropping it once no plan is in the works.
    /// </summary>
    CollisionPatches? _patches;
    public void PlansDone() => _patches?.Clear();

    [ThreadStatic] static List<Vector3>? s_triangles;

    public static int CellOf(float at) => (int)MathF.Floor(at / Cell);

    public float Height(float x, float z) => Ground(x, z);

    /// <summary>
    /// The ground's height at a point: the terrain at full resolution (<see cref="FullTerrain"/>).
    /// </summary>
    float Ground(float x, float z) => terrain.HeightAt(x, z);

    /// <summary>
    /// Drops every block when the collision changed since they were worked out, or too many are kept (serial, before the tick's searches).
    /// </summary>
    public void Refresh()
    {
        int now = statics?.Generation ?? 0;
        if (now != _worked.Generation) _worked = new(now);
        else if (_worked.Blocks.Count >= Kept) _worked.Blocks.Clear();
    }

    /// <summary>
    /// Copies the costs of the cells from column <paramref name="x"/> and row <paramref name="z"/> on, <paramref name="side"/> each way, into
    /// <paramref name="costs"/> (row by row).
    /// </summary>
    public void Read(int x, int z, int side, byte[] costs) => Read(x, z, side, costs, null, null);

    /// <summary>
    /// As <see cref="Read(int, int, int, byte[])"/>, with each cell's ground height and type too, and whether it is sheer (<see cref="CellAt"/>).
    /// </summary>
    public void Read(int x, int z, int side, byte[] costs, float[]? heights, byte[]? types, bool[]? sheer = null)
    {
        for (int bz = z >> Shift; bz <= (z + side - 1) >> Shift; bz++)
        {
            for (int bx = x >> Shift; bx <= (x + side - 1) >> Shift; bx++)
            {
                var block = _worked.Blocks.TryGetValue((bx, bz), out var known) ? known : Build(bx, bz);
                int x0 = Math.Max(x, bx << Shift), x1 = Math.Min(x + side, (bx + 1) << Shift);
                int z0 = Math.Max(z, bz << Shift), z1 = Math.Min(z + side, (bz + 1) << Shift);
                for (int cz = z0; cz < z1; cz++)
                {
                    int from = (cz - (bz << Shift)) * Side + x0 - (bx << Shift), to = (cz - z) * side + x0 - x;
                    Array.Copy(block.Costs, from, costs, to, x1 - x0);
                    if (heights is not null) Array.Copy(block.Heights, from, heights, to, x1 - x0);
                    if (types is not null) Array.Copy(block.Types, from, types, to, x1 - x0);
                    if (sheer is null) continue;
                    if (block.Sheer is not null) Array.Copy(block.Sheer, from, sheer, to, x1 - x0);
                    else Array.Clear(sheer, to, x1 - x0);
                }
            }
        }
    }

    /// <summary>
    /// The cell in column <paramref name="x"/> and row <paramref name="z"/>: its cost, its ground's height and type, its block worked out
    /// when it is not kept. Sheer: it is closed to a walker's feet alone, too steep to stand on. Its body needs no room beside such ground, as it
    /// does beside what stands in its way.
    /// </summary>
    public (byte Cost, float Height, byte Type, bool Sheer) CellAt(int x, int z)
    {
        var block = _worked.Blocks.TryGetValue((x >> Shift, z >> Shift), out var known) ? known : Build(x >> Shift, z >> Shift);
        int at = (z & (Side - 1)) * Side + (x & (Side - 1));
        return (block.Costs[at], block.Heights[at], block.Types[at], block.Sheer?[at] == true);
    }

    /// <summary>
    /// Whether every block under the cells from column <paramref name="x"/> and row <paramref name="z"/> on, <paramref name="side"/> each
    /// way, is worked out and kept (its collision was read).
    /// </summary>
    public bool Known(int x, int z, int side)
    {
        for (int bz = z >> Shift; bz <= (z + side - 1) >> Shift; bz++)
            for (int bx = x >> Shift; bx <= (x + side - 1) >> Shift; bx++)
                if (!_worked.Blocks.ContainsKey((bx, bz))) return false;

        return true;
    }

    /// <summary>
    /// The cost of the cell at a point, when its block is worked out already (false: not yet).
    /// </summary>
    public bool TryAt(float x, float z, out byte cost)
    {
        int cx = CellOf(x), cz = CellOf(z);
        bool known = _worked.Blocks.TryGetValue((cx >> Shift, cz >> Shift), out var block);
        cost = known ? block!.Costs[(cz & (Side - 1)) * Side + (cx & (Side - 1))] : Closed;
        return known;
    }

    /// <summary>
    /// What a cell at a point that <paramref name="cost"/>s that much counts for in how fast it is gone over: on a walker's map without what the
    /// water over it costs, which doesn't trip its feet.
    /// </summary>
    public float Roughness(float x, float z, float cost) =>
        _reach.Feet is not null && TryType(x, z, out byte type) && type == (byte)GroundType.Water ? cost / ShallowCost : cost;

    /// <summary>
    /// Whether the cell at a point is sheer (<see cref="CellAt"/>); false while its block is not worked out.
    /// </summary>
    public bool Sheer(float x, float z)
    {
        int cx = CellOf(x), cz = CellOf(z);
        return _worked.Blocks.TryGetValue((cx >> Shift, cz >> Shift), out var block) && block.Sheer?[(cz & (Side - 1)) * Side + (cx & (Side - 1))] == true;
    }

    /// <summary>
    /// The ground type of the cell at a point (<see cref="GroundType"/>), when its block is worked out already (false: not yet).
    /// </summary>
    public bool TryType(float x, float z, out byte type)
    {
        int cx = CellOf(x), cz = CellOf(z);
        bool known = _worked.Blocks.TryGetValue((cx >> Shift, cz >> Shift), out var block);
        type = known ? block!.Types[(cz & (Side - 1)) * Side + (cx & (Side - 1))] : (byte)0;
        return known;
    }

    /// <summary>
    /// Works a block out: each cell's cost by the ground at its corners (<see cref="Ground"/>: its slope and its bend, <see cref="Bend"/>) and
    /// the water over it at its middle, then the cells a steep collision face (a rock's side, a wall) closes in the band above that ground.
    /// </summary>
    Block Build(int bx, int bz)
    {
        long clock = PlanClock.Start();
        try
        {
            var built = BuildNow(bx, bz, out bool kept);
            PlanClock.Count(PlanClock.Built);
            if (!kept) PlanClock.Count(PlanClock.NotKept);

            return built;
        }
        finally
        {
            PlanClock.Stop(PlanClock.Work.Blocks, clock);
        }
    }

    Block BuildNow(int bx, int bz, out bool kept)
    {
        var worked = _worked;

        // The corners, and more round the block for the bend and the ridge, or for a walker's stance.
        var feet = _reach.Feet;
        int margin = Math.Max(feet?.Span ?? BendSpan, _reach.Span), wide = Side + 1 + 2 * margin;
        float x0 = (bx << Shift) * Cell, z0 = (bz << Shift) * Cell;
        Span<float> heights = stackalloc float[wide * wide];
        for (int k = 0; k < wide; k++)
            for (int i = 0; i < wide; i++) heights[k * wide + i] = Ground(x0 + (i - margin) * Cell, z0 + (k - margin) * Cell);

        var block = new byte[Side * Side];
        var grounds = new float[Side * Side];
        var kinds = new byte[Side * Side];
        var sheer = feet is null ? null : new bool[Side * Side];
        for (int k = 0; k < Side; k++)
        {
            for (int i = 0; i < Side; i++)
            {
                int corner = (k + margin) * wide + i + margin;
                float a = heights[corner], b = heights[corner + 1], c = heights[corner + wide], d = heights[corner + wide + 1];
                grounds[k * Side + i] = (a + b + c + d) / 4;
                float slope = new Vector2(b - a + d - c, c - a + d - b).Length() / (2 * Cell);
                if (feet is not null)
                {
                    int cell = k * Side + i;
                    float over = WorldWater.Height - Ground(x0 + (i + 0.5f) * Cell, z0 + (k + 0.5f) * Cell);
                    kinds[cell] = (byte)Type(x0 + (i + 0.5f) * Cell, z0 + (k + 0.5f) * Cell, over, slope);
                    (block[cell], sheer![cell]) = Trodden(feet, heights, corner, wide, (GroundType)kinds[cell], over);
                    continue;
                }

                float rise = MathF.Max(MathF.Max(MathF.Abs(b - a), MathF.Abs(d - c)), MathF.Max(MathF.Abs(c - a), MathF.Abs(d - b)));
                float bend = MathF.Max(MathF.Max(Bend(heights, corner, wide), Bend(heights, corner + 1, wide)),
                    MathF.Max(Bend(heights, corner + wide, wide), Bend(heights, corner + wide + 1, wide)));
                float depth = WorldWater.Height - Ground(x0 + (i + 0.5f) * Cell, z0 + (k + 0.5f) * Cell);
                float ridge = MathF.Max(MathF.Max(Ridge(heights, corner, wide, _reach.Span), Ridge(heights, corner + 1, wide, _reach.Span)),
                    MathF.Max(Ridge(heights, corner + wide, wide, _reach.Span), Ridge(heights, corner + wide + 1, wide, _reach.Span)));
                block[k * Side + i] = ridge > _reach.Clearance || rise > _reach.Step ? Closed : Cost(MathF.Min(rise / Cell, Steep), depth, bend, _reach.Depth);
                kinds[k * Side + i] = (byte)Type(x0 + (i + 0.5f) * Cell, z0 + (k + 0.5f) * Cell, depth, slope);
            }
        }

        bool whole = Stand(block, sheer, grounds, x0, z0);
        if (!whole)
        {
            byte unknown = (byte)(UnknownCost * Unit);
            for (int c = 0; c < block.Length; c++)
                if (block[c] < unknown) block[c] = unknown;
        }

        var built = new Block(block, grounds, kinds, sheer);
        kept = whole;
        if (kept) worked.Blocks[(bx, bz)] = built;

        return built;
    }

    /// <summary>
    /// A cell of a walker's map from the ground's heights at the corners round it (<paramref name="corner"/>: its first; <paramref name="wide"/> a
    /// row) and the depth of the water over it: what it costs its feet, and whether it is closed to them alone. What of their most it takes is the
    /// slope of the plane through the ground its stance spans round it (<see cref="WalkerFooting.Span"/>), or how near the steepest stretch of two
    /// cells in it comes to what its feet hold at all (<see cref="WalkerFooting.Holds"/>): it stands across a short bank, but each foot on it.
    /// </summary>
    (byte Cost, bool Sheer) Trodden(WalkerFooting feet, ReadOnlySpan<float> heights, int corner, int wide, GroundType type, float depth)
    {
        int span = feet.Span;
        float alongX = 0, alongZ = 0, spread = 0;
        for (int k = -span; k <= span + 1; k++)
        {
            for (int i = -span; i <= span + 1; i++)
            {
                float h = heights[corner + k * wide + i] - heights[corner];
                alongX += (i - 0.5f) * h;
                alongZ += (k - 0.5f) * h;
                spread += (i - 0.5f) * (i - 0.5f);
            }
        }

        float ridge = float.MinValue, rise = 0;
        foreach (int at in (ReadOnlySpan<int>)[corner, corner + 1, corner + wide, corner + wide + 1])
        {
            float x = heights[at + 1] - heights[at - 1], z = heights[at + wide] - heights[at - wide];
            rise = MathF.Max(rise, x * x + z * z);
            ridge = MathF.Max(ridge, Ridge(heights, at, wide, _reach.Span));
        }

        float slope = MathF.Sqrt(alongX * alongX + alongZ * alongZ) / (spread * Cell), bank = MathF.Sqrt(rise) / (2 * Cell);
        float share = MathF.Max(slope / feet[type], bank / feet.Holds(type));
        if (ridge > _reach.Clearance || depth > _reach.Depth) return (Closed, false);
        if (share > 1) return (Closed, true);

        return ((byte)MathF.Min(Closed - 1, MathF.Round(feet.Cost(share) * (depth > 0 ? ShallowCost : 1) * Unit)), false);
    }

    /// <summary>
    /// The ground's type at a point as a wheel there meets it (<see cref="VehicleDynamics.Surfaces"/>): water under the water level, else
    /// the terrain's where it rises <paramref name="slope"/>.
    /// </summary>
    GroundType Type(float x, float z, float depth, float slope)
    {
        if (depth > 0) return GroundType.Water;
        if (types is null) return GroundType.Dirt;

        return types.At(x, z, slope);
    }

    /// <summary>
    /// The cost of the ground's bend at a corner of the heights (<paramref name="wide"/> a row): the speed a body may cross it at, from its
    /// curvature over <see cref="BendSpan"/> cells each way along X and Z (a crest's against <see cref="CrestPull"/>, a dip's against
    /// <see cref="DipPull"/>), as <see cref="BendSpeed"/> over it, squared; 1 for ground that bends too little to matter.
    /// </summary>
    static float Bend(ReadOnlySpan<float> heights, int at, int wide)
    {
        const float Span = BendSpan * Cell;
        float h = heights[at];
        float alongX = (heights[at - BendSpan] + heights[at + BendSpan] - 2 * h) / (Span * Span);
        float alongZ = (heights[at - BendSpan * wide] + heights[at + BendSpan * wide] - 2 * h) / (Span * Span);
        float crest = MathF.Max(0, -MathF.Min(alongX, alongZ)), dip = MathF.Max(0, MathF.Max(alongX, alongZ));

        // The safe speed squared: the pull v² × curvature at most the allowed share of gravity.
        float safe = MathF.Min(crest > 0 ? CrestPull * VehiclePhysics.Gravity / crest : float.MaxValue,
            dip > 0 ? DipPull * VehiclePhysics.Gravity / dip : float.MaxValue);
        return MathF.Max(1, BendSpeed * BendSpeed / safe);
    }

    /// <summary>
    /// How far the ground at a corner of the heights stands above the line between the ground <paramref name="span"/> cells each way, the most
    /// of along X and along Z (units; 0 or less: not a ridge).
    /// </summary>
    static float Ridge(ReadOnlySpan<float> heights, int at, int wide, int span)
    {
        float h = heights[at];
        float alongX = h - (heights[at - span] + heights[at + span]) / 2;
        float alongZ = h - (heights[at - span * wide] + heights[at + span * wide]) / 2;
        return MathF.Max(alongX, alongZ);
    }

    /// <summary>
    /// A cell's cost by its slope (rise over run), the depth of the water over it, and its bend's cost (<see cref="Bend"/>).
    /// </summary>
    internal static byte Cost(float slope, float depth, float bend = 1, float deep = Deep)
    {
        if (slope > Steep || depth > deep) return Closed;

        float cost = slope <= Easy ? 1 : 1 + (slope - Easy) / (Steep - Easy) * (SteepCost - 1);
        cost = MathF.Max(cost, bend);
        // One that wades deeper than a wheel (a walker) goes through all it may at the shallows' cost.
        if (depth > 0) cost *= depth > Wade && deep <= Deep ? WadeCost : ShallowCost;
        return (byte)MathF.Min(Closed - 1, MathF.Round(cost * Unit));
    }

    /// <summary>
    /// Closes the block's cells a face of the collision crosses in the band above their ground: any face of the foliage's (rocks, wrecks), a
    /// building's only when steep (its floors are driven on). What is lower than a walker's step (<see cref="Reach.Step"/>) it steps on: it costs
    /// one that balances over its feet by its height, as far as those reach beside its way (<see cref="WalkerFooting.Wide"/>). False while some of
    /// the collision is not known yet.
    /// </summary>
    bool Stand(byte[] block, bool[]? sheer, float[] grounds, float x0, float z0)
    {
        if (statics is null) return true;

        var triangles = s_triangles ??= [];
        triangles.Clear();
        float wide = _reach.Feet?.Wide ?? 0;
        var min = new Vector3(x0 - wide, 0, z0 - wide);
        var max = new Vector3(x0 + Side * Cell + wide, 0, z0 + Side * Cell + wide);
        long clock = PlanClock.Start();
        bool whole;
        int buildings;

        // A plan's worker takes the collision from the patches kept for the plans (CollisionPatches: it waits for them); any other
        // thread asks the host for this block alone and goes on without what is not read yet.
        if (Patient) whole = (_patches ??= new CollisionPatches(statics, wide, !_reach.ThroughTrees)).Block((int)MathF.Round(x0 / (Side * Cell)), (int)MathF.Round(z0 / (Side * Cell)), triangles, out buildings);
        else
        {
            whole = statics.Buildings(min, max, triangles);
            buildings = triangles.Count;
            whole &= statics.Foliage(min, max, triangles, !_reach.ThroughTrees);
        }

        PlanClock.Stop(PlanClock.Work.Collision, clock);

        float low = _reach.Feet is null ? Step : _reach.Step;
        Vector3 extent = new(Cell / 2, (_reach.Height - low) / 2, Cell / 2), beside = extent + new Vector3(wide, Upright, wide);
        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            var (a, b, c) = (triangles[t], triangles[t + 1], triangles[t + 2]);
            var normal = Vector3.Cross(b - a, c - a);
            float length = normal.Length();
            if (length < DegenerateFace) continue;

            // A building's flat face is a floor to drive on; a rock's or a wreck's is not (a car climbed a scrap plate and hung on it).
            if (t < buildings && MathF.Abs(normal.Y) > FloorUp * length) continue;

            byte trips = 0;
            if (wide > 0)
            {
                var top = a.Y > b.Y ? a.Y > c.Y ? a : c : b.Y > c.Y ? b : c;
                trips = (byte)MathF.Round(_reach.Feet!.Cost((top.Y - Ground(top.X, top.Z)) / low) * Unit);
            }

            int i0 = Math.Max(0, (int)MathF.Floor((MathF.Min(a.X, MathF.Min(b.X, c.X)) - wide - x0) / Cell));
            int i1 = Math.Min(Side - 1, (int)MathF.Floor((MathF.Max(a.X, MathF.Max(b.X, c.X)) + wide - x0) / Cell));
            int k0 = Math.Max(0, (int)MathF.Floor((MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) - wide - z0) / Cell));
            int k1 = Math.Min(Side - 1, (int)MathF.Floor((MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) + wide - z0) / Cell));
            for (int k = k0; k <= k1; k++)
            {
                for (int i = i0; i <= i1; i++)
                {
                    int cell = k * Side + i;
                    if (block[cell] == Closed && sheer?[cell] != true) continue;

                    var centre = new Vector3(x0 + (i + 0.5f) * Cell, grounds[cell] + (low + _reach.Height) / 2, z0 + (k + 0.5f) * Cell);
                    if (WaterPaths.Grid.TriangleOverlapsBox(a - centre, b - centre, c - centre, extent))
                    {
                        block[cell] = Closed;
                        if (sheer is not null) sheer[cell] = false;
                    }
                    else if (trips > block[cell] && WaterPaths.Grid.TriangleOverlapsBox(a - centre, b - centre, c - centre, beside)) block[cell] = trips;
                }
            }
        }

        return whole;
    }
}
