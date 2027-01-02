using System.Numerics;
using Meitou.Data.World;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Where a hull is held as it parks (<see cref="HullDynamics"/>' settle, <see cref="HullDynamics.Still"/>): at its draft on still water and
/// level, whatever the sea or a shove left it doing, and never while it still moves. Nothing stops a hull nothing drives
/// (<see cref="HullDynamics.Idle"/>): shoved, it goes on, settled, and is not held, a captain aboard or not.
/// </summary>
public class HullParkTests(ITestOutputHelper output)
{
    /// <summary>
    /// How far over its draft on still water <paramref name="v"/> floats (units).
    /// </summary>
    static float Off(Vehicle v) => v.Position.Y - v.Definition.Size.Y / 2 - (WorldWater.Height - HullDynamics.Draft(v.Definition, v.Definition.Hull!, v.Mass));

    static float Tilt(Vehicle v) => MathF.Acos(Math.Clamp(Vector3.Transform(Vector3.UnitY, v.Rotation).Y, -1, 1)) * 180 / MathF.PI;

    /// <summary>
    /// Calmed under it (its ramp down), a hull the waves left drifting comes to its draft and level while it drifts on (nothing stops its way:
    /// it has nobody aboard), and is held only once it has stopped.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHullCalmedOnASeaSettlesAtItsDraftAndLevelAndIsHeldOnlyOnceStill(bool ship)
    {
        var waves = new HullRide.Waves((8, 700, 0.4f), (5, 400, 1.3f), (3, 200, -0.7f));
        using var sim = HullRide.Sea(ship ? TestHulls.Ship : TestVehicles.BoatDefinition, waves);
        var v = sim.Get(sim.Spawn(TestVehicles.Boat));
        // Calmed at two moments of the swell.
        for (int i = 0; i < 2; i++)
        {
            sim.RunSeconds(20 + 1.3f * i);
            Assert.False(v.Held);
            v.RampDown = true;
            float dt = sim.World.TickSeconds, going = v.GroundSpeed;
            for (float t = 0; t < 30; t += dt)
            {
                sim.Run(1);
                Assert.False(v.Held && going > 1, $"held going {going / 10:0.00} m/s");
                going = v.GroundSpeed;
            }

            output.WriteLine($"{(v.Held ? "held" : "not held")}, going {v.GroundSpeed / 10:0.00} m/s, {Off(v) / 10:0.000} m off its draft, tilted {Tilt(v):0.00} degrees");
            Assert.InRange(Off(v), -0.3f, 0.3f);
            Assert.InRange(Tilt(v), 0, 0.3f);
            v.RampDown = false;
        }
    }

    /// <summary>
    /// Shoved on still water, a hull goes on (nothing brakes it, a captain aboard or not), settled at its draft and level and never held while
    /// it moves.
    /// </summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(90, false)]
    public void AShovedHullGoesOnAndIsNotHeld(float degrees, bool captain)
    {
        using var sim = HullRide.Sea(TestHulls.Ship);
        var id = sim.Spawn(TestVehicles.Boat);
        if (captain) Assert.True(sim.Seat(id, sim.AddCharacter(0, 0)));
        var v = sim.Get(id);
        sim.RunSeconds(10);
        Assert.True(v.Held);
        float a = degrees * MathF.PI / 180;
        var way = Vector3.Normalize(Vector3.Transform(new Vector3(MathF.Sin(a), 0, MathF.Cos(a)), v.Rotation) with { Y = 0 });
        sim.Send(tick => new ShoveVehicle(v.Id, way * 20) { Tick = tick });
        sim.Run(2);
        Assert.False(v.Held);

        for (float t = 0; t < 30; t += sim.World.TickSeconds)
        {
            sim.Run(1);
            Assert.False(v.Held, $"held going {v.GroundSpeed / 10:0.00} m/s");
        }

        output.WriteLine($"{Off(v) / 10:0.000} m off its draft, tilted {Tilt(v):0.00} degrees, going {v.GroundSpeed / 10:0.00} m/s");
        Assert.True(v.GroundSpeed > 1, "it was stopped");
        Assert.InRange(Off(v), -0.3f, 0.3f);
        Assert.InRange(Tilt(v), 0, 0.3f);
    }
}
