using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Walkers sent somewhere by an order: the way is planned by what their feet take (<see cref="WalkerFooting"/>), and their driver goes as fast as the
/// ground on it lets them, all the way to its end.
/// </summary>
public class WalkerDriveTests
{
    const float Degree = MathF.PI / 180;

    /// <summary>
    /// <paramref name="definition"/> on its order from the middle of the world to <paramref name="to"/>, until it is there or <paramref name="seconds"/>
    /// are over; it must not fall. <paramref name="watch"/>: called after every tick.
    /// </summary>
    static Vehicle Sent(VehicleDefinition definition, Vector2 to, float seconds, Func<float, float, float>? shape = null, Action<SimWorld>? build = null, Action<Vehicle>? watch = null)
    {
        using var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [TestVehicles.Walker] = definition }, shape: shape);
        build?.Invoke(sim);
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-30, 0)));
        sim.RunSeconds(2);
        sim.InTick(_ => sim.Vehicles.DriveTo(id, new Vector3(to.X, SimWorld.Ground + (shape?.Invoke(to.X, to.Y) ?? 0), to.Y)));
        var walker = sim.Get(id);
        for (int tick = 0; tick < seconds / sim.World.TickSeconds && walker.Route.Goal is not null; tick++)
        {
            sim.Run(1);
            Assert.False(walker.Walk!.Toppling || walker.Walk.Fallen, $"it fell at {walker.Position}");
            watch?.Invoke(walker);
        }

        Assert.True(walker.Route.Goal is null, $"it only got to {walker.Position}");
        return walker;
    }

    static void AssertThere(Vehicle walker, Vector2 goal)
    {
        float left = Vector2.Distance(new(walker.Position.X, walker.Position.Z), goal);
        Assert.True(left < 60, $"it stopped {left} units short");
    }

    /// <summary>
    /// A slope of 24 degrees up between level ground: near the most two legs are planned over, and next to nothing for six that dig in.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItGoesUpASlopeAsFastAsItsFeetAllowAndAtFullSpeedOnLevelGround(bool six)
    {
        const float foot = 600, crest = 1000;
        var definition = six ? WalkerSlopeTests.SixLegged() : TestVehicles.WalkerDefinition;
        var goal = new Vector2(0, 2500);
        float up = 0, level = 0, walk = WalkerFooting.Of(definition).Walk;

        var walker = Sent(definition, goal, 120, (_, z) => MathF.Tan(24 * Degree) * (Math.Clamp(z, foot, crest) - foot), watch: v =>
        {
            if (v.Position.Z is > foot + 50 and < crest - 50) up = MathF.Max(up, v.GroundSpeed);
            else if (v.Position.Z > crest + 100) level = MathF.Max(level, v.GroundSpeed);
        });

        AssertThere(walker, goal);
        Assert.True(six ? up > 0.8f * level : up < 1.1f * walk && level > 2 * walk, $"{up} up the slope, {level} past it, {walk} at a walk");
    }

    /// <summary>
    /// A goal in a yard open only on its far side: the way passes it and leads on, away from it, before it comes back.
    /// </summary>
    [Fact]
    public void ItsWayPastTheGoalAndBackIsGoneToItsEnd()
    {
        const float yard = 120, back = 500, high = 200;
        var goal = new Vector2(0, 1500);
        void Wall(SimWorld sim, float x0, float z0, float x1, float z1) =>
            sim.Environment.Build(new Vector3(goal.X + x0, SimWorld.Ground - 10, goal.Y + z0), new Vector3(goal.X + x1, SimWorld.Ground + high, goal.Y + z1));

        float past = 0;
        var walker = Sent(TestVehicles.WalkerDefinition, goal, 120, build: sim =>
        {
            Wall(sim, -yard - 10, -yard - 10, yard + 10, -yard);
            Wall(sim, -yard - 10, -yard, -yard, back);
            Wall(sim, yard, -yard, yard + 10, back);
        }, watch: v => past = MathF.Max(past, v.Position.Z));

        Assert.True(past > goal.Y + back, $"it only got to {past}");
        AssertThere(walker, goal);
    }

    /// <summary>
    /// Hills up to 40 degrees steep about 100 m apart, crossed from the middle of the world.
    /// </summary>
    [Theory]
    [InlineData(2, 200)]
    [InlineData(4, 90)]
    [InlineData(6, 90)]
    public void AWayOverSteepHillsIsGoneWithoutAFall(int legs, float heading)
    {
        static float Hills(float x, float z) => 90 * MathF.Cos(x / 200) * MathF.Cos(z / 230) + 35 * MathF.Cos(x / 90 - z / 120);
        var definition = legs switch { 2 => TestVehicles.WalkerDefinition, 4 => WalkerTests.FourLegged(splayed: false), _ => WalkerSlopeTests.SixLegged() };
        var (sin, cos) = MathF.SinCos(heading * Degree);
        var goal = new Vector2(sin, cos) * 2600;

        Sent(definition, goal, 400, Hills);
    }
}
