using System.Reflection;
using HarmonyLib;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The seat a seat job's row names in the jobs list (PATCHES.md "Job labels"; README.md "Seat jobs"): the game's list shows a mod's job
/// by its type's name alone, so a postfix on its row text adds the vehicle and the seat ("Vehicle seat: Mule, Driver"). Display only.
/// Fails safe: without the patch the rows read "Vehicle seat".
/// </summary>
static class JobLabels
{
    /// <summary>
    /// The engine's jobs panel and its row text method.
    /// </summary>
    const string PanelType = "Meitou.Game.Ui.OrdersPanel", TextMethod = "JobRowText";

    /// <summary>
    /// The framework's context, for the log, and the snapshot on screen (null: none).
    /// </summary>
    static ModContext? _mod;
    static Func<WorldSnapshot?>? _shown;
    /// <summary>
    /// Whether the patch is on (off before <see cref="Install"/> succeeds and after a fault).
    /// </summary>
    static volatile bool _on;

    /// <summary>
    /// Patches the jobs panel's row text (from the display's registration). False, with the reason logged, when the engine no longer has
    /// what the patch needs or Harmony refuses it.
    /// </summary>
    internal static bool Install(ModContext mod, Func<WorldSnapshot?> shown)
    {
        (_mod, _shown) = (mod, shown);
        try
        {
            const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            if (typeof(ModContext).Assembly.GetType(PanelType) is not { } panel) return Refuse($"the engine has no {PanelType}");
            if (panel.GetMethod(TextMethod, Own, [typeof(Production.PermaJob)]) is not { } text || text.ReturnType != typeof(string))
                return Refuse($"{PanelType}.{TextMethod}(PermaJob) is gone");
            if (text.GetParameters()[0].Name != "job") return Refuse("the method's parameter changed");

            mod.Harmony.Patch(text, postfix: new HarmonyMethod(typeof(JobLabels), nameof(AfterText)));
            if (Harmony.GetPatchInfo(text)?.Postfixes.Any(p => p.owner == mod.Id) != true) return Refuse("the patch was not applied");

            _on = true;
            return true;
        }
        catch (Exception e)
        {
            return Refuse(e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// After the game made a job row's text: a seat job's gets its vehicle and seat, while that vehicle is in the world.
    /// </summary>
    static void AfterText(Production.PermaJob job, ref string __result)
    {
        if (!_on || job.Type != VehicleSeatJobs.Type) return;

        try
        {
            if (VehicleSeatJobs.Parse(job.Site) is not { } post) return;
            if (_shown?.Invoke()?.Vehicles.FirstOrDefault(v => v.Id == post.Vehicle) is not { } vehicle || post.Seat >= vehicle.Riders.Length) return;

            __result = Texts.Tr("{1}: {2}, {3}", __result, vehicle.Definition.Name, vehicle.Definition.SeatName(post.Seat));
        }
        catch (Exception e)
        {
            _on = false;
            _mod?.LogError("the job labels patch failed and is off: " + e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// Logs why the patch is not there.
    /// </summary>
    static bool Refuse(string reason)
    {
        _mod?.LogError("the seat jobs' rows do not name their seats: " + reason + ".");
        return false;
    }
}
