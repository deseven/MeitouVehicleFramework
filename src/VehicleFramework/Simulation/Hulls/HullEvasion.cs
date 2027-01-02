using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Hulls keep clear of one another: each tick a driven hull under way looks
/// <see cref="Horizon"/> ahead (a big hull further: as long as it takes to head off its way, <see cref="Ahead"/>), both going on as they go, for another hull its body would come within <see cref="Margin"/> of. The one that
/// has to give way heads off its way (<see cref="Vehicle.EvadeTurn"/>, more the sooner they would meet) and, close to it, slows down; the
/// other stands on. Who gives way, as at sea: to a hull that lies still or is not under way, everyone; of two meeting head on, both, each to
/// its right; the one overtaking; of two crossing, the one that has the other on its right, which passes astern of it; within a column, the
/// one behind in its order. From <see cref="Late"/> before they would meet, both act. A side once chosen is kept for
/// <see cref="HoldSeconds"/>. Not while steered by hand. Serial phase.
/// </summary>
internal static class HullEvasion
{
    /// <summary>
    /// How far ahead a hull looks (s, in steps of <see cref="Step"/>), the room it keeps between the two bodies (units), and how soon
    /// before they would meet the one that stands on acts too (s).
    /// </summary>
    const float Horizon = 12, Step = 1, Margin = 12, Late = 3;
    /// <summary>
    /// How soon before they would touch two hulls of one column act at all (s).
    /// </summary>
    const float Close = 2;
    /// <summary>
    /// The most a hull heads off its way (radians, about 45 degrees) and the least, the seconds before a meeting from which it slows,
    /// the share of its top speed it then keeps at least, and how long it keeps to the side it chose (s).
    /// </summary>
    const float MostTurn = 0.8f, LeastTurn = 0.3f, SlowWithin = 4, SlowShare = 0.25f, HoldSeconds = 2.5f;
    /// <summary>
    /// The speed under which a hull lies still (units per second).
    /// </summary>
    const float Still = 3;
    /// <summary>
    /// How much of the way two hulls go the same way (the dot of their headings) counts as overtaking, and as meeting head on (negated).
    /// </summary>
    const float SameWay = 0.5f;
    /// <summary>
    /// How often the trace's picture of the hulls is written (s).
    /// </summary>
    const float PictureSeconds = 1;
    /// <summary>
    /// The speed under which a hull that touches something on its way to a column's spot stays where it is (units per second).
    /// </summary>
    const float PushSpeed = 10;

    /// <summary>
    /// Before the drivers drive: each driven hull's turn off its way for this tick and its cap for what it keeps clear of.
    /// </summary>
    public static void Run(IReadOnlyList<Vehicle> vehicles, VehicleColumns columns, float dt)
    {
        if (RouteTrace.On) Picture(vehicles, columns, dt);

        foreach (var v in vehicles)
        {
            v.EvadeTurn = 0;
            v.EvadeHold = MathF.Max(0, v.EvadeHold - dt);
            if (v.EvadeHold <= 0) v.EvadeSide = 0;
            v.HelmRoom = float.MaxValue;
            if (v.Definition.Medium != VehicleMedium.Water || v.Route.Goal is null || v.Route.Steering || v.Driver.IsNone || v.Carrier is not null || v.Awaits) continue;

            // Sliding or backing to a point close by (HullHelm.Manoeuvre): no turning off its way, only the room it has that way.
            if (v.Route is { Helm: Helm.Strafe or Helm.Astern, Goal: { } point })
            {
                v.HelmRoom = Room(v, vehicles, point);
                continue;
            }

            // Sent to a spot by its column and pushing against something on the way: near enough.
            if (v.Route.Lenient && v.Touching && MathF.Abs(v.Speed) < PushSpeed)
            {
                v.Route.Arrive(v);
                continue;
            }

            float soonest = float.MaxValue, turn = 0, cap = float.MaxValue, horizon = Ahead(v), scale = horizon / Horizon;
            foreach (var other in vehicles)
            {
                if (other == v || other.Definition.Medium != VehicleMedium.Water || other.Carrier is not null) continue;
                if (Meeting(v, other, horizon) is not { } when) continue;
                // Sent to a spot by its column (a station, a mooring) that another lies on or beside: near enough, it stays here.
                if (v.Route is { Lenient: true, Goal: { } spot } && when < Step && Lies(other)
                    && Vector2.Distance(Flat(spot), Flat(other.Position)) < other.Definition.Radius + (v.Definition.Size.X + v.Definition.Size.Z) / 2)
                {
                    v.Route.Arrive(v);
                    break;
                }

                // Two of one column in their places keep them by the column's own rules: they act only when about to touch.
                bool together = columns.Of(v) is { } column && columns.Of(other) == column && columns.Stationed(v) && columns.Stationed(other);
                if (together && when > Close) continue;
                // Of one column, only the one that keeps clear acts: the other holds its course, as the column tells it.
                bool fellows = columns.Of(v) is { } mine && columns.Of(other) == mine;
                if (!GivesWay(v, other, columns, out float side) && (fellows || when > Late * scale)) continue;
                if (when >= soonest) continue;

                soonest = when;
                turn = side;
                // It slows only for one ahead of it the way it goes: beside one or past it, it steers clear and goes on.
                float ahead = Vector2.Dot(Flat(other.Position) - Flat(v.Position), Heading(v)) * MathF.Sign(v.Speed + 0.01f);
                cap = when < SlowWithin * scale && ahead > v.Definition.Size.Z / 2
                    ? MathF.Max(MathF.Max(0, Vector2.Dot(Velocity(other), Heading(v))), v.Definition.TopSpeed * SlowShare) : float.MaxValue;
            }

            if (soonest == float.MaxValue || v.Route.Goal is null) continue;

            if (v.EvadeSide == 0) v.EvadeSide = turn;

            v.EvadeHold = HoldSeconds;
            v.EvadeTurn = v.EvadeSide * (LeastTurn + (MostTurn - LeastTurn) * (1 - soonest / horizon));
            if (cap < v.SpeedCap) (v.SpeedCap, v.SoftCap) = (cap, false);
        }
    }

    /// <summary>
    /// How far hull <paramref name="v"/> may slide toward <paramref name="point"/> (its strafe zone's side) or back (its astern zone) before
    /// its body, grown by <see cref="Margin"/>, meets another vehicle's that lies that way (units, in steps of a quarter of its beam, looked
    /// at as far as the point and a beam on; the most when nothing is). Vehicles on a deck and in the air are not in the way.
    /// </summary>
    static float Room(Vehicle v, IReadOnlyList<Vehicle> vehicles, Vector3 point)
    {
        var local = Vector3.Transform(point - v.Position, Quaternion.Conjugate(v.Rotation));
        var way = v.Route.Helm == Helm.Strafe ? Side(v) * MathF.Sign(local.X) : -Heading(v);
        float step = MathF.Max(1, v.Definition.Size.X / 4), reach = Vector2.Distance(Flat(point), Flat(v.Position)) + v.Definition.Size.X;
        float room = float.MaxValue;
        foreach (var other in vehicles)
        {
            if (other == v || other.Carrier is not null || other.Aloft) continue;
            var from = Flat(other.Position) - Flat(v.Position);
            if (Vector2.Dot(from, way) <= 0 || from.Length() > reach + v.Definition.Radius + other.Definition.Radius) continue;

            for (float t = 0; t <= reach && t < room; t += step)
                if (Overlap(v, other, from - way * t))
                {
                    room = MathF.Max(0, t - step);
                    break;
                }
        }

        return room;
    }

    /// <summary>
    /// The pairs of hulls that touch now, and the seconds since the last picture of them all, for the trace.
    /// </summary>
    static readonly HashSet<(int, int)> s_touching = [];
    static float s_sincePicture;

    /// <summary>
    /// How near each other two hulls' rectangles are for the trace to have them touch (units).
    /// </summary>
    const float BumpGap = 2;

    /// <summary>
    /// The trace's picture of the hulls: every second each one's place, heading, speed, the point it steers
    /// for, its turn off its way, its cap and its place in its column; and at once, with a line saying who, when two come to touch
    /// (<see cref="BumpGap"/>).
    /// </summary>
    static void Picture(IReadOnlyList<Vehicle> vehicles, VehicleColumns columns, float dt)
    {
        var hulls = vehicles.Where(v => v.Definition.Medium == VehicleMedium.Water && v.Carrier is null).ToList();
        bool bump = false;
        for (int i = 0; i < hulls.Count; i++)
        {
            for (int k = i + 1; k < hulls.Count; k++)
            {
                var (a, b) = (hulls[i], hulls[k]);
                var pair = (a.Id.Value, b.Id.Value);
                if (!Overlap(a, b, Flat(b.Position) - Flat(a.Position), BumpGap)) s_touching.Remove(pair);
                else if (s_touching.Add(pair) && (MathF.Abs(a.Speed) > Still || MathF.Abs(b.Speed) > Still))
                {
                    bump = true;
                    RouteTrace.Write($"bump {a.Definition.Id}#{a.Id.Value} {b.Definition.Id}#{b.Id.Value}");
                }
            }
        }

        s_sincePicture += dt;
        if (!bump && (s_sincePicture < PictureSeconds || hulls.All(v => v.Route.Goal is null))) return;

        s_sincePicture = 0;
        var c = System.Globalization.CultureInfo.InvariantCulture;
        RouteTrace.Write("hulls " + string.Join(" | ", hulls.Select(v =>
        {
            var traced = columns.Traced(v);
            var (at, heading, aim) = (Flat(v.Position), Heading(v), v.Route.Goal is null ? Flat(v.Position) : v.Route.Aim);
            var spot = traced?.Spot ?? at;
            return string.Create(c, $"{v.Definition.Id}#{v.Id.Value} {at.X:0} {at.Y:0} {heading.X:0.000} {heading.Y:0.000} {v.Definition.Size.X:0} {v.Definition.Size.Z:0} {v.Speed:0.0} {aim.X:0} {aim.Y:0} {v.EvadeTurn:0.00} {MathF.Min(v.SpeedCap, 999):0} {(v.Route.Goal is null ? "still" : traced?.Mode ?? "alone")} {spot.X:0} {spot.Y:0}");
        })));
    }

    /// <summary>
    /// How far ahead hull <paramref name="v"/> looks (s): <see cref="Horizon"/>, or as long as it takes to head <see cref="MostTurn"/> off its
    /// way (its share of a half turn, <see cref="HullDynamics.HalfTurn"/>), whichever is longer: a big hull's turn takes half a minute, and
    /// the common horizon had it turn away when there was no room left to.
    /// </summary>
    static float Ahead(Vehicle v) =>
        MathF.Max(Horizon, MostTurn / MathF.PI * HullDynamics.HalfTurn(v.Definition, v.Mass, v.Attainable > 0 ? v.Attainable : v.Definition.TopSpeed));

    /// <summary>
    /// The seconds until the two bodies, each grown by half of <see cref="Margin"/>, would meet as both go on (0: they do now); null when
    /// they do not within <paramref name="horizon"/>, or are far apart.
    /// </summary>
    static float? Meeting(Vehicle a, Vehicle b, float horizon)
    {
        var from = Flat(b.Position) - Flat(a.Position);
        var closing = Velocity(b) - Velocity(a);
        float reach = a.Definition.Radius + b.Definition.Radius + Margin;
        if (from.Length() > reach + closing.Length() * horizon) return null;

        for (float t = 0; t <= horizon; t += Step)
            if (Overlap(a, b, from + closing * t)) return t;

        return null;
    }

    /// <summary>
    /// Whether the two bodies' rectangles, each <see cref="Margin"/> / 2 wider all round, overlap with <paramref name="from"/> between
    /// their middles (the separating axis test over both bodies' axes).
    /// </summary>
    static bool Overlap(Vehicle a, Vehicle b, Vector2 from, float margin = Margin)
    {
        Span<Vector2> axes = [Heading(a), Side(a), Heading(b), Side(b)];
        foreach (var axis in axes)
        {
            float span = Extent(a, axis, margin) + Extent(b, axis, margin);
            if (MathF.Abs(Vector2.Dot(from, axis)) > span) return false;
        }

        return true;
    }

    /// <summary>
    /// Half of a body's grown rectangle along <paramref name="axis"/>.
    /// </summary>
    static float Extent(Vehicle v, Vector2 axis, float margin) =>
        MathF.Abs(Vector2.Dot(Heading(v), axis)) * (v.Definition.Size.Z + margin) / 2 + MathF.Abs(Vector2.Dot(Side(v), axis)) * (v.Definition.Size.X + margin) / 2;

    /// <summary>
    /// Whether <paramref name="v"/> gives way to <paramref name="other"/>, and the side it then turns to (1: its right).
    /// </summary>
    static bool GivesWay(Vehicle v, Vehicle other, VehicleColumns columns, out float side)
    {
        var local = Vector3.Transform(other.Position - v.Position, Quaternion.Conjugate(v.Rotation));
        float away = local.X > 1 ? -1 : 1;
        side = away;

        // Lying still, or going nowhere: it is water to go round.
        if (Lies(other)) return true;

        float same = Vector2.Dot(Heading(v) * MathF.Sign(v.Speed + 0.01f), Heading(other) * MathF.Sign(other.Speed + 0.01f));
        if (columns.Of(v) is { } column && columns.Of(other) == column) return VehicleColumns.After(column, v, other);

        // Head on: both to their right.
        if (same < -SameWay)
        {
            side = 1;
            return true;
        }

        // One behind the other: the one astern keeps clear.
        if (same > SameWay) return local.Z > 0;

        // Crossing: the one with the other on its right passes astern of it.
        side = 1;
        return local.X > 0;
    }

    /// <summary>
    /// Whether a hull lies still or goes nowhere.
    /// </summary>
    static bool Lies(Vehicle v) => v.Route.Goal is null || v.Driver.IsNone || MathF.Abs(v.Speed) < Still;

    /// <summary>
    /// A hull's forward and right in the flat, and its velocity (along its length at its speed).
    /// </summary>
    static Vector2 Heading(Vehicle v)
    {
        var forward = Flat(v.Forward);
        return forward.LengthSquared() > 1e-6f ? Vector2.Normalize(forward) : Vector2.UnitY;
    }

    static Vector2 Side(Vehicle v)
    {
        var forward = Heading(v);
        return new Vector2(forward.Y, -forward.X);
    }

    static Vector2 Velocity(Vehicle v) => Heading(v) * v.Speed;
}
