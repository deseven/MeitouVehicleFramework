using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What the ground costs a ground vehicle to cross (README.md "Planning"), in cells of <see cref="Cell"/> units worked out a block at a time and
/// kept: a cell is closed where the ground (the terrain at full resolution) is steeper than 30°, a ridge would lift a body's wheels off it, the
/// water over it is too deep, or the collision stands in the band a body passes through above it (any face of a rock's or a wreck's, a
/// building's wall but not its floor); open ground costs more the steeper it is past 15° and the deeper its water. Pure reads of the ground and the
/// collision, safe on any thread; a block whose collision is still being read is worked out without it, at least <see cref="UnknownCost"/>
/// a cell, and not kept.
/// </summary>
internal sealed class GroundMap(FullTerrain terrain, Ragdolls.IRagdollEnvironment? statics, GroundKinds? types = null)
{
    /// <summary>
    /// A cell's edge (units).
    /// </summary>
    public const float Cell = 10;
    /// <summary>
    /// A closed cell's cost.
    /// </summary>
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
    const float Easy = 0.268f, Steep = 0.577f, SteepCost = 30;
    /// <summary>
    /// The band above the ground a body passes through (units): what is lower is driven over, what is higher is driven under.
    /// </summary>
    const float Step = 4, Top = 25;
    /// <summary>
    /// The least up of a collision face's normal that is a floor to drive on, not a wall (cos 30°).
    /// </summary>
    const float FloorUp = 0.866f;
    /// <summary>
    /// The water's depths that cost a little and much (units), their costs, and the depth that closes a cell.
    /// </summary>
    const float Wade = 5, Deep = 12, ShallowCost = 2, WadeCost = 6;
    /// <summary>
    /// The ground's bend (README.md "Planning"): the half span it is measured over (cells; about a wheelbase), the pull a crest may take off a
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
    const float Clearance = 5;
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
    /// The blocks worked out, by block column and row.
    /// </summary>
    readonly ConcurrentDictionary<(int X, int Z), Block> _blocks = new();

    /// <summary>
    /// A block's cells: each one's cost, its ground's height and its ground's type (<see cref="GroundType"/>; what a search's climb is
    /// measured by, <see cref="ClimbLimits"/>).
    /// </summary>
    sealed record Block(byte[] Costs, float[] Heights, byte[] Types);

    /// <summary>
    /// The collision's generation the blocks were worked out from.
    /// </summary>
    int _generation = statics?.Generation ?? 0;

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

    /// <summary>
    /// This thread's list of a block's collision triangles.
    /// </summary>
    [ThreadStatic] static List<Vector3>? s_triangles;

    /// <summary>
    /// The cell column or row of a coordinate.
    /// </summary>
    public static int CellOf(float at) => (int)MathF.Floor(at / Cell);

    /// <summary>
    /// The terrain's height at a point.
    /// </summary>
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
        if (now == _generation && _blocks.Count < Kept) return;

        _generation = now;
        _blocks.Clear();
    }

    /// <summary>
    /// Copies the costs of the cells from column <paramref name="x"/> and row <paramref name="z"/> on, <paramref name="side"/> each way, into
    /// <paramref name="costs"/> (row by row).
    /// </summary>
    public void Read(int x, int z, int side, byte[] costs) => Read(x, z, side, costs, null, null);

    /// <summary>
    /// As <see cref="Read(int, int, int, byte[])"/>, with each cell's ground height and type too.
    /// </summary>
    public void Read(int x, int z, int side, byte[] costs, float[]? heights, byte[]? types)
    {
        for (int bz = z >> Shift; bz <= (z + side - 1) >> Shift; bz++)
        {
            for (int bx = x >> Shift; bx <= (x + side - 1) >> Shift; bx++)
            {
                var block = _blocks.TryGetValue((bx, bz), out var known) ? known : Build(bx, bz);
                int x0 = Math.Max(x, bx << Shift), x1 = Math.Min(x + side, (bx + 1) << Shift);
                int z0 = Math.Max(z, bz << Shift), z1 = Math.Min(z + side, (bz + 1) << Shift);
                for (int cz = z0; cz < z1; cz++)
                {
                    int from = (cz - (bz << Shift)) * Side + x0 - (bx << Shift), to = (cz - z) * side + x0 - x;
                    Array.Copy(block.Costs, from, costs, to, x1 - x0);
                    if (heights is not null) Array.Copy(block.Heights, from, heights, to, x1 - x0);
                    if (types is not null) Array.Copy(block.Types, from, types, to, x1 - x0);
                }
            }
        }
    }

    /// <summary>
    /// The cell in column <paramref name="x"/> and row <paramref name="z"/>: its cost, its ground's height and type, its block worked out
    /// when it is not kept.
    /// </summary>
    public (byte Cost, float Height, byte Type) CellAt(int x, int z)
    {
        var block = _blocks.TryGetValue((x >> Shift, z >> Shift), out var known) ? known : Build(x >> Shift, z >> Shift);
        int at = (z & (Side - 1)) * Side + (x & (Side - 1));
        return (block.Costs[at], block.Heights[at], block.Types[at]);
    }

    /// <summary>
    /// Whether every block under the cells from column <paramref name="x"/> and row <paramref name="z"/> on, <paramref name="side"/> each
    /// way, is worked out and kept (its collision was read).
    /// </summary>
    public bool Known(int x, int z, int side)
    {
        for (int bz = z >> Shift; bz <= (z + side - 1) >> Shift; bz++)
            for (int bx = x >> Shift; bx <= (x + side - 1) >> Shift; bx++)
                if (!_blocks.ContainsKey((bx, bz))) return false;

        return true;
    }

    /// <summary>
    /// The cost of the cell at a point, when its block is worked out already (false: not yet).
    /// </summary>
    public bool TryAt(float x, float z, out byte cost)
    {
        int cx = CellOf(x), cz = CellOf(z);
        bool known = _blocks.TryGetValue((cx >> Shift, cz >> Shift), out var block);
        cost = known ? block!.Costs[(cz & (Side - 1)) * Side + (cx & (Side - 1))] : Closed;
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
        // The corners, and BendSpan more round the block for the bend.
        const int Wide = Side + 1 + 2 * BendSpan;
        float x0 = (bx << Shift) * Cell, z0 = (bz << Shift) * Cell;
        Span<float> heights = stackalloc float[Wide * Wide];
        for (int k = 0; k < Wide; k++)
            for (int i = 0; i < Wide; i++) heights[k * Wide + i] = Ground(x0 + (i - BendSpan) * Cell, z0 + (k - BendSpan) * Cell);

        var block = new byte[Side * Side];
        var grounds = new float[Side * Side];
        var kinds = new byte[Side * Side];
        bool typed = true;
        for (int k = 0; k < Side; k++)
        {
            for (int i = 0; i < Side; i++)
            {
                int corner = (k + BendSpan) * Wide + i + BendSpan;
                float a = heights[corner], b = heights[corner + 1], c = heights[corner + Wide], d = heights[corner + Wide + 1];
                grounds[k * Side + i] = (a + b + c + d) / 4;
                float rise = MathF.Max(MathF.Max(MathF.Abs(b - a), MathF.Abs(d - c)), MathF.Max(MathF.Abs(c - a), MathF.Abs(d - b)));
                float bend = MathF.Max(MathF.Max(Bend(heights, corner, Wide), Bend(heights, corner + 1, Wide)),
                    MathF.Max(Bend(heights, corner + Wide, Wide), Bend(heights, corner + Wide + 1, Wide)));
                float depth = WorldWater.Height - Ground(x0 + (i + 0.5f) * Cell, z0 + (k + 0.5f) * Cell);
                float ridge = MathF.Max(MathF.Max(Ridge(heights, corner, Wide), Ridge(heights, corner + 1, Wide)),
                    MathF.Max(Ridge(heights, corner + Wide, Wide), Ridge(heights, corner + Wide + 1, Wide)));
                block[k * Side + i] = ridge > Clearance ? Closed : Cost(rise / Cell, depth, bend);
                kinds[k * Side + i] = (byte)Type(x0 + (i + 0.5f) * Cell, z0 + (k + 0.5f) * Cell, rise / Cell, depth, ref typed);
            }
        }

        bool whole = Stand(block, grounds, x0, z0);
        if (!whole)
        {
            byte unknown = (byte)(UnknownCost * Unit);
            for (int c = 0; c < block.Length; c++)
                if (block[c] < unknown) block[c] = unknown;
        }

        var built = new Block(block, grounds, kinds);
        kept = whole && typed;
        if (kept) _blocks[(bx, bz)] = built;

        return built;
    }

    /// <summary>
    /// The ground's type at a point as a wheel there meets it (<see cref="VehicleDynamics.Surfaces"/>): water under the water level, else
    /// the terrain's where it is that steep; dirt, and <paramref name="known"/> false, while the terrain's maps load.
    /// </summary>
    GroundType Type(float x, float z, float slope, float depth, ref bool known)
    {
        if (depth > 0) return GroundType.Water;
        if (types is null) return GroundType.Dirt;

        return types.At(x, z);
    }

    /// <summary>
    /// The cost of the ground's bend at a corner of the heights (<paramref name="wide"/> a row): the speed a body may cross it at, from its
    /// curvature over <see cref="BendSpan"/> cells each way along X and Z (a crest's against <see cref="CrestPull"/>, a dip's against
    /// <see cref="DipPull"/>), as <see cref="BendSpeed"/> over it, squared; 1 for ground that bends too little to matter.
    /// </summary>
    static float Bend(Span<float> heights, int at, int wide)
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
    /// How far the ground at a corner of the heights stands above the line between the ground <see cref="RidgeSpan"/> cells each way, the most
    /// of along X and along Z (units; 0 or less: not a ridge).
    /// </summary>
    static float Ridge(Span<float> heights, int at, int wide)
    {
        float h = heights[at];
        float alongX = h - (heights[at - RidgeSpan] + heights[at + RidgeSpan]) / 2;
        float alongZ = h - (heights[at - RidgeSpan * wide] + heights[at + RidgeSpan * wide]) / 2;
        return MathF.Max(alongX, alongZ);
    }

    /// <summary>
    /// A cell's cost by its slope (rise over run), the depth of the water over it, and its bend's cost (<see cref="Bend"/>).
    /// </summary>
    internal static byte Cost(float slope, float depth, float bend = 1)
    {
        if (slope > Steep || depth > Deep) return Closed;

        float cost = slope <= Easy ? 1 : 1 + (slope - Easy) / (Steep - Easy) * (SteepCost - 1);
        cost = MathF.Max(cost, bend);
        if (depth > 0) cost *= depth > Wade ? WadeCost : ShallowCost;
        return (byte)MathF.Min(Closed - 1, MathF.Round(cost * Unit));
    }

    /// <summary>
    /// Closes the block's cells a face of the collision crosses in the band above their ground: any face of the foliage's (rocks, wrecks), a
    /// building's only when steep (its floors are driven on). False while some of the collision is not
    /// known yet.
    /// </summary>
    bool Stand(byte[] block, float[] grounds, float x0, float z0)
    {
        if (statics is null) return true;

        var triangles = s_triangles ??= [];
        triangles.Clear();
        var min = new Vector3(x0, 0, z0);
        var max = new Vector3(x0 + Side * Cell, 0, z0 + Side * Cell);
        long clock = PlanClock.Start();
        bool whole;
        int buildings;

        // A plan's worker takes the collision from the patches kept for the plans (CollisionPatches: it waits for them); any other
        // thread asks the host for this block alone and goes on without what is not read yet.
        if (Patient) whole = (_patches ??= new CollisionPatches(statics)).Block((int)MathF.Round(x0 / (Side * Cell)), (int)MathF.Round(z0 / (Side * Cell)), triangles, out buildings);
        else
        {
            whole = statics.Buildings(min, max, triangles);
            buildings = triangles.Count;
            whole &= statics.Foliage(min, max, triangles);
        }

        PlanClock.Stop(PlanClock.Work.Collision, clock);

        var extent = new Vector3(Cell / 2, (Top - Step) / 2, Cell / 2);
        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            var (a, b, c) = (triangles[t], triangles[t + 1], triangles[t + 2]);
            var normal = Vector3.Cross(b - a, c - a);
            float length = normal.Length();
            if (length < 1e-6f) continue;

            // A building's flat face is a floor to drive on; a rock's or a wreck's is not (a car climbed a scrap plate and hung on it).
            if (t < buildings && MathF.Abs(normal.Y) > FloorUp * length) continue;

            int i0 = Math.Max(0, (int)MathF.Floor((MathF.Min(a.X, MathF.Min(b.X, c.X)) - x0) / Cell));
            int i1 = Math.Min(Side - 1, (int)MathF.Floor((MathF.Max(a.X, MathF.Max(b.X, c.X)) - x0) / Cell));
            int k0 = Math.Max(0, (int)MathF.Floor((MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) - z0) / Cell));
            int k1 = Math.Min(Side - 1, (int)MathF.Floor((MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) - z0) / Cell));
            for (int k = k0; k <= k1; k++)
            {
                for (int i = i0; i <= i1; i++)
                {
                    if (block[k * Side + i] == Closed) continue;

                    var centre = new Vector3(x0 + (i + 0.5f) * Cell, grounds[k * Side + i] + (Step + Top) / 2, z0 + (k + 0.5f) * Cell);
                    if (WaterPaths.Grid.TriangleOverlapsBox(a - centre, b - centre, c - centre, extent)) block[k * Side + i] = Closed;
                }
            }
        }

        return whole;
    }
}
