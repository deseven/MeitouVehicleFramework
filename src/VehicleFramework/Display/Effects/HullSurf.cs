using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The open waves breaking on a hull (display only): for the hulls afloat nearest the camera, the drawn water (<see cref="ModContext.WaterAt"/>)
/// is read at points along the water line (its draft's, <see cref="HullDynamics.Draft"/>; <see cref="HullOutline"/>). A wave hits where the
/// water climbs the hull fast: a crest reaching it, the bow pitching down into the water. The climb is filtered over a fifth of a second (the
/// surface's fine ripples, crossed at speed, made a frame's climb mostly noise); it weighs more where the hull drives into the water (the bow
/// going ahead) and less on the side the waves come from behind (its lee: the hull's own rolling made the sheltered side throw as much).
/// While it is fast the hit lays foam in the water along the hull (<see cref="ModContext.LayWaterFoam"/>), so it takes the look of the sea's
/// own. Each time it rises past the spray's threshold the point throws at the hit's peak, and so do the points beside it the wave
/// reaches too, each by its own hit: a wave strikes a stretch of hull, hardest where it strikes first. What a point throws goes by how fast
/// the water met the hull there, in three layers (<see cref="Kind"/>, the systems in <c>mod/vehicle_spray.pu</c>): white water piling up
/// at the water line at every hit; from a hard one a sheet up the hull's side, thrown at that speed (times <see cref="Jet"/>), so it rises as
/// high as such a hit throws water and falls back at once; over the hardest a little fine spray left hanging. Each layer is many small
/// splashes spread along the piece of water line the point stands for, each where and when the crest gets there (by the waves' heading); a
/// point throws again only once its climb has fallen back. Calm water and a hull riding a long swell with it make nothing.
/// The splashes are no systems of their own: each hull keeps a few emitters on tracked points, each for one layer (<see cref="Runs"/>) and
/// moved to its next splash due once it has thrown for <see cref="Hold"/>, and stopped while none is due. So the cost is set by the emitters
/// (<see cref="NearRunners"/>, <see cref="FarRunners"/>, <see cref="MaxRunners"/>), not by the splashes. Thrown as streaks from a point at one
/// speed whatever the hit, falling at a quarter of gravity, they were fireworks, metres high over a hull the water had only nudged.
/// </summary>
sealed class HullSurf(ModContext mod)
{
    /// <summary>
    /// A splash's layer: the white water at the water line, the sheet up the hull's side (two systems, by its speed: a particle's life does
    /// not scale with the system), the fine spray over the hardest hits.
    /// </summary>
    enum Kind { Churn, SheetLow, SheetHigh, Haze }

    static readonly string[] Systems = ["vehicle_surf_churn", "vehicle_surf_sheet_1", "vehicle_surf_sheet_2", "vehicle_surf_haze"];
    /// <summary>
    /// How high each layer's water gets at size 1 (units), for whether a wave hides it (<see cref="WaterSight"/>).
    /// </summary>
    static readonly float[] Heights = [8, 5, 13, 20];
    /// <summary>
    /// The layer each of a hull's emitters throws, in the order they are given out: a hull with three has one for the white water and both
    /// sheets, the nearest one more for the white water, the fine spray and a third.
    /// </summary>
    static readonly Kind[] Runs = [Kind.Churn, Kind.SheetLow, Kind.SheetHigh, Kind.Churn, Kind.Haze, Kind.Churn];
    /// <summary>
    /// How many hulls are read at once (the nearest to the camera), how far from it (units), and how far they still splash (foam beyond).
    /// </summary>
    const int MaxHulls = 4;
    const float Reach = 2000, SplashReach = 1500;
    /// <summary>
    /// How long the climb is filtered over (seconds), and how much more a hit weighs where the point faces the way the hull goes (at its
    /// full speed ahead, by the share of its top speed).
    /// </summary>
    const float Filter = 0.2f, Drives = 0.5f;
    /// <summary>
    /// The weight of a hit on the hull's lee, and how far the point faces into the coming waves (the cosine) where it starts to grow from it and
    /// where it is whole. The lee is the waves' only: the share of a climb that is the hull itself coming down there (its middle line's fall, so
    /// a plunge off a crest or a bow pitching in, never its roll) throws on both sides alike.
    /// </summary>
    const float Lee = 0.15f, LeeFrom = -0.4f, LeeFull = 0.4f;
    /// <summary>
    /// A hit's speed (units per second the water climbs the hull, weighed) that lays foam and that lays it at its thickest; how far under the
    /// water line the water may still be and count as reaching the hull (units).
    /// </summary>
    const float FoamFrom = 4, FoamFull = 15, Touch = 3;
    /// <summary>
    /// A hit's speed that throws spray and that throws its largest; the share of the threshold the hit must fall back under before the point
    /// throws again; how much bigger the sharpest crest's white water is (fold 1).
    /// </summary>
    const float SprayFrom = 10, SprayFull = 20, Rearm = 0.4f, SharpSplash = 0.3f;
    /// <summary>
    /// The share of the threshold a point beside a throwing one needs to throw with it, and how many points either way it spreads to.
    /// </summary>
    const float Spread = 0.5f;
    const int SpreadReach = 3;
    /// <summary>
    /// The foam along the hull: its radius in beams with its least and most (units), its strength at the least and the full hit.
    /// </summary>
    const float FoamRadius = 0.15f, MinFoamRadius = 3, MaxFoamRadius = 8, WeakFoam = 0.2f, FullFoam = 0.6f;
    /// <summary>
    /// The most foam stamps a frame (the engine takes 64, the wakes use some) and the frame gap past which nothing is measured.
    /// </summary>
    const int MaxFoam = 32;
    const float Gap = 0.25f;
    /// <summary>
    /// The white water's scale at the least and the full hit, how far each splash's own strays from its scale either way (a share), the beam
    /// it is drawn for (units), with the least and most that scales it by, and how far ahead of the point a splash starts by the hull's speed
    /// there (seconds).
    /// </summary>
    const float WeakChurn = 0.8f, FullChurn = 1.4f, Stray = 0.2f, DrawnBeam = 30, MinBeamSize = 0.8f, MaxBeamSize = 1.3f, Lead = 0.15f;
    /// <summary>
    /// How much faster than the water met the hull a sheet leaves it (water struck is squeezed out faster than it came), the speed (units per
    /// second) a sheet is thrown from, the fastest one, the speed from which it is the higher system's and from which fine spray hangs over it;
    /// the speeds the two systems throw at their own scale (their fastest drops: <c>mod/vehicle_spray.pu</c>). A sheet's scale is its speed over
    /// its system's, which scales its drops too.
    /// </summary>
    const float Jet = 1.8f, SheetFrom = 30, MaxLaunch = 70, HighFrom = 45, HazeFrom = 52, LowSpeed = 30, HighSpeed = 50;
    /// <summary>
    /// How many splashes of white water and of a sheet a throw makes per <see cref="Span"/> of water line (units) its point stands for, and
    /// the most one point makes of either.
    /// </summary>
    const float ChurnSplashes = 10, SheetSplashes = 5, Span = 14;
    const int MaxPerThrow = 30;
    /// <summary>
    /// How fast a crest is taken to travel along its heading (units per second), which spaces a throw's splashes in time along the hull, the
    /// most it spaces them by and a random spread on top (seconds).
    /// </summary>
    const float Celerity = 60, MaxDelay = 0.4f, Jitter = 0.05f;
    /// <summary>
    /// How long an emitter throws one splash (seconds: its particles are the system's rates times this), how long a kept emitter lasts past its
    /// last renewal, how long a splash may wait for a free emitter before it is dropped, and how early one may be thrown so that an emitter
    /// goes on rather than stopping and starting again (each start is a new system, drawn until its particles are gone).
    /// </summary>
    const float Hold = 1f / 30, Renewal = 0.1f, MaxWait = 0.25f, Early = 1f / 30;
    /// <summary>
    /// The emitters the nearest hull and each further one keep, the most among all hulls, and the splashes a hull holds waiting.
    /// </summary>
    const int NearRunners = 6, FarRunners = 3, MaxRunners = 12, MaxPending = 96;
    /// <summary>
    /// A splash waiting to be thrown: its layer, when, where (on the water, ahead of the hull by its motion until then), the way out from
    /// the hull and its scale.
    /// </summary>
    record struct Splash(Kind Kind, float Due, Vector3 At, Vector3 Outward, float Size);

    /// <summary>
    /// A hull's probes and what each read: the water over its point of the water line a frame ago (units), the filtered climb, where the
    /// point was, whether it may throw (the climb fell back since its last throw), and the peak of a hit rising past the threshold (0: none);
    /// this frame's surface there, the way out, the point's motion, the crest's fold and heading, and the weighed hit (0: none). Then its
    /// emitters (the tracked point's name, where it throws, until when, whether it plays), its splashes waiting, and when each side was last
    /// struck (game seconds).
    /// </summary>
    sealed class Hull(VehicleId id, Vector3 size, HullOutline.Probe[] probes)
    {
        public readonly Vector3 Size = size;
        public readonly HullOutline.Probe[] Probes = probes;
        public readonly float[] Over = new float[probes.Length];
        public readonly float[] Climb = new float[probes.Length];
        public readonly float[] Middle = new float[probes.Length];
        public readonly float[] Plunge = new float[probes.Length];
        public readonly Vector3[] At = new Vector3[probes.Length];
        public readonly bool[] Armed = new bool[probes.Length];
        public readonly float[] Peak = new float[probes.Length];
        public readonly Vector3[] Surface = new Vector3[probes.Length];
        public readonly Vector3[] Outward = new Vector3[probes.Length];
        public readonly Vector3[] Motion = new Vector3[probes.Length];
        public readonly float[] Fold = new float[probes.Length];
        public readonly Vector2[] Heading = new Vector2[probes.Length];
        public readonly float[] Hit = new float[probes.Length];
        public bool Known;

        public readonly string[] Names = [.. Enumerable.Range(0, NearRunners).Select(r => string.Create(CultureInfo.InvariantCulture, $"hull surf {id.Value} {r}"))];
        public readonly EffectAnchor[] Throwing = new EffectAnchor[NearRunners];
        public readonly float[] Until = new float[NearRunners];
        public readonly bool[] Running = new bool[NearRunners];
        public readonly Splash[] Pending = new Splash[MaxPending];
        public int Waiting;
    }

    readonly List<(VehicleSnapshot Vehicle, Vector3 Position, Quaternion Rotation, float Line, float Distance)> _offered = [];
    readonly Dictionary<VehicleId, Hull> _hulls = [];
    readonly HashSet<VehicleId> _read = [];
    float _clock;
    Vector3 _tint = Vector3.One;
    Vector3 _eye;
    readonly Func<Vector3, float> _surface = mod.WaterSurface;
    int _stamps;
    /// <summary>
    /// The points that threw this frame, with their hits' peak speeds.
    /// </summary>
    readonly List<(int Probe, float Speed)> _thrown = [];

    internal void Offer(VehicleSnapshot v, Vector3 position, Quaternion rotation, Vector3 camera)
    {
        if (v.Ramps.Any(r => r.Lowered > 0)) return;

        float d2 = Vector3.DistanceSquared(position, camera);
        _eye = camera;
        var d = v.Definition;
        if (d2 <= Reach * Reach) _offered.Add((v, position, rotation, HullDynamics.Draft(d, d.Hull ?? new WaterHull(), d.Mass + v.Load) - d.Size.Y / 2, d2));
    }

    /// <summary>
    /// After the frame's offers, <paramref name="seconds"/> of game time after the last: the nearest hulls read, the others forgotten.
    /// </summary>
    internal void Show(float seconds)
    {
        _read.Clear();
        if (seconds > 0)
        {
            _clock += seconds;
            _stamps = 0;
            _offered.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            if (_offered.Count > 0) _tint = ThrownWater.Tint(_offered[0].Vehicle.Daylight);
            int budget = Systems.All(mod.HasEffect) ? MaxRunners : 0;
            for (int i = 0; i < _offered.Count && i < MaxHulls; i++)
            {
                var (v, position, rotation, line, distance) = _offered[i];
                int runners = distance <= SplashReach * SplashReach ? Math.Min(i == 0 ? NearRunners : FarRunners, budget) : 0;
                budget -= runners;
                Read(v, position, rotation, line, seconds, runners);
                _read.Add(v.Id);
            }
        }
        else foreach (var o in _offered) _read.Add(o.Vehicle.Id);

        _offered.Clear();
        if (_hulls.Count > _read.Count)
            foreach (var id in _hulls.Keys.Where(id => !_read.Contains(id)).ToArray())
            {
                Run(_hulls[id], 0);
                _hulls.Remove(id);
            }
    }

    void Read(VehicleSnapshot v, Vector3 position, Quaternion rotation, float line, float seconds, int runners)
    {
        var size = v.Definition.Size;
        if (!_hulls.TryGetValue(v.Id, out var hull) || hull.Size != size)
        {
            if (hull is not null) Run(hull, 0);
            _hulls[v.Id] = hull = new Hull(v.Id, size, HullOutline.Probes(v.Definition));
        }

        bool measured = hull.Known && seconds <= Gap;
        hull.Known = true;
        var ahead = ThrownWater.Flat(Vector3.Transform(Vector3.UnitZ * MathF.Sign(v.Speed), rotation));
        float going = Math.Clamp(MathF.Abs(v.Speed) / MathF.Max(v.Definition.TopSpeed, 1), 0, 1);
        _thrown.Clear();
        for (int i = 0; i < hull.Probes.Length; i++)
        {
            var at = position + Vector3.Transform(new Vector3(hull.Probes[i].At.X, line, hull.Probes[i].At.Y), rotation);
            float middle = position.Y + Vector3.Transform(new Vector3(0, line, hull.Probes[i].At.Y), rotation).Y;
            if (Measure(hull, i, at, middle, rotation, measured, seconds, ahead, going) is { } speed) _thrown.Add((i, speed));
        }

        foreach (var (i, speed) in _thrown)
        {
            Throw(hull, i, speed, runners > 0);
            SpreadFrom(hull, i, -1, runners > 0);
            SpreadFrom(hull, i, 1, runners > 0);
        }
        Run(hull, runners);
    }

    /// <summary>
    /// Reads point <paramref name="i"/> of the water line, now at <paramref name="at"/>, the hull's middle line abreast of it at height
    /// <paramref name="middle"/>: its filtered climb and weighed hit, the foam a fast one lays; the peak speed of a hit past its peak that throws
    /// (null: none).
    /// </summary>
    float? Measure(Hull hull, int i, Vector3 at, float middle, Quaternion rotation, bool measured, float seconds, Vector3 ahead, float going)
    {
        var probe = hull.Probes[i];
        var water = mod.WaterAt(at);
        float over = water.Height - at.Y;
        var (wasOver, wasAt, wasMiddle) = (hull.Over[i], hull.At[i], hull.Middle[i]);
        (hull.Over[i], hull.At[i], hull.Middle[i], hull.Hit[i]) = (over, at, middle, 0);
        if (!measured)
        {
            (hull.Climb[i], hull.Plunge[i], hull.Armed[i], hull.Peak[i]) = (0, 0, true, 0);
            return null;
        }

        var outward = ThrownWater.Flat(Vector3.Transform(new Vector3(probe.Out.X, 0, probe.Out.Y), rotation));
        float follow = 1 - MathF.Exp(-seconds / Filter);
        hull.Climb[i] += ((over - wasOver) / seconds - hull.Climb[i]) * follow;
        hull.Plunge[i] += ((wasMiddle - middle) / seconds - hull.Plunge[i]) * follow;
        float plunging = hull.Climb[i] > 0 ? Math.Clamp(hull.Plunge[i] / hull.Climb[i], 0, 1) : 0;
        float hit = hull.Climb[i] * Weight(outward, ahead, going, water.Heading, plunging);
        if (hit < SprayFrom * Rearm) hull.Armed[i] = true;
        if (over < -Touch) return null;

        hull.Hit[i] = hit;
        (hull.Surface[i], hull.Outward[i], hull.Motion[i], hull.Fold[i], hull.Heading[i]) =
            (at with { Y = water.Height }, outward, (at - wasAt) / seconds, water.Fold, water.Heading);
        if (hit >= FoamFrom) Foam(hull.Surface[i], outward, probe.Length, hull.Size.X, Share(hit, FoamFrom, FoamFull));
        return Peaked(hull, i, hit);
    }

    /// <summary>
    /// What a hit weighs at a point facing <paramref name="outward"/>: more where the hull drives into the water, less on its lee from waves
    /// travelling along <paramref name="heading"/> (none: no lee), but for the share of the climb that is the hull's own fall
    /// (<paramref name="plunging"/>, 0 to 1).
    /// </summary>
    internal static float Weight(Vector3 outward, Vector3 ahead, float going, Vector2 heading, float plunging)
    {
        float drives = 1 + Drives * going * MathF.Max(0, Vector3.Dot(outward, ahead));
        if (heading == Vector2.Zero) return drives;

        float facing = -(outward.X * heading.X + outward.Z * heading.Y);
        float t = Math.Clamp((facing - LeeFrom) / (LeeFull - LeeFrom), 0, 1);
        float lee = Lee + (1 - Lee) * t * t * (3 - 2 * t);
        return drives * (lee + (1 - lee) * plunging);
    }

    /// <summary>
    /// A hit past the threshold throws once, at its peak: the peak's speed when it has just passed (null: not now).
    /// </summary>
    static float? Peaked(Hull hull, int i, float hit)
    {
        if (hull.Armed[i] && hit >= SprayFrom) hull.Peak[i] = MathF.Max(hull.Peak[i], hit);
        if (hull.Peak[i] <= 0 || hit >= hull.Peak[i]) return null;

        float peak = hull.Peak[i];
        (hull.Peak[i], hull.Armed[i]) = (0, false);
        return peak;
    }

    /// <summary>
    /// The points beside a throwing one, going <paramref name="way"/> along the water line, that the wave reaches too throw with it, each by its
    /// own hit, until one it does not.
    /// </summary>
    void SpreadFrom(Hull hull, int from, int way, bool splashes)
    {
        for (int k = 1; k <= SpreadReach; k++)
        {
            int j = from + way * k;
            if (j < 0 || j >= hull.Probes.Length || hull.Hit[j] < SprayFrom * Spread) return;
            if (!hull.Armed[j]) continue;

            (hull.Peak[j], hull.Armed[j]) = (0, false);
            Throw(hull, j, hull.Hit[j], splashes);
        }
    }

    /// <summary>
    /// Point <paramref name="i"/> throws for a hit of <paramref name="speed"/> (with <paramref name="splashes"/>): white water along the piece
    /// of water line it stands for, a sheet over it from a hard hit and fine spray from the hardest, each splash due when the crest reaches it.
    /// </summary>
    void Throw(Hull hull, int i, float speed, bool splashes)
    {
        if (!splashes) return;

        float beam = Math.Clamp(MathF.Pow(hull.Size.X / DrawnBeam, 0.25f), MinBeamSize, MaxBeamSize);
        float churn = (WeakChurn + (FullChurn - WeakChurn) * Share(speed, SprayFrom * Spread, SprayFull)) * beam
            * (1 + SharpSplash * MathF.Min(1, MathF.Max(0, hull.Fold[i])));
        Scatter(hull, i, Kind.Churn, ChurnSplashes, churn);
        float launch = MathF.Min(MaxLaunch, Jet * speed);
        if (launch < SheetFrom) return;

        if (launch < HighFrom) Scatter(hull, i, Kind.SheetLow, SheetSplashes, launch / LowSpeed);
        else Scatter(hull, i, Kind.SheetHigh, SheetSplashes, launch / HighSpeed);
        if (launch >= HazeFrom) Queue(hull, new Splash(Kind.Haze, _clock, hull.Surface[i] + hull.Motion[i] with { Y = 0 } * Lead, hull.Outward[i], beam));
    }

    /// <summary>
    /// Queues point <paramref name="i"/>'s splashes of one layer: <paramref name="per"/> for each <see cref="Span"/> of its piece of water
    /// line, spread along it, each due when the crest reaches it, at <paramref name="scale"/> with its own stray.
    /// </summary>
    void Scatter(Hull hull, int i, Kind kind, float per, float scale)
    {
        float length = hull.Probes[i].Length;
        int count = Math.Clamp((int)MathF.Round(length * per / Span), 1, MaxPerThrow);
        var outward = hull.Outward[i];
        var along = Vector3.Cross(Vector3.UnitY, outward);
        var motion = hull.Motion[i] with { Y = 0 };
        // The crest reaches the piece's points in turn along its heading: the one it meets first throws first.
        var heading = hull.Heading[i];
        float facing = along.X * heading.X + along.Z * heading.Y;
        float first = MathF.Abs(facing) * length / 2;
        for (int n = 0; n < count; n++)
        {
            float offset = ((n + Random.Shared.NextSingle()) / count - 0.5f) * length;
            float delay = MathF.Min(MaxDelay, (offset * facing + first) / Celerity) + Jitter * Random.Shared.NextSingle();
            var at = hull.Surface[i] + along * offset + motion * (Lead + delay);
            Queue(hull, new Splash(kind, _clock + delay, at, outward, scale * (1 + Stray * (2 * Random.Shared.NextSingle() - 1))));
        }
    }

    static void Queue(Hull hull, Splash splash)
    {
        if (hull.Waiting < MaxPending) hull.Pending[hull.Waiting++] = splash;
    }

    /// <summary>
    /// The hull's first <paramref name="runners"/> emitters each throw the next splash of its layer due once the last has had its
    /// <see cref="Hold"/>, kept on its tracked point; an emitter with none due, or past <paramref name="runners"/>, stops (its particles live out). Splashes that waited
    /// past <see cref="MaxWait"/> are dropped.
    /// </summary>
    void Run(Hull hull, int runners)
    {
        int kept = 0;
        for (int p = 0; p < hull.Waiting; p++)
            if (hull.Pending[p].Due >= _clock - MaxWait) hull.Pending[kept++] = hull.Pending[p];
        hull.Waiting = kept;

        for (int r = 0; r < NearRunners; r++)
        {
            if (r < runners && _clock >= hull.Until[r])
            {
                hull.Until[r] = 0;
                if (Due(hull, Runs[r], hull.Running[r]) is { } splash)
                {
                    // The water was read at the point's throw, up to half a second and some metres from here: one splash in ten set by that started
                    // half a metre or more over the water (or under it).
                    var on = splash.At with { Y = mod.WaterAt(splash.At).Height };
                    // The system's +z turned to the way out, its x along the hull.
                    var turn = ThrownWater.Turn(splash.Outward);
                    hull.Throwing[r] = EffectAnchor.Tracked(hull.Names[r], on, turn).Sized(splash.Size).LitTranslucent().AtFullResolution();
                    // A splash a wave hides from the camera is not thrown (WaterSight).
                    if (!WaterSight.Hidden(_surface, _eye, on, Heights[(int)splash.Kind] * splash.Size)) hull.Until[r] = _clock + Hold;
                }
            }

            if (r < runners && _clock < hull.Until[r]) hull.Running[r] = mod.KeepEffect(Systems[(int)Runs[r]], hull.Throwing[r], Renewal, _tint);
            else if (hull.Running[r])
            {
                mod.StopEffect(Systems[(int)Runs[r]], hull.Throwing[r]);
                hull.Running[r] = false;
            }
        }
    }

    /// <summary>
    /// Takes the splash of <paramref name="kind"/> waiting longest that is due now, or <see cref="Early"/> from now for an emitter that is
    /// throwing (null: none).
    /// </summary>
    Splash? Due(Hull hull, Kind kind, bool throwing)
    {
        float by = _clock + (throwing ? Early : 0);
        for (int p = 0; p < hull.Waiting; p++)
        {
            if (hull.Pending[p].Kind != kind || hull.Pending[p].Due > by) continue;

            var splash = hull.Pending[p];
            Array.Copy(hull.Pending, p + 1, hull.Pending, p, hull.Waiting - p - 1);
            hull.Waiting--;
            return splash;
        }
        return null;
    }

    /// <summary>
    /// Foam along the hull at a hit: a band the length of water line the probe stands for, just outside it.
    /// </summary>
    void Foam(Vector3 at, Vector3 outward, float length, float beam, float share)
    {
        if (_stamps >= MaxFoam) return;

        float radius = Math.Clamp(FoamRadius * beam, MinFoamRadius, MaxFoamRadius);
        var middle = at + outward * (radius * 0.3f);
        var reach = Vector3.Cross(Vector3.UnitY, outward) * (length / 2);
        if (mod.LayWaterFoam(middle - reach, middle + reach, radius, WeakFoam + (FullFoam - WeakFoam) * share)) _stamps++;
    }

    /// <summary>
    /// How far <paramref name="value"/> is from <paramref name="from"/> to <paramref name="full"/>, 0 to 1.
    /// </summary>
    static float Share(float value, float from, float full) => Math.Clamp((value - from) / (full - from), 0, 1);
}
