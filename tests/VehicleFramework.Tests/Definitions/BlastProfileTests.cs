using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation.Combat;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Definitions;

/// <summary>
/// A blast's profile over its reach (<see cref="BlastDefinition.Share"/>): whole within its core, never more further out, its edge at the reach and
/// nothing beyond. The stock warhead's damage on a body part through the game's hit
/// pipeline (<see cref="HitResolver.Resolve"/>) against the documented thresholds (the test world has no bodies of the game's races: a human part
/// has 100 health and is destroyed past -100, a vital one killing): in its core it destroys a bare part at toughness 50 whatever the roll and
/// not one under high-grade heavy plate even at toughness 0; in its middle it takes most of a part, at its edge under half.
/// </summary>
public class BlastProfileTests
{
    /// <summary>
    /// A human body part's health, and the damage past which a part is destroyed (its health to 0, then as much below).
    /// </summary>
    const float PartHealth = 100, Destroys = 2 * PartHealth;

    static readonly BlastDefinition Warhead = ShellDefinition.Warhead;

    [Fact]
    public void TheShareIsWholeInTheCoreNeverGrowsWithDistanceAndEndsAtTheReach()
    {
        float reach = Warhead.Reach;
        float last = 1;
        for (float d = 0; d <= reach * 1.2f; d += reach / 100)
        {
            float share = Warhead.Share(d);
            Assert.True(share <= last, $"{share} at {d} is over {last}");
            if (d <= reach * Warhead.Core) Assert.Equal(1, share);
            last = share;
        }

        Assert.InRange(Warhead.Share(reach * 0.999f), Warhead.Edge, Warhead.Edge + 0.01f);
        Assert.Equal(0, Warhead.Share(reach));
    }

    /// <summary>
    /// What a part takes of the warhead at <paramref name="share"/> through <paramref name="armour"/> at <paramref name="toughness"/>, its rolls at
    /// <paramref name="roll"/>.
    /// </summary>
    static float Taken(float share, ArmourEffect armour, float toughness, float roll)
    {
        var raw = VehicleBlasts.Damage(Warhead, share, roll, roll);
        var hit = HitResolver.Resolve(new DamagePacket(raw.Cut, raw.Blunt, 0, 0, 1, 0), armour, toughness, 1, CombatConstants.BaseGame);
        return hit.Cut + hit.Blunt;
    }

    /// <summary>
    /// The best plate there is: heavy, of the highest grade.
    /// </summary>
    static ArmourEffect Plate()
    {
        var (_, high) = ArmourPiece.MaterialRange(ArmourType.MetalPlate);
        var (cut, blunt) = ArmourPiece.ClassFactors(ArmourClass.Heavy);
        return new ArmourEffect(high.Cut * cut, high.Blunt * blunt, high.Pierce, 0);
    }

    [Fact]
    public void TheCoreDestroysABarePartButNotOneUnderGoodPlate()
    {
        Assert.True(Taken(1, ArmourEffect.None, 50, 0) > Destroys);
        Assert.True(Taken(1, Plate(), 0, 1) < Destroys);
    }

    [Fact]
    public void TheMiddleDownsAndTheEdgeHurtsLightly()
    {
        float middle = Warhead.Share(Warhead.Reach * 2 / 3), edge = Warhead.Share(Warhead.Reach * 0.99f);

        Assert.InRange(Taken(middle, ArmourEffect.None, 50, 0.5f), PartHealth * 0.8f, Destroys);
        Assert.True(Taken(edge, ArmourEffect.None, 50, 1) < PartHealth / 2);
        // Everybody it reaches goes down, the edge included.
        Assert.True(edge >= Warhead.KnockOutShare);
    }
}
