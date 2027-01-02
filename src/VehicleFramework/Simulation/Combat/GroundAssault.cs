using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// <see cref="CombatMode.GroundAssault"/>: hit and run in the open. It draws the pursuit out to open ground (<see cref="CombatIntent.DrawOut"/>),
/// where the hostiles string out behind it by their speeds, comes round wide (<see cref="CombatIntent.ComeRound"/>) and runs back through the
/// strung-out line at speed (<see cref="CombatIntent.Charge"/>), on past it into the open, and again. A line is taken only through as many
/// standing hostiles as its momentum carries it through (<see cref="Carry"/>) and only where it ends in open ground, clear of the crowd and short
/// of anything closed. Slowed among them or pressed at its body, it drops the pass and breaks out by the open way out, backing if that lies
/// behind (<see cref="CombatIntent.BreakOut"/>). Plunged into the middle of a horde at a crawl, it was pinned among the bodies and broken.
/// </summary>
internal static class GroundAssault
{
    /// <summary>
    /// The share of its speed a vehicle loses to each body it runs over (from the run-over trace: 1.6 to 1.9% at any speed), the speed it must
    /// still have leaving a line (units per second: faster than a guard runs) and the share of what that allows a line is given (a margin).
    /// </summary>
    const float LossPerBody = 0.018f, ExitSpeed = 50, CarryMargin = 0.5f;
    /// <summary>
    /// The nearest hostile's gap at which it turns for a pass (units), and the least and most seconds it draws them out.
    /// </summary>
    const float DrawGap = 300, DrawLeast = 4, DrawMost = 20;
    /// <summary>
    /// The seconds a heading is held drawing out, and how much better another must score to be taken before.
    /// </summary>
    const float DrawHoldSeconds = 2, DrawSwitch = 0.5f;
    /// <summary>
    /// How much a group's member draws the pursuit toward its group's middle (against straight away from it): onto its mates' turrets.
    /// </summary>
    const float DrawToGroup = 0.6f;
    /// <summary>
    /// The lines looked at either side of the way to the threats' middle (radians, about 60 degrees), how many, and how far along one the
    /// hostiles are counted (units).
    /// </summary>
    const float LineArc = 1.05f, LineReach = 600;
    const int Lines = 9;
    /// <summary>
    /// How far round from its nose a line may lie to be charged (radians, about 30 degrees; else it comes round to it first), and the most
    /// seconds coming round takes before it draws them out again.
    /// </summary>
    const float FaceArc = 0.5f, RoundSeconds = 8;
    /// <summary>
    /// How far past the last hostile on its line a pass runs (units), how near its end counts as through, the most seconds a pass takes, how far
    /// short of closed ground its middle ends and how far its nose at least (a long one's stood out over the ledge its middle kept off), and how
    /// many hostiles may stand within <see cref="EndClear"/> of its end.
    /// </summary>
    const float Overshoot = 250, Through = 60, PassSeconds = 12, WallGap = 100, NoseGap = 60, EndClear = 80;
    const int EndMost = 2;
    /// <summary>
    /// What makes it break out: under <see cref="SlowSpeed"/> with hostiles within <see cref="CloseGap"/> for <see cref="SlowSeconds"/>, or
    /// more than <see cref="PressMost"/> of them that near; how far it heads out (units) and the most seconds that takes.
    /// </summary>
    const float SlowSpeed = 20, SlowSeconds = 2.5f, BreakRun = 300, BreakSeconds = 4;
    public const float CloseGap = 60;
    const int PressMost = 8;
    /// <summary>
    /// The crowd weight of the way out (hostiles in the way count double), and its share of its top speed coming round.
    /// </summary>
    const float OutCrowd = 2, RoundShare = 0.7f;
    /// <summary>
    /// The cosine off its nose under which the way out lies behind it (about 107 degrees): it backs out.
    /// </summary>
    const float Behind = -0.3f;

    public static CombatPlan Plan(in TacticContext c)
    {
        var state = c.State;
        var v = c.Vehicle;
        var at = c.At;
        long tick = c.World.Tick;
        int close = Close(c);
        float look = VehicleCombat.LookTicks * c.World.TickSeconds;
        state.Slow = MathF.Abs(v.Speed) < SlowSpeed && close > 0 ? state.Slow + look : 0;

        // A pass going through at speed has many at its body for a moment: only slowing ends it. Slowed: under SlowSpeed for SlowSeconds (a start from rest takes a second or two to pass it).
        // A reverse smash backs into them on purpose.
        if (state.Phase != CombatIntent.BreakOut && (state.Slow >= SlowSeconds || close > PressMost && state.Phase is not (CombatIntent.Charge or CombatIntent.Smash)))
        {
            if (state.Phase == CombatIntent.Smash) Smashed(c, "slowed");
            return BreakOut(c);
        }

        switch (state.Phase)
        {
            case CombatIntent.BreakOut:
                if (tick < state.HoldUntil && Vector2.Distance(at, state.Hold) > Through && (close > 0 || MathF.Abs(v.Speed) < SlowSpeed))
                    return new CombatPlan(state.Hold, Out(c, state.Hold), state.Reverse, CombatIntent.BreakOut);
                state.Slow = 0;
                return DrawOut(c, start: true);

            case CombatIntent.Charge:
                if (tick < state.HoldUntil && Vector2.Distance(at, state.Hold) > Through)
                    return new CombatPlan(state.Hold, Charge(v, state), false, CombatIntent.Charge);
                return c.Picture.Nearest < DrawGap ? DrawOut(c, start: true) : ComeRound(c, start: true);

            case CombatIntent.Smash:
                if (tick < state.HoldUntil && Vector2.Distance(at, state.Hold) > Through) return new CombatPlan(state.Hold, VehicleDriver.BackingSpeed, true, CombatIntent.Smash);
                Smashed(c, tick < state.HoldUntil ? "through" : "time");
                return ComeRound(c, start: true);

            case CombatIntent.DrawOut:
                if (Smash(c) is { } smash) return smash;
                float drawn = (tick - state.PhaseTick) * c.World.TickSeconds;
                if (drawn >= DrawMost || drawn >= DrawLeast && c.Picture.Nearest >= DrawGap || c.Idle) return ComeRound(c, start: true);
                return DrawOut(c, start: false);

            case CombatIntent.ComeRound:
                return ComeRound(c, start: false);

            default:
                return c.Picture.Nearest < DrawGap ? DrawOut(c, start: true) : ComeRound(c, start: true);
        }
    }

    /// <summary>
    /// A reverse smash: the melee hostiles behind its tail within <see cref="SmashReach"/> and the cone (<see cref="SmashCone"/>, a share of how
    /// far behind) that start one, at least <see cref="SmashPack"/> with the nearest within <see cref="SmashNear"/> (units); how far past the
    /// last it backs (units), the least seconds between two, how far its trail may stray from the straight way back (units) and the seconds its
    /// stop takes at most, and the time it is given beside (a share of what its run takes at its backing speed).
    /// </summary>
    const float SmashReach = 200, SmashCone = 0.7f, SmashNear = 80, SmashPast = 40, SmashEvery = 10, TrailSlack = 30, SmashStop = 2.5f, SmashSpare = 1.5f;
    const int SmashPack = 4;

    /// <summary>
    /// Drawing the pursuit out, a vehicle that rams with a pack strung out close behind it stops and backs over its own track through them
    /// (<see cref="CombatIntent.Smash"/>): a heavy body knocks down whoever it backs into at any speed, and they run onto it. Only where its
    /// trail runs straight back that far (ground it has just driven over), open on its window with its mates' bodies closed and no mate's way
    /// on it, within the firm leash; with more of them than its backing carries through (<see cref="Carry"/> at
    /// <see cref="VehicleDriver.BackingSpeed"/>, the body's share of the hit by its own mass) it comes round for a pass instead. Null: none.
    /// </summary>
    static CombatPlan? Smash(in TacticContext c)
    {
        var state = c.State;
        var v = c.Vehicle;
        long tick = c.World.Tick;
        if (v.Walk is not null || v.Speed <= 0 || state.TrailCount < 2 || state.SmashTick != long.MinValue && tick - state.SmashTick < c.Ticks(SmashEvery))
            return null;

        var at = c.At;
        var back = -c.Forward;
        float half = v.Definition.Size.Z / 2;
        var p = c.Picture;
        int pack = 0;
        float last = 0, nearest = float.MaxValue;
        for (int i = 0; i < p.Count; i++)
        {
            ref readonly var h = ref p.Hostiles[i];
            if (h.Ranged) continue;

            var to = h.At - at;
            float along = Vector2.Dot(to, back) - half;
            if (along <= 0 || along > SmashReach || MathF.Abs(to.X * back.Y - to.Y * back.X) > v.Definition.HalfWidth + SmashCone * along) continue;

            pack++;
            (last, nearest) = (MathF.Max(last, along), MathF.Min(nearest, h.Gap));
        }

        if (pack < SmashPack || nearest > SmashNear) return null;

        float run = half + last + SmashPast;
        if (!Backed(state, at, back, run, v.Definition.HalfWidth)) return null;
        if (GroundHeadings.Lines(c) is { } w && MathF.Max(0, w.Free(at, back, run + half).Free - half) < run) return null;
        if (c.Kin is not null && GroundHeadings.Mates(c, back, run) > 0) return null;

        var end = at + back * run;
        if (c.Anchored && Vector2.Distance(end, c.Anchor) > CombatLeash.Firm) return null;

        state.SmashTick = tick;
        float carry = Carry(VehicleDriver.BackingSpeed, SlowSpeed, CombatChoice.BodyLoss(v));
        if (pack > carry)
        {
            if (CombatTrace.On) CombatTrace.State(c.World, v, "ai-smash", $"round pack={pack} carry={carry:0}");
            return ComeRound(c, start: true);
        }

        state.Enter(c.World.Tick, CombatIntent.Smash);
        (state.Hold, state.HoldUntil) = (end, tick + c.Ticks(SmashStop + run / VehicleDriver.BackingSpeed * SmashSpare));
        if (CombatTrace.On)
            CombatTrace.State(c.World, v, "ai-smash", string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"back pack={pack} nearest={nearest / 10:0.0} run={run / 10:0} carry={carry:0}"));
        return new CombatPlan(end, VehicleDriver.BackingSpeed, true, CombatIntent.Smash);
    }

    /// <summary>
    /// Whether the vehicle's trail runs straight back from <paramref name="at"/> along <paramref name="back"/> for <paramref name="run"/>
    /// (units), within its half width and <see cref="TrailSlack"/> of that line all the way.
    /// </summary>
    static bool Backed(CombatState state, Vector2 at, Vector2 back, float run, float halfWidth)
    {
        float covered = 0;
        for (int i = 0; i < state.TrailCount && covered < run; i++)
        {
            var p = state.Trail[(state.TrailHead - i + VehicleCombat.TrailPoints) % VehicleCombat.TrailPoints];
            var to = p - at;
            if (MathF.Abs(to.X * back.Y - to.Y * back.X) > halfWidth + TrailSlack) return false;

            covered = MathF.Max(covered, Vector2.Dot(to, back));
        }

        return covered >= run;
    }

    /// <summary>
    /// A reverse smash ends (for the trace).
    /// </summary>
    static void Smashed(in TacticContext c, string why)
    {
        if (CombatTrace.On) CombatTrace.State(c.World, c.Vehicle, "ai-smash-end", why);
    }

    /// <summary>
    /// Away from the threats where the ground is open and smooth, at the speed the ground allows, holding a heading a while.
    /// </summary>
    static CombatPlan DrawOut(in TacticContext c, bool start)
    {
        var state = c.State;
        if (start) state.Enter(c.World.Tick, CombatIntent.DrawOut);
        var keep = c.Held;
        var want = GroundTactics.ToGroup(c, GroundTactics.Away(c), DrawToGroup);
        var (dir, free, _, rough) = GroundHeadings.Choose(c, want, 1, keep * (1 + DrawSwitch), escape: true);
        c.Hold(dir, DrawHoldSeconds);
        return new CombatPlan(c.At + dir * GroundHeadings.ProbeLength, GroundFeel.Safe(c.Vehicle, free, rough, c.Picture.Nearest < DrawGap), false,
            CombatIntent.DrawOut);
    }

    /// <summary>
    /// Round toward the best line through the pursuit; once its nose is on it, the pass. With no line to take for <see cref="RoundSeconds"/>, it
    /// draws them out again.
    /// </summary>
    static CombatPlan ComeRound(in TacticContext c, bool start)
    {
        var state = c.State;
        var v = c.Vehicle;
        if (start) state.Enter(c.World.Tick, CombatIntent.ComeRound);
        var line = Line(c);
        if (line is { } l && MathF.Abs(GroundFeel.Angle(MathF.Atan2(l.Dir.X, l.Dir.Y) - MathF.Atan2(c.Forward.X, c.Forward.Y))) < FaceArc)
        {
            state.Enter(c.World.Tick, CombatIntent.Charge);
            (state.Hold, state.HoldUntil, state.Rough) = (l.End, c.World.Tick + c.Ticks(PassSeconds), l.Rough);
            if (CombatTrace.On) CombatTrace.State(c.World, v, "ai-pass", $"bodies={l.Bodies} carry={l.Carry:0}");
            return new CombatPlan(l.End, Charge(v, state), false, CombatIntent.Charge);
        }

        if ((c.World.Tick - state.PhaseTick) * c.World.TickSeconds > RoundSeconds && line is null)
        {
            int Lines(Refusal why) => state.Notes.Refused[(int)why];
            if (CombatTrace.On)
                CombatTrace.State(c.World, v, "ai-noline", $"empty={Lines(Refusal.Empty)} shut={Lines(Refusal.Shut)} crowded={Lines(Refusal.Crowded)} heavy={Lines(Refusal.Heavy)} mates={Lines(Refusal.Mates)} far={Lines(Refusal.Far)}");
            return DrawOut(c, start: true);
        }

        // A wide turn in the open toward it (or toward the threats).
        var want = line?.Dir ?? -GroundTactics.Away(c);
        var (dir, free, _, rough) = GroundHeadings.Choose(c, want, 1, Vector2.Zero);
        return new CombatPlan(c.At + dir * GroundHeadings.ProbeLength, MathF.Min(v.Definition.TopSpeed * RoundShare, GroundFeel.Safe(v, free, rough)), false,
            CombatIntent.ComeRound);
    }

    /// <summary>
    /// Out of the crowd by the open way out with the fewest in it, forward or backing when it lies behind.
    /// </summary>
    static CombatPlan BreakOut(in TacticContext c)
    {
        var state = c.State;
        var v = c.Vehicle;
        state.Enter(c.World.Tick, CombatIntent.BreakOut);
        state.Slow = 0;
        // Ahead where it can: backing is slow (under the speed that counts as slowed, it broke out again and again in place).
        var (dir, _, _, rough) = GroundHeadings.Choose(c, GroundTactics.Away(c), OutCrowd, c.Forward, leash: false);
        state.Reverse = Vector2.Dot(dir, c.Forward) < Behind;
        (state.Hold, state.HoldUntil, state.Rough) = (c.At + dir * BreakRun, c.World.Tick + c.Ticks(BreakSeconds), rough);
        if (CombatTrace.On) CombatTrace.State(c.World, v, "ai-breakout", state.Reverse ? "backing" : "ahead");
        return new CombatPlan(state.Hold, Out(c, state.Hold), state.Reverse, CombatIntent.BreakOut);
    }

    /// <summary>
    /// A break-out's speed toward <paramref name="point"/>: pressed, but never faster than it stops short of closed ground on the way (taken at
    /// any speed, a walker broke out onto ground its feet don't hold and fell).
    /// </summary>
    static float Out(in TacticContext c, Vector2 point)
    {
        var v = c.Vehicle;
        var way = point - c.At;
        if (way.LengthSquared() < 1) return GroundFeel.Safe(v, 0, c.State.Rough, pressed: true);

        int budget = GroundFeel.BlockBudget;
        var dir = Vector2.Normalize(way);
        float half = v.Definition.Size.Z / 2;
        var from = c.At + dir * half;
        var (free, _, rough) = GroundHeadings.Lines(c) is { } lines ? lines.Free(c.At, dir, way.Length() + half)
            : GroundFeel.Probe(c.Map, from, dir, way.Length(), v.Definition.HalfWidth, ref budget, GroundHeadings.Bank(v), GroundHeadings.Climb(v));
        if (v.Walk is null) free = MathF.Max(0, free - half);
        return GroundFeel.Safe(v, free >= way.Length() ? float.MaxValue : free, rough, pressed: true);
    }

    /// <summary>
    /// A charge's speed: its top, or what the roughest ground of its line allows, never under the pressed least.
    /// </summary>
    static float Charge(Vehicle v, CombatState state) => GroundFeel.Safe(v, float.MaxValue, state.Rough, pressed: true);

    /// <summary>
    /// How many standing bodies a run at <paramref name="speed"/> goes through and still leaves at <paramref name="exit"/>, each taking
    /// <paramref name="loss"/> of its speed, with the margin.
    /// </summary>
    static float Carry(float speed, float exit = ExitSpeed, float loss = LossPerBody) => speed <= exit ? 0 : CarryMargin * MathF.Log(exit / speed) / MathF.Log(1 - loss);

    /// <summary>
    /// The hostiles within <see cref="CloseGap"/> of the footprint.
    /// </summary>
    static int Close(in TacticContext c)
    {
        int n = 0;
        for (int i = 0; i < c.Picture.Count; i++)
            if (c.Picture.Hostiles[i].Gap < CloseGap) n++;

        return n;
    }

    /// <summary>
    /// The hostiles in a corridor <paramref name="half"/> wide along <paramref name="dir"/> up to <see cref="LineReach"/>, and how far along
    /// the last of them stands (units).
    /// </summary>
    static (int Bodies, float Last) Along(in TacticContext c, Vector2 dir, float half)
    {
        var p = c.Picture;
        int bodies = 0;
        float last = 0;
        for (int i = 0; i < p.Count; i++)
        {
            var to = p.Hostiles[i].At - c.At;
            float along = Vector2.Dot(to, dir);
            if (along <= 0 || along > LineReach || MathF.Abs(to.X * dir.Y - to.Y * dir.X) > half) continue;

            bodies++;
            last = MathF.Max(last, along);
        }

        return (bodies, last);
    }

    /// <summary>
    /// The hostiles within <see cref="EndClear"/> of <paramref name="end"/>.
    /// </summary>
    static int Round(CombatPicture p, Vector2 end)
    {
        int n = 0;
        for (int i = 0; i < p.Count; i++)
            if (Vector2.DistanceSquared(p.Hostiles[i].At, end) < EndClear * EndClear) n++;

        return n;
    }

    /// <summary>
    /// Why a line is refused (<see cref="CombatNotes.Refused"/>).
    /// </summary>
    public enum Refusal
    {
        /// <summary>
        /// Nobody stands on it.
        /// </summary>
        Empty,
        /// <summary>
        /// It would end among them or at a wall.
        /// </summary>
        Shut,
        /// <summary>
        /// A crowd at its end.
        /// </summary>
        Crowded,
        /// <summary>
        /// More on it than its momentum carries it through.
        /// </summary>
        Heavy,
        /// <summary>
        /// A mate's body or line on it: its pass, or the mate's.
        /// </summary>
        Mates,
        /// <summary>
        /// Its end is beyond the firm leash.
        /// </summary>
        Far,
        Count,
    }

    /// <summary>
    /// The best line through the hostiles round the way to the threats' middle: the most bodies its momentum carries it through, ending
    /// <see cref="Overshoot"/> past the last of them in open ground with few round its end, short of anything closed; null when none.
    /// </summary>
    static (Vector2 Dir, Vector2 End, int Bodies, float Carry, float Rough)? Line(in TacticContext c)
    {
        var refused = c.State.Notes.Refused;
        Array.Clear(refused);
        var v = c.Vehicle;
        var at = c.At;
        var p = c.Picture;
        var toward = -GroundTactics.Away(c);
        float centre = MathF.Atan2(toward.X, toward.Y), nose = MathF.Atan2(c.Forward.X, c.Forward.Y);
        float half = v.Definition.HalfWidth + GroundHeadings.WayMargin;
        // Half its length taken off every line, as the other looks do, would refuse an ordinary vehicle, whose nose WallGap keeps clear, passes
        // over open ground: these lines reach the window's edge, which ends them as closed ground does.
        float gap = MathF.Max(WallGap, v.Definition.Size.Z / 2 + NoseGap);
        int budget = GroundFeel.BlockBudget;
        var climb = GroundHeadings.Climb(v);
        var lines = GroundHeadings.Lines(c);
        (Vector2 Dir, Vector2 End, int Bodies, float Carry, float Rough)? best = null;
        float bestScore = 0;
        for (int k = 0; k < Lines; k++)
        {
            float heading = centre + (k / (float)(Lines - 1) * 2 - 1) * LineArc;
            var dir = new Vector2(MathF.Sin(heading), MathF.Cos(heading));
            if (GroundFeel.Blocked(c.World, c.State, heading)) continue;

            var (bodies, last) = Along(c, dir, half);
            if (bodies == 0)
            {
                refused[(int)Refusal.Empty]++;
                continue;
            }

            float length = last + Overshoot;
            // A wheeled vehicle's line is one its searches would drive (GroundPaths.Lines: the same map, room and rules), its mates' bodies closed.
            var (free, _, rough) = lines is { } w ? w.Free(at, dir, length + gap)
                : GroundFeel.Probe(c.Map, at, dir, length + gap, v.Walk is null ? v.Definition.HalfWidth : WalkerGround.Feet(v.Definition), ref budget, GroundHeadings.Bank(v), climb);
            if (free < last + Through + gap)
            {
                refused[(int)Refusal.Shut]++;
                continue;
            }

            length = MathF.Min(length, free - gap);
            var end = at + dir * length;
            if (c.Kin is not null && GroundHeadings.Mates(c, dir, length) > 0)
            {
                refused[(int)Refusal.Mates]++;
                continue;
            }

            if (c.Anchored && Vector2.Distance(end, c.Anchor) > CombatLeash.Firm)
            {
                refused[(int)Refusal.Far]++;
                continue;
            }

            if (Round(p, end) > EndMost)
            {
                refused[(int)Refusal.Crowded]++;
                continue;
            }

            float speed = MathF.Min(v.Definition.TopSpeed, GroundFeel.Safe(v, float.MaxValue, rough, pressed: true));
            float carry = Carry(speed);
            if (bodies > carry)
            {
                refused[(int)Refusal.Heavy]++;
                continue;
            }

            float score = bodies / (1 + MathF.Abs(GroundFeel.Angle(heading - nose)));
            if (score <= bestScore) continue;

            (best, bestScore) = ((dir, end, bodies, carry, rough), score);
        }

        return best;
    }
}
