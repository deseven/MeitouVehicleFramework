using System.Numerics;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestTrailers;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A vehicle of a train put elsewhere (by a command, recovered, freed from a rock) or changed (refitted): the others go with it, and nothing is torn.
/// </summary>
public class CoupledPlacingTests
{
    static void StandsWell(SimWorld sim, Vehicle head, params Vehicle[] behind)
    {
        Assert.All(behind.Prepend(head), v =>
        {
            Assert.True(Vector3.Transform(Vector3.UnitY, v.Rotation).Y > 0.99f, $"{v.Definition.Id} doesn't stand upright");
            Assert.True(v.Velocity.Length() < 2, $"{v.Definition.Id} goes {v.Velocity.Length()}");
            Assert.Equal(0, v.Damage);
        });
        Assert.All(behind, v => Assert.True(v.Head == head && Gap(v) < 0.05f, $"{v.Definition.Id} is off by {Gap(v)}"));
    }

    [Fact]
    public void ThoseItTowsGoWithAVehiclePutElsewhere()
    {
        using var sim = World();
        var (lorry, all, _) = Train(sim, Lorry, Wagon, Wagon, Trailer);
        sim.RunSeconds(2);
        Put(sim, lorry, new Vector3(900, 0, 700), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 2));
        sim.RunSeconds(3);
        Assert.True(Vector3.Distance(lorry.Position, new Vector3(900, lorry.Position.Y, 700)) < 3);
        StandsWell(sim, lorry, all);
    }

    [Fact]
    public void ATowedOnePutElsewhereComesOffItsHitchAndTakesItsOwnAlong()
    {
        using var sim = World();
        var (lorry, all, _) = Train(sim, Lorry, Wagon, Wagon);
        sim.RunSeconds(2);
        Put(sim, all[0], new Vector3(-600, 0, 0));
        sim.RunSeconds(3);
        Assert.Null(lorry.Towing);
        Assert.Equal(-600, all[0].Position.X, 3f);
        StandsWell(sim, all[0], all[1]);
    }

    /// <summary>
    /// The lorry put elsewhere, by so much, while the wagon is on its way over to it: they meet there, and no joint is made across the gap.
    /// </summary>
    [Theory]
    [InlineData(0, 20)]
    [InlineData(0, 60)]
    [InlineData(200, 150)]
    public void PutElsewhereWhileAnotherIsOnItsWayToItTheyMeetThere(float x, float z)
    {
        using var sim = World();
        var (lorry, _, _) = Train(sim, Lorry);
        var wagon = SpawnBehind(sim, lorry, Wagon, gap: 15, aside: 5);
        sim.RunSeconds(1);
        sim.Send(tick => new CoupleVehicle(lorry.Id) { Tick = tick });
        sim.Run(4);
        Assert.True(lorry.Train.Moving);
        Put(sim, lorry, new Vector3(x, 0, z));
        float fastest = 0;
        for (int t = 0; t < 90; t++)
        {
            sim.Run(1);
            fastest = MathF.Max(fastest, MathF.Max(lorry.Velocity.Length(), wagon.Velocity.Length()));
        }

        Assert.True(fastest < 5, $"one went {fastest}");
        Assert.True(Vector3.Distance(lorry.Position, new Vector3(x, lorry.Position.Y, z)) < 1);
        StandsWell(sim, lorry, wagon);
    }

    /// <summary>
    /// Turns <paramref name="all"/>, which stand in line along z, over onto their roofs about one axis a little over the ground: their hitches stay together.
    /// </summary>
    static void TurnOver(SimWorld sim, params Vehicle[] all)
    {
        sim.InTick(world =>
        {
            var over = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI);
            sim.Vehicles.Loose(world, all[0]);
            foreach (var v in all)
            {
                var (axis, body) = (new Vector3(all[0].Position.X, SimWorld.Ground + 9, 0), sim.Vehicles.Scene!.Simulation.Bodies[v.Body]);
                (v.Position, v.Rotation) = (axis + Vector3.Transform(v.Position - axis, over), over * v.Rotation);
                body.Pose = new BepuPhysics.RigidPose(v.Position + Vector3.Transform(v.Definition.CentreOfMass, v.Rotation), v.Rotation);
            }
        });
        sim.RunSeconds(6);
        Assert.All(all, v => Assert.True(VehicleSystem.Recoverable(sim.World, v), $"{v.Definition.Id} doesn't lie"));
        sim.InTick(_ => Array.ForEach(all, v => v.Damage = 0));
    }

    /// <summary>
    /// Whichever of a train that lies is asked to be recovered, all of it is set up by that.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void ATrainThatLiesIsSetUpAtOnce(int asked)
    {
        using var sim = World();
        var (lorry, all, _) = Train(sim, Lorry, Wagon, Trailer);
        Vehicle[] train = [lorry, .. all];
        TurnOver(sim, train);
        Assert.All(all, v => Assert.True(v.Towed && Gap(v) < 0.1f));

        sim.Send(tick => new RecoverVehicle(train[asked].Id) { Tick = tick });
        sim.RunSeconds(3);
        StandsWell(sim, lorry, all);
    }

    [Theory]
    [InlineData(Wagon)]
    [InlineData(Trailer)]
    public void TheEndOfATrainThatLiesIsSetUpAtTheHitchItHangsOn(string towed)
    {
        using var sim = World();
        var (lorry, all, _) = Train(sim, Lorry, Wagon, towed);
        sim.InTick(world => sim.Vehicles.Couplings.Uncouple(world, all[1]));
        TurnOver(sim, all[1]);
        sim.InTick(_ => sim.Vehicles.Couplings.Restore([(all[1].Id.Value, all[0].Id.Value)]));
        Assert.True(all[1].Towed);

        var stood = lorry.Position;
        sim.Send(tick => new RecoverVehicle(all[1].Id) { Tick = tick });
        sim.RunSeconds(3);
        Assert.True(Vector3.Distance(stood, lorry.Position) < 2, $"the lorry moved by {Vector3.Distance(stood, lorry.Position)}");
        StandsWell(sim, lorry, all);
    }

    [Fact]
    public void MovedByAModATrainGoesAsOneWhicheverOfThemItNames()
    {
        using var sim = World();
        var (lorry, all, _) = Train(sim, Lorry, Wagon);
        sim.Send(tick => new RecoverVehicle(all[0].Id) { Tick = tick, At = new Vector3(-700, 0, 300) });
        sim.RunSeconds(3);
        Assert.True(Vector3.Distance(lorry.Position, new Vector3(-700, lorry.Position.Y, 300)) < 60);
        StandsWell(sim, lorry, all);
    }

    /// <summary>
    /// A rock that turns up round the lorry or round the wagon (<see cref="StuckVehicleTests"/>).
    /// </summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(-85, false)]
    public void OneFreedFromARockIsPutBesideItWithWhatItTows(float z, bool together)
    {
        using var sim = World();
        var (lorry, all, _) = Train(sim, Lorry, Wagon);
        sim.RunSeconds(2);
        sim.Environment.Grow(StuckVehicleTests.Block(new Vector3(-14, 0, z - 8), new Vector3(14, 30, z + 8)));
        sim.RunSeconds(5);
        Assert.Equal(together, all[0].Towed);
        foreach (var v in new[] { lorry, all[0] })
        {
            Assert.False(VehicleRoom.Stuck(sim.Environment, v.Definition, v.Position, v.Rotation), $"{v.Definition.Id} is in the rock");
            Assert.True(v.Velocity.Length() < 2 && v.Damage == 0);
        }

        if (together) StandsWell(sim, lorry, all);
    }

    /// <summary>
    /// Bigger wheels, the components of both changed while they hang together: the drawbar finds the new height.
    /// </summary>
    [Fact]
    public void RefittedItHangsOnWithItsNewHeight()
    {
        using var sim = World();
        var (car, all, _) = Train(sim, Towable, Towable);
        float height = all[0].Position.Y;
        sim.Fit(all[0].Id, TestVehicles.WheelSlot, TestVehicles.BigWheels);
        sim.RunSeconds(3);
        Assert.True(all[0].Towed && Gap(all[0]) < 0.05f);
        Assert.Equal(height + TestVehicles.WheelRadius, all[0].Position.Y, 0.3f);
        sim.Fit(car.Id, TestVehicles.WheelSlot, TestVehicles.BigWheels);
        sim.RunSeconds(3);
        StandsWell(sim, car, all);
    }

    /// <summary>
    /// The component that brings the drawbar, or the hitch, taken out as the driver is about to set off: with nothing to hang on by it comes off, and the
    /// order is carried out without it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutItsDrawbarOrTheHitchItComesOffAndTheOrderGoesOn(bool hitch)
    {
        var made = hitch ? TowableDefinition with { Id = "test-bare", Hitch = null } : TowableDefinition with { Id = "test-bare", Drawbar = null };
        var part = TestVehicles.Rack with
        {
            Id = "test-joint", Name = "Joint", Apply = d => hitch ? d with { Hitch = TowableDefinition.Hitch } : d with { Drawbar = TowableDefinition.Drawbar },
        };
        using var sim = new SimWorld(definitions: All.Values.Append(made).ToDictionary(d => d.Id), components: [part]);
        var (puller, driver) = TestDrives.Manned(sim, hitch ? made.Id : Lorry);
        if (hitch) sim.Fit(puller.Id, TestVehicles.RackSlot, part);
        var car = sim.Get(sim.Spawn(hitch ? Towable : made.Id, 0, hitch ? -40 : -66));
        if (!hitch) sim.Fit(car.Id, TestVehicles.RackSlot, part);
        sim.RunSeconds(1);
        Couple(sim, puller, car);
        sim.RunSeconds(1);

        TestDrives.Order(sim, new Vector3(0, SimWorld.Ground, 3000), driver);
        for (int t = 0; t < 30 && puller.Route.Goal is null; t++) sim.Run(1);
        Assert.NotNull(puller.Route.Goal);
        sim.Fit((hitch ? puller : car).Id, TestVehicles.RackSlot, null);
        sim.Run(1);
        Assert.False(car.Towed);
        Assert.Null(puller.Towing);

        var stood = car.Position;
        sim.RunSeconds(6);
        Assert.True(puller.Position.Z > 100, $"went {puller.Position.Z}");
        Assert.True(car.Held && car.Damage == 0 && Vector3.Distance(stood, car.Position) < 1);
    }
}
