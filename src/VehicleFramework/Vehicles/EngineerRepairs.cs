using System.Reflection;
using HarmonyLib;
using Meitou.Data.Gameplay.Ai;
using Meitou.Modding;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Vehicle repairs as work of the game's Engineer job (PATCHES.md "Engineer job"; README.md "Health", repair): the engine's job finds
/// building sites and doors only and no mod can add work to a game job, so two Harmony patches on its production system ask the framework
/// when the job finds none: a postfix on <c>Runnable</c> lets the job run while <see cref="VehicleRepairs.Wanted"/> has a vehicle for the
/// character, and a prefix on <c>StartJob</c> starts that repair (<see cref="VehicleRepairs.StartJob"/>) in place of the engine's start.
/// The engine's own work always comes first. Fails safe: when the engine no longer has what the patches need, or one faults, the Engineer
/// job is the game's alone and repairs are ordered from the vehicle's menu.
/// </summary>
static class EngineerRepairs
{
    /// <summary>
    /// The engine's methods the patches go on.
    /// </summary>
    const string RunnableMethod = "Runnable", StartMethod = "StartJob";

    /// <summary>
    /// The framework's context, for the log.
    /// </summary>
    static ModContext? _mod;
    /// <summary>
    /// Whether the patches are on (off before <see cref="Install"/> succeeds and after a fault), and whether one ran.
    /// </summary>
    static volatile bool _on;
    static bool _ran;

    /// <summary>
    /// Patches the production system's job check and start (from the framework's initialisation). False, with the reason logged, when the
    /// engine no longer has what the patches need or Harmony refuses them.
    /// </summary>
    internal static bool Install(ModContext mod)
    {
        _mod = mod;
        try
        {
            const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var system = typeof(Production.ProductionSystem);
            Type[] runnableShape = [typeof(World), typeof(int), typeof(CharacterCold), typeof(int)], startShape = [typeof(World), typeof(int), typeof(int)];
            if (system.GetMethod(RunnableMethod, Own, runnableShape) is not { } runnable || runnable.ReturnType != typeof(bool))
                return Refuse($"ProductionSystem.{RunnableMethod}(World, int, CharacterCold, int) is gone");
            if (system.GetMethod(StartMethod, Own, startShape) is not { } start || start.ReturnType != typeof(void))
                return Refuse($"ProductionSystem.{StartMethod}(World, int, int) is gone");
            if (!Named(runnable, "world", "slot", "cold", "k") || !Named(start, "world", "slot", "k")) return Refuse("the methods' parameters changed");

            mod.Harmony.Patch(runnable, postfix: new HarmonyMethod(typeof(EngineerRepairs), nameof(AfterRunnable)));
            mod.Harmony.Patch(start, prefix: new HarmonyMethod(typeof(EngineerRepairs), nameof(BeforeStart)));
            if (Harmony.GetPatchInfo(runnable)?.Postfixes.Any(p => p.owner == mod.Id) != true
                || Harmony.GetPatchInfo(start)?.Prefixes.Any(p => p.owner == mod.Id) != true)
                return Refuse("the patches were not applied");

            _on = true;
            return true;
        }
        catch (Exception e)
        {
            return Refuse(e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// Whether <paramref name="method"/>'s parameters have <paramref name="names"/> (the patches name them).
    /// </summary>
    static bool Named(MethodInfo method, params string[] names) => method.GetParameters().Select(p => p.Name).SequenceEqual(names);

    /// <summary>
    /// After the engine's check of list job <paramref name="k"/>: an Engineer job it cannot run can, while the framework has a vehicle
    /// for the character to repair.
    /// </summary>
    static void AfterRunnable(World world, int slot, CharacterCold cold, int k, ref bool __result)
    {
        if (__result || !_on) return;

        try
        {
            if ((uint)k >= (uint)cold.Jobs.Count || cold.Jobs[k].Type != TaskType.JobBuilder) return;
            if (world.SystemOf<VehicleSystem>() is not { Count: > 0 } vehicles || !vehicles.Repairs.Wanted(world, slot, cold)) return;

            __result = true;
            if (_ran) return;

            _ran = true;
            _mod?.Log("the engineer job patch runs.");
        }
        catch (Exception e)
        {
            Fault(e);
        }
    }

    /// <summary>
    /// Before the engine starts list job <paramref name="k"/>: an Engineer job the framework answered for starts its repair instead
    /// (false: the engine's start is skipped).
    /// </summary>
    static bool BeforeStart(World world, int slot, int k)
    {
        if (!_on) return true;

        try
        {
            var cold = world.Characters.Cold(slot);
            if (cold is null || (uint)k >= (uint)cold.Jobs.Count || cold.Jobs[k].Type != TaskType.JobBuilder) return true;

            return world.SystemOf<VehicleSystem>() is not { } vehicles || !vehicles.Repairs.StartJob(world, slot, k);
        }
        catch (Exception e)
        {
            Fault(e);
            return true;
        }
    }

    /// <summary>
    /// A fault inside a patch turns both off for the session.
    /// </summary>
    static void Fault(Exception e)
    {
        _on = false;
        _mod?.LogError("the engineer job patch failed and is off: " + e.GetType().Name + ": " + e.Message);
    }

    /// <summary>
    /// Logs why the patches are not there.
    /// </summary>
    static bool Refuse(string reason)
    {
        _mod?.LogError("the engineer job does not repair vehicles: " + reason + ".");
        return false;
    }
}
