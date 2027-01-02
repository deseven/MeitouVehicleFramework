using System.Runtime.CompilerServices;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The ground a walker's plans take and how fast its driver goes over it, by the rules its legs obey: under its stance no steeper than a share of
/// what its feet hold on that type of ground and its weight stays between them on (<see cref="WalkerDynamics.Hold"/>,
/// <see cref="WalkerDynamics.Steepest"/>), nowhere steeper than all of it, and nothing standing there higher than the same share of what its legs
/// fold to (<see cref="WalkerDynamics.StepUp"/>). Its feet hold the same whichever way it goes, so what is past that is closed uphill, down and
/// along alike; and the nearer to it the ground comes, the more it costs and the slower it is taken, most by one that balances over its feet.
/// </summary>
internal sealed class WalkerFooting : IEquatable<WalkerFooting>
{
    /// <summary>
    /// The share of what its feet hold and its legs step up that a plan counts on, for one that balances over its feet and one that stands by
    /// itself (<see cref="WalkerStance.Stands"/>). The rest is for bumps, for the ground's type changing under it and for its way through a turn:
    /// with a tenth more of it, each fell every few dozen kilometres of steep ground.
    /// </summary>
    const float BalancingShare = 0.66f, StandingShare = 0.72f;
    /// <summary>
    /// How much of the most it takes costs no more than level ground and slows it no more, and what the most costs, for one that balances and one
    /// that stands.
    /// </summary>
    const float Free = 0.3f, BalancingCost = 6, StandingCost = 2.5f;
    /// <summary>
    /// From how much of the most on it only walks, and how fast it goes over the most (a share of its walk): at a run a foot that finds no hold
    /// has no time for another.
    /// </summary>
    const float Walks = 0.6f, Slowest = 0.6f;
    /// <summary>
    /// How fast it goes over closed ground it stands on (a share of its walk).
    /// </summary>
    const float Crawl = 0.3f;
    /// <summary>
    /// What the slopes are rounded down to (rise over run: few maps, <see cref="GroundMap.Reach"/>).
    /// </summary>
    const float Round = 0.01f;

    readonly float[] _steepest, _holds;
    readonly float _dear;

    WalkerFooting(float[] steepest, float[] holds, float step, int span, float wide, float dear, float walk) =>
        (_steepest, _holds, Step, Span, Wide, _dear, Walk) = (steepest, holds, step, span, wide, dear, walk);

    /// <summary>
    /// The highest thing standing on the ground it steps on or over (units).
    /// </summary>
    public float Step { get; }

    /// <summary>
    /// The half span its ground's slope is measured over (cells of <see cref="GroundMap"/>): a step ahead of it and behind, no less than its feet
    /// stand apart. Over less every bump is a slope; over more a steep bank it can't stand on is none.
    /// </summary>
    public int Span { get; }

    /// <summary>
    /// How far beside its way what stands there costs it (units): to its soles' outer edges, for one that balances over its feet, which a stone
    /// under one of them throws at a run; 0 for one that stands by itself.
    /// </summary>
    public float Wide { get; }

    /// <summary>
    /// The fastest it walks (units per second).
    /// </summary>
    public float Walk { get; }

    /// <summary>
    /// The steepest ground of <paramref name="type"/> its plans take (rise over run).
    /// </summary>
    public float this[GroundType type] => _steepest[Index(type)];

    /// <summary>
    /// The steepest ground of <paramref name="type"/> it stands on (rise over run).
    /// </summary>
    public float Holds(GroundType type) => _holds[Index(type)];

    static int Index(GroundType type) => (int)type < GroundResponse.Count ? (int)type : (int)GroundType.Dirt;

    /// <summary>
    /// What <paramref name="d"/> takes, worked out once for a definition.
    /// </summary>
    public static WalkerFooting Of(VehicleDefinition d) => s_known.GetValue(d, Make);

    static readonly ConditionalWeakTable<VehicleDefinition, WalkerFooting> s_known = [];

    static WalkerFooting Make(VehicleDefinition d)
    {
        var walker = d.Walker!;
        bool stands = WalkerStance.Stands(walker);
        float share = stands ? StandingShare : BalancingShare, steepest = WalkerDynamics.Steepest(d);
        float[] limits = new float[GroundResponse.Count], holds = new float[GroundResponse.Count];
        for (int type = 0; type < limits.Length; type++)
        {
            float hold = MathF.Min(WalkerDynamics.Hold(d, (GroundType)type), steepest);
            holds[type] = Down(hold);
            limits[type] = Down(MathF.Min(share * hold, ClimbLimits.Pushes(d, d.DesignMass, (GroundType)type)));
        }

        float far = 0, wide = 0;
        foreach (var leg in walker.Legs)
        {
            float beside = MathF.Abs(leg.Hip.X) + MathF.Abs(leg.Splay.X);
            far = MathF.Max(far, MathF.Max(walker.Stride(leg), MathF.Max(beside, MathF.Abs(leg.Hip.Z) + MathF.Abs(leg.Splay.Y))));
            wide = MathF.Max(wide, beside + leg.Sole.X / 2);
        }

        return new WalkerFooting(limits, holds, MathF.Floor(share * WalkerDynamics.StepUp(walker)), Math.Max(1, (int)MathF.Ceiling(far / GroundMap.Cell)),
            stands ? 0 : wide, stands ? StandingCost : BalancingCost, walker.RunStart);
    }

    static float Down(float slope) => MathF.Max(1, MathF.Floor(slope / Round)) * Round;

    /// <summary>
    /// What both take.
    /// </summary>
    public WalkerFooting With(WalkerFooting other) =>
        new([.. _steepest.Zip(other._steepest, MathF.Min)], [.. _holds.Zip(other._holds, MathF.Min)], MathF.Min(Step, other.Step), Math.Max(Span, other.Span),
            MathF.Max(Wide, other.Wide), MathF.Max(_dear, other._dear), MathF.Min(Walk, other.Walk));

    /// <summary>
    /// What ground costs that takes <paramref name="share"/> of the most it takes (0: level, 1: the most; 1: what level ground costs).
    /// </summary>
    public float Cost(float share) => share <= Free ? 1 : 1 + (_dear - 1) * (MathF.Min(share, 1) - Free) / (1 - Free);

    /// <summary>
    /// How much of the most it takes ground of <paramref name="cost"/> takes (<see cref="Cost"/>; at least <see cref="Free"/>, at most 1).
    /// </summary>
    public float Share(float cost) => Math.Clamp(Free + (1 - Free) * (cost - 1) / (_dear - 1), Free, 1);

    /// <summary>
    /// How fast one with the top speed <paramref name="top"/> goes over ground that takes <paramref name="share"/> of the most it takes (over 1:
    /// closed ground it stands on).
    /// </summary>
    public float Pace(float top, float share)
    {
        float walk = MathF.Min(top, Walk);
        if (share > 1) return walk * Crawl;

        return share < Walks ? float.Lerp(top, walk, Math.Clamp((share - Free) / (Walks - Free), 0, 1)) : float.Lerp(walk, walk * Slowest, (share - Walks) / (1 - Walks));
    }

    /// <summary>
    /// The limits by <see cref="GroundType"/> (rise over run), for a search that goes by them alone (<see cref="ClimbLimits"/>).
    /// </summary>
    public float[] Limits() => [.. _steepest];

    public bool Equals(WalkerFooting? other) => ReferenceEquals(this, other)
        || other is not null && Step == other.Step && Span == other.Span && Wide == other.Wide && _dear == other._dear && Walk == other.Walk
        && _steepest.AsSpan().SequenceEqual(other._steepest) && _holds.AsSpan().SequenceEqual(other._holds);

    public override bool Equals(object? obj) => Equals(obj as WalkerFooting);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (float limit in _steepest) hash.Add(limit);
        foreach (float hold in _holds) hash.Add(hold);
        hash.Add(Step);
        hash.Add(Span);
        hash.Add(Wide);
        hash.Add(_dear);
        hash.Add(Walk);
        return hash.ToHashCode();
    }
}
