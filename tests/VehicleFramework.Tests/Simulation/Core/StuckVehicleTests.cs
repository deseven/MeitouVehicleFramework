using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle that turns out to stand inside a rock (<see cref="VehicleRoom"/>): it is put beside it, not thrown out by the solver.
/// </summary>
public class StuckVehicleTests
{
    const float Half = 30, Height = 25;

    /// <summary>
    /// A rock of two blocks stuck into each other, open under the ground, its side at <see cref="Half"/> on X.
    /// </summary>
    static IEnumerable<Vector3> Rock() => Block(new(-Half, 0, -Half), new(5, Height, Half)).Concat(Block(new(-5, 0, -20), new(Half, Height - 3, 20)));

    /// <summary>
    /// A block standing on the level ground, open below.
    /// </summary>
    internal static IEnumerable<Vector3> Block(Vector3 low, Vector3 high)
    {
        Vector3 At(int x, int y, int z) => new Vector3(x == 0 ? low.X : high.X, y == 0 ? low.Y : high.Y, z == 0 ? low.Z : high.Z) + new Vector3(0, SimWorld.Ground, 0);
        IEnumerable<Vector3> Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d) => [a, b, c, a, c, d];

        return [.. Face(At(0, 1, 0), At(0, 1, 1), At(1, 1, 1), At(1, 1, 0)), .. Face(At(0, 0, 0), At(0, 1, 0), At(1, 1, 0), At(1, 0, 0)),
            .. Face(At(1, 0, 1), At(1, 1, 1), At(0, 1, 1), At(0, 0, 1)), .. Face(At(0, 0, 1), At(0, 1, 1), At(0, 1, 0), At(0, 0, 0)),
            .. Face(At(1, 0, 0), At(1, 1, 0), At(1, 1, 1), At(1, 0, 1))];
    }

    static (Vehicle V, CharacterId Driver) Manned(SimWorld sim, float x)
    {
        var v = sim.Get(sim.Spawn(TestVehicles.Car, x));
        var driver = sim.AddCharacter(x + 40, 0, player: true);
        Assert.True(sim.Seat(v.Id, driver));
        return (v, driver);
    }

    /// <summary>
    /// Runs three seconds in which it must not be thrown about, then has it driven off.
    /// </summary>
    static void ComesFreeCalmly(SimWorld sim, Vehicle v, CharacterId driver)
    {
        for (int i = 0; i < 90; i++)
        {
            sim.Run(1);
            Assert.True(v.Velocity.Length() < 10, $"thrown at {v.Velocity.Length()}");
        }

        Assert.False(VehicleRoom.Stuck(sim.Environment, v.Definition, v.Position, v.Rotation));
        Assert.True(v.Damage == 0 && v.Driver == driver && Vector3.Transform(Vector3.UnitY, v.Rotation).Y > 0.99f);

        var stood = v.Position;
        var goal = stood + 600 * Vector3.Normalize(stood with { Y = 0 });
        for (int i = 0; i < 150; i++)
        {
            sim.Send(tick => new MoveOrder([driver], goal with { Y = SimWorld.Ground }) { Tick = tick });
            sim.Run(1);
        }

        Assert.True(Vector3.Distance(v.Position, stood) > 100, $"went {Vector3.Distance(v.Position, stood)}");
    }

    [Theory]
    [InlineData(Half + 5)]
    [InlineData(Half - 4)]
    [InlineData(0)]
    public void OnePutInARockComesToStandBesideIt(float x)
    {
        using var sim = new SimWorld();
        sim.Environment.Grow(Rock());
        var (v, driver) = Manned(sim, x);
        ComesFreeCalmly(sim, v, driver);
    }

    [Fact]
    public void OneARockComesBackRoundIsPutBesideItToo()
    {
        using var sim = new SimWorld();
        var (v, driver) = Manned(sim, Half);
        sim.RunSeconds(3);
        Assert.True(v.Held);

        sim.Environment.Grow(Rock());
        ComesFreeCalmly(sim, v, driver);
    }

    [Fact]
    public void OneSavedInARockIsPutBesideItAfterTheLoad()
    {
        byte[] save;
        using (var old = new SimWorld())
        {
            old.Spawn(TestVehicles.Car, Half);
            old.RunSeconds(3);
            save = old.Save();
        }

        using var sim = new SimWorld(save: save);
        sim.Environment.Grow(Rock());
        var v = Assert.Single(sim.Vehicles.All);
        Assert.True(v.Held);
        sim.RunSeconds(3);
        Assert.True(v.Damage == 0 && v.Velocity.Length() < 1 && !VehicleRoom.Stuck(sim.Environment, v.Definition, v.Position, v.Rotation));
        Assert.True(v.Position.X > Half + 5 || MathF.Abs(v.Position.Z) > 20);
    }

    [Fact]
    public void OneBesideARockStaysWhereItStands()
    {
        using var sim = new SimWorld();
        sim.Environment.Grow(Rock());
        var v = sim.Get(sim.Spawn(TestVehicles.Car, Half + TestVehicles.All[TestVehicles.Car].HalfWidth + 0.5f));
        var at = v.Position;
        sim.RunSeconds(3);
        Assert.True(Vector3.Distance(at, v.Position) < 2, $"moved {Vector3.Distance(at, v.Position)}");
    }
}
