using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The white water a hull under way throws off its bow (display only): for the hulls nearest the camera that are afloat and going ahead,
/// kept up at both sides of the stem (<c>mod/vehicle_spray.pu</c>). The same water as a wave's on the hull (<see cref="HullSurf"/>):
/// white water that leaves the stem and runs aft along the hull's water line (<see cref="HullOutline"/>), sized by the hull's speed, so
/// it runs faster and further the faster the hull goes; and over it, from the Froude number (its speed over √(g × its length)) where a
/// bow wave breaks, the sheet the bow lifts, thrown out and aft as fast as a share of the hull's speed, so its height goes by the speed
/// (torn clumps and streaks at one speed, falling at a quarter of gravity, hung over the bow as a cloud; thrown out from the hull, the
/// white water stood off it). Its particles stay in the bow's frame (the systems' <c>keep_local</c>): thrown in the world, they fell
/// behind a fast hull and the spray seemed to start half way along it. On tracked points renewed each frame.
/// When a layer stops throwing (the bow out of the water, too slow, hidden by a wave, the hull no longer among the nearest) it is carried on with
/// the bow until its particles are gone (<see cref="CarriedLayer"/>).
/// </summary>
sealed class BowSpray
{
    static readonly string[] Systems = ["vehicle_bow_churn", "vehicle_bow_sheet"];
    const int Churn = 0, Sheet = 1;
    /// <summary>
    /// How many hulls throw spray at once (the nearest to the camera) and how far from it (units).
    /// </summary>
    const int MaxHulls = 4;
    const float Reach = 2500;
    /// <summary>
    /// The Froude numbers the white water and the sheet over it start at.
    /// </summary>
    const float From = 0.12f, SheetFrom = 0.25f;
    /// <summary>
    /// Where the white water leaves, aft of the stem along the water line, and how far aft of that its way along the hull is taken to
    /// (beams); how far out from the hull it is aimed, as a share of its way along it (the white water's and the sheet's).
    /// </summary>
    const float StemAft = 0.04f, Run = 0.4f, Out = 0.12f, SheetOut = 0.6f;
    /// <summary>
    /// The hull's speed the white water is drawn for (units per second) and the least and most it is sized by: the size scales its speed
    /// along the hull, how far it gets and its particles, so it grows with the hull's speed. How long a kept system emits past its last
    /// renewal (seconds).
    /// </summary>
    const float DrawnSpeed = 50, MinSize = 0.35f, MaxSize = 1.8f, Renewal = 0.3f;
    /// <summary>
    /// How high the white water gets at size 1 (units, for whether a wave hides it); the sheet's speed up as a share of the hull's, the
    /// speed the system is drawn at (units per second), and the least and most it is sized by (a planing skiff's spray goes out flat, not
    /// up by its speed).
    /// </summary>
    const float Height = 8, Lift = 0.6f, SheetSpeed = 25, MinSheet = 0.6f, MaxSheet = 1.8f;
    static readonly int[] Sides = [-1, 1];

    readonly List<(VehicleSnapshot Vehicle, Vector3 Position, Quaternion Rotation, float Froude, float Distance, bool Wants)> _offered = [];
    readonly CarriedLayers<(VehicleId Vehicle, int Side, int Layer)> _layers;
    readonly HashSet<VehicleId> _seen = [];
    readonly ModContext _mod;
    readonly Func<Vector3, float> _surface;
    Vector3 _eye;

    internal BowSpray(ModContext mod)
    {
        _mod = mod;
        _surface = mod.WaterSurface;
        _layers = new(static k => k.Vehicle, Play);
    }

    /// <summary>
    /// Offers a hull with its screw <paramref name="wet"/> in the water (0: not afloat). Every hull is offered, so that spray it threw is
    /// carried on with it after it stops.
    /// </summary>
    internal void Offer(VehicleSnapshot v, Vector3 position, Quaternion rotation, Vector3 camera, float wet)
    {
        float froude = v.Speed / MathF.Sqrt(VehiclePhysics.Gravity * MathF.Max(v.Definition.Size.Z, 1));
        float d2 = Vector3.DistanceSquared(position, camera);
        _eye = camera;
        bool wants = v.Speed > 0 && wet > 0 && !v.Ramps.Any(r => r.Lowered > 0) && froude > From && d2 <= Reach * Reach;
        if (wants || _layers.Any) _offered.Add((v, position, rotation, froude, d2, wants));
    }

    /// <summary>
    /// After the frame's offers, <paramref name="seconds"/> of game time after the last: the nearest hulls' spray kept, the rest carried on
    /// until it is gone, a gone hull's ended.
    /// </summary>
    internal void Show(float seconds)
    {
        _seen.Clear();
        _offered.Sort((a, b) => (b.Wants, a.Distance).CompareTo((a.Wants, b.Distance)));
        bool loaded = Systems.All(_mod.HasEffect);
        for (int i = 0; i < _offered.Count; i++)
        {
            var (v, position, rotation, froude, _, wants) = _offered[i];
            Spray(v, position, rotation, froude, loaded && wants && i < MaxHulls, seconds);
            _seen.Add(v.Id);
        }
        _offered.Clear();

        _layers.EndGone(_seen);
    }

    void Spray(VehicleSnapshot v, Vector3 position, Quaternion rotation, float froude, bool throws, float seconds)
    {
        if (!throws && !_layers.Has(v.Id)) return;

        var d = v.Definition;
        float churn = Math.Clamp(v.Speed / DrawnSpeed, MinSize, MaxSize);
        float sheet = Math.Clamp(Lift * v.Speed / SheetSpeed, MinSheet, MaxSheet);
        var tint = ThrownWater.Tint(v.Daylight);
        foreach (int side in Sides)
        {
            var (at, outward) = HullOutline.FromStem(d, side, StemAft * d.Size.X);
            var aft = HullOutline.FromStem(d, side, (StemAft + Run) * d.Size.X).At - at;
            var point = position + Vector3.Transform(new Vector3(at.X, 0, at.Y), rotation);
            point.Y = _mod.WaterSurface(point);
            // A wave between the camera and the bow hides it: nothing new is thrown there (what flies is carried on).
            bool seen = throws && !WaterSight.Hidden(_surface, _eye, point, Height * churn);

            var along = ThrownWater.Flat(Vector3.Transform(new Vector3(aft.X, 0, aft.Y), rotation));
            var away = ThrownWater.Flat(Vector3.Transform(new Vector3(outward.X, 0, outward.Y), rotation));
            _layers.Step((v.Id, side, Churn), seen, point, ThrownWater.Turn(along + away * Out), churn, tint, seconds);
            _layers.Step((v.Id, side, Sheet), seen && froude >= SheetFrom, point, ThrownWater.Turn(along + away * SheetOut), sheet, tint, seconds);
        }
    }

    void Play((VehicleId Vehicle, int Side, int Layer) key, int generation, Vector3 point, Quaternion turn, float? size, Vector3 tint)
    {
        var anchor = Anchor(key.Vehicle, key.Side, key.Layer, generation, point, turn);
        if (size is not { } kept) _mod.StopEffect(Systems[key.Layer], anchor);
        else _mod.KeepEffect(Systems[key.Layer], anchor.Sized(kept).LitTranslucent().AtFullResolution(), Renewal, tint);
    }

    static EffectAnchor Anchor(VehicleId id, int side, int layer, int generation, Vector3 at, Quaternion turn) =>
        EffectAnchor.Tracked(string.Create(CultureInfo.InvariantCulture, $"bow spray {side} {layer} {generation} {id.Value}"), at, turn);
}
