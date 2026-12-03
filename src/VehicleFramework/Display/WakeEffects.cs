using System.Globalization;
using System.Numerics;
using Meitou.Data.World;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The foam a moving hull leaves on the water (README.md "Wakes"; display only): for the water vehicles nearest the camera that are afloat
/// and under way, a trail of foam from the end they leave behind and a wash at the end they push ahead, both of the base game's wading foam
/// (<c>mod/meitou_wake.pu</c>), flat on the water, sized by the hull's beam and a little by its speed. Each is one of three systems by rate,
/// picked by the speed over the beam, so the patches overlap behind a slow barge and a fast skiff alike. On tracked points renewed each
/// frame, so the foam stays where it was laid.
/// </summary>
sealed class WakeEffects(ModContext mod)
{
    /// <summary>
    /// The systems (<c>mod/meitou_wake.pu</c>): the trail and the wash, each by its rate (particles a second).
    /// </summary>
    const string Trail = "meitou_wake_trail_", Bow = "meitou_wake_bow_";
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

    readonly List<(VehicleSnapshot Vehicle, Vector3 Position, Quaternion Rotation, float Distance)> _offered = [];
    /// <summary>
    /// The system each hull keeps at each end ("trail", "bow").
    /// </summary>
    readonly Dictionary<(VehicleId Vehicle, string End), string> _kept = [];
    readonly HashSet<(VehicleId, string)> _wanted = [];
    bool _missingLogged;

    /// <summary>
    /// Whether <paramref name="v"/> is a hull in the water: a water vehicle whose body box's bottom is under the water level at
    /// <paramref name="position"/>.
    /// </summary>
    internal static bool Afloat(VehicleSnapshot v, Vector3 position) =>
        v.Definition.Medium == VehicleMedium.Water && position.Y - v.Definition.Size.Y / 2 < WorldWater.Height;

    /// <summary>
    /// Offers a vehicle drawn at this pose this frame.
    /// </summary>
    internal void Offer(VehicleSnapshot v, Vector3 position, Quaternion rotation, Vector3 camera)
    {
        if (MathF.Abs(v.Speed) < TrailFrom || !Afloat(v, position)) return;

        float d2 = Vector3.DistanceSquared(position, camera);
        if (d2 <= Reach * Reach) _offered.Add((v, position, rotation, d2));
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
            for (int i = 0; i < _offered.Count && i < MaxVehicles; i++) Foam(_offered[i].Vehicle, _offered[i].Position, _offered[i].Rotation);
        }

        _offered.Clear();
        if (_kept.Count == _wanted.Count) return;

        foreach (var key in _kept.Keys.Where(k => !_wanted.Contains(k)).ToArray())
        {
            mod.StopEffect(_kept[key], Anchor(key.Vehicle, key.End, default));
            _kept.Remove(key);
        }
    }

    /// <summary>
    /// Whether the wake systems are loaded; logs once when the particles are but the mod's are not.
    /// </summary>
    bool Available()
    {
        if (mod.HasEffect(Trail + "1")) return true;

        if (!_missingLogged && mod.HasEffect("WadingFoam"))
        {
            _missingLogged = true;
            mod.LogError($"the boats' wakes are off: the particle system {Trail}1 is not loaded (mod/meitou_wake.pu).");
        }

        return false;
    }

    /// <summary>
    /// One hull's foam: the trail from the end behind it, the wash at the end ahead once it is fast enough.
    /// </summary>
    void Foam(VehicleSnapshot v, Vector3 position, Quaternion rotation)
    {
        var d = v.Definition;
        float speed = MathF.Abs(v.Speed), way = MathF.Sign(v.Speed), beam = d.Size.X, half = d.Size.Z / 2;
        float size = beam / DrawnBeam * (0.7f + 0.3f * MathF.Min(1, speed / MathF.Max(d.TopSpeed, 1)));
        int rate = Rate(speed / (Spacing * 1.2f * beam));

        Keep(v.Id, "trail", Trail, rate, Surface(position, rotation, -way * half), size, true);
        Keep(v.Id, "bow", Bow, rate, Surface(position, rotation, way * (half - 0.3f * beam)), size * 0.8f, speed >= BowFrom);
    }

    /// <summary>
    /// The system rate nearest <paramref name="wanted"/> particles a second, by ratio.
    /// </summary>
    static int Rate(float wanted) => Rates.MinBy(r => MathF.Abs(MathF.Log(MathF.Max(wanted, 0.01f) / r)));

    /// <summary>
    /// The point on the water over the hull's centreline <paramref name="along"/> units ahead of its middle.
    /// </summary>
    static Vector3 Surface(Vector3 position, Quaternion rotation, float along) =>
        (position + Vector3.Transform(new Vector3(0, 0, along), rotation)) with { Y = WorldWater.Height + Lift };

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

        if (mod.KeepEffect(name, anchor.Sized(Math.Clamp(size, 0.05f, 100)).Lit(), Renewal)) _kept[key] = name;
        _wanted.Add(key);
    }

    /// <summary>
    /// The tracked point of one end's foam.
    /// </summary>
    static EffectAnchor Anchor(VehicleId id, string end, Vector3 at) =>
        EffectAnchor.Tracked(string.Create(CultureInfo.InvariantCulture, $"wake {end} {id.Value}"), at);
}
