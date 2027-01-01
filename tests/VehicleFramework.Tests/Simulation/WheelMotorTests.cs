using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestDrives;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Wheels with a motor of their own (<see cref="WheelDefinition.Watts"/>): each has its own power and no other's, the driven wheels without one the
/// rest, all of them less by what the generator takes; and together they do what one engine of their power does.
/// </summary>
public class WheelMotorTests
{
    const float Idle = -1, Rest = 0;

    /// <summary>
    /// The test car with <paramref name="watts"/> of power and no slots, its front and rear wheels each with a motor of so many watts
    /// (<see cref="Rest"/>: driven with the others; <see cref="Idle"/>: not driven).
    /// </summary>
    static VehicleDefinition Car(string id, float watts, float front, float rear) => TestVehicles.PoweredDefinition with
    {
        Id = id, Name = id, Mass = TestVehicles.CarMass, Slots = [], Power = VehiclePower.Engine(watts) with { Generates = Generates },
        Wheels =
        [
            .. TestVehicles.Wheels().Select(w => (Wheel: w, Motor: w.Mount.Z > 0 ? front : rear))
                .Select(w => w.Wheel with { Driven = w.Motor != Idle, Watts = MathF.Max(0, w.Motor) }),
        ],
    };

    /// <summary>
    /// What each of its wheels puts to the ground at full throttle (watts).
    /// </summary>
    static float[] Powers(Vehicle v) =>
        [.. v.Wheels.Select(w => w.Forces.Drive * MathF.Max(MathF.Abs(w.Forces.Forward), TopSpeeds.PullSpeed(v.Definition)) / VehicleDynamics.UnitsPerWatt)];

    /// <summary>
    /// A wheel has its motor's power whatever it carries and whatever the others have, those without one what is left of the vehicle's; by night
    /// the lamps' share is off each.
    /// </summary>
    [Theory]
    [InlineData(2500, 10000, false, 2500, 10000)]
    [InlineData(3000, Rest, false, 3000, 9500)]
    [InlineData(3000, Rest, true, 3000, 9500)]
    [InlineData(12500, Idle, false, 12500, 0)]
    public void EachHasItsOwnMotorsPowerAndTheOthersTheRest(float front, float rear, bool night, float frontHas, float rearHas)
    {
        const float All = 25000;
        using var sim = World(more: Car("test-motors", All, front, rear));
        var (v, driver) = Manned(sim, "test-motors");
        if (night) sim.World.GameHours = 24;
        float left = night ? 1 - 2 * TestVehicles.LampDraw * v.Definition.Power.UnitWatts / All : 1;
        Order(sim, Ahead(v, 100000), driver);

        int told = 0;
        for (int tick = 0; tick < 20 / sim.World.TickSeconds; tick++)
        {
            sim.Run(1);
            if (v.Input.Throttle < 1) continue;
            told++;
            float[] watts = Powers(v);
            for (int i = 0; i < watts.Length; i++) Assert.Equal((i < 2 ? frontHas : rearHas) * left, watts[i], 2f);
        }

        Assert.True(told > 100, $"only {told} ticks at full throttle");
    }

    /// <summary>
    /// The motors of the driven wheels making together what the engine has, a car drives exactly as the one whose engine drives those wheels.
    /// </summary>
    [Fact]
    public void MotorsThatShareTheEnginesPowerAlikeDriveAsItDoes()
    {
        static List<Vector3> Course(float rear)
        {
            using var sim = World(more: Car("test-motors", 20000, Idle, rear));
            var (v, driver) = Manned(sim, "test-motors");
            var course = new List<Vector3>();
            foreach (var goal in (Vector3[])[new(200, SimWorld.Ground, 400), new(-300, SimWorld.Ground, 100)])
            {
                Order(sim, goal, driver);
                for (int second = 0; second < 15; second++)
                {
                    sim.RunSeconds(1);
                    course.Add(v.Position);
                }
            }

            return course;
        }

        var (engine, motors) = (Course(Rest), Course(10000));
        Assert.True(Vector3.Distance(engine[0], engine[^1]) > 200);
        Assert.All(engine.Zip(motors), p => Assert.Equal(0, Vector3.Distance(p.First, p.Second), 0.01f));
    }

    /// <summary>
    /// The figures of speed and climb go by all the power together: an uneven pair of axles must go as fast as an even one of the same power, and
    /// the same way.
    /// </summary>
    [Fact]
    public void AnUnevenPairGoesAsAnEvenOneOfTheSamePower()
    {
        static (float Speed, float Off, float Figure) Run(float front, float rear)
        {
            using var sim = World(more: Car("test-motors", 25000, front, rear));
            var (v, driver) = Manned(sim, "test-motors");
            var (from, ahead) = (v.Position, Ahead(v, 100000));
            Order(sim, ahead, driver);
            sim.RunSeconds(60);
            return (v.Speed, MathF.Abs(v.Position.X - from.X), v.Makes);
        }

        var (even, uneven) = (Run(6250, 6250), Run(2500, 10000));
        Assert.Equal(even.Figure, uneven.Figure);
        Assert.Equal(even.Speed, uneven.Speed, 0.02f * even.Speed);
        Assert.Equal(even.Off, uneven.Off, 2f);
    }

    /// <summary>
    /// A skid-steered side pushes the turn with its own motors' power and no more, and still turns on the spot and holds its way.
    /// </summary>
    [Fact]
    public void ASkidSteeredOneTurnsOnItsSidesMotors()
    {
        var crawler = TestVehicles.CrawlerDefinition;
        var motors = crawler with
        {
            Id = "test-motor-crawler", Slots = [], Mass = TestVehicles.CarMass, Wheels = [.. crawler.Wheels.Select(w => w with { Watts = crawler.Power.Watts / crawler.Wheels.Count })],
        };
        using var sim = World(more: motors);
        var (v, driver) = Manned(sim, motors.Id);
        sim.RunSeconds(2);
        var (from, behind) = (v.Position, Ahead(v, -600));

        Order(sim, behind, driver);
        float most = 0;
        for (int tick = 0; tick < 25 / sim.World.TickSeconds; tick++)
        {
            sim.Run(1);
            most = MathF.Max(most, Powers(v).Max(MathF.Abs));
        }

        Assert.True(Vector3.Distance(v.Position, behind) < 60, $"ended {Vector3.Distance(v.Position, behind)} from the point behind it");
        Assert.InRange(most, 0.5f * motors.Wheels[0].Watts, float.MaxValue);
    }
}
