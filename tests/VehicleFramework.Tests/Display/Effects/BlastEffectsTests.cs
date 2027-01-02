using System.Numerics;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// What mods do at a blast (<see cref="VehicleFrameworkMod.AddBlastEffect"/>).
/// </summary>
public class BlastEffectsTests
{
    static readonly BlastEffect Blast = new(new Vector3(10, 200, 20), Size: 2, Seed: 42, Blast: new BlastDefinition(), First: true);

    static readonly HashSet<Func<BlastEffect, bool>> NoneFailed = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Whether the framework's own particles are left out.
    /// </summary>
    [Fact]
    public void ModsEffectsAllComeAndOneThatSaysSoReplacesTheFrameworks()
    {
        int calls = 0;
        bool Beside(BlastEffect _) => calls++ < 0;
        bool Instead(BlastEffect _) => calls++ >= 0;

        Assert.False(BlastEffects.Notify([], NoneFailed, Blast, _ => { }));
        Assert.False(BlastEffects.Notify([Beside], NoneFailed, Blast, _ => { }));
        Assert.True(BlastEffects.Notify([Instead, Beside], NoneFailed, Blast, _ => { }));
        Assert.Equal(3, calls);
    }

    [Fact]
    public void ThrowingHookIsLoggedOnceAndCalledNoMore()
    {
        int goodCalls = 0, badCalls = 0;
        var logged = new List<string>();
        Func<BlastEffect, bool> bad = _ => { badCalls++; throw new InvalidOperationException("boom"); };
        var hooks = new List<Func<BlastEffect, bool>> { bad, _ => { goodCalls++; return true; } };
        var failed = new HashSet<Func<BlastEffect, bool>>(ReferenceEqualityComparer.Instance);

        Assert.True(BlastEffects.Notify(hooks, failed, Blast, logged.Add));
        Assert.True(BlastEffects.Notify(hooks, failed, Blast, logged.Add));
        Assert.Equal(2, goodCalls);
        Assert.Equal(1, badCalls);
        Assert.Single(logged);
    }
}
