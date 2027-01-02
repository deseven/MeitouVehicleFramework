using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The water takes out of a vehicle whoever it covers in an open seat or on a deck (<see cref="VehicleRiders.Covered"/>): let go as a ragdoll
/// moving as it sat, a swimmer too; a held seat keeps its rider, water at the feet takes nobody, and a low boat riding a storm keeps its crew.
/// </summary>
public class SwampTests
{
    static VehicleDefinition Open(VehicleDefinition d) => d with { Seats = [.. d.Seats.Select(s => s with { Secured = false })] };

    static CharacterCold Cold(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!;
    }

    /// <summary>
    /// <paramref name="d"/> afloat on deep water with a rider (a swimmer) in its seat 1.
    /// </summary>
    static (SimWorld Sim, Vehicle Boat, CharacterId Rider) Afloat(VehicleDefinition d)
    {
        var sim = HullRide.Sea(d);
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat));
        var rider = sim.AddCharacter(20, 0, player: true);
        var cold = Cold(sim, rider);
        cold.Medical = new MedicalState([]);
        cold.Race = new RaceData { StringId = "test-race", Swims = true };
        Assert.True(sim.Seat(boat.Id, rider, 1));
        sim.RunSeconds(2);
        return (sim, boat, rider);
    }

    /// <summary>
    /// The boat pushed under, level, <paramref name="deep"/> units under the surface and going ahead at 5 m/s.
    /// </summary>
    static void Under(SimWorld sim, Vehicle boat, float deep) =>
        sim.Send(tick => new PlaceVehicle(boat.Id, boat.Position with { Y = WorldWater.Height - deep }, boat.Rotation) { Velocity = boat.Forward * 50, Tick = tick });

    [Fact]
    public void AnOpenSeatsRiderUnderTheWaterIsLetGoAsARagdollMovingAsItSat()
    {
        var (sim, boat, rider) = Afloat(Open(TestVehicles.BoatDefinition));
        using var _ = sim;
        Under(sim, boat, 40);
        var moving = Vector3.Zero;
        int ticks = 0;
        for (; ticks < 60 && boat.Riders[1] == rider; ticks++)
        {
            moving = boat.Velocity;
            sim.Run(1);
        }

        var cold = Cold(sim, rider);
        Assert.True(boat.Riders[1].IsNone, "the water did not take it");
        Assert.True(ticks * sim.World.TickSeconds >= VehicleRiders.CoverSeconds, "taken at once");
        Assert.Null(cold.Riding);
        Assert.True(cold.Medical!.Incapacitated, "not a ragdoll");
        var launch = Assert.IsType<Vector3>(cold.Launch);
        Assert.True(Vector2.Distance(new(launch.X, launch.Z), new(moving.X, moving.Z)) < 10, $"launched at {launch} where it sat going {moving}");
        Assert.True(new Vector2(launch.X, launch.Z).Length() > 20, "it lost its way");
    }

    [Fact]
    public void AHeldSeatKeepsItsRiderUnderTheWater()
    {
        var (sim, boat, rider) = Afloat(TestVehicles.BoatDefinition);
        using var _ = sim;
        Under(sim, boat, 40);
        sim.RunSeconds(3);

        Assert.Equal(rider, boat.Riders[1]);
    }

    /// <summary>
    /// Afloat its seats stand at the water line (water at the rider's feet and lap); pushed a little under, to under its chest, it holds on.
    /// </summary>
    [Fact]
    public void WaterAtTheFeetTakesNobody()
    {
        var (sim, boat, rider) = Afloat(Open(TestVehicles.BoatDefinition));
        using var _ = sim;
        sim.RunSeconds(20);
        Assert.Equal(rider, boat.Riders[1]);

        var seat = boat.Position + Vector3.Transform(boat.Definition.Seats[1].Position, boat.Rotation);
        sim.Send(tick => new PlaceVehicle(boat.Id, boat.Position - Vector3.UnitY * (seat.Y - WorldWater.Height + VehicleRiders.SeatedCover - 1), boat.Rotation) { Tick = tick });
        sim.RunSeconds(3);
        Assert.Equal(rider, boat.Riders[1]);
    }

    /// <summary>
    /// A low, light skiff with open seats driven through a storm's swell (as high as the sea-keeping tests' big wave scale) and a 300 kg
    /// open boat lying in it keep their crews over a minute.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALowBoatInAStormKeepsItsCrew(bool driven)
    {
        var skiff = TestVehicles.BoatDefinition with
        {
            Size = new Vector3(18, 6, 55), Mass = 1300, CentreOfMass = new Vector3(0, -1.5f, -3), Health = 350, Power = VehiclePower.Engine(247_000),
            Hull = new WaterHull { Draft = 1.5f, SideDrag = 25, TurnRate = 0.9f, Form = new HullForm { Deadrise = 0.05f, Entrance = 0.3f, BowRise = 0.5f, Transom = 1 } },
            Seats = [new SeatDefinition(new Vector3(-3.6f, 0, -13.5f)) { Driver = true, Secured = false }, new SeatDefinition(new Vector3(3.6f, 0, -13.5f)) { Secured = false }],
        };
        var d = driven ? skiff : Open(TestVehicles.BoatDefinition);
        const float Storm = 8;
        var sea = new HullRide.Waves((Storm, 900, 0.2f), (0.6f * Storm, 600, -0.4f), (0.4f * Storm, 400, 0.5f));
        using var sim = HullRide.Sea(d, sea);
        var boat = sim.Get(sim.Spawn(TestVehicles.Boat));
        var crew = new CharacterId[d.Seats.Count];
        for (int s = 0; s < crew.Length; s++) Assert.True(sim.Seat(boat.Id, crew[s] = sim.AddCharacter(20 * s, 0, player: true), s));
        sim.RunSeconds(5);
        for (int t = 0; t < 60 / sim.World.TickSeconds; t++)
        {
            if (driven && boat.Route.Goal is null) sim.Vehicles.DriveTo(boat.Id, boat.Position - Vector3.UnitX * 6000);
            sim.Run(1);
        }

        Assert.Equal(crew, boat.Riders);
    }

    /// <summary>
    /// One standing on a deck pushed under, level (no tilt to throw it), is taken by the water as a ragdoll.
    /// </summary>
    [Fact]
    public void TheWaterTakesWhoStandsOnADeckPushedUnder()
    {
        var b = TestVehicles.BoatDefinition;
        float floor = b.Size.Y / 2 - 1;
        var d = b with
        {
            Deck = new DeckDefinition(new Vector2(-b.Size.X / 2 + 1, -b.Size.Z / 2 + 2), new Vector2(b.Size.X / 2 - 1, b.Size.Z / 2 - 2), floor),
            Ramp = new RampDefinition(new Vector3(0, floor, b.Size.Z / 2), b.Size.X / 2, b.Size.X / 2) { AtFront = true, Seconds = 1 },
        };
        var (sim, boat, _) = Afloat(d);
        using var __ = sim;
        var standing = sim.AddCharacter(0, 0, player: true);
        Cold(sim, standing).Medical = new MedicalState([]);
        sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(standing, out int slot));
            world.Characters.Next[slot].Position = boat.Position + Vector3.Transform(new Vector3(0, floor, 0), boat.Rotation);
        });
        sim.Run(2);
        Assert.Contains(standing, boat.Aboard);

        Under(sim, boat, 60);
        sim.RunSeconds(2);
        var place = Cold(sim, standing);
        Assert.True(place.Medical is { Incapacitated: true }, "the water left it on its feet");
        Assert.NotNull(place.Launch);
    }
}
