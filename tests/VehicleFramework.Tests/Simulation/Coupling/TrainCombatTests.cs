using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using VehicleFramework.Vehicles;
using static VehicleFramework.Tests.Simulation.TestTrailers;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A train in a fight: nobody but the player's driver drives it, its gunners on all its vehicles shoot, and its riders are one crew.
/// </summary>
public class TrainCombatTests
{
    const string Guns = "test-armed-wagon", Car = "test-armed-tower";
    const int WagonGunner = 1;

    /// <summary>
    /// Shoots at whoever is not the player's.
    /// </summary>
    sealed class Hostile : IWeaponTargeting
    {
        public static readonly Hostile Instance = new();

        public int Choose(StationTick tick)
        {
            var table = tick.World.Characters;
            for (int s = 0; s < table.HighWater; s++)
                if (table.Previous[s].Alive && table.Cold(s) is { IsPlayer: false, Riding: null }) return s;

            return -1;
        }
    }

    static WeaponStationDefinition Gun(WeaponOperator by) => new("gun", new Vector3(0, 8, 0), 0)
    {
        Operator = by, Targeting = Hostile.Instance,
        Places = [new WeaponPlace(Vector3.Zero) { Weapon = TestVehicles.Rifle.Weapon! with { Carriage = new CarriageDefinition { TurnRate = 3, Down = 1.4f } } }],
    };

    static readonly Dictionary<string, VehicleDefinition> Definitions = new(All)
    {
        [Guns] = WagonDefinition with
        {
            Id = Guns, Name = "Armed wagon", Weapons = [Gun(WeaponOperator.Seat(WagonGunner))],
            Seats = [new SeatDefinition(new Vector3(-4, 4, 8)) { Name = "Passenger" }, new SeatDefinition(new Vector3(0, 4, -8)) { Name = "Gunner" }],
        },
        // The combat AI fights with this one where nothing hangs on it.
        [Car] = TowableDefinition with { Id = Car, Name = "Armed car", Weapons = [Gun(WeaponOperator.Driver)], Hitch = WagonDefinition.Hitch },
    };

    static (SimWorld Sim, Vehicle Head, Vehicle Wagon) Armed(string head = Lorry)
    {
        var sim = new SimWorld(definitions: Definitions, combat: true);
        sim.World.SystemOf<CombatSystem>()!.Memory = new Meitou.Simulation.Dialogue.SquadMemory();
        var (first, all, _) = Train(sim, head, Guns);
        for (int seat = 0; seat < 2; seat++) Assert.True(sim.Seat(all[0].Id, sim.AddCharacter(60, all[0].Position.Z + 20 * seat, player: true), seat));
        sim.RunSeconds(VehicleExits.GraceSeconds + 1);
        return (sim, first, all[0]);
    }

    /// <summary>
    /// <paramref name="seconds"/> in which <paramref name="struck"/> are hit all the time.
    /// </summary>
    static void Strike(SimWorld sim, float seconds, params Vehicle[] struck)
    {
        for (int tick = 0; tick < seconds * 30; tick++)
            sim.InTick(world =>
            {
                foreach (var v in struck) VehicleCombat.Hurt(world, v);
            });
    }

    static CharacterId[] Riders(Vehicle v) => [.. v.Riders.Where(r => !r.IsNone)];

    [Fact]
    public void TheCombatAiLeavesATrainWhereItStandsAndTakesItsHeadOnceItIsAlone()
    {
        var (sim, car, wagon) = Armed(Car);
        using var _ = sim;
        var at = car.Position;
        sim.AddCharacter(car.Position.X + 250, car.Position.Z + 250);
        Strike(sim, 5, car, wagon);
        Assert.False(VehicleCombat.Drives(car));
        Assert.True(Vector3.Distance(at, car.Position) < 5, $"moved {Vector3.Distance(at, car.Position)}");
        Assert.True(car.Stations[0].Weapons[0].Shots > 0 && wagon.Stations[0].Weapons[0].Shots > 0, "the gunners hold their fire");

        sim.Send(tick => new UncoupleVehicle(wagon.Id) { Tick = tick });
        Strike(sim, 3, car, wagon);
        Assert.True(VehicleCombat.Drives(car));
    }

    /// <summary>
    /// Left to themselves those of a standing train who are in a fight get out to it, but for a gunner at work; the stance of the one that tows keeps
    /// them all in.
    /// </summary>
    [Theory]
    [InlineData(CombatStance.Auto)]
    [InlineData(CombatStance.Evade)]
    public void ItsRidersGetOutToAFightUnlessTheOneThatTowsKeepsOutOfIt(CombatStance stance)
    {
        var (sim, lorry, wagon) = Armed();
        using var _ = sim;
        sim.Send(tick => new SetCombatStance(lorry.Id, stance) { Tick = tick });
        sim.Run(1);
        CharacterId driver = lorry.Driver, passenger = wagon.Riders[0], gunner = wagon.Riders[WagonGunner];
        for (int tick = 0; tick < 5 * 30; tick++)
            sim.InTick(world =>
            {
                foreach (var rider in new[] { driver, passenger, gunner })
                    if (world.Characters.TryResolveNext(rider, out int slot)) world.Characters.Cold(slot)!.InCombat = true;
            });

        bool kept = stance != CombatStance.Auto;
        Assert.Equal(kept ? [driver] : [], Riders(lorry));
        Assert.Equal(kept ? [passenger, gunner] : [gunner], Riders(wagon));
    }

    [Fact]
    public void AnAttackOrderToTheDriverIsTheTowedOnesGunnersToo()
    {
        var (sim, lorry, wagon) = Armed();
        using var _ = sim;
        var foe = sim.AddCharacter(200, 200);
        sim.Send(tick => new AttackOrder([lorry.Driver], foe) { Tick = tick, Picked = true });
        sim.Run(2);
        Assert.Equal(foe, wagon.Stations[0].Ordered);
        Assert.False(lorry.Driver.IsNone);

        sim.Send(tick => new StopCommand([lorry.Driver]) { Tick = tick });
        sim.Run(2);
        Assert.True(wagon.Stations[0].Ordered.IsNone);
    }

    /// <summary>
    /// A shot past the heads of their own, on any vehicle of the train, hits none of them.
    /// </summary>
    [Fact]
    public void AStrayBoltFliesPastTheRestOfTheTrain()
    {
        var (sim, lorry, wagon) = Armed();
        using var _ = sim;
        bool Passes(CharacterId victim)
        {
            var hit = new PendingHit { Source = CombatHitSource.Projectile, Attacker = wagon.Riders[WagonGunner], Victim = victim };
            VehicleRiders.Crossfire(sim.World, ref hit);
            return hit.Cancelled;
        }

        Assert.True(Passes(lorry.Driver) && Passes(wagon.Riders[0]));
        sim.Send(tick => new UncoupleVehicle(wagon.Id) { Tick = tick });
        sim.Run(1);
        Assert.False(Passes(lorry.Driver));
    }
}
