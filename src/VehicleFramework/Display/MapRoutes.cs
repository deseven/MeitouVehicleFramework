using System.Numerics;
using Meitou.Game.Ui;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The routes of the vehicles under way on the game's world map (the overview's Map tab): for each one with somewhere to go, a line from
/// where it is along what is left of its way (a column of hulls: of the column's route) to its goal, and the game's movement marker on the goal, named after the vehicle. A convoy
/// shows its leader's way only (the others drive the same). Made from the snapshot the map shows: a route is gone with
/// its vehicle's goal (arrived, called off, its driver out). Host thread; it only reads.
/// </summary>
sealed class MapRoutes(PlayerSettings settings) : IUiExtension
{
    /// <summary>
    /// A way's last point farther than this from the goal is joined to it (units).
    /// </summary>
    const float GoalApart = 20;
    /// <summary>
    /// A way's points nearer to each other than this (units: 12 pixels at the map's closest zoom and UI scale 1) are left out of its line: it
    /// shows where the way goes, not its every turn.
    /// </summary>
    const float Apart = 576;
    /// <summary>
    /// The game's map marker drawn on a goal.
    /// </summary>
    const string GoalMarker = "Movement";

    static readonly Vector4 Way = new(0.3f, 1, 0.3f, 0.9f), Goal = new(0.3f, 1, 0.3f, 1);

    /// <summary>
    /// The snapshot the lines were last made from, and the lines: the map asks every frame.
    /// </summary>
    WorldSnapshot? _drawn;
    IReadOnlyList<UiMapLine> _lines = [];

    public string Id => "vehicle-map-routes";

    /// <summary>
    /// The lines and the goals' markers, while the player wants them (<see cref="PlayerSettings.MapRoutes"/>).
    /// </summary>
    public void Register(UiRegistration registration)
    {
        registration.AddMapLines(context => settings.MapRoutes ? Lines(context.Snapshot) : []);
        registration.AddMapMarkers(context => settings.MapRoutes ? Routes(context.Snapshot).Select(Marker) : []);
    }

    static UiMapMarker Marker(VehicleSnapshot v) => new(Flat(v.Goal!.Value), GoalMarker, Goal, Tooltip: v.Definition.Text(v.Definition.Name));

    IReadOnlyList<UiMapLine> Lines(WorldSnapshot snapshot)
    {
        if (!ReferenceEquals(snapshot, _drawn))
            (_drawn, _lines) = (snapshot, [.. Routes(snapshot).Select(v => new UiMapLine(Line(v), Way))]);

        return _lines;
    }

    /// <summary>
    /// The vehicles whose routes show: under way to a goal, a ground or water one with its way there planned (an air one flies straight), and
    /// no follower of a convoy.
    /// </summary>
    static IEnumerable<VehicleSnapshot> Routes(WorldSnapshot snapshot) => snapshot.Vehicles.Where(v =>
        v is { Goal: not null, Destroyed: false } && (Planned(v) && !v.Steered || v.Flight is not null) && !Follows(v.Column));

    /// <summary>
    /// Whether it has its way to its goal: not while it goes on along an earlier order's, which joined to the new goal looked like its route.
    /// </summary>
    static bool Planned(VehicleSnapshot v) => v.PathAhead.Count > 0 && (!v.PathStale || v.RouteAhead.Count > 0);

    /// <summary>
    /// Whether a convoy's role (<see cref="VehicleSnapshot.Column"/>) is a follower's.
    /// </summary>
    static bool Follows(string? column) =>
        column is not null && (column.StartsWith("trail", StringComparison.Ordinal) || column.StartsWith("rejoin", StringComparison.Ordinal)
            || column.StartsWith("waiting", StringComparison.Ordinal));

    static Vector2 Flat(Vector3 at) => new(at.X, at.Z);

    /// <summary>
    /// The points of a route's line, from the goal back along what is left of the way to the vehicle: thinned out from that end, the line stays
    /// put while the vehicle goes along it.
    /// </summary>
    static Vector2[] Line(VehicleSnapshot v)
    {
        var goal = Flat(v.Goal!.Value);
        var ahead = v.RouteAhead.Count > 0 ? v.RouteAhead : v.PathAhead;
        var way = new List<Vector2>(ahead.Count + 2) { Flat(v.Position) };
        foreach (var point in ahead) way.Add(Flat(point));
        if (Vector2.Distance(way[^1], goal) > GoalApart) way.Add(goal);

        way.Reverse();
        return RouteLines.Rounded([.. way], Apart);
    }
}
