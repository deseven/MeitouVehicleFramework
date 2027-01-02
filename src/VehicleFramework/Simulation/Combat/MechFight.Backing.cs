using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Backing from its pursuers, its arcs on them: which way its tail goes (<see cref="Retreat"/>), what ground a way back needs
/// (<see cref="Room"/>, <see cref="Pocket"/>) and how fast it backs (<see cref="BackPace"/>).
/// </summary>
internal static partial class MechFight
{
    /// <summary>
    /// The tails looked at while it backs (a full turn, besides its tail now); what a tail's score adds to the fight's (<see cref="MechForecast.FaceScore"/>):
    /// the gap it ends with (per <see cref="MechForecast.GapUnit"/>), its room (<see cref="Room"/>, a share of <see cref="RoomReach"/>), less
    /// <see cref="ShortWeight"/> for a way back shorter than <see cref="LongBack"/> stops at its backing speed, and keeping its tail (a dot
    /// product); and how far its way back is kept clear of hostiles (seconds at its backing speed).
    /// </summary>
    const int Tails = 16;
    const float BackGap = 0.5f, BackRoom = 3, LongBack = 2, TailSwitch = 0.5f, BackLook = 2;
    /// <summary>
    /// How far its room behind is looked at (units), the most room there is so (all of that, and half of it to the sides), and the angle off its way back its sides are looked along (radians).
    /// </summary>
    const float RoomReach = 2 * GroundHeadings.ProbeLength, RoomMost = 1.5f * RoomReach, RoomSide = 0.9f;
    /// <summary>
    /// The map's blocks a look may work out for its ways back (unknown ground closes a way back).
    /// </summary>
    const int BackBudget = 16;

    /// <summary>
    /// The open ground along <paramref name="dir"/> from its tail (units, up to <see cref="RoomReach"/>) and its room: that and the less open of
    /// its sides from halfway along it (each up to half of it), a share of the most. Straight lines alone took it back up gullies and into
    /// pockets, where the pursuit caught it with no way out.
    /// </summary>
    static (float Free, float Room) Room(in TacticContext c, Vector2 dir, float feet, ref int budget)
    {
        if (c.Map is null) return (0, 0);

        var tail = c.At + dir * (c.Vehicle.Definition.Size.Z / 2);
        float free = GroundFeel.Probe(c.Map, tail, dir, RoomReach, feet, ref budget).Free, side = RoomReach / 2;
        var mid = tail + dir * (free / 2);
        foreach (float turn in (ReadOnlySpan<float>)[RoomSide, -RoomSide])
        {
            side = MathF.Min(side, GroundFeel.Probe(c.Map, mid, GroundHeadings.Rotate(dir, turn), RoomReach / 2, feet, ref budget).Free);
        }

        return (free, (free + side) / RoomMost);
    }

    /// <summary>
    /// Backing from its pursuers: the tail whose prediction at its backing speed keeps the most of them in its arcs and away from its body, on
    /// ground open behind it as far as it takes to stop (<see cref="WalkerGround.Backable"/>), with no hostile in its way back, by its place;
    /// held a while. Null: no way back is open and clear.
    /// </summary>
    static CombatPlan? Retreat(in TacticContext c, ReadOnlySpan<FireArc> arcs, ReadOnlySpan<Hostile> hostiles, float nose, MechForecast.Mover m, float pace,
        float gap)
    {
        var state = c.State;
        var d = c.Vehicle.Definition;
        int budget = GroundFeel.BlockBudget, backBudget = BackBudget;
        float reach = KeptReach(c), full = BackPace(state.Closing, MechSight.Pursuit(hostiles, c.At, reach).Gap, VehicleDriver.Backing(d), reach), half = d.Size.Z / 2, feet = WalkerGround.Feet(d), tail = nose + MathF.PI;
        var keep = state.Phase == CombatIntent.Back ? c.Held : Vector2.Zero;
        (Vector2 Dir, float Speed, float Score) best = (Vector2.Zero, 0, float.MinValue);
        for (int k = -1; k < Tails; k++)
        {
            float heading = k < 0 ? tail : k * MathF.Tau / Tails;
            var dir = new Vector2(MathF.Sin(heading), MathF.Cos(heading));
            if (InWay(hostiles, c.At, dir, half + full * BackLook + GroundHeadings.WayMargin, feet + GroundHeadings.WayMargin) > 0) continue;

            float speed = WalkerGround.Backable(c, -dir, full, ref backBudget);
            if (speed <= 0) continue;

            var (free, room) = Room(c, dir, feet, ref budget);
            if (Pocket(gap, room)) continue;

            var o = MechForecast.Predict(hostiles, arcs, c.At, nose, m, pace, heading + MathF.PI, -speed);
            float score = MechForecast.FaceScore(o) + BackGap * MathF.Min(o.EndGap, MechForecast.EndMost) / MechForecast.GapUnit + BackRoom * room
                + TailSwitch * Vector2.Dot(dir, keep) + Place(c, dir);
            if (free < LongBack * WalkerGround.Need(c.Vehicle, speed)) score -= ShortWeight;
            if (score > best.Score) best = (dir, speed, score);
        }

        if (best.Score == float.MinValue) return null;

        c.Hold(best.Dir, RunHold);
        return new CombatPlan(c.At + best.Dir * GroundHeadings.ProbeLength, best.Speed, true, CombatIntent.Back);
    }

    /// <summary>
    /// Paced backing: how much faster than its pursuers close it backs (the gap opens slowly and its arcs stay on them), the gap (units from its
    /// footprint) under which it backs faster, rising to its full backing at <see cref="PaceFull"/>, the gap past which it eases off, down to
    /// <see cref="PaceSlack"/> of their speed at its pursuit's reach (the gap then holds short of it), the least speed it backs at (units a
    /// second), and how long the pursuers' closing speed is smoothed over (seconds). Backing at its full speed at once, it opened the gap in
    /// seconds, stopped, waited for them and went again; paced but not eased off, it opened the gap past its pursuit's reach and did the same.
    /// </summary>
    public const float PaceMargin = 1.15f, PaceClose = 200, PaceFull = 100, PaceOpen = 300, PaceSlack = 0.85f, PaceLeast = 30, PaceSeconds = 1.5f;

    /// <summary>
    /// The speed it backs at (units a second) from pursuers closing at <paramref name="closing"/> with the nearest <paramref name="gap"/> off,
    /// its full backing <paramref name="full"/> and its pursuit's reach <paramref name="reach"/>: <see cref="PaceMargin"/> above theirs, more
    /// the nearer they are under <see cref="PaceClose"/>, less past <see cref="PaceOpen"/>; at least <see cref="PaceLeast"/>, never over its full.
    /// </summary>
    public static float BackPace(float closing, float gap, float full, float reach = MechSight.PursuitReach)
    {
        float easing = Math.Clamp((gap - PaceOpen) / MathF.Max(reach - PaceOpen, 1), 0, 1);
        float paced = MathF.Min(full, MathF.Max(PaceLeast, closing * float.Lerp(PaceMargin, PaceSlack, easing)));
        return paced + (full - paced) * Math.Clamp((PaceClose - gap) / (PaceClose - PaceFull), 0, 1);
    }

    /// <summary>
    /// How fast its leading pursuers come at it (units a second, their own speed toward it): the third quarter of those within
    /// <see cref="LeadBand"/> of the nearest one's gap among its pursuers (<see cref="MechSight.Pursuit"/>); 0 with none.
    /// </summary>
    public static float Closing(ReadOnlySpan<Hostile> hostiles, Vector2 at, float reach)
    {
        float nearest = MechSight.Pursuit(hostiles, at, reach).Gap;
        Span<float> speeds = stackalloc float[hostiles.Length];
        int n = 0;
        foreach (var h in hostiles)
        {
            if (h.Ranged || h.Gap > reach || h.Gap > nearest + LeadBand) continue;

            var to = at - h.At;
            float coming = to.LengthSquared() > 1e-6f ? Vector2.Dot(h.Velocity, Vector2.Normalize(to)) : 0;
            if (coming >= MechSight.PursuitSpeed) speeds[n++] = coming;
        }

        if (n == 0) return 0;

        var sorted = speeds[..n];
        sorted.Sort();
        return sorted[Math.Min(n - 1, 3 * n / 4)];
    }

    /// <summary>
    /// How far behind the nearest pursuer the leading pack reaches (units).
    /// </summary>
    const float LeadBand = 100;

    /// <summary>
    /// The pursuers' closing speed smoothed over <see cref="PaceSeconds"/> (<see cref="CombatState.Closing"/>), taken afresh after a quiet spell;
    /// a look with no pursuer coming keeps it.
    /// </summary>
    static void Smooth(in TacticContext c, ReadOnlySpan<Hostile> hostiles)
    {
        var state = c.State;
        float closing = Closing(hostiles, c.At, KeptReach(c));
        if (closing <= 0) return;

        float dt = (c.World.Tick - state.ClosingTick) * c.World.TickSeconds;
        state.Closing = state.ClosingTick == long.MinValue || dt > QuietSeconds ? closing : state.Closing + (closing - state.Closing) * MathF.Min(1, dt / PaceSeconds);
        state.ClosingTick = c.World.Tick;
    }

    /// <summary>
    /// How far its nearest pursuer must be (units from its footprint) for it to keep off ways back with less room than
    /// <see cref="ShortRoom"/> (of <see cref="Room"/>'s most), going to open ground instead (<see cref="Open"/>).
    /// </summary>
    const float PursuerFar = 250, ShortRoom = 0.4f;
    /// <summary>
    /// Whether a way back with <paramref name="room"/> (of <see cref="Room"/>'s most) is a pocket to keep out of, its nearest pursuer
    /// <paramref name="gap"/> off: one closing on it backs into any way back open and clear.
    /// </summary>
    public static bool Pocket(float gap, float room) => gap > PursuerFar && room < ShortRoom;
}
