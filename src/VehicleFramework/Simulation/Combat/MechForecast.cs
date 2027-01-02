using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A short prediction of an armed walker's fight (<see cref="Predict"/>), which <see cref="MechFight"/> scores its choices by: the walker turns
/// at its turn rate and speeds up as its legs let it, its pursuers run at it at their pace. It knows nothing of the ground or the group.
/// </summary>
internal static class MechForecast
{
    /// <summary>
    /// How it moves as the prediction has it: its turn rate (radians a second), how fast it speeds up (units a second each second), its speed
    /// now along its nose and the angle off its nose past which it stands to turn (radians: its driver's pivot).
    /// </summary>
    public readonly record struct Mover(float Turn, float Accel, float Speed, float Pivot = 0.5f);

    /// <summary>
    /// What the prediction weighs: the seconds a hostile stands in an arc and reach, the seconds the nearest of them stands in two arcs,
    /// how much melee hostiles outside every arc within <see cref="MechSight.BehindReach"/> weigh (by nearness, a second each), the seconds a
    /// melee hostile is at its body, and the nearest melee hostile's gap at the end (units).
    /// </summary>
    public readonly record struct Outcome(float Fire, float Both, float Rear, float Contact, float EndGap);

    /// <summary>
    /// How far ahead the prediction looks and its step (seconds).
    /// </summary>
    public const float Horizon = 5, Step = 0.5f;
    /// <summary>
    /// A melee hostile's reach past the footprint: at its body (units).
    /// </summary>
    public const float Reach = 25;
    /// <summary>
    /// The least pace its pursuers are taken to run at (units a second: a guard's run), whatever they do this moment.
    /// </summary>
    public const float PaceFloor = 70;

    /// <summary>
    /// The pace its melee pursuers run at (units a second): the third quarter of the speeds of those whose fight is with it, at least
    /// <see cref="PaceFloor"/>.
    /// </summary>
    public static float Pace(ReadOnlySpan<Hostile> hostiles)
    {
        Span<float> speeds = stackalloc float[hostiles.Length];
        int n = 0;
        foreach (var h in hostiles)
            if (!h.Ranged && h.Threatens) speeds[n++] = h.Velocity.Length();

        if (n == 0) return PaceFloor;

        var sorted = speeds[..n];
        sorted.Sort();
        return MathF.Max(PaceFloor, sorted[Math.Min(n - 1, 3 * n / 4)]);
    }

    /// <summary>
    /// The fight as it goes over <see cref="Horizon"/> if the walker at <paramref name="at"/> with its nose at <paramref name="nose"/> turns
    /// to <paramref name="heading"/> and goes along it at <paramref name="speed"/> (units a second; 0: it stands, negative: it backs): it stands
    /// to turn past its pivot, then turns as it goes, speeding up at its rate. Melee hostiles whose fight is with it run at it at
    /// <paramref name="pace"/> or their own speed if faster, up to its body; others keep their way; ranged ones stand.
    /// </summary>
    public static Outcome Predict(ReadOnlySpan<Hostile> hostiles, ReadOnlySpan<FireArc> arcs, Vector2 at, float nose, Mover m, float pace,
        float heading, float speed)
    {
        int n = hostiles.Length;
        Span<Vector2> where = stackalloc Vector2[n];
        Span<float> offset = stackalloc float[n];
        for (int i = 0; i < n; i++)
        {
            where[i] = hostiles[i].At;
            offset[i] = MathF.Max(0, Vector2.Distance(at, hostiles[i].At) - hostiles[i].Gap);
        }

        float fire = 0, both = 0, rear = 0, contact = 0, end = CombatPicture.Radius;
        float now = MathF.Abs(GroundFeel.Angle(heading - nose)) > m.Pivot ? 0 : MathF.Abs(m.Speed) * MathF.Sign(speed);
        var p = at;
        for (float t = Step; t <= Horizon + 1e-3f; t += Step)
        {
            // The walker: turned toward the heading, standing while it is past its pivot, else going and speeding up.
            float off = GroundFeel.Angle(heading - nose);
            nose += Math.Clamp(off, -m.Turn * Step, m.Turn * Step);
            if (MathF.Abs(GroundFeel.Angle(heading - nose)) > m.Pivot) now = 0;
            else now += Math.Clamp(speed - now, -m.Accel * Step, m.Accel * Step);
            p += new Vector2(MathF.Sin(nose), MathF.Cos(nose)) * (now * Step);

            float nearest = CombatPicture.Radius, nearestGap = float.MaxValue;
            int nearestArcs = 0;
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                ref readonly var h = ref hostiles[i];
                var to = p - where[i];
                float distance = to.Length();
                if (!h.Ranged)
                {
                    if (h.Threatens)
                    {
                        float run = MathF.Min(MathF.Max(pace, h.Velocity.Length()) * Step, MathF.Max(0, distance - offset[i] - Reach * 0.5f));
                        if (distance > 1e-3f) where[i] += to / distance * run;
                    }
                    else where[i] += h.Velocity * Step;

                    distance = Vector2.Distance(p, where[i]);
                }

                float gap = MathF.Max(0, distance - offset[i]);
                int covering = MechSight.Covering(arcs, MechSight.Bearing(p, nose, where[i]), distance);
                any |= covering > 0;
                if (h.Ranged) continue;

                if (gap < nearest) nearest = gap;
                if (gap <= Reach) contact += Step;
                if (covering == 0 && gap < MechSight.BehindReach) rear += Step * (1 - gap / MechSight.BehindReach);
                if (covering > 0 && gap < nearestGap) (nearestGap, nearestArcs) = (gap, covering);
            }

            if (any) fire += Step;
            if (nearestArcs > 1) both += Step;
            end = nearest;
        }

        return new Outcome(fire, both, rear, MathF.Min(contact, Horizon), end);
    }

    /// <summary>
    /// The weights of a facing's score: fire, two arms on the nearest, hostiles at its back, at its body.
    /// </summary>
    const float FireWeight = 1, BothWeight = 0.5f, RearWeight = 0.5f, ContactWeight = 2;
    /// <summary>
    /// The weights of a run's score: the gap it ends with (per <see cref="GapUnit"/>, at most <see cref="EndMost"/> of it), fire on the way, the time hostiles stand at its back or
    /// its body.
    /// </summary>
    const float GapWeight = 1, RunFire = 0.3f, RunRear = 0.3f, RunContact = 2;
    public const float GapUnit = 100, EndMost = 4 * CombatPicture.Close;

    /// <summary>
    /// A facing's score (<see cref="Predict"/> standing).
    /// </summary>
    public static float FaceScore(in Outcome o) =>
        FireWeight * o.Fire + BothWeight * o.Both - RearWeight * o.Rear - ContactWeight * o.Contact;

    /// <summary>
    /// A run's score by the fight alone (<see cref="Predict"/> at its speed); the ground, the leash and the mates are added by the planner.
    /// </summary>
    public static float RunScore(in Outcome o) =>
        GapWeight * MathF.Min(o.EndGap, EndMost) / GapUnit + RunFire * o.Fire - RunRear * o.Rear - RunContact * o.Contact;
}
