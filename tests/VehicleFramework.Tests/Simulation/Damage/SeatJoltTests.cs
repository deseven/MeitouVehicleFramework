using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A rider feels the jolt of its own seat's point (<see cref="VehicleCrashes"/>): a body struck at one end swings round a point near its
/// other, so a seat at the struck end is jolted far harder than its centre and one near that point less, and the rider thrown from the end
/// goes on as its seat moved before the blow.
/// </summary>
public class SeatJoltTests(ITestOutputHelper output)
{
    /// <summary>
    /// A long car (6 m) with open seats at its front end and at the point a blow sideways at the front end turns it about (a sixth of its
    /// length behind its middle, for a box: the centre of percussion).
    /// </summary>
    static readonly VehicleDefinition Long = TestVehicles.CarDefinition with
    {
        Size = new Vector3(15, 6, 60),
        Seats =
        [
            new SeatDefinition(new Vector3(-3, -4.5f, -10.6f)) { Name = "Driver", Driver = true, Secured = false },
            new SeatDefinition(new Vector3(3, -4.5f, 27)) { Name = "Front", Secured = false },
        ],
    };

    [Fact]
    public void ACarSlidingSidewaysIntoAWallByItsFrontEndWhipsTheSeatThereAndHardlyTheOneAtThePointItTurnsAbout()
    {
        var definitions = new Dictionary<string, VehicleDefinition>(TestVehicles.All) { [TestVehicles.Car] = Long };
        using var sim = new SimWorld(definitions: definitions);
        var car = sim.Get(sim.Spawn(TestVehicles.Car));
        var riders = new CharacterId[2];
        for (int s = 0; s < 2; s++)
        {
            riders[s] = sim.AddCharacter(20 * s, 30, player: true);
            Assert.True(sim.World.Characters.TryResolveNext(riders[s], out int slot));
            sim.World.Characters.Cold(slot)!.Medical = new MedicalState([]);
            Assert.True(sim.Seat(car.Id, riders[s], s));
        }

        // A wall the car's front end alone runs into as it slides sideways.
        sim.Environment.Build(new Vector3(60, SimWorld.Ground, 18), new Vector3(100, SimWorld.Ground + 30, 80));
        sim.RunSeconds(2);
        sim.Send(tick => new PlaceVehicle(car.Id, car.Position, car.Rotation) { Velocity = Vector3.UnitX * 200, Tick = tick });
        float centre = 0, pivot = 0, front = 0;
        // What a crash did counts once it is over: when the last of it, the tail coming down, has passed.
        for (int t = 0; t < 30 || car.Crash.Rising; t++)
        {
            Assert.True(t < 90, "the crash never ended");
            sim.Run(1);
            var g = car.Crash.SeatJolts(2);
            (centre, pivot, front) = (MathF.Max(centre, car.Crash.Last), MathF.Max(pivot, g[0]), MathF.Max(front, g[1]));
        }

        output.WriteLine($"jolts: centre {centre:0.0} g, front {front:0.0} g, pivot {pivot:0.0} g; front {(car.Riders[1] == riders[1] ? "kept" : "thrown")}");
        Assert.True(front > 1.5f * centre && pivot < 0.75f * centre, "the seats read the body's centre");
        Assert.True(front > Long.Crashes.RiderFullG, $"the front took {front} g");
        Assert.NotEqual(riders[1], car.Riders[1]);
        Assert.True(sim.World.Characters.TryResolveNext(riders[1], out int thrown));
        var launch = Assert.IsType<Vector3>(sim.World.Characters.Cold(thrown)!.Launch);
        // It goes on as its seat moved before the blow, sideways into the wall's way, while the end it sat at was stopped.
        Assert.True(launch.X > 40, $"launched at {launch}");
    }
}
