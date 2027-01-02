using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Movement;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// Riders who do nothing from their seats: animals (only where a seat takes them) and those who are down, who stay in a held seat, fall out of
/// an open one sooner than one who holds on, and are put in by whoever carries them.
/// </summary>
public class SeatedBodyTests
{
    const int DriverSeat = 0, PassengerSeat = 1;
    const string OpenCar = "test-open-car";

    /// <summary>
    /// The test car with its driver's seat open (animals may have it) and its passenger's held.
    /// </summary>
    static readonly Dictionary<string, VehicleDefinition> Definitions = new(TestVehicles.All)
    {
        [OpenCar] = TestVehicles.CarDefinition with
        {
            Id = OpenCar,
            Seats = [TestVehicles.CarDefinition.Seats[DriverSeat] with { Secured = false }, TestVehicles.CarDefinition.Seats[PassengerSeat]],
        },
    };

    static CharacterCold Cold(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!;
    }

    /// <summary>
    /// A character that can be knocked out.
    /// </summary>
    static CharacterId Person(SimWorld sim, float x, float z)
    {
        var id = sim.AddCharacter(x, z, player: true);
        Cold(sim, id).Medical = new MedicalState([]);
        return id;
    }

    static void KnockOut(SimWorld sim, CharacterId id) => sim.InTick(_ => Cold(sim, id).Medical!.KnockOut(600));

    [Fact]
    public void ACabinFittedRoundAnOpenSeatKeepsTheWeatherAndAnimalsOutUnlessTheSeatSaysOtherwise()
    {
        var open = new SeatDefinition(default) { Secured = false };
        Assert.True(open is { Sheltered: false, Animals: true });

        Assert.True(open with { Secured = true } is { Sheltered: true, Animals: false });
        Assert.True(open with { Animals = true, Secured = true } is { Animals: true });
    }

    [Fact]
    public void AnAnimalHasOnlyASeatForAnimalsAndDrivesNothingFromIt()
    {
        using var sim = new SimWorld(definitions: Definitions);
        var id = sim.Spawn(OpenCar);
        var animal = sim.AddCharacter(-20, 0, player: true);
        Cold(sim, animal).Fighter = new Fighter(null) { IsAnimal = true };

        Assert.False(sim.Seat(id, animal, PassengerSeat));
        Assert.True(sim.Seat(id, animal));
        sim.RunSeconds(1);

        var v = sim.Get(id);
        Assert.Equal(animal, v.Riders[DriverSeat]);
        Assert.True(v.Passive[DriverSeat]);
        Assert.True(v.Driver.IsNone);
        Assert.False(v.DrivenBy(animal));
    }

    const string Rider = "test-riding-animal", Other = "test-other-animal";

    /// <summary>
    /// The clips of two animals of the data, of which only <see cref="Rider"/> has a riding clip.
    /// </summary>
    static AnimationSystem Clips()
    {
        const uint NewRecord = 0x10;
        const string Ride = "test-ride", Idle = "test-idle";
        var file = new FcsFile();
        FcsRecord Add(string id, FcsRecordType type, string name)
        {
            var record = new FcsRecord { StringId = id, Name = name, RecordType = type, Flags = NewRecord };
            file.Records.Add(record);
            return record;
        }

        Add(Ride, FcsRecordType.AnimalAnimation, SeatDefinition.AnimalClip).Bools["loop"] = true;
        Add(Idle, FcsRecordType.AnimalAnimation, "idle1").Bools["idle"] = true;
        Add(Rider, FcsRecordType.AnimalCharacter, Rider).References["animations"] = [new FcsReference(Idle, 0, 0, 0), new FcsReference(Ride, 0, 0, 0)];
        Add(Other, FcsRecordType.AnimalCharacter, Other).References["animations"] = [new FcsReference(Idle, 0, 0, 0)];
        var db = new Meitou.Data.GameDatabase();
        db.Apply(file, "test.mod");
        return new AnimationSystem(Meitou.Data.Gameplay.AnimationLibrary.FromDatabase(db), new Meitou.Data.Gameplay.AnimationLengths());
    }

    static CharacterId Animal(SimWorld sim, string record)
    {
        var id = Person(sim, -20, 0);
        var cold = Cold(sim, id);
        (cold.RecordId, cold.Fighter) = (record, new Fighter(null) { IsAnimal = true });
        return id;
    }

    static float HeightOverSeat(SimWorld sim, Vehicle v, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return Vector3.Transform(sim.World.Characters.Next[slot].Position - v.Position, Quaternion.Conjugate(v.Rotation)).Y
            - v.Definition.Seats[DriverSeat].Position.Y;
    }

    [Theory]
    [InlineData(Rider, true)]
    [InlineData(Other, false)]
    public void OnlyAnAnimalWithARidingClipSitsOnTheCushion(string record, bool rides)
    {
        using var sim = new SimWorld(definitions: Definitions, animation: Clips());
        var id = sim.Spawn(OpenCar);
        var animal = Animal(sim, record);
        Assert.True(sim.Seat(id, animal));
        sim.RunSeconds(1);

        var v = sim.Get(id);
        float height = rides ? v.Definition.Seats[DriverSeat].Cushion : 0;
        Assert.Equal(rides ? SeatDefinition.AnimalClip : null, Cold(sim, animal).ActionClip);
        Assert.Equal(height, HeightOverSeat(sim, v, animal), 0.01f);

        // One who is down lies there too, and nothing of the seat is left once it is out.
        KnockOut(sim, animal);
        sim.RunSeconds(1);
        Assert.Equal(height, HeightOverSeat(sim, v, animal), 0.01f);
        sim.InTick(world => Assert.True(sim.Vehicles.Unseat(world, animal)));
        Assert.Null(Cold(sim, animal).ActionClip);
    }

    [Fact]
    public void ADriverWhoGoesDownStaysInAHeldSeatAndDrivesNoMore()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        var driver = Person(sim, -20, 0);
        Assert.True(sim.Seat(id, driver));
        sim.RunSeconds(1);
        var v = sim.Get(id);
        sim.Vehicles.DriveTo(id, new Vector3(0, SimWorld.Ground, 2500));
        sim.RunSeconds(1);
        Assert.Equal(driver, v.Driver);

        KnockOut(sim, driver);
        sim.RunSeconds(5);

        Assert.Equal(driver, v.Riders[DriverSeat]);
        Assert.NotNull(Cold(sim, driver).Riding);
        Assert.True(v.Passive[DriverSeat]);
        Assert.True(v.Driver.IsNone);
        Assert.Null(v.Route.Goal);
    }

    [Fact]
    public void OneWhoIsDownStaysInItsSeatWhateverItIsToldButDoesNotSitDownByItself()
    {
        using var sim = new SimWorld();
        var id = sim.Spawn(TestVehicles.Car);
        var rider = Person(sim, -20, 0);
        Assert.True(sim.Seat(id, rider, PassengerSeat));
        KnockOut(sim, rider);
        sim.RunSeconds(1);
        Assert.Equal(rider, sim.Get(id).Riders[PassengerSeat]);
        // It rests as the engine's bed occupant does, in no bed, and no longer once it is out of its seat.
        var cold = sim.World.Characters.Cold(sim.World.Characters.TryResolveNext(rider, out int slot) ? slot : -1)!;
        Assert.Equal((Meitou.Simulation.Locks.HeldState.Bed, null), (cold.InSomething, cold.InWhat));

        sim.Send(tick => new MoveOrder([rider], new Vector3(300, SimWorld.Ground, 0)) { Tick = tick });
        sim.RunSeconds(1);
        sim.Send(tick => new LeaveVehicleOrder([rider]) { Tick = tick });
        sim.RunSeconds(1);
        Assert.Equal(rider, sim.Get(id).Riders[PassengerSeat]);

        sim.InTick(world => Assert.True(sim.Vehicles.Unseat(world, rider)));
        Assert.Equal(Meitou.Simulation.Locks.HeldState.None, cold.InSomething);
        Assert.False(sim.Seat(id, rider, PassengerSeat));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATiltThatAnAwakeRiderHoldsOnThroughThrowsOneWhoIsDownOutOfAnOpenSeat(bool down)
    {
        using var sim = new SimWorld(definitions: Definitions);
        var id = sim.Spawn(OpenCar);
        var rider = Person(sim, -20, 0);
        Assert.True(sim.Seat(id, rider));
        if (down) KnockOut(sim, rider);
        sim.RunSeconds(1);
        var v = sim.Get(id);
        Assert.Equal(rider, v.Riders[DriverSeat]);

        // Past the limp tilt, short of its side.
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (VehicleRiders.LimpTilt + 15) * MathF.PI / 180);
        sim.Send(tick => new PlaceVehicle(id, v.Position + new Vector3(0, 30, 0), tilt) { Tick = tick });
        sim.Run(3);

        Assert.Equal(down, v.Riders[DriverSeat].IsNone);
        Assert.Equal(down, Cold(sim, rider).Riding is null);
    }

    [Fact]
    public void OneWhoCarriesSomebodyPutsItInTheSeatAndStaysOut()
    {
        using var sim = new SimWorld(carrying: true);
        var id = sim.Spawn(TestVehicles.Car);
        var v = sim.Get(id);
        var carrier = Person(sim, -(v.Definition.Size.X / 2 + 5), 0);
        var body = Person(sim, -40, 0);
        KnockOut(sim, body);
        sim.InTick(_ => (Cold(sim, carrier).Carrying, Cold(sim, body).CarriedBy) = (body, carrier));

        sim.Send(tick => new SeatBodyOrder([carrier], id, PassengerSeat) { Tick = tick });
        sim.RunSeconds(1);

        Assert.Equal(body, v.Riders[PassengerSeat]);
        Assert.True(v.Passive[PassengerSeat]);
        Assert.True(Cold(sim, carrier).Carrying.IsNone);
        Assert.True(Cold(sim, body).CarriedBy.IsNone);
        Assert.Null(Cold(sim, carrier).Riding);
        Assert.Equal(PassengerSeat, Cold(sim, body).Riding?.Seat);

        // It comes to in its seat and stays, an ordinary rider.
        sim.InTick(_ => Cold(sim, body).Medical = new MedicalState([]));
        sim.RunSeconds(1);
        Assert.Equal(body, v.Riders[PassengerSeat]);
        Assert.False(v.Passive[PassengerSeat]);
    }
}
