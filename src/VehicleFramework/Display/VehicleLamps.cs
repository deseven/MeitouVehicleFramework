using System.Reflection;
using HarmonyLib;
using Meitou.Data.World;
using Meitou.Modding;

namespace VehicleFramework.Display;

/// <summary>
/// The framework's own lamps in the game's lighting (PATCHES.md "Moving lamps"): the engine has no way for a mod to add a lamp that moves, so a
/// Harmony prefix on the renderer's lamp update appends the lamps shown this frame to its moving ones (the list the characters' lanterns are
/// in), each drawn by its own <see cref="WorldLight.Rule"/>. Everything it needs of the engine is looked up by name and checked: when a piece is
/// missing or the patch fails, the lamps are not shown and nothing else changes.
/// </summary>
static class VehicleLamps
{
    /// <summary>
    /// The engine's lamps (internal there), the method patched and its list of moving lamps.
    /// </summary>
    const string LampsType = "Meitou.Game.Rendering.Objects.WorldLamps", UpdateMethod = "Update", MovingList = "Moving";

    /// <summary>
    /// How long shown lamps stay without being shown again (milliseconds): the mod's frame stops where the engine still draws (the title).
    /// </summary>
    const long StaleAfter = 250;

    /// <summary>
    /// Frames of shown lamps the patch may miss before it is reported as not running (a caller that inlined the patched method).
    /// </summary>
    const int MissedLimit = 600;

    /// <summary>
    /// The lamps shown last and when (<see cref="Environment.TickCount64"/>); swapped whole, as the patch may run on another thread.
    /// </summary>
    sealed record Shown(WorldLight[] Lamps, long At);

    static volatile Shown _shown = new([], 0);

    /// <summary>
    /// The engine's list of moving lamps, read off its lamps; null until <see cref="Install"/> succeeds and after a fault.
    /// </summary>
    static volatile PropertyInfo? _moving;

    /// <summary>
    /// The framework's context, for the log.
    /// </summary>
    static ModContext? _mod;

    /// <summary>
    /// Frames of shown lamps since the patch last ran, and whether it ever ran or was reported as not running.
    /// </summary>
    static int _missed;
    static bool _ran, _reported;

    /// <summary>
    /// Whether shown lamps reach the game.
    /// </summary>
    internal static bool Installed => _moving is not null;

    /// <summary>
    /// Patches the engine's lamp update (from the framework's <see cref="IMod.Initialize"/>). False, with the reason logged, when the engine no
    /// longer has what the patch needs or Harmony refuses it.
    /// </summary>
    internal static bool Install(ModContext mod)
    {
        _mod = mod;
        try
        {
            if (typeof(ModContext).Assembly.GetType(LampsType) is not { } lamps) return Refuse($"the engine has no {LampsType}");

            const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var updates = lamps.GetMethods(Own).Where(m => m.Name == UpdateMethod).ToArray();
            if (updates.Length != 1) return Refuse($"{LampsType} has {updates.Length} {UpdateMethod} methods");
            if (lamps.GetProperty(MovingList, Own) is not { CanRead: true } moving || moving.PropertyType != typeof(List<WorldLight>))
                return Refuse($"{LampsType}.{MovingList} is not a readable list of lamps");

            var prefix = new HarmonyMethod(typeof(VehicleLamps), nameof(BeforeUpdate));
            mod.Harmony.Patch(updates[0], prefix: prefix);
            if (Harmony.GetPatchInfo(updates[0])?.Prefixes.Any(p => p.owner == mod.Id) != true) return Refuse("the patch was not applied");

            _moving = moving;
            return true;
        }
        catch (Exception e)
        {
            return Refuse(e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// The lamps to draw this frame, in the world's space (host thread, every frame while there are any: lamps not shown again go out).
    /// </summary>
    internal static void Show(IReadOnlyList<WorldLight> lamps)
    {
        if (_moving is null) return;

        _shown = new([.. lamps], Environment.TickCount64);
        if (lamps.Count == 0 || _reported || ++_missed <= MissedLimit) return;

        _reported = true;
        _mod?.LogError("the lamps patch is installed but does not run; the vehicles' lights are not drawn.");
    }

    /// <summary>
    /// The prefix: the shown lamps join the engine's moving ones before it bins them. A fault puts the lamps out for the session; the game's own
    /// update always runs.
    /// </summary>
    static void BeforeUpdate(object __instance)
    {
        if (_moving is not { } moving) return;

        try
        {
            _missed = 0;
            if (!_ran)
            {
                _ran = true;
                _mod?.Log("the lamps patch runs.");
            }

            var shown = _shown;
            if (shown.Lamps.Length == 0 || Environment.TickCount64 - shown.At > StaleAfter) return;

            ((List<WorldLight>)moving.GetValue(__instance)!).AddRange(shown.Lamps);
        }
        catch (Exception e)
        {
            _moving = null;
            _mod?.LogError("the lamps patch failed and is off: " + e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// Logs why the lamps are not installed.
    /// </summary>
    static bool Refuse(string reason)
    {
        _mod?.LogError("the vehicles' lights are not available: " + reason + ".");
        return false;
    }
}
