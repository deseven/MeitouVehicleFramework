using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What the run of a walker whose legs carry it (<see cref="WalkerDynamics.Run"/>) is at a speed, on a grade and under a pull: how much of a run it is (0: as its walk hands
/// over, 1: fully); how long a foot stands, how long of that it carries the body and how long no foot does (seconds); how far ahead of its hip a foot comes down and how
/// far behind it leaves, and how high the hips go over the ankle that stands (units).
/// <para>
/// Its figures are for legs of <see cref="Legs"/>. On others it runs alike, as walkers of every size do (<see cref="WalkerDefinition.Natural"/>): lengths go by the legs'
/// (<paramref name="Size"/>), times and speeds by the root of that (<paramref name="Slow"/>).
/// </para>
/// </summary>
internal readonly record struct RunGait(float Size, float Slow, float Run, float Stand, float Carry, float Fly, float Ahead, float Behind, float Line)
{
    /// <summary>
    /// The legs its figures are for (units).
    /// </summary>
    const float Legs = 50;
    /// <summary>
    /// Where it takes over from the walk and where it is fully one, in the speeds a walker of its size starts to run at and runs fully at (<see cref="WalkerDefinition.RunStart"/>,
    /// <see cref="WalkerDefinition.RunEnd"/>): its walk quickens into a run first.
    /// </summary>
    const float TakesOver = 1.3524f, RunsFully = 1.151f;
    /// <summary>
    /// The seconds no foot stands between two steps running fully (user: longer it seems to float, shorter to glide), unless <see cref="WalkerDefinition.Flight"/> has it less; both
    /// stand as it takes over; a leg stands at most; and a fore foot comes down after the hind one of its side.
    /// </summary>
    const float Air = 0.075f, Both = 0.03f, LongestStand = 0.8f;
    internal const float ForeAfter = 0.06f;
    /// <summary>
    /// How far ahead of its hip a foot comes down and how far behind it leaves (shares of its leg), as it takes over and running fully; how much further ahead and less far behind
    /// the faster it goes (per unit per second: a leg still stretching out as it leaves snapped straight), and on four legs.
    /// </summary>
    const float AheadFrom = 0.36f, AheadTo = 0.335f, BehindFrom = 0.58f, BehindTo = 0.78f, Sooner = 0.0004f, SoonerAhead = 0.7f, BehindLess = 0.08f;
    /// <summary>
    /// How high its hips go over the ankle that stands (shares of its leg), as it takes over and running fully, how much lower on a slope (per unit of grade, up to so steep) and how
    /// low at most.
    /// </summary>
    const float LineFrom = 0.79f, LineTo = 0.855f, HillLower = 0.25f, MostHill = 0.8f, Lowest = 0.74f;
    /// <summary>
    /// How much further behind it pushes and less far ahead it reaches under a pull (a share of its hips' height per g, up to so many g; walking less of it).
    /// </summary>
    const float PullShift = 0.45f, MostPull = 0.4f, WalkShift = 0.4f;
    /// <summary>
    /// The room its hips keep under the height its legs would have them at as they leave (units; on four legs more).
    /// </summary>
    const float Room = 1.5f, RoomFour = 0.4f;
    /// <summary>
    /// How long a leg is as it leaves the ground (a share of its length), how much less the faster it goes (per unit per second), and as it lands or leaves on a slope at most.
    /// </summary>
    const float Straight = 0.985f, Slack = 0.00022f, LandsAt = 0.965f, LeavesAt = 0.975f;
    /// <summary>
    /// The most a heel is lifted to push off (radians); how far it is as the foot leaves near its hip and how much more far behind, from where to over how far (shares of its leg); the
    /// share of the way behind its hip the sole of one on two legs stays flat, and how softly it comes up from there.
    /// </summary>
    internal const float MostHeel = 1.15f, FlatShare = 0.2f;
    const float HeelNear = 0.1f, HeelFar = 0.68f, HeelFrom = 0.38f, HeelOver = 0.36f, HeelSoft = 0.25f;
    /// <summary>
    /// The seconds it looks ahead for ground at most: a foot that meets none within them has none in reach.
    /// </summary>
    internal const float Never = 3;

    /// <summary>
    /// How long a step takes from one touch-down to the next, and how long a foot is in the air.
    /// </summary>
    public float Step => Carry + Fly;
    public float Swing => 2 * Step - Stand;

    public static float SizeOf(WalkerDefinition walker) => walker.Reach(walker.Legs[0]) / Legs;

    /// <summary>
    /// The speed from which it runs so (units per second), and the one from which it runs fully.
    /// </summary>
    public static float From(WalkerDefinition walker) => TakesOver * walker.RunStart;

    public static float Full(WalkerDefinition walker) => RunsFully * walker.RunEnd;

    public static RunGait At(WalkerDefinition walker, float speed, float grade, float pull)
    {
        var leg = walker.Legs[0];
        float size = SizeOf(walker), slow = MathF.Sqrt(size), l = walker.Reach(leg), fast = speed / slow, from = From(walker);
        float t = Math.Clamp((speed - from) / (Full(walker) - from), 0, 1), run = t * t * (3 - 2 * t), four = walker.Legs.Count == 4 ? run : 0;
        float ahead = float.Lerp(AheadFrom, AheadTo + Sooner * fast * SoonerAhead, run) * l, behind = (float.Lerp(BehindFrom, BehindTo - Sooner * fast, run) - BehindLess * four) * l;
        float line = float.Lerp(LineFrom, LineTo, run) * l * (1 - HillLower * MathF.Min(MathF.Abs(grade), MostHill));
        // Braking the other way about.
        float shift = Math.Clamp(pull / VehiclePhysics.Gravity, -MostPull, MostPull) * PullShift * line * float.Lerp(WalkShift, 1, run);
        (ahead, behind) = (MathF.Max(ahead - shift, 0.04f * l), MathF.Max(behind + shift, 0.2f * l));
        // As low as a foot so far behind takes, its heel coming up.
        float low = float.MaxValue, stretch = Stretch(fast);
        foreach (float share in (ReadOnlySpan<float>)[0.6f, 0.7f, 0.8f, 0.9f, 1])
        {
            var (toe, heel) = LegJoints.OnToes(leg, Heel(behind / l) * Raised(share, walker.Legs.Count == 4 ? 0 : FlatShare));
            float off = MathF.Min(MathF.Max(behind * share - toe, 0), 0.8f * l);
            low = MathF.Min(low, heel + MathF.Sqrt(stretch * stretch * l * l - off * off));
        }

        line = MathF.Max(MathF.Min(line, low - Room * size - RoomFour * size * four), Lowest * l);
        // As far as its legs reach along the slope: ahead on a leg nearly stretched, behind on its toes.
        float g = grade, k = 1 + g * g, r = LandsAt * l, root = g * g * line * line - k * (line * line - r * r);
        ahead = MathF.Min(ahead, root <= 0 ? 0.05f * l : MathF.Max(0.05f * l, (g * line + MathF.Sqrt(root)) / k));
        var (back, up) = LegJoints.OnToes(leg, MostHeel);
        float c = line - up + g * back;
        r = LeavesAt * l;
        root = g * g * c * c - k * (c * c - r * r);
        behind = MathF.Min(behind, root <= 0 ? 0.2f * l : MathF.Max(0.2f * l, back + (-g * c + MathF.Sqrt(root)) / k));

        float stand = (ahead + behind) / MathF.Max(speed, 1), longest = LongestStand * slow;
        if (stand > longest) (ahead, behind, stand) = (ahead * longest / stand, behind * longest / stand, longest);
        float fly = float.Lerp(-Both * slow, MathF.Min(Air * slow, walker.Air), run) + (walker.Legs.Count == 4 ? ForeAfter * slow * run : 0);
        return new(size, slow, run, stand, stand + MathF.Min(fly, 0), MathF.Max(fly, 0), ahead, behind, line);
    }

    /// <summary>
    /// How much later than the others of its group the foot of <paramref name="leg"/> comes down (seconds): fore feet after hind ones.
    /// </summary>
    public float After(WalkerDefinition walker, LegDefinition leg) => walker.Legs.Count == 4 && leg.Hip.Z > 0 ? ForeAfter * Slow * Run : 0;

    /// <summary>
    /// How long a leg may be as it leaves the ground at a speed (<paramref name="fast"/>: over <see cref="Slow"/>; a share of its length).
    /// </summary>
    public static float Stretch(float fast) => Straight - Slack * fast;

    /// <summary>
    /// How far a heel is lifted as its foot leaves so far <paramref name="behind"/> its hip (a share of its leg; radians).
    /// </summary>
    public static float Heel(float behind) => HeelNear + HeelFar * Math.Clamp((behind - HeelFrom) / HeelOver, 0, 1);

    /// <summary>
    /// How much of its way up a heel has gone at <paramref name="share"/> of its foot's way behind its hip, <paramref name="flat"/> of which its sole stays flat: evenly.
    /// </summary>
    public static float Raised(float share, float flat)
    {
        float comes = Math.Clamp((share - flat) / (1 - flat), 0, 1);
        return (MathF.Sqrt(comes * comes + HeelSoft * HeelSoft) - HeelSoft) / (MathF.Sqrt(1 + HeelSoft * HeelSoft) - HeelSoft);
    }
}
