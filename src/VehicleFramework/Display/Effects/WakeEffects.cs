using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The foam a moving hull leaves on the water (display only): for the water vehicles nearest the camera that are afloat
/// and under way, a trail of foam from the end they leave behind and a wash at the end they push ahead, laid in the water itself
/// (<see cref="Laid"/>). Where the water takes none, both are particles of the base game's wading foam instead (<c>mod/vehicle_wake.pu</c>),
/// flat on the water, sized by the hull's beam and a little by its speed: each one of three systems by rate, picked by the speed over the
/// beam, so the patches overlap behind a slow barge and a fast skiff alike, on tracked points renewed each frame, so the foam stays where
/// it was laid.
/// </summary>
sealed class WakeEffects(ModContext mod)
{
    /// <summary>
    /// The systems (<c>mod/vehicle_wake.pu</c>): the trail and the wash, each by its rate (particles a second).
    /// </summary>
    const string Trail = "vehicle_wake_trail_", Bow = "vehicle_wake_bow_";
    static readonly int[] Rates = [1, 3, 9];
    /// <summary>
    /// The beam the systems are drawn for (units), and how many patch widths (1.2 beams) apart the patches of a trail lie.
    /// </summary>
    const float DrawnBeam = 10, Spacing = 0.5f;
    /// <summary>
    /// How many hulls leave foam at once (the nearest to the camera) and how far from it (units): the engine keeps 64 mod effects alive.
    /// </summary>
    const int MaxVehicles = 6;
    const float Reach = 2500;
    /// <summary>
    /// The speed a hull leaves a trail from, and its wash from (units per second); how long a kept effect emits past its last renewal (seconds).
    /// </summary>
    const float TrailFrom = 3, BowFrom = 8, Renewal = 0.5f;
    /// <summary>
    /// How far over the water the foam lies (units).
    /// </summary>
    const float Lift = 0.2f;
    /// <summary>
    /// A foam's size at rest and what the speed adds to it (as a share of the hull's top speed), as a share of the size for the hull's beam;
    /// how much smaller the wash is than the trail; a patch's width in beams; the least rate and the size limits the systems are asked for.
    /// </summary>
    const float RestSize = 0.7f, SpeedSize = 0.3f, BowSize = 0.8f, PatchWidth = 1.2f, MinWanted = 0.01f, MinSize = 0.05f, MaxSize = 100;
    /// <summary>
    /// How far inside the bow the wash lies, in beams.
    /// </summary>
    const float BowInset = 0.3f;

    readonly List<(VehicleSnapshot Vehicle, Vector3 Position, Quaternion Rotation, float Wet, float Distance)> _offered = [];
    /// <summary>
    /// The system each hull keeps at each end ("trail", "bow").
    /// </summary>
    readonly Dictionary<(VehicleId Vehicle, string End), string> _kept = [];
    readonly HashSet<(VehicleId, string)> _wanted = [];
    /// <summary>
    /// Laid foam: the trail's half width and the bow patch's half width and radius, in beams; how far inside the stern the trail starts, in
    /// beams; the least radius laid (units); the trail's thickness at rest and at top speed, and the bow's at top speed (under 1, so the foam is lace, not a sheet).
    /// </summary>
    const float TrailWidth = 0.6f, BowWidth = 0.3f, SternInset = 0.3f, MinFoamRadius = 4, TrailFoam = 0.35f, TopFoam = 0.7f, BowFoam = 0.5f;
    /// <summary>
    /// Where each hull's stern was when it last laid foam.
    /// </summary>
    readonly Dictionary<VehicleId, Vector3> _sterns = [];
    bool _missingLogged;

    /// <summary>
    /// Whether <paramref name="v"/> is a hull in the water: a water vehicle whose body box's bottom at <paramref name="position"/> is under
    /// the drawn water's <paramref name="surface"/> there.
    /// </summary>
    internal static bool Afloat(VehicleSnapshot v, Vector3 position, float surface) =>
        v.Definition.Medium == VehicleMedium.Water && position.Y - v.Definition.Size.Y / 2 < surface;

    /// <summary>
    /// Offers a hull afloat whose screw is <paramref name="wet"/> in the water (<see cref="VehicleSnapshot.Immersion"/>): none leaves no foam,
    /// and its laid foam is as thin as the share.
    /// </summary>
    internal void Offer(VehicleSnapshot v, Vector3 position, Quaternion rotation, Vector3 camera, float wet)
    {
        if (MathF.Abs(v.Speed) < TrailFrom || wet <= 0) return;

        float d2 = Vector3.DistanceSquared(position, camera);
        if (d2 <= Reach * Reach) _offered.Add((v, position, rotation, wet, d2));
    }

    /// <summary>
    /// After the frame's offers: the nearest hulls' foam kept, the others' stopped.
    /// </summary>
    internal void Show()
    {
        _wanted.Clear();
        if (_offered.Count > 0 && Available())
        {
            _offered.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            for (int i = 0; i < _offered.Count && i < MaxVehicles; i++) Foam(_offered[i].Vehicle, _offered[i].Position, _offered[i].Rotation, _offered[i].Wet);
        }

        _offered.Clear();
        if (_kept.Count == _wanted.Count) return;

        foreach (var key in _kept.Keys.Where(k => !_wanted.Contains(k)).ToArray())
        {
            mod.StopEffect(_kept[key], Anchor(key.Vehicle, key.End, default));
            _kept.Remove(key);
        }
    }

    internal void Forget(IReadOnlySet<int> present) => _sterns.KeepOnly(present, static k => k.Value);

    /// <summary>
    /// Whether the wake systems are loaded; logs once when the particles are but the mod's are not.
    /// </summary>
    bool Available()
    {
        if (mod.HasEffect(Trail + "1")) return true;

        if (!_missingLogged && mod.HasEffect("WadingFoam"))
        {
            _missingLogged = true;
            mod.LogError($"the boats' wakes are off: the particle system {Trail}1 is not loaded (mod/vehicle_wake.pu).");
        }

        return false;
    }

    void Foam(VehicleSnapshot v, Vector3 position, Quaternion rotation, float wet)
    {
        var d = v.Definition;
        float speed = MathF.Abs(v.Speed), way = MathF.Sign(v.Speed), beam = d.Size.X, half = d.Size.Z / 2;
        if (Laid(v.Id, position, rotation, beam, half, way, MathF.Min(1, speed / MathF.Max(d.TopSpeed, 1)), speed >= BowFrom, wet)) return;

        float size = beam / DrawnBeam * (RestSize + SpeedSize * MathF.Min(1, speed / MathF.Max(d.TopSpeed, 1)));
        int rate = Rate(speed / (Spacing * PatchWidth * beam));

        Keep(v.Id, "trail", Trail, rate, Surface(position, rotation, -way * half), size, true);
        Keep(v.Id, "bow", Bow, rate, Surface(position, rotation, way * (half - BowInset * beam)), size * BowSize, speed >= BowFrom);
    }

    /// <summary>
    /// The wake as foam laid in the water itself (<see cref="ModContext.LayWaterFoam"/>), which then lies in the waves and takes the
    /// look of the water's own foam: a band from where the stern was a frame ago to where it is, a little wider than the hull, and a
    /// patch across the bow, both thicker the nearer the hull is to its top speed (<paramref name="share"/>). False where the water
    /// takes none (the particles do it then).
    /// </summary>
    bool Laid(VehicleId id, Vector3 position, Quaternion rotation, float beam, float half, float way, float share, bool bow, float wet)
    {
        var stern = Surface(position, rotation, -way * (half - SternInset * beam));
        var from = _sterns.TryGetValue(id, out var last) && Vector3.Distance(last, stern) < half ? last : stern;
        _sterns[id] = stern;
        if (!mod.LayWaterFoam(from, stern, MathF.Max(TrailWidth * beam, MinFoamRadius), wet * (TrailFoam + (TopFoam - TrailFoam) * share))) return false;

        if (!bow) return true;

        var nose = Surface(position, rotation, way * (half - BowInset * beam));
        var across = Vector3.Transform(new Vector3(BowWidth * beam, 0, 0), rotation);
        mod.LayWaterFoam(nose - across, nose + across, MathF.Max(BowWidth * beam, MinFoamRadius), wet * BowFoam * share);
        return true;
    }

    /// <summary>
    /// The system rate nearest <paramref name="wanted"/> particles a second, by ratio.
    /// </summary>
    static int Rate(float wanted) => Rates.MinBy(r => MathF.Abs(MathF.Log(MathF.Max(wanted, MinWanted) / r)));

    /// <summary>
    /// The point on the drawn water over the hull's centreline <paramref name="along"/> units ahead of its middle.
    /// </summary>
    Vector3 Surface(Vector3 position, Quaternion rotation, float along)
    {
        var at = position + Vector3.Transform(new Vector3(0, 0, along), rotation);
        return at with { Y = mod.WaterSurface(at) + Lift };
    }

    /// <summary>
    /// Keeps the system of <paramref name="rate"/> at a hull's end while <paramref name="on"/> (another rate's stopped first), or stops it.
    /// </summary>
    void Keep(VehicleId id, string end, string system, int rate, Vector3 at, float size, bool on)
    {
        var key = (id, end);
        string name = system + rate.ToString(CultureInfo.InvariantCulture);
        var anchor = Anchor(id, end, at);
        if (_kept.TryGetValue(key, out var playing) && (!on || playing != name))
        {
            mod.StopEffect(playing, anchor);
            _kept.Remove(key);
        }

        if (!on) return;

        if (mod.KeepEffect(name, anchor.Sized(Math.Clamp(size, MinSize, MaxSize)).Lit(), Renewal)) _kept[key] = name;
        _wanted.Add(key);
    }

    static EffectAnchor Anchor(VehicleId id, string end, Vector3 at) =>
        EffectAnchor.Tracked(string.Create(CultureInfo.InvariantCulture, $"wake {end} {id.Value}"), at);
}
