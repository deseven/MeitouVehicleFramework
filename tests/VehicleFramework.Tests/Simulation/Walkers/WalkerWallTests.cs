using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What stops a walking base driven by hand (240 t and 50 m long, on six legs of 23 m): a wall, which it can back away from again, but no stone that
/// its legs lift it over.
/// </summary>
public class WalkerWallTests
{
    const float Degree = MathF.PI / 180;
    /// <summary>
    /// How far ahead of the base what it meets stands.
    /// </summary>
    const float Ahead = 700;

    internal static VehicleDefinition Base()
    {
        var legs = new LegDefinition[6];
        for (int i = 0; i < 6; i++)
        {
            int side = i < 3 ? -1 : 1, row = i % 3 - 1;
            var splay = row == 0 ? new Vector2(100 * side, 0) : new Vector2(80 * side, 60 * row);
            legs[i] = new LegDefinition(new Vector3(110 * side, -130, 170 * row))
            {
                Thigh = 90, Shin = 140, Ankle = 18, Sole = new Vector2(50, 50), Group = (i + i / 3) % 2, Knee = KneeBend.Outward,
                Splay = splay, Toes = MathF.Atan2(splay.X, splay.Y),
            };
        }

        return TestVehicles.WalkerDefinition with
        {
            Size = new Vector3(256, 300, 508),
            Mass = 240000,
            Health = 1e6f,
            CentreOfMass = new Vector3(0, -75, 0),
            Power = VehiclePower.Engine(12e6f),
            Resistance = 50,
            Braking = 60,
            Walker = new WalkerDefinition
            {
                Legs = legs, Stand = 0.75f, StepHeight = 30, Lean = 0.3f, AnkleTilt = 45 * Degree, Dig = 0.93f, Collapses = true, RunLift = 0.05f, Flight = 0,
            }.Paced(100),
        };
    }

    /// <summary>
    /// The base with its pilot aboard on ground that rises by <paramref name="degrees"/> ahead of it, and <see cref="Ahead"/> of it by a cliff
    /// <paramref name="cliff"/> high or with a stone <paramref name="stone"/> high on it.
    /// </summary>
    static (SimWorld Sim, Vehicle Walker) Ridden(float degrees, float cliff = 0, float stone = 0)
    {
        float grade = MathF.Tan(degrees * Degree), foot = SimWorld.Ground + grade * Ahead;
        var sim = new SimWorld(definitions: new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [TestVehicles.Walker] = Base() },
            shape: (_, z) => grade * z + (z > Ahead ? cliff : 0));
        if (stone > 0) sim.Environment.Build(new Vector3(-60, foot - 50, Ahead), new Vector3(60, foot + stone, Ahead + 40));
        var id = sim.Spawn(TestVehicles.Walker);
        Assert.True(sim.Seat(id, sim.AddCharacter(-200, 0)));
        sim.RunSeconds(3);
        return (sim, sim.Get(id));
    }

    /// <summary>
    /// Holds the button for <paramref name="seconds"/> with the point ahead of it or behind it.
    /// </summary>
    static void Hold(SimWorld sim, Vehicle walker, float seconds, bool behind = false)
    {
        for (int tick = 0; tick < seconds / sim.World.TickSeconds; tick++)
        {
            SteeredByHand.Hold(sim, walker, behind ? 180 : 0);
            Assert.False(walker.Walk!.Toppling || walker.Walk.Fallen, $"it fell at {walker.Position}");
        }
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(20f)]
    public void ItStopsBeforeAWallAndBacksAwayFromIt(float degrees)
    {
        var (sim, walker) = Ridden(degrees, cliff: 300);
        using var _ = sim;
        Hold(sim, walker, 25);
        float stood = walker.Position.Z;
        Assert.InRange(stood, 50, Ahead - walker.Definition.Size.Z / 2);
        Assert.True(MathF.Abs(walker.Speed) < 5, $"it still goes {walker.Speed}");

        Hold(sim, walker, 15, behind: true);

        Assert.True(walker.Position.Z < stood - 200, $"it only got from {stood} to {walker.Position.Z}");
    }

    [Fact]
    public void AStoneOnASlopeThatItsLegsLiftItOverDoesNotStopIt()
    {
        var (sim, walker) = Ridden(25, stone: 30);
        using var _ = sim;
        Hold(sim, walker, 25);
        Assert.True(walker.Position.Z > Ahead + walker.Definition.Size.Z, $"it stopped at {walker.Position.Z}");
    }
}
