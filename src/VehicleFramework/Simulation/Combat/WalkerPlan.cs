using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a walker makes of any ground mode's plan before it is driven (<see cref="Mind"/>): it steadies itself when its balance runs low, keeps
/// to open ground (<see cref="WalkerGround"/>), walks on in an arc near hostiles rather than turning where it stands, and keeps to the side it
/// turns to.
/// </summary>
internal static class WalkerPlan
{
    /// <summary>
    /// <paramref name="plan"/> as the walker drives it: it minds its balance (<see cref="Steady"/>) and its footing (<see cref="Footing"/>), its
    /// fight laid in an open area (<see cref="CombatArena"/>).
    /// </summary>
    public static CombatPlan Mind(in TacticContext c, WalkState walk, CombatPlan plan)
    {
        // The armed mode keeps its fight where its arcs need it, not in an open area: it backs over ground its own look sweeps.
        if (c.State.Mode == CombatMode.MechArmed) return Turn(c, Footing(c, Steady(c, walk, plan), gather: false));

        return Turn(c, Footing(c, Arc(c, Steady(c, walk, plan))));
    }

    /// <summary>
    /// The balance a walker lost over which it steadies itself, and under which it goes back to its mode, and its share of its top speed
    /// meanwhile. A fall is the worst a fight can bring it: a reserve is kept. Steadied from 0.2 at full speed, it ran through the crowd, its
    /// feet met more of them and it fell more often (4 of 5 runs, against 1 of 3).
    /// </summary>
    const float SteadyFrom = 0.45f, SteadyTo = 0.2f, SteadyShare = 0.6f;
    /// <summary>
    /// The seconds its heading away is held, unless another scores better by <see cref="SteadySwitch"/>.
    /// </summary>
    const float SteadyHold = 2, SteadySwitch = 0.4f;

    /// <summary>
    /// A walker whose balance runs low (<see cref="WalkState.Balance"/>) walks away from the crowd at an easy pace until it has it back: each
    /// foot that meets somebody and every blow cost it some. Its mode starts afresh then.
    /// </summary>
    static CombatPlan Steady(in TacticContext c, WalkState walk, CombatPlan plan)
    {
        var state = c.State;
        bool was = state.Steadying;
        state.Steadying = walk.Balance > SteadyFrom || was && walk.Balance > SteadyTo;
        if (!state.Steadying)
        {
            if (was) state.Afresh();
            return plan;
        }

        if (!was)
        {
            state.Afresh();
            if (CombatTrace.On) CombatTrace.State(c.World, c.Vehicle, "ai-steady", null);
        }

        var keep = c.Held;
        var (dir, free, _, rough) = GroundHeadings.Choose(c, GroundTactics.Away(c), 1, keep * (1 + SteadySwitch));
        c.Hold(dir, SteadyHold);
        return new CombatPlan(c.At + dir * GroundHeadings.ProbeLength, MathF.Min(GroundFeel.Safe(c.Vehicle, free, rough, c.Picture.Near > 0), c.Vehicle.Definition.TopSpeed * SteadyShare),
            false, CombatIntent.Steady);
    }

    /// <summary>
    /// A walker's plan kept on open ground (<see cref="WalkerGround"/>): first out to an open area as its fight starts and back into it after a
    /// manoeuvre took it out, and regaining open ground when it stands on closed ground or its plan has no open way.
    /// </summary>
    static CombatPlan Footing(in TacticContext c, CombatPlan plan, bool gather = true)
    {
        var state = c.State;
        if (gather) CombatArena.Ask(c);
        bool open = WalkerGround.OnOpen(c);
        (state.Notes.OnOpen, state.Notes.OpenAhead) = (open, WalkerGround.Ahead(c));
        if (!open || WalkerGround.Regaining(c)) return WalkerGround.Regain(c);

        if (gather && CombatArena.Gather(c, plan) is { } gathering) return gathering;

        return WalkerGround.Constrain(c, plan) ?? WalkerGround.Regain(c);
    }

    /// <summary>
    /// How near the nearest hostile a walker keeps walking instead of turning on the spot (units), and how far off its nose it aims then
    /// (radians: the driver pivots from 0.5). Standing and turning among them, its feet landed on rough ground under the turn and it fell
    /// (3 of 4 falls in the balance trace).
    /// </summary>
    const float ArcWithin = CombatPicture.Middle, ArcMost = 0.45f;

    /// <summary>
    /// A walker near hostiles goes forward in an arc toward its plan's point rather than standing to turn or backing, unless the ground
    /// ahead closes: then it turns where it stands.
    /// </summary>
    static CombatPlan Arc(in TacticContext c, CombatPlan plan)
    {
        if (c.Picture.Nearest > ArcWithin || OpenAhead(c) < GroundHeadings.WalkerShortWay) return plan;

        var to = plan.Point - c.At;
        float length = MathF.Max(to.Length(), c.Vehicle.Definition.Size.Z);
        float nose = MathF.Atan2(c.Forward.X, c.Forward.Y);
        float off = GroundFeel.Angle(MathF.Atan2(to.X, to.Y) - nose);
        if (!plan.Reverse && MathF.Abs(off) <= ArcMost) return plan;

        float heading = nose + Math.Clamp(off, -ArcMost, ArcMost);
        return plan with { Point = c.At + new Vector2(MathF.Sin(heading), MathF.Cos(heading)) * length, Reverse = false };
    }

    /// <summary>
    /// How far the ground is open along the nose (units, up to <see cref="GroundHeadings.WalkerShortWay"/>).
    /// </summary>
    static float OpenAhead(in TacticContext c)
    {
        int budget = GroundFeel.BlockBudget;
        var from = c.At + c.Forward * (c.Vehicle.Definition.Size.Z / 2);
        return GroundFeel.Probe(c.Map, from, c.Forward, GroundHeadings.WalkerShortWay, c.Vehicle.Definition.HalfWidth, ref budget).Free;
    }

    /// <summary>
    /// How far off its nose a heading is behind a walker (radians), and how near its nose it must come for the side it turns to to be let go.
    /// </summary>
    const float BehindFrom = 2.6f, SideFree = MathF.PI / 2;

    /// <summary>
    /// A walker's way to a heading nearly behind it: turned toward on the side it chose first while it stays behind (aimed at
    /// <see cref="BehindFrom"/> off its nose on that side), until it comes within <see cref="SideFree"/> of its nose. Its heading swung across
    /// its back from one look to the next (a run's best way changing by a little), it turned on the spot left, then right, standing.
    /// </summary>
    internal static CombatPlan Turn(in TacticContext c, CombatPlan plan)
    {
        var state = c.State;
        var to = plan.Point - c.At;
        if (plan.Reverse || plan.Seek || plan.Speed <= 0 || to.LengthSquared() < 1)
        {
            state.TurnSide = 0;
            return plan;
        }

        float nose = MathF.Atan2(c.Forward.X, c.Forward.Y), off = GroundFeel.Angle(MathF.Atan2(to.X, to.Y) - nose);
        if (MathF.Abs(off) < SideFree) state.TurnSide = 0;
        if (MathF.Abs(off) < BehindFrom) return plan;

        if (state.TurnSide == 0) state.TurnSide = off >= 0 ? 1 : -1;
        if (MathF.Sign(off) == state.TurnSide) return plan;

        float heading = nose + state.TurnSide * BehindFrom;
        return plan with { Point = c.At + new Vector2(MathF.Sin(heading), MathF.Cos(heading)) * to.Length() };
    }
}
