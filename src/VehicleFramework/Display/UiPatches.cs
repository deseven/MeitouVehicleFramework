using System.Reflection;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;

namespace VehicleFramework.Display;

/// <summary>
/// The interface patches of the route map (PATCHES.md "Route map"): a picture node turned about its middle (the engine's painter turns
/// pictures, as the map's camera marker; a mod's node cannot ask for it), which draws the routes' lines, and the game's interface
/// hidden while the map shows (the engine's F7 switch, which no mod API sets). Each fails safe: without the first the routes are not
/// drawn, without the second the interface stays.
/// </summary>
static class UiPatches
{
    /// <summary>
    /// What a picture node's <see cref="UiNode.Argument"/> starts with to be turned: then the angle (radians clockwise, invariant).
    /// </summary>
    internal const string Turn = "vehicle-turn:";
    /// <summary>
    /// What a picture node's <see cref="UiNode.Argument"/> is to show the game's own map picture, the texture the overview's map
    /// shows (loaded with the interface, uploaded as it is stored): by its file a mod's node had it decoded again, a second late.
    /// </summary>
    internal const string Map = "vehicle-map";
    const string MapTexture = "GUI_Map.dds";

    const string ControlMethod = "Control", ChannelType = "Meitou.Game.DevTools.Agents.AgentChannel", PollMethod = "PollControl", HiddenField = "InterfaceHidden";

    static ModContext? _mod;
    static volatile bool _turns;
    static volatile object? _channel;
    static FieldInfo? _hidden;

    /// <summary>
    /// Whether turned pictures are drawn turned, and whether the interface can be hidden.
    /// </summary>
    internal static bool Turns => _turns;
    internal static bool Hides => _hidden is not null && _channel is not null;

    /// <summary>
    /// Installs both patches (from the framework's <see cref="IMod.Initialize"/>); each one refused is logged with its reason.
    /// </summary>
    internal static void Install(ModContext mod)
    {
        _mod = mod;
        const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        try
        {
            var controls = typeof(UiHost).GetMethods(Own).Where(m => m.Name == ControlMethod && m.ReturnType == typeof(UiControl)
                && m.GetParameters().FirstOrDefault()?.ParameterType == typeof(UiNode)).ToArray();
            if (controls.Length != 1) mod.LogError($"the route map's lines are not available: UiHost has {controls.Length} {ControlMethod} methods");
            else
            {
                mod.Harmony.Patch(controls[0], postfix: new HarmonyMethod(typeof(UiPatches), nameof(AfterControl)));
                _turns = Harmony.GetPatchInfo(controls[0])?.Postfixes.Any(p => p.owner == mod.Id) == true;
                if (!_turns) mod.LogError("the route map's lines are not available: the patch was not applied");
            }
        }
        catch (Exception e)
        {
            mod.LogError($"the route map's lines are not available: {e.GetType().Name}: {e.Message}");
        }

        try
        {
            var channel = typeof(ModContext).Assembly.GetType(ChannelType);
            var poll = channel?.GetMethods(Own).Where(m => m.Name == PollMethod).ToArray() ?? [];
            var hidden = channel?.GetField(HiddenField, Own);
            if (poll.Length != 1 || hidden?.FieldType != typeof(bool))
            {
                mod.LogError("the route map does not hide the interface: the engine's switch is not where it was");
                return;
            }

            mod.Harmony.Patch(poll[0], prefix: new HarmonyMethod(typeof(UiPatches), nameof(BeforePoll)));
            _hidden = hidden;
        }
        catch (Exception e)
        {
            mod.LogError($"the route map does not hide the interface: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// Hides or shows the game's interface as F7 does (host thread); the state it had, to put back (null: not available).
    /// </summary>
    internal static bool? Hide(bool hide)
    {
        if (_hidden is not { } field || _channel is not { } channel) return null;

        try
        {
            bool was = (bool)field.GetValue(channel)!;
            field.SetValue(channel, hide);
            return was;
        }
        catch (Exception e)
        {
            _hidden = null;
            _mod?.LogError($"the route map's interface switch failed and is off: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// The postfix: a picture node asking to be turned gets the painter's <c>ImageAngle</c>.
    /// </summary>
    static void AfterControl(UiNode node, UiControl __result)
    {
        try
        {
            if (!_turns || node.Kind != UiNodeKind.Image || __result.Properties is not Dictionary<string, string> properties) return;

            if (node.Argument == Map) properties["ImageTexture"] = MapTexture;
            else if (node.Argument.StartsWith(Turn, StringComparison.Ordinal)) properties["ImageAngle"] = node.Argument[Turn.Length..];
        }
        catch (Exception e)
        {
            _turns = false;
            _mod?.LogError($"the route map's lines patch failed and is off: {e.Message}");
        }
    }

    /// <summary>
    /// The prefix: remembers the engine's channel object, which holds the interface switch.
    /// </summary>
    static void BeforePoll(object __instance) => _channel ??= __instance;
}
