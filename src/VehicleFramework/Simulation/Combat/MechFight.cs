using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// <see cref="CombatMode.MechArmed"/>: a walker that fights by its weapons' arcs. Pursued, it runs backward at once (<see cref="CombatIntent.Back"/>),
/// its pursuers in front of it and in its arcs, steering its tail along open ground clear of hostiles and its leash, as long as they come at it;
/// with nobody coming at it, it turns to bring the most of them into its arcs (<see cref="CombatIntent.Face"/>) and stands while its weapons
/// work (<see cref="CombatIntent.Fire"/>). Each choice is scored by a short prediction of the fight (<see cref="MechForecast"/>). It never backs
/// into anyone; with no way behind it runs forward to open ground (<see cref="CombatIntent.Run"/>), and with no way at all free of hostiles it
/// breaks out by the one with fewest in it (<see cref="CombatIntent.BreakOut"/>). Which of these it does is chosen here (<see cref="Plan"/>), with
/// the standing fight; how it backs and how it goes forward are in files of their own.
/// </summary>
internal static partial class MechFight
{
    /// <summary>
    /// The facings looked at (a full turn), and the run headings.
    /// </summary>
    const int Facings = 24, Headings = 16;
    /// <summary>
    /// How near its facing its nose must be to stand and fire (radians), how much better another facing must score to be turned to (an
    /// arm's swing is no reason to turn the body), and the run heading's and the tail's hold (seconds) and margin.
    /// </summary>
    const float Faced = 0.3f, FaceSwitch = 0.5f, RunHold = 2, RunSwitch = 0.5f;
    /// <summary>
    /// How long it stays pursued with no pursuer seen (seconds), and how much further off it takes them for pursuers the more health it lost
    /// (at none left, by this share).
    /// </summary>
    const float QuietSeconds = 3, HealthMargin = 0.5f;
    /// <summary>
    /// The weights a run heading's ground and place add: open way (share of the probe), rough ground, a short way, keeping its group's
    /// mates' ways clear.
    /// </summary>
    const float OpenWeight = 1, RoughWeight = 0.3f, ShortWeight = 10, MateWeight = 1.5f;

    public static CombatPlan Plan(in TacticContext c)
    {
        var state = c.State;
        var v = c.Vehicle;
        var walker = v.Definition.Walker!;
        Span<FireArc> arcs = stackalloc FireArc[MechSight.MostArcs];
        arcs = arcs[..MechSight.Arcs(c.World, v, arcs)];
        var hostiles = c.Picture.Hostiles.AsSpan(0, c.Picture.Count);
        float nose = MathF.Atan2(c.Forward.X, c.Forward.Y);
        if (hostiles.Length == 0)
        {
            // Those it outran, past its picture: it faces them and waits (VehicleCombat.WalkerWatch).
            var to = c.Picture.WatchCentre - c.At;
            return c.Picture.Watched + c.Picture.Others > 0 && to.LengthSquared() > 1 ? Face(c, nose, MathF.Atan2(to.X, to.Y)) : new CombatPlan(c.At, 0, false, CombatIntent.Fire);
        }

        var m = new MechForecast.Mover(MathF.Min(walker.TurnRate, walker.TurnIn(walker.QuickStance)), MathF.Max(walker.Acceleration, 1), v.Speed);
        float pace = MechForecast.Pace(hostiles);
        state.Notes.Pace = pace;
        if (Pursued(c, hostiles))
        {
            Smooth(c, hostiles);
            // A break-out is held while its heading is: let go the moment a way back opened between two looks, it went back and forth
            // between backing and breaking out among them.
            if (state.Phase == CombatIntent.BreakOut && c.World.Tick < state.HoldUntil) return BreakOut(c, hostiles);

            // Too slow to open the gap, it walks over those at its feet rather than backing into them.
            float nearest = MechSight.Chase(hostiles, c.At, Vector2.Zero).Gap;
            if (CloseQuarters(Outruns(VehicleDriver.Backing(v.Definition), state.Closing), nearest, state.Phase == CombatIntent.Trample))
            {
                Enter(c, CombatIntent.Trample);
                return Trample(c, hostiles);
            }

            // With its pursuers still far it backs only onto open ground: into a pocket it went on backing until they closed round it there.
            float gap = MechSight.Pursuit(hostiles, c.At, PursuitReach(c)).Gap;
            bool far = gap > PursuerFar;
            if (Retreat(c, arcs, hostiles, nose, m, pace, gap) is { } backing)
            {
                Enter(c, CombatIntent.Back);
                return backing;
            }

            if (far)
            {
                if (Open(c, hostiles) is { } open)
                {
                    if (CombatTrace.On && c.State.Phase != CombatIntent.Run) CombatTrace.State(c.World, c.Vehicle, "ai-open", $"gap={gap / 10:0}");
                    Enter(c, CombatIntent.Run);
                    return open;
                }

                var (stand, _) = Facing(c, arcs, hostiles, nose, m, pace);
                return Face(c, nose, stand);
            }

            Enter(c, CombatIntent.Run);
            if (Run(c, arcs, hostiles, nose, m, pace) is { } running) return running;

            Enter(c, CombatIntent.BreakOut);
            return BreakOut(c, hostiles);
        }

        var (facing, _) = Facing(c, arcs, hostiles, nose, m, pace);
        return Face(c, nose, facing);
    }

    /// <summary>
    /// Whether it is pursued: a melee hostile comes at it (<see cref="MechSight.Pursuit"/>, from further off the more health it lost, and
    /// once pursued from further still, <see cref="PursuitKeep"/>), or did within the last <see cref="QuietSeconds"/>.
    /// </summary>
    static bool Pursued(in TacticContext c, ReadOnlySpan<Hostile> hostiles)
    {
        var state = c.State;
        if (MechSight.Pursuit(hostiles, c.At, KeptReach(c)).Count > 0) (state.Pursued, state.QuietTick) = (true, c.World.Tick);
        else if (state.Pursued && c.World.Tick - state.QuietTick >= c.Ticks(QuietSeconds)) state.Pursued = false;
        return state.Pursued;
    }

    /// <summary>
    /// How long it has had no pursuer before its leash takes it back toward its group (seconds): returning as soon as it was not pursued, it
    /// walked back into the pursuit, backed off again, and went to and fro between the two.
    /// </summary>
    const float ReturnQuiet = 8;

    /// <summary>
    /// Whether its leash may take it back toward its group: no pursuer for <see cref="ReturnQuiet"/>.
    /// </summary>
    public static bool Settled(in TacticContext c) => !c.State.Pursued && c.World.Tick - c.State.QuietTick >= c.Ticks(ReturnQuiet);

    static float PursuitReach(in TacticContext c) => MechSight.PursuitReach * (1 + HealthMargin * (1 - CombatChoice.Health(c.Vehicle)));

    /// <summary>
    /// How much further off than its pursuit's reach a pursued walker still counts those coming at it: its guns downed the leading runner
    /// as it closed, the next was just past the reach, and it stopped and backed again with every one.
    /// </summary>
    const float PursuitKeep = 1.35f;

    static float KeptReach(in TacticContext c) => PursuitReach(c) * (c.State.Pursued ? PursuitKeep : 1);

    static void Enter(in TacticContext c, CombatIntent phase)
    {
        if (c.State.Enter(c.World.Tick, phase) && CombatTrace.On) CombatTrace.State(c.World, c.Vehicle, "ai-phase", phase.ToString());
    }

    /// <summary>
    /// The best facing (a heading of its nose, radians) and its score: the most fire over the prediction standing, by
    /// <see cref="MechForecast.FaceScore"/>; its nose now and the facing it held win ties within <see cref="FaceSwitch"/>.
    /// </summary>
    static (float Heading, float Score) Facing(in TacticContext c, ReadOnlySpan<FireArc> arcs, ReadOnlySpan<Hostile> hostiles, float nose, MechForecast.Mover m,
        float pace)
    {
        var state = c.State;
        float held = state.Phase is CombatIntent.Face or CombatIntent.Fire ? MathF.Atan2(state.Hold.X, state.Hold.Y) : nose;
        float bestHeading = held, best = MechForecast.FaceScore(MechForecast.Predict(hostiles, arcs, c.At, nose, m, pace, held, 0)) + FaceSwitch;
        float here = MechForecast.FaceScore(MechForecast.Predict(hostiles, arcs, c.At, nose, m, pace, nose, 0)) + FaceSwitch;
        if (here > best) (bestHeading, best) = (nose, here);
        for (int k = 0; k < Facings; k++)
        {
            float heading = GroundFeel.Angle(k * MathF.Tau / Facings);
            float score = MechForecast.FaceScore(MechForecast.Predict(hostiles, arcs, c.At, nose, m, pace, heading, 0));
            if (score > best) (bestHeading, best) = (heading, score);
        }

        return (bestHeading, best);
    }

    /// <summary>
    /// Standing to its facing: turning on the spot to it, then firing, a creep along its nose (the driver turns only toward a point it goes for).
    /// </summary>
    static CombatPlan Face(in TacticContext c, float nose, float facing)
    {
        var state = c.State;
        var dir = new Vector2(MathF.Sin(facing), MathF.Cos(facing));
        state.Hold = dir;
        bool faced = MathF.Abs(GroundFeel.Angle(facing - nose)) <= Faced;

        Enter(c, faced ? CombatIntent.Fire : CombatIntent.Face);
        return new CombatPlan(c.At + dir * GroundHeadings.ProbeLength, Creep, false, faced ? CombatIntent.Fire : CombatIntent.Face);
    }

    /// <summary>
    /// The speed asked standing to a facing (units a second): the driver turns a walker toward a point asked for under its stuck speed but takes no step.
    /// </summary>
    const float Creep = 1;

    /// <summary>
    /// What its place adds to a heading's score: the leash's pull toward its anchor and its group's mates' ways.
    /// </summary>
    static float Place(in TacticContext c, Vector2 dir)
    {
        float score = CombatLeash.Pull(c, c.At) * Vector2.Dot(dir, c.Toward(c.Anchor));
        if (c.Kin is not null) score -= MateWeight * GroundHeadings.Mates(c, dir, GroundHeadings.ProbeLength);
        return score;
    }

    /// <summary>
    /// The hostiles in the way from <paramref name="at"/> along <paramref name="dir"/> for <paramref name="length"/> (units): within
    /// <paramref name="half"/> of the line (its feet's half width and a margin).
    /// </summary>
    public static int InWay(ReadOnlySpan<Hostile> hostiles, Vector2 at, Vector2 dir, float length, float half)
    {
        int n = 0;
        foreach (var h in hostiles)
        {
            var to = h.At - at;
            float along = Vector2.Dot(to, dir);
            if (along > 0 && along < length && MathF.Abs(to.X * dir.Y - to.Y * dir.X) < half) n++;
        }

        return n;
    }

    /// <summary>
    /// The hostiles in the way from <paramref name="at"/> along <paramref name="dir"/> (within <paramref name="half"/> of the line, up to
    /// <paramref name="length"/>), each weighing from 2 at its body to 1 at the far end.
    /// </summary>
    public static float Crowd(ReadOnlySpan<Hostile> hostiles, Vector2 at, Vector2 dir, float length, float half)
    {
        float crowd = 0;
        foreach (var h in hostiles)
        {
            var to = h.At - at;
            float along = Vector2.Dot(to, dir);
            if (along > 0 && along < length && MathF.Abs(to.X * dir.Y - to.Y * dir.X) < half) crowd += 2 - along / length;
        }

        return crowd;
    }
}
