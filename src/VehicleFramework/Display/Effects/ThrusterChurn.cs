using System.Globalization;
using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The water a hull's side thrusters churn up (display only): for the hulls nearest the camera whose thrusters push
/// (<see cref="VehicleSnapshot.BowThruster"/>, <see cref="VehicleSnapshot.SternThruster"/>: fitted, the engine running, a side or a turn
/// asked of them and their push not faded with the hull's way), at each end that pushes, a patch of white water boiling up at the surface
/// beside its tunnel on the side its jet leaves (the hull goes the other way), as strong and as far out as its push: foam laid in the water
/// (<see cref="ModContext.LayWaterFoam"/>) and froth and a few drops over it (<c>mod/vehicle_spray.pu</c>), small next to a wake. None where
/// the tunnel is out of the water. The particles are left in the world (the water stays where it boiled); a system that stops is carried
/// on quietly with the hull until they are gone, as the bow's spray is (<see cref="CarriedLayer"/>).
/// </summary>
sealed class ThrusterChurn
{
    const string System = "vehicle_thruster_churn";
    /// <summary>
    /// How many hulls churn at once (the nearest to the camera) and how far from it (units).
    /// </summary>
    const int MaxHulls = 3;
    const float Reach = 2500;
    /// <summary>
    /// The share of a thruster's push under which it churns nothing.
    /// </summary>
    const float Least = 0.05f;
    /// <summary>
    /// The tunnel's diameter the system is drawn for (units), the share of the size its push adds to its least, and the size limits.
    /// </summary>
    const float DrawnDiameter = 12, PushSize = 0.6f, MinSize = 0.25f, MaxSize = 2.5f;
    /// <summary>
    /// How far out from the water line the jet boils up (tunnel diameters), how far its foam reaches at full push (diameters), the foam's
    /// width (diameters, no less than <see cref="MinFoamRadius"/> units) and its thickness at full push; how long a kept system emits past
    /// its last renewal (seconds).
    /// </summary>
    const float Out = 1, FoamReach = 3, FoamWidth = 0.8f, MinFoamRadius = 4, Foam = 0.45f, Renewal = 0.3f;
    static readonly int[] Sides = [-1, 1];

    readonly List<(VehicleSnapshot Vehicle, Vector3 Position, Quaternion Rotation, float Distance, bool Wants)> _offered = [];
    readonly CarriedLayers<(VehicleId Vehicle, bool Bow, int Side)> _layers;
    readonly HashSet<VehicleId> _seen = [];
    readonly ModContext _mod;

    internal ThrusterChurn(ModContext mod)
    {
        _mod = mod;
        _layers = new(static k => k.Vehicle, Play);
    }

    /// <summary>
    /// Offers a hull afloat or not (what it churned is carried on with it after its thrusters stop).
    /// </summary>
    internal void Offer(VehicleSnapshot v, Vector3 position, Quaternion rotation, Vector3 camera)
    {
        if (v.Definition.Medium != VehicleMedium.Water) return;

        float d2 = Vector3.DistanceSquared(position, camera);
        bool wants = (MathF.Abs(v.BowThruster) >= Least || MathF.Abs(v.SternThruster) >= Least) && d2 <= Reach * Reach;
        if (wants || _layers.Any) _offered.Add((v, position, rotation, d2, wants));
    }

    /// <summary>
    /// After the frame's offers, <paramref name="seconds"/> of game time after the last: the nearest hulls' churn kept, the rest carried on
    /// until it is gone, a gone hull's ended.
    /// </summary>
    internal void Show(float seconds)
    {
        _seen.Clear();
        _offered.Sort((a, b) => (b.Wants, a.Distance).CompareTo((a.Wants, b.Distance)));
        bool loaded = _mod.HasEffect(System);
        for (int i = 0; i < _offered.Count; i++)
        {
            var (v, position, rotation, _, wants) = _offered[i];
            bool near = loaded && wants && i < MaxHulls;
            if (near || _layers.Has(v.Id))
            {
                Churn(v, position, rotation, true, near ? v.BowThruster : 0, seconds);
                Churn(v, position, rotation, false, near ? v.SternThruster : 0, seconds);
            }
            _seen.Add(v.Id);
        }
        _offered.Clear();

        _layers.EndGone(_seen);
    }

    void Churn(VehicleSnapshot v, Vector3 position, Quaternion rotation, bool bow, float push, float seconds)
    {
        var d = v.Definition;
        var tunnel = HullThrust.Position(d, bow);
        float diameter = HullThrust.Diameter(d), half = HullOutline.HalfWidth(d, tunnel.Z), share = MathF.Abs(push);
        // The jet leaves on the side away from the hull's push.
        int leaves = push > 0 ? -1 : 1;
        var mouth = position + Vector3.Transform(new Vector3(leaves * half, tunnel.Y, tunnel.Z), rotation);
        bool churns = share >= Least && diameter > 0 && mouth.Y < _mod.WaterSurface(mouth);

        var outward = Vector3.Transform(new Vector3(leaves, 0, 0), rotation) with { Y = 0 };
        outward = outward.LengthSquared() > 1e-6f ? Vector3.Normalize(outward) : Vector3.UnitX;
        var side = mouth with { Y = 0 };
        var at = side + outward * (Out * diameter);
        at.Y = _mod.WaterSurface(at);
        if (churns)
        {
            var from = side with { Y = _mod.WaterSurface(side) };
            _mod.LayWaterFoam(from, at + outward * (FoamReach * diameter * share), MathF.Max(FoamWidth * diameter, MinFoamRadius), Foam * share);
        }

        float size = Math.Clamp(diameter / DrawnDiameter * (1 - PushSize + PushSize * share), MinSize, MaxSize);
        var turn = ThrownWater.Turn(outward);
        var tint = ThrownWater.Tint(v.Daylight);
        foreach (int s in Sides) _layers.Step((v.Id, bow, s), churns && s == leaves, at, turn, size, tint, seconds);
    }

    void Play((VehicleId Vehicle, bool Bow, int Side) key, int generation, Vector3 point, Quaternion turn, float? size, Vector3 tint)
    {
        var anchor = EffectAnchor.Tracked(string.Create(CultureInfo.InvariantCulture,
            $"thruster churn {(key.Bow ? "bow" : "stern")} {key.Side} {generation} {key.Vehicle.Value}"), point, turn);
        if (size is not { } kept) _mod.StopEffect(System, anchor);
        else _mod.KeepEffect(System, anchor.Sized(kept).LitTranslucent(), Renewal, tint);
    }
}
