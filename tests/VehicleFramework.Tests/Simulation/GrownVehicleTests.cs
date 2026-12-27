using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A save from before a vehicle's mod changed its model (<see cref="VehicleFitting.Lift"/>): a platform on taller wheels with a higher deck, and what
/// stood on it.
/// </summary>
public class GrownVehicleTests
{
    const float Higher = 7, Taller = 5;

    /// <summary>
    /// The platform as it was saved, and as it is now: its deck <see cref="Higher"/> over its middle, its wheels as much further down and
    /// <see cref="Taller"/>.
    /// </summary>
    static readonly VehicleDefinition Was = DeckLevelTests.PlatformDefinition;
    static readonly VehicleDefinition Is = Was with
    {
        Size = Was.Size with { Y = Was.Size.Y + 2 * Higher },
        Wheels = [.. Was.Wheels.Select(w => w with { Mount = w.Mount with { Y = w.Mount.Y - Higher }, Radius = w.Radius + Taller })],
        Deck = Was.Deck! with
        {
            Height = Was.Deck!.Height + Higher,
            Levels = [.. Was.Deck.Levels.Select(l => l with { Aft = l.Aft + Higher, Fore = l.Fore + Higher })],
        },
        Ramps = [.. Was.Ramps.Select(r => r with { Hinge = r.Hinge with { Y = r.Hinge.Y + Higher } })],
    };

    /// <summary>
    /// A world loaded with the platform as <paramref name="now"/> has it, from a save made with <see cref="Was"/>: a car, a building and somebody of
    /// the player's on its deck, its ramp down or not.
    /// </summary>
    static (SimWorld Sim, Vehicle Platform, Vehicle Car, BuildSite Site, CharacterId Man) Loaded(VehicleDefinition now, bool ramp)
    {
        byte[] save;
        Vector3 building, man;
        using (var old = new SimWorld(definitions: With(Was)))
        {
            var platform = old.Get(old.Spawn(Was.Id));
            var car = old.Spawn(TestVehicles.Car, 400, 0);
            old.Send(tick => new RampOrder(platform.Id, true) { Tick = tick });
            old.RunSeconds(2);
            old.Send(tick => new PlaceVehicle(car, OnDeck(platform, 0, 40) + new Vector3(0, 9, 0), platform.Rotation) { Tick = tick });
            old.RunSeconds(4);
            if (!ramp) old.Send(tick => new RampOrder(platform.Id, false) { Tick = tick });
            old.RunSeconds(2);
            (save, building, man) = (old.Save(), OnDeck(platform, 0, -40), OnDeck(platform, 20, 120));
        }

        var sim = new SimWorld(definitions: With(now));
        using (var stream = new MemoryStream(save)) sim.Vehicles.Read(stream);
        var site = new BuildSite { Id = "1-zone0.0-INGAME", Record = "test-seat", Materials = [], Complete = true };
        sim.World.Buildings.Add(site);
        sim.World.Buildings.Move(site, building, Quaternion.Identity);
        var id = sim.AddCharacter(man.X, man.Z, player: true);
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        sim.World.Characters.Place(slot, man, 0);
        return (sim, sim.Vehicles.All.Single(v => v.Definition.Id == Was.Id), sim.Vehicles.All.Single(v => v.Definition.Id == TestVehicles.Car), site, id);
    }

    static IReadOnlyDictionary<string, VehicleDefinition> With(VehicleDefinition platform)
    {
        var all = TestVehicles.All.ToDictionary();
        all[platform.Id] = platform;
        return all;
    }

    static Vector3 OnDeck(Vehicle v, float x, float z) =>
        v.Position + Vector3.Transform(new Vector3(x, v.Definition.Deck!.FloorOr(new Vector2(x, z)), z), v.Rotation);

    /// <summary>
    /// How high <paramref name="at"/> is over the platform's deck there.
    /// </summary>
    static float OverFloor(Vehicle v, Vector3 at)
    {
        var local = Vector3.Transform(at - v.Position, Quaternion.Conjugate(v.Rotation));
        return local.Y - v.Definition.Deck!.FloorOr(new Vector2(local.X, local.Z));
    }

    static Vector3 PlaceOf(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Previous[slot].Position;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneStandsOnItsNewWheelsWithItsLoadOnItsNewDeckAndIsNotThrown(bool ramp)
    {
        var (sim, v, car, site, man) = Loaded(Is, ramp);
        using var _ = sim;
        float carStands;
        using (var level = new SimWorld())
        {
            var other = level.Get(level.Spawn(TestVehicles.Car));
            level.RunSeconds(3);
            carStands = other.Position.Y - SimWorld.Ground;
        }

        sim.Vehicles.Ready(sim.World, fromSave: true);

        Assert.Equal(SimWorld.Ground + VehicleFitting.Stance(Is), v.Position.Y, 1f);
        Assert.Equal(carStands, OverFloor(v, car.Position), 0.5f);
        Assert.Equal(0, OverFloor(v, PlaceOf(sim, man)), 0.01f);
        sim.Run(1);
        Assert.Equal(0, OverFloor(v, site.Position), 0.01f);

        sim.Send(tick => new RampOrder(v.Id, false) { Tick = tick });
        for (int tick = 0; tick < 150; tick++)
        {
            sim.Run(1);
            Assert.True(v.Velocity.Length() < 10 && car.Velocity.Length() < 10, $"thrown at {v.Velocity}, the car at {car.Velocity}");
        }

        Assert.Equal(v.Id, car.Carrier?.Vehicle);
        Assert.True(site.Stowed);
        Assert.Contains(man, v.Aboard);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneThatHasNotChangedStaysExactlyAsItWasSaved(bool ramp)
    {
        var (sim, v, car, site, man) = Loaded(Was, ramp);
        using var _ = sim;
        var before = (v.Position, car.Position, site.Position, PlaceOf(sim, man), v.StillTicks);

        sim.Vehicles.Ready(sim.World, fromSave: true);

        Assert.Equal(before, (v.Position, car.Position, site.Position, PlaceOf(sim, man), v.StillTicks));
        Assert.Equal(0, OverFloor(v, v.Position + Vector3.Transform(site.Carried!.Local, v.Rotation)), 0.01f);
    }

    /// <summary>
    /// Those lie on their bodies, their wheels in the ground.
    /// </summary>
    [Fact]
    public void AWreckAndAFallenBikeStayWhereTheyLie()
    {
        byte[] save;
        Vector3[] lay;
        using (var old = new SimWorld())
        {
            var car = old.Spawn(TestVehicles.Car);
            var bike = old.Get(old.Spawn(TestVehicles.Bike, 200));
            old.Hit(car, 1e6f);
            old.Send(tick => new PlaceVehicle(bike.Id, bike.Position + new Vector3(0, 5, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.4f)) { Tick = tick });
            old.RunSeconds(20);
            Assert.True(old.Get(car).Destroyed && bike.Down && old.Vehicles.All.All(v => v.Velocity.Length() < 0.1f));
            (save, lay) = (old.Save(), [.. old.Vehicles.All.Select(v => v.Position)]);
        }

        using var sim = new SimWorld(save: save);
        Assert.Equal(lay, sim.Vehicles.All.Select(v => v.Position));
    }
}
