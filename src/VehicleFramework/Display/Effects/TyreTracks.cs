using System.Numerics;
using Meitou.Game.Rendering.Terrain;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// Tyre tracks in the game's ground trails (drawn only with the player's Ground trails setting on): each new snapshot, every standing wheel and
/// belt near the camera's target presses a furrow from where its contact was to where it is (<see cref="TreadContact"/>), and every foot of a
/// walker that comes down there its sole's print. Whether the ground there takes a mark, and how deep, is the engine's to say
/// (<see cref="ModContext.PressGround"/>: how soft it is, water, floors and decks), as for the characters' own.
/// </summary>
sealed class TyreTracks(ModContext mod)
{
    /// <summary>
    /// How far a contact may move between two snapshots and still be pressed as one furrow (units; farther: put there, a new track starts).
    /// </summary>
    const float MaxStep = 40;
    /// <summary>
    /// The mass (kg) whose tyres press as deep as a foot; lighter press less, down to <see cref="LeastDepth"/>; the depth a furrow goes at
    /// most (of the trail's full depth).
    /// </summary>
    const float FullMass = 3000, LeastDepth = 0.5f, MostDepth = 1;
    /// <summary>
    /// The longest and widest mark the engine takes (units): a larger sole or strip is pressed as large as that.
    /// </summary>
    const float LargestMark = 64;
    /// <summary>
    /// The tracked wheels (8 each of 64 vehicles) above which the wheels of vehicles that are gone are forgotten.
    /// </summary>
    const int ForgetAbove = 64 * 8;
    /// <summary>
    /// The shortest move of a contact (units) that is pressed as a furrow.
    /// </summary>
    const float MinStep = 1e-3f;
    /// <summary>
    /// The shortest move of a long belt's half (units) that is pressed: its furrow is as wide as the belt lies across its way, which a shorter
    /// one, mostly the body's rocking, does not tell.
    /// </summary>
    const float BeltStep = 0.5f;
    /// <summary>
    /// How far a tyre is still drawn into the ground from the camera's target (the trail renderer's coarse reach).
    /// </summary>
    static readonly float Reach = TerrainTrailRenderer.Reach;

    readonly Dictionary<(int Vehicle, int Wheel, bool Rear), Vector3> _last = [];
    /// <summary>
    /// One vehicle's contacts, reused.
    /// </summary>
    readonly List<TreadContact> _contacts = [];
    /// <summary>
    /// Which of each walker's feet stood at the last snapshot.
    /// </summary>
    readonly Dictionary<int, bool[]> _stood = [];
    /// <summary>
    /// The snapshot last pressed from, and the world.
    /// </summary>
    WorldSnapshot? _pressed;
    int _world = -1;

    /// <summary>
    /// Once a frame (host thread): the furrows of the wheels and belts since the last snapshot, with the trails on.
    /// </summary>
    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            (_world, _pressed) = (frame.WorldNumber, null);
            _last.Clear();
            _stood.Clear();
        }

        var snapshot = frame.Snapshot;
        if (!TerrainTrails.Enabled || ReferenceEquals(snapshot, _pressed)) return;

        _pressed = snapshot;
        var focus = frame.CameraTarget;
        foreach (var v in snapshot.Vehicles)
        {
            var flat = new Vector2(v.Position.X - focus.X, v.Position.Z - focus.Z);
            if (flat.LengthSquared() > (Reach + v.Definition.Radius) * (Reach + v.Definition.Radius))
            {
                _stood.Remove(v.Id.Value);
                continue;
            }

            if (v.Definition.Walker is { } walker && v.Legs.Length == walker.Legs.Count && !v.Down) Tread(v, walker);
            else _stood.Remove(v.Id.Value);

            _contacts.Clear();
            TreadContact.Of(v, _contacts);
            foreach (var contact in _contacts) Roll(v, contact);
        }

        if (_last.Count > ForgetAbove) Forget(snapshot.Vehicles);
    }

    /// <summary>
    /// One contact: a furrow from its last place to this one when it stands and moved, else a new track starts.
    /// </summary>
    void Roll(VehicleSnapshot v, in TreadContact contact)
    {
        var key = (v.Id.Value, contact.Wheel, contact.Rear);
        bool had = _last.Remove(key, out var last);
        if (!contact.Stands) return;

        float length = new Vector2(contact.At.X - last.X, contact.At.Z - last.Z).Length();
        if (had && contact.Run > 0 && length < BeltStep)
        {
            _last[key] = last;
            return;
        }

        _last[key] = contact.At;
        if (!had || length < MinStep || length > MaxStep) return;

        Press((last.Y + contact.At.Y) / 2, contact.Furrow(last, v.Definition.Mass + v.Load));
    }

    /// <summary>
    /// A walker's feet: each one that came down since the last snapshot presses its print. One first seen stands and leaves none.
    /// </summary>
    void Tread(VehicleSnapshot v, WalkerDefinition walker)
    {
        bool known = _stood.TryGetValue(v.Id.Value, out var stood) && stood!.Length == v.Legs.Length;
        if (!known) _stood[v.Id.Value] = stood = new bool[v.Legs.Length];
        for (int i = 0; i < v.Legs.Length; i++)
        {
            var foot = v.Legs[i];
            if (known && foot.Planted && !stood![i]) Press(foot.Foot.Y, Print(walker.Legs[i], foot, v.Definition.Mass + v.Load));
            stood![i] = foot.Planted;
        }
    }

    /// <summary>
    /// The print of a foot under a walker of <paramref name="mass"/> (kg, its load included): as long and wide as its sole, the way its toes point.
    /// </summary>
    internal static TrailStamp Print(LegDefinition leg, in LegView foot, float mass) =>
        new(new Vector2(foot.Foot.X, foot.Foot.Z), new Vector2(MathF.Sin(foot.Yaw), MathF.Cos(foot.Yaw)), leg.Sole.Y, leg.Sole.X, Depth(mass), TrailKind.Press);

    /// <summary>
    /// How deep a <paramref name="mass"/> (kg) presses the softest ground (of the trail's full depth).
    /// </summary>
    internal static float Depth(float mass) => Math.Clamp(mass / FullMass, LeastDepth, MostDepth);

    /// <summary>
    /// Has the engine press a mark made <paramref name="height"/> up (world y), where the ground takes one.
    /// </summary>
    void Press(float height, in TrailStamp mark) =>
        mod.PressGround(new Vector3(mark.Centre.X, height, mark.Centre.Y), mark.Along, MathF.Min(mark.Length, LargestMark), MathF.Min(mark.Width, LargestMark),
            mark.Strength, mark.Kind);

    void Forget(IReadOnlyList<VehicleSnapshot> now)
    {
        foreach (var key in _last.Keys.Where(k => !now.Any(v => v.Id.Value == k.Vehicle)).ToArray()) _last.Remove(key);
        foreach (int id in _stood.Keys.Where(k => !now.Any(v => v.Id.Value == k)).ToArray()) _stood.Remove(id);
    }
}
