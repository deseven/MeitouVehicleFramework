using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.World;
using Meitou.Game.Rendering.Terrain;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// Tyre tracks in the game's ground trails (README.md "Tyre tracks", PATCHES.md "Tyre tracks"; Meitou's, drawn only with the <c>trails</c>
/// switch on): each new snapshot, every grounded wheel on soft ground near the camera's target presses a furrow from where its contact was to
/// where it is. The engine has no way for a mod to press the ground, so a Harmony postfix on the host's trail update hands the frame's
/// furrows to its trail renderer. Everything it needs of the engine is looked up by name and checked: when a piece is missing or the patch
/// fails, no tracks are pressed and nothing else changes.
/// </summary>
sealed class TyreTracks
{
    /// <summary>
    /// The host type, its trail update (patched), its world GPU field and that one's trail renderer field.
    /// </summary>
    const string HostType = "Meitou.Game.GameHost", UpdateMethod = "UpdateTrails", GpuField = "Gpu", TrailsField = "Trails";
    /// <summary>
    /// A tyre's width as a share of its radius (the wheel's shape, README.md "Physics").
    /// </summary>
    const float WidthShare = 0.7f;
    /// <summary>
    /// How far a contact may move between two snapshots and still be pressed as one furrow (units; farther: put there, a new track starts),
    /// and how much each furrow reaches past its ends (so the next joins it).
    /// </summary>
    const float MaxStep = 40, Overlap = 0.5f;
    /// <summary>
    /// The mass (kg) whose tyres press as deep as a foot; lighter press less, down to <see cref="LeastDepth"/>; the depth a furrow goes at
    /// most (of the trail's full depth).
    /// </summary>
    const float FullMass = 3000, LeastDepth = 0.5f, MostDepth = 1;
    /// <summary>
    /// The most furrows pressed in a frame.
    /// </summary>
    const int MaxStamps = 128;
    /// <summary>
    /// How far a tyre is still drawn into the ground from the camera's target (the trail renderer's coarse reach).
    /// </summary>
    static readonly float Reach = TerrainTrailRenderer.Reach;

    /// <summary>
    /// The frame's furrows waiting for the trail update; the patch may run on another thread.
    /// </summary>
    static readonly List<TrailStamp> Pending = [];
    /// <summary>
    /// The host's world GPU and its trail renderer fields; null until <see cref="Install"/> succeeds and after a fault.
    /// </summary>
    static volatile FieldInfo? _gpu, _trails;
    /// <summary>
    /// The framework's context, for the log.
    /// </summary>
    static ModContext? _log;
    /// <summary>
    /// Whether the patch ran.
    /// </summary>
    static bool _ran;

    /// <summary>
    /// Each wheel's last contact, by vehicle and wheel.
    /// </summary>
    readonly Dictionary<(int Vehicle, int Wheel), Vector3> _last = [];
    /// <summary>
    /// The snapshot last pressed from, and the world.
    /// </summary>
    WorldSnapshot? _pressed;
    int _world = -1;

    /// <summary>
    /// Patches the host's trail update (from the display's registration). False, with the reason logged, when the engine no longer has what the
    /// patch needs or Harmony refuses it.
    /// </summary>
    internal static bool Install(ModContext mod)
    {
        _log = mod;
        try
        {
            const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            if (typeof(ModContext).Assembly.GetType(HostType) is not { } host) return Refuse($"the engine has no {HostType}");

            var updates = host.GetMethods(Own).Where(m => m.Name == UpdateMethod && m.GetParameters().Length == 0).ToArray();
            if (updates.Length != 1) return Refuse($"{HostType} has {updates.Length} {UpdateMethod}() methods");
            if (host.GetField(GpuField, Own) is not { } gpu) return Refuse($"{HostType}.{GpuField} is gone");
            if (gpu.FieldType.GetField(TrailsField, Own) is not { } trails || trails.FieldType != typeof(TerrainTrailRenderer))
                return Refuse($"{gpu.FieldType.Name}.{TrailsField} is not the trail renderer");

            var postfix = new HarmonyMethod(typeof(TyreTracks), nameof(AfterUpdate));
            mod.Harmony.Patch(updates[0], postfix: postfix);
            if (Harmony.GetPatchInfo(updates[0])?.Postfixes.Any(p => p.owner == mod.Id) != true) return Refuse("the patch was not applied");

            (_gpu, _trails) = (gpu, trails);
            return true;
        }
        catch (Exception e)
        {
            return Refuse(e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// Once a frame (host thread): the furrows of the wheels since the last snapshot, with the trails on.
    /// </summary>
    internal void Update(ModFrame frame)
    {
        if (_world != frame.WorldNumber)
        {
            (_world, _pressed) = (frame.WorldNumber, null);
            _last.Clear();
            lock (Pending) Pending.Clear();
        }

        var snapshot = frame.Snapshot;
        if (_trails is null || !TerrainTrails.Enabled || ReferenceEquals(snapshot, _pressed)) return;

        _pressed = snapshot;
        var focus = frame.CameraTarget;
        lock (Pending)
        {
            foreach (var v in snapshot.Vehicles)
            {
                var flat = new Vector2(v.Position.X - focus.X, v.Position.Z - focus.Z);
                if (flat.LengthSquared() > (Reach + v.Definition.Radius) * (Reach + v.Definition.Radius)) continue;

                for (int w = 0; w < v.Wheels.Length; w++) Roll(v, w);
            }
        }

        if (_last.Count > 64 * 8) Forget(snapshot.Vehicles);
    }

    /// <summary>
    /// One wheel: a furrow from its last contact to this one when it stands on soft ground and moved, else a new track starts.
    /// </summary>
    void Roll(VehicleSnapshot v, int w)
    {
        var view = v.Wheels[w];
        var wheel = v.Definition.Wheels[w];
        var key = (v.Id.Value, w);
        var contact = v.World(wheel.Mount - new Vector3(0, view.Drop + wheel.Radius, 0));
        // A wheel that is not drawn leaves no track: it stands for what else carries the body there (those who pull it).
        float soft = wheel.Mesh is not null && view.Grounded && contact.Y > WorldWater.Height ? Softness(view.Ground) : 0;
        bool had = _last.Remove(key, out var last);
        if (soft <= 0) return;

        _last[key] = contact;
        var step = new Vector2(contact.X - last.X, contact.Z - last.Z);
        float length = step.Length();
        if (!had || length < 1e-3f || length > MaxStep || Pending.Count >= MaxStamps) return;

        float depth = Math.Clamp((v.Definition.Mass + v.Load) / FullMass, LeastDepth, MostDepth) * soft;
        var centre = new Vector2(contact.X + last.X, contact.Z + last.Z) / 2;
        float width = wheel.Radius * WidthShare;
        Pending.Add(new TrailStamp(centre, step / length, length + 2 * Overlap, width, depth, TrailKind.Drag));
    }

    /// <summary>
    /// How soft a ground type is for a tyre (0: it leaves nothing): sand the most, the ash, the dry flats and dirt less; grass, rock, floors and
    /// decks not at all.
    /// </summary>
    static float Softness(GroundType ground) => ground switch
    {
        GroundType.Sand => 1,
        GroundType.Snow => 0.8f,
        GroundType.Mud => 0.6f,
        GroundType.Dirt => 0.4f,
        _ => 0,
    };

    /// <summary>
    /// Forgets the wheels of vehicles that are gone.
    /// </summary>
    void Forget(IReadOnlyList<VehicleSnapshot> now)
    {
        foreach (var key in _last.Keys.Where(k => !now.Any(v => v.Id.Value == k.Vehicle)).ToArray()) _last.Remove(key);
    }

    /// <summary>
    /// The postfix: the waiting furrows go to the trail renderer, which the host made or kept this frame (none: the trails are off, they are
    /// dropped). A fault turns the tracks off for the session.
    /// </summary>
    static void AfterUpdate(object __instance)
    {
        if (_gpu is not { } gpu || _trails is not { } field) return;

        try
        {
            if (!_ran)
            {
                _ran = true;
                _log?.Log("the tyre tracks patch runs.");
            }

            lock (Pending)
            {
                if (Pending.Count == 0) return;

                if (gpu.GetValue(__instance) is { } world && field.GetValue(world) is TerrainTrailRenderer trails)
                    foreach (var stamp in Pending) trails.Stamp(stamp);

                Pending.Clear();
            }
        }
        catch (Exception e)
        {
            _gpu = null;
            _log?.LogError("the tyre tracks patch failed and is off: " + e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// Logs why the tracks are not installed.
    /// </summary>
    static bool Refuse(string reason)
    {
        _log?.LogError("the vehicles' tyre tracks are not available: " + reason + ".");
        return false;
    }
}
