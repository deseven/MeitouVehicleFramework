using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The ways of the wheeled vehicles of a group, for them to keep out of each other's: where each drove lately (<see cref="Trail"/>), where it is
/// about to (<see cref="Announce"/>), which of two goes first (<see cref="Outranks"/>) and what the other's searches make of it
/// (<see cref="Announced"/>).
/// </summary>
internal sealed partial class VehicleCombat
{
    /// <summary>
    /// The trail's spacing (units) and length in points (<see cref="CombatState.Trail"/>).
    /// </summary>
    public const float TrailGap = 20;
    public const int TrailPoints = 24;

    /// <summary>
    /// Keeps a wheeled vehicle's trail: a point each <see cref="TrailGap"/> it goes ahead; backing or turning in points starts it again.
    /// </summary>
    static void Trail(Vehicle v, CombatState state)
    {
        if (v.Walk is not null || v.Flight is not null) return;

        var at = new Vector2(v.Position.X, v.Position.Z);
        if (v.Speed < 0 || v.Route.Backing || v.Route.Reversing > 0 || v.Route.Swing > 0)
        {
            state.TrailCount = 0;
            return;
        }

        if (state.TrailCount > 0 && Vector2.Distance(state.Trail[state.TrailHead], at) < TrailGap) return;

        state.TrailHead = (state.TrailHead + 1) % TrailPoints;
        state.Trail[state.TrailHead] = at;
        state.TrailCount = Math.Min(state.TrailCount + 1, TrailPoints);
    }

    /// <summary>
    /// How far ahead a wheeled vehicle's way is announced to its mates (seconds at the speed it goes, its leg's at least), in how many points
    /// (the first where it is).
    /// </summary>
    public const float AnnounceSeconds = 3;
    public const int AheadPoints = 7;

    /// <summary>
    /// Announces the way <paramref name="v"/> is about to drive (<see cref="CombatState.Ahead"/>): two legs searched each round the other's
    /// body as it stood met where both went next, a kite and a draw-out converging on its group, a draw-out turning out of a pass.
    /// </summary>
    internal static void Announce(Vehicle v, CombatState state)
    {
        state.AheadCount = 0;
        if (v.Walk is not null || v.Flight is not null || !state.Engaged || state.Plan is not { Speed: > 0 } plan) return;

        var route = v.Route;
        var at = new Vector2(v.Position.X, v.Position.Z);
        float reach = MathF.Max(MathF.Abs(v.Speed), MathF.Min(plan.Speed, v.Definition.TopSpeed)) * AnnounceSeconds;
        Vector2? line = route.Tactic is not null && route.Goal is { } goal && new Vector2(goal.X, goal.Z) - at is var to && to.LengthSquared() > 1
            ? Vector2.Normalize(to) * MathF.Min(reach, to.Length()) : null;
        if (line is null && (route.Tactic is not null || route.Path.Count == 0 || route.Next >= route.Path.Count)) return;

        for (int k = 0; k < AheadPoints; k++)
        {
            float d = reach * k / (AheadPoints - 1);
            state.Ahead[k] = line is { } l ? at + l * (k / (float)(AheadPoints - 1)) : PathPursuit.Aim(route.Path, route.Next, at, d);
        }

        state.AheadCount = AheadPoints;
    }

    /// <summary>
    /// Whether <paramref name="a"/> goes first of two mates in a fight, by fixed rules: one that assaults (an armed walker counts) before one that does not, then the
    /// heavier as built, then the lower id. The other keeps its searches off the first's announced way and gives way to it.
    /// </summary>
    public static bool Outranks(Vehicle a, Vehicle b)
    {
        bool sa = a.Combat is { Assaults: true }, sb = b.Combat is { Assaults: true };
        if (sa != sb) return sa;
        if (a.Definition.Mass != b.Definition.Mass) return a.Definition.Mass > b.Definition.Mass;

        return a.Id.Value < b.Id.Value;
    }

    /// <summary>
    /// What one announced way of a mate costs another's search (times its ground; <see cref="GroundPaths.Block.Cost"/>), and the
    /// room kept from it past both half widths (units).
    /// </summary>
    const float AnnouncedCost = 8, AnnouncedRoom = 30;

    /// <summary>
    /// The ways its group's mates that go first (<see cref="Outranks"/>) are about to drive, as dear patches for the near search of
    /// <paramref name="v"/>'s leg; not round its own body, which it must be able to leave.
    /// </summary>
    internal static void Announced(Vehicle v, IReadOnlyList<Vehicle> vehicles, List<GroundPaths.Block> blocks)
    {
        if (v.Combat is not { Engaged: true, Seeking: true }) return;

        var at = new Vector2(v.Position.X, v.Position.Z);
        foreach (var o in vehicles)
        {
            if (o == v || o.Combat is not { Engaged: true, AheadCount: > 1 } mate || !Together(v, o) || !Outranks(o, v)) continue;

            float radius = o.Definition.HalfWidth + v.Definition.HalfWidth + AnnouncedRoom, keep = v.Definition.Radius + o.Definition.Radius;
            for (int k = 1; k < mate.AheadCount; k++)
            {
                var a = mate.Ahead[k - 1];
                var b = mate.Ahead[k];
                int n = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(a, b) / radius));
                for (int i = k == 1 ? 0 : 1; i <= n; i++)
                {
                    var p = Vector2.Lerp(a, b, i / (float)n);
                    if (Vector2.Distance(p, at) > keep) blocks.Add(new GroundPaths.Block(p, radius, AnnouncedCost));
                }
            }
        }
    }
}
