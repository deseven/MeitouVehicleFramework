using System.Numerics;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What a mod sees of the scene the vehicles collide with (<see cref="VehicleSystem.Raycast"/>), and that it is built where a mod asks for it
/// (<see cref="VehicleSystem.SceneReady"/>).
/// </summary>
public class SceneTests
{
    const float Top = SimWorld.Ground + 100, Merlon = Top + 20;

    /// <summary>
    /// A wall across the way at <paramref name="z"/>, 20 thick and 100 high, with a merlon of 20 on its front half over x from 0 to 30.
    /// </summary>
    static void Wall(SimWorld sim, float z)
    {
        sim.Environment.Build(new Vector3(-200, SimWorld.Ground, z), new Vector3(200, Top, z + 20));
        sim.Environment.Build(new Vector3(0, Top, z), new Vector3(30, Merlon, z + 10));
    }

    /// <summary>
    /// The ticks until the scene is there round <paramref name="at"/>.
    /// </summary>
    static int Built(SimWorld sim, Vector3 at, float reach)
    {
        for (int ticks = 1; ticks < 600; ticks++)
        {
            bool ready = false;
            sim.InTick(world => ready = sim.Vehicles.SceneReady(world, at, reach));
            if (ready) return ticks;
        }

        throw new InvalidOperationException($"nothing built round {at}");
    }

    static Vector3 At(float x, float y, float z) => new(x, SimWorld.Ground + y, z);

    [Fact]
    public void ARayMeetsTheWallItsBattlementsAndTheGroundWhereTheyAre()
    {
        using var sim = new SimWorld();
        sim.Spawn(TestVehicles.Car);
        Wall(sim, 2000);
        Assert.Null(sim.Vehicles.Raycast(At(-50, 50, 1900), Vector3.UnitZ, 500));

        Built(sim, At(0, 0, 2000), 120);
        var face = sim.Vehicles.Raycast(At(-50, 50, 1900), new Vector3(0, 0, 7), 500)!.Value;
        Assert.Equal(100, face.Distance, 1);
        Assert.True(Vector3.Distance(At(-50, 50, 2000), face.Point) < 0.1f && Vector3.Distance(-Vector3.UnitZ, face.Normal) < 1e-3f, $"{face}");
        Assert.True(face is { Building: true, Vehicle.IsNone: true });
        Assert.Null(sim.Vehicles.Raycast(At(-50, 50, 1900), Vector3.UnitZ, 99));

        SceneHit Down(float x, float z) => sim.Vehicles.Raycast(At(x, 500, z), -Vector3.UnitY, 1000)!.Value;
        Assert.Equal(Top, Down(-50, 2005).Point.Y, 1);
        Assert.Equal(Merlon, Down(15, 2005).Point.Y, 1);
        Assert.Equal(Top, Down(15, 2015).Point.Y, 1);
        var ground = Down(-50, 1950);
        Assert.Equal(SimWorld.Ground, ground.Point.Y, 1);
        Assert.True(ground is { Building: false, Vehicle.IsNone: true } && ground.Normal.Y > 0.99f, $"{ground}");
    }

    [Fact]
    public void OtherVehiclesAreMetAndTheOneLeftOutIsNot()
    {
        using var sim = new SimWorld();
        var (own, other) = (sim.Spawn(TestVehicles.Car), sim.Spawn(TestVehicles.Car, 0, 200));
        sim.RunSeconds(2);
        var from = sim.Get(own).Position;
        Assert.Equal(other, sim.Vehicles.Raycast(from, Vector3.UnitZ, 500, own)?.Vehicle);
        Assert.Equal(own, sim.Vehicles.Raycast(from - new Vector3(0, 0, 100), Vector3.UnitZ, 500)?.Vehicle);
        Assert.False(sim.Vehicles.Raycast(from, Vector3.UnitZ, 500, own)!.Value.Building);
    }

    /// <summary>
    /// What is asked for is built a little a tick, two mods' looks within the one budget, and a wall put up or changed since is seen at the next look.
    /// </summary>
    [Fact]
    public void TheSceneIsBuiltALittleATickForAllWhoAskAndKeepsUpWithTheWorld()
    {
        const float Reach = 200;
        int Ticks(params Vector3[] places)
        {
            using var sim = new SimWorld();
            sim.Spawn(TestVehicles.Car);
            sim.RunSeconds(1);
            var ready = new bool[places.Length];
            int ticks = 0;
            for (; !ready.All(r => r) && ticks < 1000; ticks++)
                sim.InTick(world =>
                {
                    for (int i = 0; i < places.Length; i++) ready[i] = sim.Vehicles.SceneReady(world, places[i], Reach);
                });
            return ticks;
        }

        int one = Ticks(At(0, 0, 3000)), two = Ticks(At(0, 0, 3000), At(3000, 0, 0));
        Assert.True(one > 5, $"built in {one} ticks: a hitch");
        Assert.InRange(two, 2 * one - 1, 2 * one + 1);

        using var sim = new SimWorld();
        sim.Spawn(TestVehicles.Car);
        Built(sim, At(0, 0, 2000), 60);
        Assert.Null(sim.Vehicles.Raycast(At(-50, 50, 1950), Vector3.UnitZ, 100));
        Wall(sim, 2000);
        Built(sim, At(0, 0, 2000), 60);
        Assert.True(sim.Vehicles.Raycast(At(-50, 50, 1950), Vector3.UnitZ, 100) is { Building: true });
    }

    [Fact]
    public void WithoutAVehicleOrWithBadNumbersThereIsNothing()
    {
        using var sim = new SimWorld();
        bool ready = true;
        sim.InTick(world => ready = sim.Vehicles.SceneReady(world, At(0, 0, 0), 50));
        Assert.False(ready);
        Assert.Null(sim.Vehicles.Raycast(At(0, 50, 0), -Vector3.UnitY, 100));

        sim.Spawn(TestVehicles.Car, 300);
        Built(sim, At(0, 0, 0), 50);
        Assert.NotNull(sim.Vehicles.Raycast(At(0, 50, 0), -Vector3.UnitY, 100));
        Assert.Null(sim.Vehicles.Raycast(At(0, 50, 0), Vector3.Zero, 100));
        Assert.Null(sim.Vehicles.Raycast(At(0, 50, 0), new Vector3(float.NaN, 0, 0), 100));
        Assert.Null(sim.Vehicles.Raycast(At(0, float.PositiveInfinity, 0), -Vector3.UnitY, 100));
        Assert.Null(sim.Vehicles.Raycast(At(0, 50, 0), -Vector3.UnitY, float.NaN));
        Assert.False(sim.Vehicles.SceneReady(sim.World, new Vector3(float.PositiveInfinity, 0, 0), 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.Vehicles.SceneReady(sim.World, At(0, 0, 0), VehicleSystem.SceneReach + 1));
    }
}
