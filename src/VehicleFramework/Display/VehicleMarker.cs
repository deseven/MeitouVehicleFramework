using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Game.Rendering.Gpu;
using Meitou.Game.Rendering.Overlays;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// How the movement marker shows: the game's own, the game's own sized by the view (an order to a vehicle), or what a steered vehicle does (direct
/// control).
/// </summary>
enum MarkerLook
{
    Stock,
    Order,
    Steered,
}

/// <summary>
/// The game's movement marker where the selected characters drive vehicles (PATCHES.md "Vehicle marker"): as large on the screen from near as from
/// far, whatever the vehicle (decided with the user), and a blue one of its own while one is under direct control
/// (<see cref="VehicleSnapshot.Steered"/>), so the player sees whether the held button steers yet or the click was an order. An arrow shows the
/// vehicle's course (<see cref="VehicleSnapshot.Course"/>, <see cref="CourseArrow"/>): its tail points the way it sets off (its nose's, its stern's
/// when it backs, sideways when it slides), its head, at the point, the way it ends up going; it lies level in the world, so it reads against the
/// vehicle beside it. How hard the vehicle is driven (<see cref="SteeredCourse.Power"/>) is how much of the tail is lit, from the head back: all of
/// the arrow is blue at full power, the rest of the tail dark and see-through at less (decided with the user). A vehicle that stops, the point being
/// at its body, has a stop sign turned to the eye (<see cref="StopSign"/>, decided with the user). Both are drawn over the scene. Fails safe: without
/// the patches the game's marker stays as it is.
/// </summary>
static class VehicleMarker
{
    const string DrawMethod = "Draw", AppendMethod = "Append", MeshField = "_marker", MeshFile = "position.mesh";

    static readonly Vector3 Blue = new(0.2f, 0.6f, 1);
    /// <summary>
    /// The unlit part of the arrow's tail: its colour, and how much of what is under it that covers.
    /// </summary>
    static readonly Vector3 Dark = new(0.03f, 0.06f, 0.1f);
    const float DarkCover = 0.5f;
    /// <summary>
    /// The brightest of the red, green and blue of the marker's own colour where nothing hides it; behind something it is darker.
    /// </summary>
    const float OwnBrightness = 0.694f;
    /// <summary>
    /// The height of the game's marker as it draws it (units).
    /// </summary>
    const float OwnHeight = 12.5f;
    /// <summary>
    /// The height of the game's marker and the length of a straight arrow (what the stop sign is sized by too), as shares of the distance from the eye (the view is 0.83 of it high).
    /// </summary>
    const float OrderShare = 0.07f, ArrowShare = 0.09f;
    /// <summary>
    /// The least angle the arrow and the stop sign are looked down at from (radians, 40 degrees): from a lower eye they are tilted up toward it, or
    /// they were a line.
    /// </summary>
    const float LeastPitch = 40 * MathF.PI / 180;
    /// <summary>
    /// The share of their brightness the sun gives, less than the marker's own half: at night a broad face was dark.
    /// </summary>
    const float ArrowContrast = 0.25f;

    /// <summary>
    /// What this frame's marker is drawn for: whether one of the driven vehicles is steered, and the course of the first that has one.
    /// </summary>
    sealed record Driven(bool Steered, SteeredCourse? Course);

    /// <summary>
    /// The renderer's own draw of a part of its vertices.
    /// </summary>
    delegate void DrawPart(MarkerRenderer renderer, IGpuCommandList cmd, (int First, int Count) mesh, Vector3 relative, Matrix4x4 turn, Vector4 c,
        float contrast);

    static ModContext? _log;
    static volatile bool _on, _fresh;
    static bool _ran;
    static AccessTools.FieldRef<MarkerRenderer, (int First, int Count)>? _mesh;
    static DrawPart? _draw;
    /// <summary>
    /// The arrows' vertices in the renderer's buffer, from the one bent furthest to the right on, and the stop sign's (none: it was made before the
    /// patch, and direct control shows by the colour alone).
    /// </summary>
    static (int First, int Count)[] _arrows = [];
    static (int First, int Count) _stop;
    static volatile Driven? _driven;
    /// <summary>
    /// The way the camera looks.
    /// </summary>
    static Vector3 _view;
    /// <summary>
    /// The marker's look and strength as last drawn, and the course of the vehicle last steered (kept while the marker fades).
    /// </summary>
    static MarkerLook _look;
    static float _strength;
    static SteeredCourse? _course;

    /// <summary>
    /// Patches the marker's making and its draw (from the display's registration, before the interface is made); refused, it is logged with its
    /// reason.
    /// </summary>
    internal static void Install(ModContext mod)
    {
        _log = mod;
        try
        {
            const BindingFlags Own = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var draw = Single(DrawMethod, ("cmd", typeof(IGpuCommandList)), ("mesh", typeof((int, int))), ("relative", typeof(Vector3)),
                ("turn", typeof(Matrix4x4)), ("c", typeof(Vector4)), ("contrast", typeof(float)));
            var append = Single(AppendMethod, ("data", typeof(List<float>)), ("name", typeof(string)));
            if (draw is null || append is null || typeof(MarkerRenderer).GetField(MeshField, Own)?.FieldType != typeof((int, int)))
            {
                mod.LogError("the movement marker stays the game's own for vehicles: the engine's drawing of it is not what it was");
                return;
            }

            _mesh = AccessTools.FieldRefAccess<MarkerRenderer, (int First, int Count)>(MeshField);
            _draw = draw.CreateDelegate<DrawPart>();
            mod.Harmony.Patch(append, postfix: new HarmonyMethod(typeof(VehicleMarker), nameof(AfterAppend)));
            mod.Harmony.Patch(draw, prefix: new HarmonyMethod(typeof(VehicleMarker), nameof(BeforeDraw)));
            _on = true;

            static MethodInfo? Single(string name, params (string Name, Type Type)[] parameters) =>
                typeof(MarkerRenderer).GetMethods(Own).Where(m => m.Name == name).ToArray() is [var only]
                    && parameters.All(p => only.GetParameters().Any(q => q.Name == p.Name && q.ParameterType == p.Type)) ? only : null;
        }
        catch (Exception e)
        {
            mod.LogError($"the movement marker stays the game's own for vehicles: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// Each frame (host thread): the vehicles the selected characters drive, and the way the camera looks.
    /// </summary>
    internal static void Update(IReadOnlyList<DrivenVehicle> driven, Vector3 view)
    {
        _view = view;
        _driven = driven.Count == 0 ? null : new Driven(driven.Any(d => d.Vehicle.Steered), driven.Select(d => d.Vehicle.Course).FirstOrDefault(c => c is not null));
        _fresh = true;
    }

    /// <summary>
    /// The marker's look in this frame: the course while a vehicle is <paramref name="steered"/>; one that fades (weaker than in the last frame)
    /// goes as it was; one put down is an order's with a vehicle <paramref name="driven"/>, else the game's own.
    /// </summary>
    internal static MarkerLook Next(MarkerLook look, bool driven, bool steered, float strength, float before) =>
        steered ? MarkerLook.Steered : strength < before ? look : driven ? MarkerLook.Order : MarkerLook.Stock;

    /// <summary>
    /// The arrow for <paramref name="course"/>: which bend it is (steps of <see cref="CourseArrow.Step"/>, to the left positive) and how far it is
    /// turned about the vertical (radians), its head exactly the way the vehicle ends up going.
    /// </summary>
    internal static (int Bend, float Turn) Arrow(SteeredCourse course)
    {
        var (from, to) = course;
        float bend = MathF.Atan2(from.Y * to.X - from.X * to.Y, Vector2.Dot(from, to));
        int step = (int)MathF.Round(bend / CourseArrow.Step);
        return (step, MathF.Atan2(to.X, to.Y) - step * CourseArrow.Step);
    }

    /// <summary>
    /// The turn of the stop sign about the vertical (radians) for a camera looking along <paramref name="view"/>: a side of it level on the screen.
    /// </summary>
    internal static float Facing(Vector3 view) => MathF.Atan2(view.X, view.Z);

    /// <summary>
    /// The turn that tilts what lies level at <paramref name="at"/> from the eye up toward it, as far as it takes to be looked down at from
    /// <see cref="LeastPitch"/>.
    /// </summary>
    internal static Matrix4x4 Tilt(Vector3 at)
    {
        float level = new Vector2(at.X, at.Z).Length(), pitch = MathF.Atan2(-at.Y, level);
        return pitch >= LeastPitch || level == 0 ? Matrix4x4.Identity
            : Matrix4x4.CreateFromAxisAngle(new Vector3(-at.Z, 0, at.X) / level, LeastPitch - pitch);
    }

    /// <summary>
    /// The blue for a pass of the marker drawn in <paramref name="own"/>: as bright and as opaque as that.
    /// </summary>
    internal static Vector4 Tint(Vector4 own) =>
        new(Blue * MathF.Min(1, MathF.Max(own.X, MathF.Max(own.Y, own.Z)) / OwnBrightness), own.W);

    /// <summary>
    /// The postfix (as the renderer is made): the arrows and the stop sign go into its vertices after the marker's own.
    /// </summary>
    static void AfterAppend(List<float> data, string name)
    {
        if (name != MeshFile) return;

        var arrows = new (int First, int Count)[2 * CourseArrow.Bends + 1];
        for (int i = 0; i < arrows.Length; i++) arrows[i] = Add(CourseArrow.Make((i - CourseArrow.Bends) * CourseArrow.Step));
        (_arrows, _stop) = (arrows, Add(StopSign.Make()));

        (int First, int Count) Add(float[] mesh)
        {
            int first = data.Count / 6;
            data.AddRange(mesh);
            return (first, mesh.Length / 6);
        }
    }

    /// <summary>
    /// The prefix (rendering), for the marker's own mesh only: the other things drawn so stay, the arrow's dark part that is drawn from here too.
    /// An attack move's keeps its red and its form.
    /// </summary>
    static void BeforeDraw(MarkerRenderer __instance, IGpuCommandList cmd, ref (int First, int Count) mesh, ref Vector3 relative, ref Matrix4x4 turn,
        ref Vector4 c, ref float contrast)
    {
        if (!_on) return;

        try
        {
            if (mesh != _mesh!(__instance)) return;

            if (!_ran)
            {
                _ran = true;
                _log?.Log("the vehicle marker patch runs.");
            }

            // Once a frame, for both its passes.
            if (_fresh)
            {
                _fresh = false;
                var driven = _driven;
                float strength = __instance.Strength;
                _look = Next(_look, driven is not null, driven is { Steered: true }, strength, _strength);
                _strength = strength;
                if (driven is { Steered: true }) _course = driven.Course;
            }

            if (_look == MarkerLook.Stock) return;

            float distance = relative.Length();
            if (_look == MarkerLook.Steered && !__instance.Attack)
            {
                if (_arrows.Length > 0)
                {
                    var (bend, about) = _course is { } course ? Arrow(course) : (0, Facing(_view));
                    (mesh, contrast) = (_course is null ? _stop : _arrows[bend + CourseArrow.Bends], ArrowContrast);
                    turn = Matrix4x4.CreateScale(ArrowShare * distance) * Matrix4x4.CreateRotationY(about) * Tilt(relative);
                    // As bright and as clear behind the scene as before it: level, half of it lay in any slope.
                    c = new Vector4(Blue, __instance.Strength);
                    int dark = CourseArrow.Unlit(_course?.Power ?? 1);
                    if (dark == 0) return;

                    _draw!(__instance, cmd, (mesh.First, dark), relative, turn, new Vector4(Dark, DarkCover * __instance.Strength), contrast);
                    mesh = (mesh.First + dark, mesh.Count - dark);
                    return;
                }

                c = Tint(c);
            }

            turn = Matrix4x4.CreateScale(OrderShare * distance / OwnHeight) * turn;
        }
        catch (Exception e)
        {
            _on = false;
            _log?.LogError($"the vehicle marker patch failed and is off: {e.GetType().Name}: {e.Message}");
        }
    }
}
