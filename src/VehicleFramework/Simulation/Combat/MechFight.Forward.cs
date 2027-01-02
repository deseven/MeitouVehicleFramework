using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The ways it goes nose first while it is pursued: to open ground with its pursuers still far (<see cref="Open"/>), away from them
/// (<see cref="Run"/>), out through the thinnest of a ring (<see cref="BreakOut"/>), and over those at its feet (<see cref="Trample"/>).
/// </summary>
internal static partial class MechFight
{
    /// <summary>
    /// How much going toward its anchor adds to a way to open ground (a dot product).
    /// </summary>
    const float OpenHome = 0.5f;

    /// <summary>
    /// Going to open ground while its pursuers are far: the heading, nose first, with the most room (<see cref="Room"/>) from it, toward its
    /// anchor and by its place, no hostile in its way, at a safe speed; held a while. Null: none with room enough.
    /// </summary>
    static CombatPlan? Open(in TacticContext c, ReadOnlySpan<Hostile> hostiles)
    {
        var state = c.State;
        var v = c.Vehicle;
        int budget = GroundFeel.BlockBudget, roomBudget = BackBudget;
        float feet = WalkerGround.Feet(v.Definition), half = v.Definition.Size.Z / 2;
        var keep = c.Held;
        var home = c.Toward(c.Anchor);
        (Vector2 Dir, float Speed, float Score) best = (Vector2.Zero, 0, float.MinValue);
        for (int k = 0; k < Headings; k++)
        {
            float heading = k * MathF.Tau / Headings;
            var dir = new Vector2(MathF.Sin(heading), MathF.Cos(heading));
            if (WalkerGround.Fastest(c, dir, GroundFeel.Least, ref budget) < 0) continue;

            var (free, room) = Room(c, dir, feet, ref roomBudget);
            if (room < ShortRoom) continue;

            var (_, _, rough) = GroundFeel.Probe(c.Map, c.At + dir * half, dir, GroundHeadings.ProbeLength, feet, ref budget);
            float speed = GroundFeel.Safe(v, free, rough, pressed: false);
            if (InWay(hostiles, c.At, dir, speed * MechForecast.Horizon + half, feet + GroundHeadings.WayMargin) > 0) continue;

            float score = room + OpenHome * Vector2.Dot(dir, home) + RunSwitch * Vector2.Dot(dir, keep) + Place(c, dir);
            if (score > best.Score) best = (dir, speed, score);
        }

        if (best.Score == float.MinValue) return null;

        c.Hold(best.Dir, RunHold);
        return new CombatPlan(c.At + best.Dir * GroundHeadings.ProbeLength, best.Speed, false, CombatIntent.Run);
    }

    /// <summary>
    /// The run: the heading whose prediction at its fastest safe speed ends with the widest gap (<see cref="MechForecast.RunScore"/>), on open ground, with
    /// no hostile in its way, by the ground and its place; held a while. Null: every way is closed or has hostiles in it.
    /// </summary>
    static CombatPlan? Run(in TacticContext c, ReadOnlySpan<FireArc> arcs, ReadOnlySpan<Hostile> hostiles, float nose, MechForecast.Mover m, float pace)
    {
        var state = c.State;
        var v = c.Vehicle;
        int budget = GroundFeel.BlockBudget;
        float feet = WalkerGround.Feet(v.Definition), half = v.Definition.Size.Z / 2;
        var keep = c.Held;
        (Vector2 Dir, float Speed, float Score) best = (Vector2.Zero, 0, float.MinValue);
        for (int k = 0; k < Headings; k++)
        {
            float heading = k * MathF.Tau / Headings;
            var dir = new Vector2(MathF.Sin(heading), MathF.Cos(heading));
            if (WalkerGround.Fastest(c, dir, GroundFeel.Least, ref budget) < 0) continue;

            var (free, cost, rough) = GroundFeel.Probe(c.Map, From(c, dir, half), dir, GroundHeadings.ProbeLength, feet, ref budget);
            float speed = GroundFeel.Safe(v, free, rough, pressed: true);
            if (InWay(hostiles, c.At, dir, speed * MechForecast.Horizon + half, feet + GroundHeadings.WayMargin) > 0) continue;

            float score = MechForecast.RunScore(MechForecast.Predict(hostiles, arcs, c.At, nose, m, pace, heading, speed)) + OpenWeight * free / GroundHeadings.ProbeLength
                - RoughWeight * MathF.Min(MathF.Max(0, cost - 1), GroundHeadings.RoughMost) + RunSwitch * Vector2.Dot(dir, keep) + Place(c, dir);
            if (free < GroundHeadings.WalkerShortWay) score -= ShortWeight;
            if (score > best.Score) best = (dir, speed, score);
        }

        if (best.Score == float.MinValue) return null;

        c.Hold(best.Dir, RunHold);
        return new CombatPlan(c.At + best.Dir * GroundHeadings.ProbeLength, best.Speed, false, CombatIntent.Run);
    }

    /// <summary>
    /// How far along a break-out's way its crowd is counted (units), what a heading's score weighs: each hostile in its way (the nearer, up to
    /// twice), its open ground (a share of the probe), going on along its nose, keeping its heading; and how long it holds a break-out's heading
    /// (seconds).
    /// </summary>
    const float BreakReach = GroundHeadings.ProbeLength, BreakCrowd = 1, BreakOpen = 1, BreakNose = 0.3f, BreakKeep = 1, BreakHold = 2;

    /// <summary>
    /// Ringed with no way back and no way out free of hostiles: out forward through the thinnest of the ring (<see cref="Crowd"/>) along open
    /// ground at the speed it allows; the one manoeuvre that walks through hostiles. Its heading is held <see cref="BreakHold"/> while it stays
    /// open: changed at every look, it turned on the spot among them.
    /// </summary>
    static CombatPlan BreakOut(in TacticContext c, ReadOnlySpan<Hostile> hostiles)
    {
        var state = c.State;
        var v = c.Vehicle;
        int budget = GroundFeel.BlockBudget;
        float feet = WalkerGround.Feet(v.Definition), half = v.Definition.Size.Z / 2;
        var keep = state.Phase == CombatIntent.BreakOut ? c.Held : Vector2.Zero;
        if (keep != Vector2.Zero && WalkerGround.Fastest(c, keep, GroundFeel.Least, ref budget) >= 0)
        {
            // Held while it stays open: another heading scoring better a look later had it turn on the spot to and fro among them.
            var (held, _, roughHeld) = GroundFeel.Probe(c.Map, From(c, keep, half), keep, GroundHeadings.ProbeLength, feet, ref budget);
            return new CombatPlan(c.At + keep * GroundHeadings.ProbeLength, GroundFeel.Safe(v, held, roughHeld, pressed: true), false, CombatIntent.BreakOut);
        }

        (Vector2 Dir, float Free, float Rough, float Score) best = (c.Forward, 0, 1, float.MinValue);
        for (int k = 0; k < Headings; k++)
        {
            float heading = k * MathF.Tau / Headings;
            var dir = new Vector2(MathF.Sin(heading), MathF.Cos(heading));
            if (WalkerGround.Fastest(c, dir, GroundFeel.Least, ref budget) < 0) continue;

            var (free, _, rough) = GroundFeel.Probe(c.Map, From(c, dir, half), dir, GroundHeadings.ProbeLength, feet, ref budget);
            float score = -BreakCrowd * Crowd(hostiles, c.At, dir, BreakReach, feet + GroundHeadings.WayMargin) + BreakOpen * free / GroundHeadings.ProbeLength
                + BreakNose * Vector2.Dot(dir, c.Forward) + BreakKeep * Vector2.Dot(dir, keep) + Place(c, dir);
            if (free < GroundHeadings.WalkerShortWay) score -= ShortWeight;
            if (score > best.Score) best = (dir, free, rough, score);
        }

        if (best.Score == float.MinValue)
            return new CombatPlan(c.At + c.Forward * GroundHeadings.ProbeLength, GroundFeel.Least, false, CombatIntent.BreakOut);

        c.Hold(best.Dir, BreakHold);
        return new CombatPlan(c.At + best.Dir * GroundHeadings.ProbeLength, GroundFeel.Safe(v, best.Free, best.Rough, pressed: true), false,
            CombatIntent.BreakOut);
    }

    /// <summary>
    /// Close quarters: the melee hostile gap (units from its footprint) under which a walker that can't outrun its pursuers tramples them, and
    /// the gap past which it stops.
    /// </summary>
    public const float TrampleFrom = 80, TrampleTo = 150;
    /// <summary>
    /// What a trampling heading's score weighs: the hostiles it walks over within <see cref="TrampleReach"/> past its body (at most
    /// <see cref="TrampleMost"/> of them counted), going on along its nose, keeping its heading; and how long a heading is held (seconds).
    /// </summary>
    const float TrampleReach = 100, TrampleCrowd = 0.5f, TrampleMost = 3, TrampleNose = 0.5f, TrampleKeep = 1, TrampleHold = 3;
    /// <summary>
    /// The most melee hostiles within <see cref="TrampleTo"/> for it to stand and kick those at its body rather than walk on: among more it
    /// keeps moving.
    /// </summary>
    const int KickAmong = 3;

    /// <summary>
    /// Whether backing at <paramref name="full"/> opens the gap on pursuers closing at <paramref name="closing"/> (units a second).
    /// </summary>
    public static bool Outruns(float full, float closing) => full > closing;

    /// <summary>
    /// Whether it tramples: it can't outrun them and the nearest melee hostile is within <see cref="TrampleFrom"/> (once trampling, within
    /// <see cref="TrampleTo"/>).
    /// </summary>
    public static bool CloseQuarters(bool outruns, float nearest, bool trampling) => !outruns && nearest < (trampling ? TrampleTo : TrampleFrom);

    /// <summary>
    /// Trampling: on forward at its pace along open ground, over those at its feet in its way: a heading scored as a run's is (the open way, its
    /// roughness), with the hostiles it walks over a bonus, never a reason to keep off it; held while it stays open. Its weapons work on the
    /// rest. Turned into the thick of them at a crawl, it stood among them on rough ground and was beaten; kept moving, they mostly chase it.
    /// With a few at its feet and none in its way, on four legs or more it stands and kicks them (<see cref="WalkerDynamics.Strike"/>).
    /// </summary>
    static CombatPlan Trample(in TacticContext c, ReadOnlySpan<Hostile> hostiles)
    {
        var state = c.State;
        var v = c.Vehicle;
        int budget = GroundFeel.BlockBudget;
        float feet = WalkerGround.Feet(v.Definition), half = v.Definition.Size.Z / 2, reach = half + TrampleReach;
        if (Kickable(c, hostiles) is { } kick && InWay(hostiles, c.At, c.Forward, reach, feet) == 0
            && MechSight.Ring(hostiles, c.At, TrampleTo).Count <= KickAmong)
        {
            WalkerDynamics.Strike(v, kick);
            return new CombatPlan(c.At + c.Forward * GroundHeadings.ProbeLength, Creep, false, CombatIntent.Kick);
        }

        var keep = state.Phase == CombatIntent.Trample ? c.Held : Vector2.Zero;
        if (keep != Vector2.Zero && WalkerGround.Fastest(c, keep, GroundFeel.Least, ref budget) >= 0)
        {
            var (held, _, roughHeld) = GroundFeel.Probe(c.Map, From(c, keep, half), keep, GroundHeadings.ProbeLength, feet, ref budget);
            if (held >= GroundHeadings.WalkerShortWay)
                return new CombatPlan(c.At + keep * GroundHeadings.ProbeLength, GroundFeel.Safe(v, held, roughHeld, pressed: true), false, CombatIntent.Trample);
        }

        (Vector2 Dir, float Free, float Rough, float Score) best = (c.Forward, 0, 1, float.MinValue);
        for (int k = -1; k < Headings; k++)
        {
            var dir = k < 0 ? c.Forward : new Vector2(MathF.Sin(k * MathF.Tau / Headings), MathF.Cos(k * MathF.Tau / Headings));
            if (WalkerGround.Fastest(c, dir, GroundFeel.Least, ref budget) < 0) continue;

            var (free, cost, rough) = GroundFeel.Probe(c.Map, From(c, dir, half), dir, GroundHeadings.ProbeLength, feet, ref budget);
            float score = OpenWeight * free / GroundHeadings.ProbeLength - RoughWeight * MathF.Min(MathF.Max(0, cost - 1), GroundHeadings.RoughMost)
                + TrampleCrowd * MathF.Min(Crowd(hostiles, c.At, dir, reach, feet), TrampleMost) + TrampleNose * Vector2.Dot(dir, c.Forward)
                + TrampleKeep * Vector2.Dot(dir, keep) + Place(c, dir);
            if (free < GroundHeadings.WalkerShortWay) score -= ShortWeight;
            if (score > best.Score) best = (dir, free, rough, score);
        }

        if (best.Score == float.MinValue)
            return new CombatPlan(c.At + c.Forward * GroundHeadings.ProbeLength, GroundFeel.Least, false, CombatIntent.Trample);

        (state.Hold, state.HoldUntil) = (best.Dir, c.World.Tick + c.Ticks(TrampleHold));
        return new CombatPlan(c.At + best.Dir * GroundHeadings.ProbeLength, GroundFeel.Safe(v, best.Free, best.Rough, pressed: true), false, CombatIntent.Trample);
    }

    /// <summary>
    /// The end of its body a way along <paramref name="dir"/> leaves by: its nose, or its tail for one behind it.
    /// </summary>
    static Vector2 From(in TacticContext c, Vector2 dir, float half) => Vector2.Dot(dir, c.Forward) >= 0 ? c.At + c.Forward * half : c.At - c.Forward * half;

    /// <summary>
    /// How near its footprint a melee hostile is to be kicked (units).
    /// </summary>
    const float KickGap = MechForecast.Reach;

    /// <summary>
    /// The nearest melee hostile at its body that one of its legs reaches (<see cref="WalkerDynamics.Reaches"/>); null: none, or it does not kick.
    /// </summary>
    static Vector2? Kickable(in TacticContext c, ReadOnlySpan<Hostile> hostiles)
    {
        if (!WalkerDynamics.Kicks(c.Vehicle.Definition.Walker!)) return null;

        Vector2? best = null;
        float nearest = KickGap;
        foreach (var h in hostiles)
            if (!h.Ranged && h.Gap <= nearest && WalkerDynamics.Reaches(c.Vehicle, h.At)) (best, nearest) = (h.At, h.Gap);

        return best;
    }
}
