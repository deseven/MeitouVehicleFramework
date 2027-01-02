using System.Numerics;
using Meitou.Data.World;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// Hands the drawn water to the simulation (<see cref="DrawnWaves"/>): every frame, for each hull afloat, the drawn surface
/// (<see cref="ModContext.WaterSurface"/>) on a lattice fixed in the world over its footprint, grown by a margin and by the way it makes in
/// <see cref="LeadSeconds"/> (the tick reads it a frame or two later), stamped with the world's moment the frame shows. How fast the water
/// rises at each node is its change since a sample at least a tick older (the lattice is the world's, so the nodes are the same). Its
/// spacing is a share of the hull's beam: a narrow boat reads the chop it rocks in, a ship the waves it lies on. Each of the framework's shells
/// in flight whose arc comes down on waves within <see cref="ShellLookSeconds"/> gets a small patch of its own round where it meets the drawn
/// surface now (at most 64 nodes and three reads to find the point, a frame), so a shot that misses a hull's water still bursts on the waves. A new world starts with
/// none. Host thread. Also the console's <c>vehicle-waves</c> (dev tools): what the simulation reads under each hull against the drawn water.
/// </summary>
sealed class WaveSampler(ModContext mod, DrawnWaves waves)
{
    /// <summary>
    /// The lattice's spacing as a share of the beam, its least and most (units); the margin round the footprint (units) and the seconds of way
    /// it is grown by.
    /// </summary>
    const float BeamShare = 0.34f, MinSpacing = 6, MaxSpacing = 40, Margin = 8, LeadSeconds = 0.3f;
    /// <summary>
    /// How far over the water's level a hull's bottom may be and still be sampled (units): one thrown off a crest falls back into it.
    /// </summary>
    const float Clear = 60;
    /// <summary>
    /// The ticks a sample must be older to measure the water's rate against, and the most.
    /// </summary>
    const double RateTicks = 1, RateStale = 15;

    /// <summary>
    /// Each hull's sample the rates are measured against, and its last patch (whose rates stand until a new measure).
    /// </summary>
    Dictionary<int, DrawnWaves.Patch> _reference = [], _last = [];
    /// <summary>
    /// The same for each shell, by its number.
    /// </summary>
    Dictionary<int, DrawnWaves.Patch> _shellReference = [], _shellLast = [];
    int _world = -1;

    /// <summary>
    /// A shell's patch: its spacing and its reach round where it comes down (units; a coarser lattice missed the chop by several units), how
    /// long before it comes down it is sampled (seconds), and the times its point is found again on the drawn surface after the level's (the
    /// waves move a shell's point along its way by about their height).
    /// </summary>
    const float ShellSpacing = 4, ShellReach = 12, ShellLookSeconds = 1;
    const int ShellFinds = 3;

    internal void Update(ModFrame frame)
    {
        if (frame.WorldNumber != _world)
        {
            _world = frame.WorldNumber;
            (_reference, _last, _shellReference, _shellLast) = ([], [], [], []);
            waves.Publish(new Dictionary<int, DrawnWaves.Patch>());
        }

        if (frame.Snapshot.Extra<VehicleViews>() is not { } views) return;

        var before = frame.PreviousSnapshot;
        double ticks = before.Tick + (frame.Snapshot.Tick - before.Tick) * (double)frame.Alpha;
        var hulls = new Patches(ticks, _reference, _last);
        foreach (var v in views.All)
        {
            var d = v.Definition;
            if (d.Medium != VehicleMedium.Water || v.Destroyed || v.Position.Y - d.Size.Y / 2 > WorldWater.Height + Clear) continue;

            float spacing = Math.Clamp(BeamShare * d.Size.X, MinSpacing, MaxSpacing);
            float reach = new Vector2(d.Size.X, d.Size.Z).Length() / 2 + Margin + MathF.Abs(v.Speed) * LeadSeconds;
            hulls.Add(this, v.Id.Value, v.Position, reach, spacing);
        }

        var shells = new Patches(ticks, _shellReference, _shellLast);
        foreach (var s in views.Shells)
            if (Down(s) is { } point) shells.Add(this, s.Id, point, ShellReach, ShellSpacing);

        (_reference, _last, _shellReference, _shellLast) = (hulls.References, hulls.Sampled, shells.References, shells.Sampled);
        waves.Publish(hulls.Sampled, shells.Sampled);
    }

    /// <summary>
    /// One frame's patches of one kind, sampled against the last frame's (<paramref name="reference"/>, <paramref name="last"/>), by key.
    /// </summary>
    sealed class Patches(double ticks, Dictionary<int, DrawnWaves.Patch> reference, Dictionary<int, DrawnWaves.Patch> last)
    {
        public Dictionary<int, DrawnWaves.Patch> Sampled { get; } = [];
        public Dictionary<int, DrawnWaves.Patch> References { get; } = [];

        public void Add(WaveSampler sampler, int key, Vector3 at, float reach, float spacing)
        {
            var old = reference.GetValueOrDefault(key);
            var patch = sampler.Sample(at, reach, spacing, ticks, old, last.GetValueOrDefault(key));
            Sampled[key] = patch;
            References[key] = old is not null && ticks - old.Ticks < RateTicks && ticks >= old.Ticks ? old : patch;
        }
    }

    /// <summary>
    /// Where shell <paramref name="s"/>'s arc meets the drawn water as it stands now (null: it does not come down on waves): its point on the
    /// level, found again on the surface there a few times.
    /// </summary>
    Vector3? Down(ShellView s)
    {
        float gravity = s.Definition.Gravity;
        Vector3 At(float t) => s.Position + s.Velocity * t + new Vector3(0, -gravity * t * t / 2, 0);
        if (When(s, gravity, WorldWater.Height) is not { } t || t > ShellLookSeconds) return null;

        var point = At(t);
        float surface = mod.WaterSurface(point);
        if (surface == WorldWater.Height) return null;

        for (int i = 1; i < ShellFinds && When(s, gravity, surface) is { } next; i++)
        {
            point = At(next);
            surface = mod.WaterSurface(point);
        }

        return point;
    }

    /// <summary>
    /// The seconds from now until shell <paramref name="s"/> comes down to <paramref name="height"/> (null: it never does).
    /// </summary>
    static float? When(ShellView s, float gravity, float height)
    {
        float under = s.Velocity.Y * s.Velocity.Y + 2 * gravity * (s.Position.Y - height);
        if (!(under >= 0)) return null;

        float t = (s.Velocity.Y + MathF.Sqrt(under)) / gravity;
        return t >= 0 ? t : null;
    }

    /// <summary>
    /// The drawn water on the lattice of <paramref name="spacing"/> over <paramref name="reach"/> round <paramref name="centre"/>.
    /// </summary>
    DrawnWaves.Patch Sample(Vector3 centre, float reach, float spacing, double ticks, DrawnWaves.Patch? old, DrawnWaves.Patch? last)
    {
        int i0 = (int)MathF.Floor((centre.X - reach) / spacing), k0 = (int)MathF.Floor((centre.Z - reach) / spacing);
        int columns = (int)MathF.Ceiling((centre.X + reach) / spacing) - i0 + 1, rows = (int)MathF.Ceiling((centre.Z + reach) / spacing) - k0 + 1;
        var heights = new float[columns * rows];
        var rates = new float[heights.Length];
        bool measured = old is not null && old.Spacing == spacing && ticks - old.Ticks is >= RateTicks and <= RateStale;
        // Not measured this frame: the last measure stands.
        var from = measured ? old : last is not null && last.Spacing == spacing ? last : null;
        for (int k = 0; k < rows; k++)
        {
            for (int i = 0; i < columns; i++)
            {
                int at = k * columns + i;
                heights[at] = mod.WaterSurface(new Vector3((i0 + i) * spacing, WorldWater.Height, (k0 + k) * spacing));
                if (from is null) continue;

                int oi = i0 + i - from.I0, ok = k0 + k - from.K0;
                if (oi < 0 || ok < 0 || oi >= from.Columns || ok >= from.Rows) continue;

                int was = ok * from.Columns + oi;
                rates[at] = measured ? (heights[at] - from.Heights[was]) / (float)(ticks - from.Ticks) : from.Rates[was];
            }
        }

        return new DrawnWaves.Patch(ticks, spacing, i0, k0, columns, rows, heights, rates);
    }

    /// <summary>
    /// The console's <c>vehicle-waves</c>: for each hull its share of the waves, the height the simulation reads under its middle (as sampled
    /// a frame ago, the share in) against the drawn water there now, and its screw's immersion.
    /// </summary>
    internal string Report(ConsoleCommandContext c)
    {
        var hulls = c.Snapshot.Extra<VehicleViews>()?.All.Where(v => v.Definition.Medium == VehicleMedium.Water && !v.Destroyed).ToList() ?? [];
        if (hulls.Count == 0) return "no hulls";

        double ticks = c.Snapshot.Tick;
        return string.Join('\n', hulls.Select(v =>
        {
            var read = waves.At(v.Id, v.Position.X, v.Position.Z, ticks);
            float drawn = mod.WaterSurface(v.Position) - WorldWater.Height;
            string sim = read is { } r ? (WorldWater.Height + (r.Height - WorldWater.Height) * v.SeaShare - WorldWater.Height).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "none";
            return string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{v.Id.Value} {v.Definition.Id}: share {v.SeaShare:0.00}, read {sim}, drawn {drawn:0.00}, bottom {v.Position.Y - v.Definition.Size.Y / 2 - WorldWater.Height:0.00}, screw {v.Immersion:0.00}, rough {v.Roughness:0.00}{(v.TooRough ? " (no ramp)" : "")}");
        }));
    }
}
