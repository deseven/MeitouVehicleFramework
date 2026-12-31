using System.Numerics;
using Meitou.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A mod's say before a vehicle takes damage (<see cref="IVehicleListener.Damaging"/>): the vehicle takes what the listeners leave, and they are told
/// what did it, who, and where it struck.
/// </summary>
public class DamagingTests
{
    /// <summary>
    /// Writes down what it is asked and answers with <paramref name="answer"/>'s amount.
    /// </summary>
    sealed class Armour(Func<PendingDamage, float> answer) : IVehicleListener
    {
        public List<(VehicleId Vehicle, PendingDamage Damage)> Asked { get; } = [];
        public List<float> Taken { get; } = [];

        public void Damaging(World world, VehicleSystem vehicles, VehicleId vehicle, ref PendingDamage damage)
        {
            Asked.Add((vehicle, damage));
            damage.Amount = answer(damage);
        }

        public void Damaged(World world, VehicleSystem vehicles, VehicleId vehicle, float damage) => Taken.Add(damage);

        public PendingDamage Of(VehicleId vehicle, DamageCause cause) => Asked.First(a => a.Vehicle == vehicle && a.Damage.Cause == cause).Damage;
    }

    static Armour Watching() => new(d => d.Amount);

    [Fact]
    public void TheVehicleTakesWhatIsLeftOfItAndNothingIsToldOfNone()
    {
        float share = 0.5f;
        var armour = new Armour(d => d.Amount * share);
        using var sim = new SimWorld([armour]);
        var v = sim.Get(sim.Spawn(TestVehicles.Car));
        sim.Hit(v.Id, 40);
        Assert.Equal(20, v.Damage, 3);

        share = 0;
        sim.Hit(v.Id, 10 * v.Definition.Health);
        Assert.Equal(20, v.Damage, 3);
        Assert.False(v.Broken);

        share = 3;
        sim.Hit(v.Id, 10);
        Assert.Equal(50, v.Damage, 3);
        Assert.Equal([20, 30], armour.Taken.Select(t => MathF.Round(t, 3)));
        Assert.All(armour.Asked, a => Assert.True(a.Damage is { Cause: DamageCause.Command, At: null, Other.IsNone: true, By.IsNone: true }));
    }

    /// <summary>
    /// Each listener sees what the ones before it left, but for one that throws or leaves what is no damage: that is as if it had not been asked.
    /// </summary>
    [Fact]
    public void EachSeesWhatTheOnesBeforeLeftAndABrokenOneIsPassedOver()
    {
        foreach (float bad in new[] { -5, float.NaN, float.PositiveInfinity })
        {
            var last = Watching();
            using var sim = new SimWorld([new Armour(d => d.Amount - 10), new Armour(_ => bad), new Armour(_ => throw new InvalidOperationException("a broken mod")), last]);
            var v = sim.Get(sim.Spawn(TestVehicles.Car));
            sim.Hit(v.Id, 40);
            sim.Hit(v.Id, 40);
            Assert.Equal([30, 30], last.Asked.Select(a => a.Damage.Amount));
            Assert.Equal(60, v.Damage, 3);
        }
    }

    /// <summary>
    /// A car thrown aslant at a wall, by each of its sides: struck on that side.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    [InlineData(1, 0)]
    [InlineData(-1, 0)]
    public void ACrashIsWhereItHitTheWall(int x, int z)
    {
        var armour = Watching();
        using var sim = new SimWorld([armour]);
        var v = sim.Get(sim.Spawn(TestVehicles.Car, yaw: 0.4f - MathF.Atan2(x, z)));
        sim.Environment.Build(new Vector3(-200, SimWorld.Ground, 60), new Vector3(200, SimWorld.Ground + 60, 110));
        sim.RunSeconds(2);
        var way = Vector3.Transform(new Vector3(x, 0, z), v.Rotation) with { Y = 0 };
        Assert.True(way.Z > 0.9f, $"thrown {way}");
        sim.Send(tick => new PlaceVehicle(v.Id, v.Position, v.Rotation) { Velocity = way * 250, Tick = tick });
        sim.RunSeconds(1);

        var damage = armour.Of(v.Id, DamageCause.Crash);
        Assert.True(damage is { Other.IsNone: true, By.IsNone: true });
        var (at, half) = (damage.At!.Value, v.Definition.Size / 2);
        float deep = x != 0 ? at.X * x / half.X : at.Z * z / half.Z;
        Assert.True(deep is > 0.8f and < 1.1f && MathF.Abs(at.X) < 1.1f * half.X && MathF.Abs(at.Z) < 1.1f * half.Z, $"struck at {at}, thrown {(x, z)}");
    }

    [Fact]
    public void ALandingIsUnderItAndTwoThatCrashAreToldOfEachOther()
    {
        var armour = Watching();
        using var sim = new SimWorld([armour]);
        var fallen = sim.Get(sim.Spawn(TestVehicles.Car));
        sim.RunSeconds(1);
        sim.Send(tick => new PlaceVehicle(fallen.Id, fallen.Position + new Vector3(0, 100, 0), Quaternion.Identity) { Tick = tick });
        sim.RunSeconds(3);
        var landed = armour.Of(fallen.Id, DamageCause.Crash);
        Assert.True(landed.Other.IsNone && landed.At!.Value.Y < 0, $"landed at {landed.At}");

        // One runs into the other's side, which slides the other way.
        var (ram, rammed) = (sim.Get(sim.Spawn(TestVehicles.Car, 1000)), sim.Get(sim.Spawn(TestVehicles.Car, 1000, 100, MathF.PI / 2)));
        sim.RunSeconds(2);
        armour.Asked.Clear();
        foreach (var (v, way) in new[] { (ram, Vector3.UnitZ), (rammed, -Vector3.UnitZ) })
            sim.Send(tick => new PlaceVehicle(v.Id, v.Position, v.Rotation) { Velocity = way * 150, Tick = tick });
        sim.RunSeconds(1);
        var (front, side) = (armour.Of(ram.Id, DamageCause.Crash), armour.Of(rammed.Id, DamageCause.Crash));
        Assert.Equal((rammed.Id, ram.Id), (front.Other, side.Other));
        Assert.True(front.At!.Value.Z > 0.8f * ram.Definition.Size.Z / 2, $"the front struck at {front.At}");
        // Turned to +x, it has its right side to where the other came from.
        Assert.True(side.At!.Value.X > 0.8f * rammed.Definition.Size.X / 2, $"the side struck at {side.At}");
    }

    [Fact]
    public void AShellsBurstNamesItsShooterAndABlownVehicleItself()
    {
        var armour = Watching();
        using var sim = new SimWorld([armour]);
        var v = sim.Get(sim.Spawn(TestVehicles.Car));
        var shooter = sim.AddCharacter(300, 300);
        sim.RunSeconds(1);
        sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(shooter, out int slot));
            sim.Vehicles.Burst(world, BlastDefinition.Default, v.Position + new Vector3(20, 0, 0), slot, 1);
        });
        var shot = armour.Of(v.Id, DamageCause.Blast);
        Assert.Equal((shooter, VehicleId.None), (shot.By, shot.Other));
        Assert.Equal(v.Definition.Size.X / 2, shot.At!.Value.X, 1);

        var (blown, neighbour) = (sim.Get(sim.Spawn(TestVehicles.Car, 1000)), sim.Get(sim.Spawn(TestVehicles.Car, 1040)));
        sim.RunSeconds(1);
        sim.Hit(blown.Id, 10 * blown.Definition.Health);
        sim.RunSeconds(1);
        var blast = armour.Of(neighbour.Id, DamageCause.Blast);
        Assert.Equal((blown.Id, true), (blast.Other, blast.By.IsNone));
        Assert.True(blast.At!.Value.X < 0, $"struck at {blast.At}");
    }

    /// <summary>
    /// A walker's foot on a vehicle too light for it presses on its top, every tick.
    /// </summary>
    [Fact]
    public void AFootOnItNamesItsWalker()
    {
        var light = TestVehicles.CarDefinition with { Mass = 100 };
        var armour = Watching();
        using var sim = new SimWorld([armour], definitions: new Dictionary<string, VehicleDefinition> { [TestVehicles.Walker] = TestVehicles.WalkerDefinition, [TestVehicles.Car] = light });
        var walker = sim.Get(sim.Spawn(TestVehicles.Walker));
        Assert.True(sim.Seat(walker.Id, sim.AddCharacter(-30, 0)));
        var car = sim.Get(sim.Spawn(TestVehicles.Car, 1000));
        sim.RunSeconds(3);
        // Its top where the foot stands, and the walker not parked: a parked one presses on nothing.
        var under = walker.Walk!.Legs[0].Foot - new Vector3(0, light.Size.Y / 2, 0);
        sim.Send(tick => new PlaceVehicle(car.Id, under, Quaternion.Identity) { Tick = tick });
        sim.Send(tick => new ShoveVehicle(walker.Id, new Vector3(0, 0, 1)) { Tick = tick });
        sim.Run(3);
        var pressed = armour.Of(car.Id, DamageCause.Press);
        Assert.Equal((walker.Id, true), (pressed.Other, pressed.By.IsNone));
        Assert.True(MathF.Abs(pressed.At!.Value.Y - light.Size.Y / 2) < 3, $"pressed at {pressed.At}");
    }

    /// <summary>
    /// A blow a listener takes all of is an attack still: the vehicle's crew knows it is under attack.
    /// </summary>
    [Fact]
    public void AnAttackThatDoesNothingIsNoticedStill()
    {
        using var sim = new SimWorld([new Armour(_ => 0)]);
        var v = sim.Get(sim.Spawn(TestVehicles.Car));
        var foe = sim.AddCharacter(40, 0);
        sim.InTick(world => sim.Vehicles.Hurt(world, v, 10, DamageCause.Bash, foe));
        Assert.Equal((0, sim.World.Tick - 1), (v.Damage, v.Combat?.HurtTick));
    }

    /// <summary>
    /// What takes a little every tick asks every tick, at no place.
    /// </summary>
    [Fact]
    public void AFireAsksEveryTickAndAListenerPutsItOut()
    {
        bool fireproof = false;
        var armour = new Armour(d => fireproof && d.Cause == DamageCause.Burn ? 0 : d.Amount);
        using var sim = new SimWorld([armour]);
        var v = sim.Get(sim.Spawn(TestVehicles.Car));
        sim.Hit(v.Id, 0.8f * v.Definition.Health);
        Assert.True(v is { Broken: true, Destroyed: false });
        sim.RunSeconds(1);
        var burnt = armour.Asked.Where(a => a.Damage.Cause == DamageCause.Burn).ToList();
        Assert.True(burnt.Count > 20 && burnt.All(a => a.Damage is { At: null, Amount: > 0 }), $"asked {burnt.Count} times");

        fireproof = true;
        float damage = v.Damage;
        sim.RunSeconds(1);
        Assert.Equal(damage, v.Damage);
    }
}
