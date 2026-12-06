using System.Numerics;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicles under the pointer, as the engine's world objects (<see cref="ModContext.AddWorldObjects"/>): a right
/// click's target is a vehicle's body box (one with a deck: its other body boxes, so a click on its deck walks there), its quick action sends the
/// selected characters not in it to board it and its menu has its rows (<see cref="VehicleMenus"/>); a left click selects it by its whole body. A
/// right press on a deck the selection stands on sends them there (<see cref="DeckPress"/>), onto their own level of a deck of several levels.
/// </summary>
static class VehiclePicks
{
    /// <summary>
    /// The vehicle under the pick's ray (the nearest not hidden); null for none.
    /// </summary>
    internal static UiWorldObject? Pick(UiPickContext context)
    {
        var vehicles = context.Snapshot.Vehicles;
        if (vehicles.Count == 0) return null;

        var ray = (context.Origin, context.Direction);
        VehicleSnapshot? best = null;
        float bestT = float.MaxValue;
        foreach (var v in vehicles)
        {
            // A wreck is scenery: nothing to select, board or open.
            if (v.Destroyed) continue;

            var t = context.Purpose == UiPickPurpose.Select ? BodyT(ray, v) : BoxT(ray, v);
            if (t is not { } hit || hit >= bestT || context.Obscured(hit)) continue;

            (best, bestT) = (v, hit);
        }

        return best is { } found ? Picked(context, found, bestT) : null;
    }

    /// <summary>
    /// A ray direction component under this is parallel to the slab's planes.
    /// </summary>
    const float ParallelRay = 1e-6f;

    /// <summary>
    /// A picked vehicle as a world object: its quick action boards it with the selected characters not in it (none: the menu opens).
    /// </summary>
    static UiWorldObject Picked(UiPickContext context, VehicleSnapshot v, float t)
    {
        var walkers = context.Selected.Where(id => !v.Riders.Contains(id)).ToArray();
        Action? quick = walkers.Length > 0 ? () => context.Enqueue(new BoardOrder(walkers, v.Id) { Tick = context.Tick }) : null;
        return new UiWorldObject(VehicleMenus.ObjectId(v.Id), v.Definition.Text(v.Definition.Name), v.Position, t) { Quick = quick };
    }

    /// <summary>
    /// A right press on a vehicle's deck one of the selected stands on: they are sent there (a move order). When the first of the selected on the
    /// deck stands on another level than the main deck (<see cref="DeckCutaway.LevelOf"/>), a press over that level's areas meets its floor (the
    /// level the cutaway shows): the framework walks them there on a closed deck, the engine paths them there on an open one. Else a press on a
    /// closed deck meets the top of the body box, as for the main deck. False when no press was taken (the engine's own then).
    /// </summary>
    internal static bool DeckPress(UiPickContext context, ModInterface ui)
    {
        var ray = (context.Origin, context.Direction);
        foreach (var v in context.Snapshot.Vehicles)
        {
            if (Standing(context, v) is { } level and not 0 && LevelT(ray, v, level) is { } onLevel && !context.Obscured(onLevel))
            {
                ui.MoveSelection(context.Origin + context.Direction * onLevel, context.Shift);
                return true;
            }

            if (!v.Aboard.Any(context.Selected.Contains)) continue;
            if (BoxT(ray, v, Vector3.Zero, v.Definition.Size / 2) is not { } t || context.Obscured(t)) continue;

            ui.MoveSelection(context.Origin + context.Direction * t, context.Shift);
            return true;
        }

        return false;
    }

    /// <summary>
    /// The level of <paramref name="v"/>'s deck of several levels the first of the selected on it stands on, or null (none on it, or a deck of one
    /// level).
    /// </summary>
    static int? Standing(UiPickContext context, VehicleSnapshot v)
    {
        if (v.Definition.Deck is not { Levels.Count: > 0 }) return null;

        foreach (var id in context.Selected)
            if (DeckCutaway.LevelOf(v, id, DeckCutaway.PositionOf(context.Snapshot, id)) is { } level) return level;

        return null;
    }

    /// <summary>
    /// Where the ray meets the floor of <paramref name="v"/>'s deck level <paramref name="level"/> over one of its areas, coming down onto it; null
    /// when it misses.
    /// </summary>
    internal static float? LevelT((Vector3 Origin, Vector3 Direction) ray, VehicleSnapshot v, int level)
    {
        if (v.Definition.Deck is not { } deck || deck.HeightOf(level) is not { } height) return null;

        var inverse = Quaternion.Conjugate(v.Rotation);
        var origin = Vector3.Transform(ray.Origin - v.Position, inverse);
        var direction = Vector3.Transform(ray.Direction, inverse);
        if (direction.Y > -ParallelRay) return null;

        float t = (height - origin.Y) / direction.Y;
        var at = origin + direction * t;
        return t > 0 && deck.HoldsFlat(level, new Vector2(at.X, at.Z)) ? t : null;
    }

    static float? BoxT((Vector3 Origin, Vector3 Direction) ray, VehicleSnapshot v)
    {
        if (v.Definition.Deck is null) return BoxT(ray, v, Vector3.Zero, v.Definition.Size / 2);

        float? best = null;
        foreach (var box in v.Definition.Boxes)
            if (BoxT(ray, v, box.Centre, box.Size / 2) is { } t && (best is null || t < best)) best = t;

        return best;
    }

    internal static float? BodyT((Vector3 Origin, Vector3 Direction) ray, VehicleSnapshot v)
    {
        float? best = BoxT(ray, v, Vector3.Zero, v.Definition.Size / 2);
        foreach (var box in v.Definition.Boxes)
            if (BoxT(ray, v, box.Centre, box.Size / 2) is { } t && (best is null || t < best)) best = t;

        return best;
    }

    /// <summary>
    /// Where the ray enters the box of the vehicle's space at <paramref name="centre"/> with half size <paramref name="half"/> (slab test in the
    /// box's own space), or null when it misses.
    /// </summary>
    static float? BoxT((Vector3 Origin, Vector3 Direction) ray, VehicleSnapshot v, Vector3 centre, Vector3 half)
    {
        var inverse = Quaternion.Conjugate(v.Rotation);
        var origin = Vector3.Transform(ray.Origin - v.World(centre), inverse);
        var direction = Vector3.Transform(ray.Direction, inverse);
        float near = 0, far = float.MaxValue;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = origin[axis], d = direction[axis], h = half[axis];
            if (MathF.Abs(d) < ParallelRay)
            {
                if (MathF.Abs(o) > h) return null;
                continue;
            }

            float t0 = (-h - o) / d, t1 = (h - o) / d;
            (near, far) = (MathF.Max(near, MathF.Min(t0, t1)), MathF.Min(far, MathF.Max(t0, t1)));
            if (near > far) return null;
        }

        return near;
    }
}
