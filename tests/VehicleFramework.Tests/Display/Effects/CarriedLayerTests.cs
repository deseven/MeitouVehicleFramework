using System.Numerics;
using VehicleFramework.Display;
using Act = VehicleFramework.Display.CarriedLayer.Act;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// What a layer of thrown water does when it stops throwing (<see cref="CarriedLayer"/>): carried on with the bow until its particles are
/// gone, never ended while they live, nor restarted by a change of tint.
/// </summary>
public class CarriedLayerTests
{
    const float Frame = 1f / 60;
    static readonly Vector3 Day = Vector3.One, Dusk = new(0.8f, 0.8f, 0.9f);
    readonly List<(int Generation, Act Act, Vector3 Tint)> _acts = [];

    [Fact]
    public void ALayerThatStopsThrowingIsCarriedWithTheBowUntilItsParticlesAreGone()
    {
        var slot = new CarriedLayer();
        slot.Step(true, Day, Frame, _acts);
        Assert.Equal([(0, Act.Throw, Day)], _acts);

        float carried = 0;
        for (int i = 0; i < 600 && !slot.Idle; i++)
        {
            slot.Step(false, Day, Frame, _acts);
            var (generation, act, tint) = Assert.Single(_acts);
            Assert.Equal((0, Day), (generation, tint));
            if (act == Act.Carry) carried += Frame;
            else Assert.Equal(Act.End, act);
        }

        Assert.True(slot.Idle);
        // The bow systems' particles live up to 1 s: none is left when it ends, and it does not linger much past them.
        Assert.InRange(carried, 1.05f, 1.5f);
    }

    [Fact]
    public void ANewTintStartsBesideTheOldOneWhichIsCarriedInItsOwn()
    {
        var slot = new CarriedLayer();
        slot.Step(true, Day, Frame, _acts);
        slot.Step(true, Dusk, Frame, _acts);
        Assert.Contains((1, Act.Throw, Dusk), _acts);
        Assert.Contains((0, Act.Carry, Day), _acts);
        Assert.DoesNotContain(_acts, a => a.Act == Act.End);

        bool ended = false;
        for (int i = 0; i < 120; i++)
        {
            slot.Step(true, Dusk, Frame, _acts);
            Assert.Contains((1, Act.Throw, Dusk), _acts);
            ended |= _acts.Contains((0, Act.End, Day));
        }
        Assert.True(ended);
        Assert.False(slot.Idle);
    }

    [Fact]
    public void APausedGameCarriesWithoutEnding()
    {
        var slot = new CarriedLayer();
        slot.Step(true, Day, Frame, _acts);
        for (int i = 0; i < 1000; i++) slot.Step(false, Day, 0, _acts);
        Assert.Equal([(0, Act.Carry, Day)], _acts);
    }
}
