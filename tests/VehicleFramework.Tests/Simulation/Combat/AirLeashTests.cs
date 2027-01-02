using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The air combat modes' soft leash (<see cref="AirTactics.Follow"/>): the middle an orbit goes round follows what it wants freely within
/// <see cref="AirTactics.LeashSoft"/> of its anchor, is drawn back past it, the farther wanted the farther out, and never goes past
/// <see cref="AirTactics.LeashFirm"/>.
/// </summary>
public class AirLeashTests
{
    [Fact]
    public void TheOrbitsMiddleIsFreeWithinTheSoftLeashAndNeverPastTheFirm()
    {
        using var sim = new SimWorld();
        var heli = sim.Get(sim.Spawn(TestVehicles.Heli, 0, 0, 0));
        var state = new CombatState { Home = new Vector3(0, SimWorld.Ground, 0), HasHome = true };
        var c = new TacticContext(sim.World, heli, state, state.Picture, null);

        var near = new Vector2(0.6f * AirTactics.LeashSoft, 0.6f * AirTactics.LeashSoft);
        Assert.Equal(near, AirTactics.Follow(c, near, 130, fresh: true));

        float last = AirTactics.LeashSoft;
        foreach (float times in new[] { 1.1f, 1.5f, 3f, 20f })
        {
            float far = AirTactics.Follow(c, new Vector2(-times * AirTactics.LeashSoft, 0), 130, fresh: true).Length();
            Assert.InRange(far, last, AirTactics.LeashFirm);
            last = far;
        }
    }
}
