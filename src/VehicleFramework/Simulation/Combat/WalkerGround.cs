using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The combat AI's footing rules for a walker: closed ground of its own reach's map (a slope its feet don't hold, a rock) is a hard limit on
/// every plan, not a weight. A plan whose way, from the turn it starts with to as far as it needs to stop at the speed asked, crosses a closed
/// cell under its feet is slowed until it does not, or not driven at all (<see cref="Constrain"/>); a walker on or boxed in by closed ground
/// regains open ground by a near search (<see cref="CombatIntent.Regain"/>). Its falls all came of stepping or turning onto such ground at a
/// crawl, never of blows.
/// </summary>
internal static class WalkerGround
{
    /// <summary>
    /// The margin kept past its feet's outer edges and past its stopping distance (units).
    /// </summary>
    const float FeetPad = GroundMap.Cell, StopPad = 2 * GroundMap.Cell;
    /// <summary>
    /// The shares of the speed asked tried in turn when the way is not clear at it; under the last, the least the AI asks.
    /// </summary>
    static readonly float[] Shares = [1, 0.6f, 0.35f];
    /// <summary>
    /// How far off its nose a heading makes its driver turn on the spot first (radians; <see cref="VehicleDriver"/>'s skid pivot).
    /// </summary>
    const float Pivot = 0.5f;
    /// <summary>
    /// The map's blocks worked out for one look at most: what lies further is taken as the probes take unknown ground.
    /// </summary>
    const int LookBudget = 16;
    /// <summary>
    /// How far round it open ground is looked for when it regains it (units), the step of that search, and the seconds a found spot is kept.
    /// </summary>
    const float RegainReach = 400, RegainStep = 2 * GroundMap.Cell, RegainSeconds = 2;
    /// <summary>
    /// How far a seek's point moves before the near search is asked again for the new one (units).
    /// </summary>
    public const float SeekMove = 50;

    /// <summary>
    /// Half the width its feet stand over, with the margin (units).
    /// </summary>
    public static float Feet(VehicleDefinition d)
    {
        float half = d.HalfWidth;
        if (d.Walker is { } walker)
            foreach (var leg in walker.Legs) half = MathF.Max(half, MathF.Abs(leg.Hip.X + MathF.Sign(leg.Hip.X) * MathF.Abs(leg.Splay.X)) + leg.Sole.X / 2);

        return half + FeetPad;
    }

    /// <summary>
    /// How far it goes before it stands from <paramref name="speed"/> braking as the AI does (units), its half length and the margin.
    /// </summary>
    public static float Need(Vehicle v, float speed) =>
        speed * speed / (2 * v.Definition.Braking * GroundFeel.BrakeShare) + v.Definition.Size.Z / 2 + StopPad;

    /// <summary>
    /// The plan as a walker may drive it: forward at the fastest of its speed's shares whose way is open; null when even the least speed's is
    /// not (it has to regain open ground). A plan that stands passes. Backing (only the armed mode's, its nose already on its way's line) goes
    /// at the fastest share whose way behind it is open (<see cref="Backable"/>), else it stands; any other plan that backs turns on the spot
    /// instead.
    /// </summary>
    public static CombatPlan? Constrain(in TacticContext c, CombatPlan plan)
    {
        if (plan.Speed <= 0 || plan.Seek) return plan;

        var to = plan.Point - c.At;
        if (to.LengthSquared() < 1) return plan;

        int budget = LookBudget;
        var dir = Vector2.Normalize(to);
        if (plan.Reverse && plan.Intent == CombatIntent.Back)
        {
            float back = Backable(c, -dir, plan.Speed, ref budget);
            return back < 0 ? plan with { Speed = 0, Reverse = false, Intent = CombatIntent.Fire } : plan with { Speed = back };
        }

        float speed = Fastest(c, dir, plan.Speed, ref budget);
        if (speed < 0) return null;

        return plan with { Speed = speed, Reverse = false };
    }

    /// <summary>
    /// The fastest of <paramref name="wanted"/>'s shares (then the least the AI asks) at which the way along <paramref name="dir"/> is open;
    /// -1 when none.
    /// </summary>
    public static float Fastest(in TacticContext c, Vector2 dir, float wanted, ref int budget)
    {
        foreach (float share in Shares)
            if (Swept(c, dir, wanted * share, ref budget)) return wanted * share;

        return GroundFeel.Least < wanted && Swept(c, dir, GroundFeel.Least, ref budget) ? GroundFeel.Least : -1;
    }

    /// <summary>
    /// The fastest of <paramref name="wanted"/>'s shares at which it backs with its nose along <paramref name="nose"/>: the ground under its
    /// feet open from its tail straight back as far as it needs to stop and <see cref="BackPad"/> more; -1 when none. Closed ground behind it
    /// is a hard stop, and so is ground the map has not worked out within the budget: it never backs blind.
    /// </summary>
    public static float Backable(in TacticContext c, Vector2 nose, float wanted, ref int budget)
    {
        var tail = c.At - nose * (c.Vehicle.Definition.Size.Z / 2);
        float feet = Feet(c.Vehicle.Definition);
        foreach (float share in Shares)
        {
            float need = Need(c.Vehicle, wanted * share) - c.Vehicle.Definition.Size.Z / 2 + BackPad;
            if (GroundFeel.Probe(c.Map, tail, -nose, need, feet, ref budget, blind: true).Free >= need) return wanted * share;
        }

        return -1;
    }

    /// <summary>
    /// The room kept behind a backing walker past where it stops (units).
    /// </summary>
    const float BackPad = 4 * GroundMap.Cell;

    /// <summary>
    /// Whether the ground its feet cross is open from where it stands toward <paramref name="dir"/> at <paramref name="speed"/>: the turn its
    /// driver makes first (on the spot from <see cref="Pivot"/> off its nose: the round its body sweeps; under it an arc at the speed's
    /// radius, followed cell by cell), then straight on as far as it needs to stop.
    /// </summary>
    public static bool Swept(in TacticContext c, Vector2 dir, float speed, ref int budget)
    {
        var v = c.Vehicle;
        float feet = Feet(v.Definition), nose = MathF.Atan2(c.Forward.X, c.Forward.Y), heading = MathF.Atan2(dir.X, dir.Y);
        float off = GroundFeel.Angle(heading - nose);
        var at = c.At;
        if (MathF.Abs(off) >= Pivot)
        {
            float spin = MathF.Max(feet, v.Definition.Size.Z / 2 + FeetPad);
            if (!Open(c.Map, at, spin, ref budget)) return false;
        }
        else if (v.Definition.Turning is { TurnRate: > 0 } skid && speed > 0)
        {
            float radius = speed / skid.TurnRate, h = nose;
            while (MathF.Abs(GroundFeel.Angle(heading - h)) > 0.01f)
            {
                float turn = Math.Clamp(GroundFeel.Angle(heading - h), -GroundMap.Cell / radius, GroundMap.Cell / radius);
                var step = new Vector2(MathF.Sin(h + turn / 2), MathF.Cos(h + turn / 2));
                if (GroundFeel.Probe(c.Map, at, step, GroundMap.Cell, feet, ref budget).Free < GroundMap.Cell) return false;

                at += step * GroundMap.Cell;
                h += turn;
            }
        }

        float need = Need(v, speed);
        return GroundFeel.Probe(c.Map, at, dir, need, feet, ref budget).Free >= need;
    }

    /// <summary>
    /// Whether the ground round <paramref name="at"/> is open within <paramref name="radius"/> (its middle and eight points on the round).
    /// </summary>
    public static bool Open(GroundMap? map, Vector2 at, float radius, ref int budget)
    {
        if (map is null) return true;
        if (GroundFeel.CostAt(map, at, ref budget) < 0) return false;

        for (int k = 0; k < 8; k++)
        {
            float a = k * MathF.PI / 4;
            if (GroundFeel.CostAt(map, at + new Vector2(MathF.Sin(a), MathF.Cos(a)) * radius, ref budget) < 0) return false;
        }

        return true;
    }

    /// <summary>
    /// Whether it stands on open ground: the ground under its feet open.
    /// </summary>
    public static bool OnOpen(in TacticContext c)
    {
        int budget = LookBudget;
        return Open(c.Map, c.At, Feet(c.Vehicle.Definition), ref budget);
    }

    /// <summary>
    /// How far the ground is open under its feet along its nose (units, up to <see cref="GroundHeadings.ProbeLength"/>).
    /// </summary>
    public static float Ahead(in TacticContext c)
    {
        int budget = LookBudget;
        return GroundFeel.Probe(c.Map, c.At, c.Forward, GroundHeadings.ProbeLength, Feet(c.Vehicle.Definition), ref budget).Free;
    }

    /// <summary>
    /// How far the ground is open under its feet behind it, from its tail straight back (units, up to <paramref name="length"/>).
    /// </summary>
    public static float Behind(in TacticContext c, float length)
    {
        int budget = LookBudget;
        return GroundFeel.Probe(c.Map, c.At - c.Forward * (c.Vehicle.Definition.Size.Z / 2), -c.Forward, length, Feet(c.Vehicle.Definition), ref budget).Free;
    }

    /// <summary>
    /// The way back to open ground for a walker that stands on closed ground or whose every way is shut: a near search to the nearest open spot
    /// its feet fit on, found again every <see cref="RegainSeconds"/>; standing (its guns still at work) only when none lies within
    /// <see cref="RegainReach"/>.
    /// </summary>
    public static CombatPlan Regain(in TacticContext c)
    {
        var state = c.State;
        // Found afresh as it starts regaining: a spot kept from an earlier spell lay behind it, and its time ran out a moment in.
        if (c.World.Tick >= state.RegainUntil || state.Intent != CombatIntent.Regain)
        {
            state.RegainTo = NearestOpen(c);
            state.RegainUntil = c.World.Tick + c.Ticks(RegainSeconds);
            if (CombatTrace.On)
                CombatTrace.State(c.World, c.Vehicle, "ai-regain", state.RegainTo is { } spot ? $"to={Vector2.Distance(spot, c.At):0}" : "none");
        }

        return state.RegainTo is { } to
            ? new CombatPlan(to, GroundFeel.Least, false, CombatIntent.Regain, Seek: true)
            : new CombatPlan(c.At, 0, false, CombatIntent.Regain);
    }

    /// <summary>
    /// Whether it goes on regaining open ground: it was, and the spot it found is not yet reached within its time (<see cref="RegainSeconds"/>).
    /// Back to its plan as soon as it stood on open ground again, at the edge of closed ground it turned to and fro between the two, standing.
    /// </summary>
    public static bool Regaining(in TacticContext c) =>
        c.State.Intent == CombatIntent.Regain && c.World.Tick < c.State.RegainUntil && c.State.RegainTo is { } spot
        && Vector2.Distance(spot, c.At) > RegainStep;

    /// <summary>
    /// The nearest spot round it where its feet fit on open ground (rings out to <see cref="RegainReach"/>); null when none.
    /// </summary>
    static Vector2? NearestOpen(in TacticContext c)
    {
        int budget = LookBudget * 4;
        float feet = Feet(c.Vehicle.Definition);
        for (float r = RegainStep; r <= RegainReach; r += RegainStep)
        {
            int count = Math.Max(8, (int)(2 * MathF.PI * r / RegainStep));
            for (int k = 0; k < count; k++)
            {
                float a = k * 2 * MathF.PI / count;
                var spot = c.At + new Vector2(MathF.Sin(a), MathF.Cos(a)) * r;
                if (Open(c.Map, spot, feet, ref budget)) return spot;
            }
        }

        return null;
    }
}
