using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The routes of the vehicles under way on the game's world map (the overview's Map tab): for each one with somewhere to go, a line from
/// where it is along what is left of its way (a column of hulls: of the column's route) to its goal, and the game's movement marker on the goal, named after the vehicle. A convoy
/// shows its leader's way only (the others drive the same). Made afresh from the snapshot each frame the map shows: a route is gone with
/// its vehicle's goal (arrived, called off, its driver out). Host thread; it only reads.
/// </summary>
sealed class MapRoutes(ModContext mod) : IUiExtension
{
    /// <summary>
    /// The most line pieces all routes share (the engine keeps a mod's controls on a screen under <c>ScreenControls.MaxControls</c>), and
    /// the fewest one route gets.
    /// </summary>
    const int MostPieces = 200, LeastPieces = 12;
    /// <summary>
    /// A way's last point farther than this from the goal is joined to it (units).
    /// </summary>
    const float GoalApart = 20;
    /// <summary>
    /// The game's map marker drawn on a goal.
    /// </summary>
    const string GoalMarker = "Movement";

    static readonly Vector4 Way = new(0.3f, 1, 0.3f, 0.9f), Goal = new(0.3f, 1, 0.3f, 1);

    public string Id => "vehicle-map-routes";

    public void Register(UiRegistration registration)
    {
        registration.AddScreenControls("overview", "MapImage", UiAnchorPlacement.Inside, Build);
        registration.AddMapMarkers(context => Routes(context.Snapshot).Select(v =>
            new UiMapMarker(Flat(v.Goal!.Value), GoalMarker, Goal, Tooltip: v.Definition.Text(v.Definition.Name))));
    }

    /// <summary>
    /// The vehicles whose routes show: under way to a goal, a ground or water one with its way planned (an air one flies straight), and
    /// no follower of a convoy.
    /// </summary>
    static IEnumerable<VehicleSnapshot> Routes(WorldSnapshot snapshot) => snapshot.Vehicles.Where(v =>
        v is { Goal: not null, Destroyed: false } && (v.PathAhead.Count > 0 || v.Flight is not null) && !Follows(v.Column));

    /// <summary>
    /// Whether a convoy's role (<see cref="VehicleSnapshot.Column"/>) is a follower's.
    /// </summary>
    static bool Follows(string? column) =>
        column is not null && (column.StartsWith("trail", StringComparison.Ordinal) || column.StartsWith("rejoin", StringComparison.Ordinal)
            || column.StartsWith("waiting", StringComparison.Ordinal));

    static Vector2 Flat(Vector3 at) => new(at.X, at.Z);

    /// <summary>
    /// The routes' lines over the map image (which pans and zooms: the points are placed in it), or nothing while the map does not show
    /// or no vehicle is under way.
    /// </summary>
    UiNode? Build(UiScreenContext context)
    {
        if (context.Map is not { } map) return null;

        var routes = Routes(context.Snapshot).ToList();
        if (routes.Count == 0) return null;

        RouteLines.Files(mod);
        var root = new UiNode("vehicle-map-routes") { Flow = UiFlow.Absolute, Pickable = false };
        var corner = new Vector2(map.Image.X, map.Image.Y);
        var view = new UiRect(map.Viewport.X - corner.X, map.Viewport.Y - corner.Y, map.Viewport.Width, map.Viewport.Height);
        int most = Math.Max(LeastPieces, MostPieces / routes.Count);
        foreach (var v in routes.Take(MostPieces / LeastPieces))
        {
            var goal = Flat(v.Goal!.Value);
            var ahead = v.RouteAhead.Count > 0 ? v.RouteAhead : v.PathAhead;
            var way = new List<Vector2>(ahead.Count + 2) { Flat(v.Position) };
            foreach (var point in ahead) way.Add(Flat(point));
            if (Vector2.Distance(way[^1], goal) > GoalApart) way.Add(goal);

            RouteLines.Curve(root, $"map-{v.Id.Value}", [.. way], world => map.WorldToScreen(world) - corner, Way, false, most, view);
        }

        return root.Children.Count > 0 ? root : null;
    }
}
