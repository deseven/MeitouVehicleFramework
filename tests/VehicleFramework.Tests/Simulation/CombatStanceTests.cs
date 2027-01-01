using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Dialogue;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// What the player lets the combat AI do with a vehicle (<see cref="CombatStance"/>): its own choice, only keep out of the way, or nothing; under the
/// last two its riders stay in their seats, its gunners shoot on, and the player's orders are carried out as ever.
/// </summary>
public class CombatStanceTests
{
    const string GunCar = "test-stance-car", GunHeli = "test-stance-heli", GunWalker = "test-stance-walker", GunSteamer = "test-stance-steamer", GunElectric = "test-stance-electric";
    const int Driver = 0, Passenger = 1;

    static readonly WeaponDefinition Rifle = TestVehicles.Rifle.Weapon! with { Carriage = new CarriageDefinition { TurnRate = 3, Down = 1.4f } };

    /// <summary>
    /// <paramref name="kind"/> with a gun its driver works that turns all round, down to what is under it, and needs no ammunition: one that can fight.
    /// </summary>
    static VehicleDefinition Armed(string id, VehicleDefinition kind) => kind with
    {
        Id = id,
        Weapons =
        [
            new WeaponStationDefinition("gun", new Vector3(0, 5, 0), 0)
            {
                Operator = WeaponOperator.Driver, Places = [new WeaponPlace(Vector3.Zero) { Weapon = Rifle }], Targeting = Hostile.Instance,
            },
        ],
    };

    static readonly Dictionary<string, VehicleDefinition> Definitions = new(TestVehicles.All)
    {
        [GunCar] = Armed(GunCar, TestVehicles.CarDefinition),
        [GunHeli] = Armed(GunHeli, TestVehicles.HeliDefinition),
        [GunWalker] = Armed(GunWalker, TestVehicles.WalkerDefinition),
        [GunSteamer] = Armed(GunSteamer, TestDrives.SlowSteamCar),
    };

    /// <summary>
    /// Whoever is not the player's: a target choice that needs neither senses nor factions.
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

    static SimWorld Fight()
    {
        var sim = new SimWorld(definitions: Definitions, combat: true);
        sim.World.SystemOf<CombatSystem>()!.Memory = new SquadMemory();
        return sim;
    }

    static Vehicle Manned(SimWorld sim, string kind, float x = 0, float z = 0, bool passenger = false)
    {
        var v = sim.Get(sim.Spawn(kind, x, z));
        Assert.True(sim.Seat(v.Id, sim.AddCharacter(x - 40, z, player: true), Driver));
        if (passenger) Assert.True(sim.Seat(v.Id, sim.AddCharacter(x + 40, z, player: true), Passenger));
        return v;
    }

    static void Stand(SimWorld sim, Vehicle v, CombatStance stance) => sim.Send(tick => new SetCombatStance(v.Id, stance) { Tick = tick });

    static CharacterCold Cold(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!;
    }

    /// <summary>
    /// <paramref name="seconds"/> of <paramref name="foes"/> attacking <paramref name="attacked"/>: their squads hold its driver for an enemy, and it is
    /// struck all the time. <paramref name="watch"/>: called after every tick.
    /// </summary>
    static void Attack(SimWorld sim, float seconds, CharacterId[] foes, Vehicle[] attacked, Action? watch = null)
    {
        for (int tick = 0; tick < seconds / sim.World.TickSeconds; tick++)
        {
            sim.InTick(world =>
            {
                var memory = world.SystemOf<CombatSystem>()!.Memory!;
                foreach (var v in attacked)
                {
                    VehicleCombat.Hurt(world, v);
                    foreach (var foe in foes)
                        if (!v.Driver.IsNone) memory.Flag(world, Cold(sim, foe).SquadId, v.Driver, MemoryTag.TempEnemy);
                }
            });
            watch?.Invoke();
        }
    }

    static bool Driven(Vehicle v) => VehicleCombat.Drives(v);

    static Vehicle Up(SimWorld sim, string kind)
    {
        var v = Manned(sim, kind);
        if (v.Flight is null) return v;

        sim.Send(tick => new FlightModeOrder(v.Id, FlightMode.Hover) { Tick = tick });
        sim.Run(1);
        sim.Vehicles.DriveTo(v.Id, new Vector3(0, SimWorld.Ground, 50));
        sim.RunSeconds(25);
        Assert.Equal(FlightPhase.Hover, v.Flight.Phase);
        return v;
    }

    [Theory]
    [InlineData(GunCar)]
    [InlineData(GunHeli)]
    [InlineData(GunWalker)]
    public void AnArmedOneFightsLeftToItselfAvoidsToldToEvadeAndStaysWhereItIsToldNothing(string kind)
    {
        CombatMode[] avoiding = [CombatMode.GroundAvoid, CombatMode.AirAvoid, CombatMode.MechAvoid];
        foreach (var stance in Enum.GetValues<CombatStance>())
        {
            using var sim = Fight();
            var v = Up(sim, kind);
            Stand(sim, v, stance);
            sim.RunSeconds(1);
            var foe = sim.AddCharacter(v.Position.X + 200, v.Position.Z + 200);
            var from = v.Position;
            var modes = new HashSet<CombatMode>();
            bool driven = false;
            float moved = 0;
            Attack(sim, 8, [foe], [v], () =>
            {
                if (v.Combat is { Engaged: true, Mode: not CombatMode.None } state) modes.Add(state.Mode);
                driven |= Driven(v);
                moved = MathF.Max(moved, Vector2.Distance(new(v.Position.X, v.Position.Z), new(from.X, from.Z)));
            });

            Assert.Equal(CombatStance.Off != stance, driven);
            if (stance == CombatStance.Off)
            {
                Assert.Empty(modes);
                Assert.True(moved < 30, $"{kind} went {moved} on its own");
                Assert.True(v.Stations[0].Weapons[0].Shots > 0, "its gunner holds its fire");
            }
            else
            {
                var mode = Assert.Single(modes);
                Assert.Equal(stance == CombatStance.Evade, avoiding.Contains(mode));
            }

            Assert.False(v.Driver.IsNone);
        }
    }

    [Fact]
    public void AStanceChangedInAFightIsTakenUpAtOnce()
    {
        using var sim = Fight();
        var v = Up(sim, GunCar);
        var foe = sim.AddCharacter(150, 150);
        Attack(sim, 4, [foe], [v]);
        Assert.Equal(CombatMode.GroundRange, v.Combat!.Mode);

        Stand(sim, v, CombatStance.Evade);
        Attack(sim, 0.1f, [foe], [v]);
        Assert.Equal(CombatMode.GroundAvoid, v.Combat.Mode);
        Attack(sim, 2, [foe], [v]);
        Assert.True(Driven(v));

        Stand(sim, v, CombatStance.Off);
        Attack(sim, 0.1f, [foe], [v]);
        Assert.False(v.Combat.Engaged);
        Assert.Null(v.Route.Goal);
        Attack(sim, 5, [foe], [v]);
        Assert.False(Driven(v));
        Assert.True(v.GroundSpeed < 5, $"still at {v.GroundSpeed}");

        Stand(sim, v, CombatStance.Auto);
        Attack(sim, 1, [foe], [v]);
        Assert.Equal(CombatMode.GroundRange, v.Combat.Mode);
    }

    /// <summary>
    /// Without its steam up it goes nowhere, and the AI leaves it alone as it does one out of fuel; once it is, it fights like any.
    /// </summary>
    [Fact]
    public void TheCombatAiDrivesASteamOneOnlyOnceItsSteamIsUp()
    {
        using var sim = Fight();
        var v = Manned(sim, GunSteamer);
        var foe = sim.AddCharacter(150, 150);
        Attack(sim, 5, [foe], [v], () => Assert.False(Driven(v)));
        Assert.True(v.Heating);

        TestDrives.Heat(sim, v);
        Attack(sim, 5, [foe], [v]);

        Assert.True(Driven(v));
        Assert.Equal(CombatMode.GroundRange, v.Combat!.Mode);
    }

    /// <summary>
    /// One that is plugged in stays so: its gunner fights from where it stands, and the AI has it once it is unplugged.
    /// </summary>
    [Fact]
    public void TheCombatAiLeavesOnePluggedInWhereItIs()
    {
        var town = new TestTown();
        using var sim = town.World(combat: true, Armed(GunElectric, TestDrives.ElectricCar));
        sim.World.SystemOf<CombatSystem>()!.Memory = new SquadMemory();
        town.Found(sim, "Town", new Vector3(0, SimWorld.Ground, 0), 1000, TestTown.Generator);
        var v = Manned(sim, GunElectric);
        sim.RunSeconds(2);
        void Plug(bool on)
        {
            sim.Send(tick => new PlugVehicle(v.Id, on) { Tick = tick });
            sim.Run(1);
        }

        Plug(true);
        var foe = sim.AddCharacter(150, 150);
        Attack(sim, 5, [foe], [v], () => Assert.False(Driven(v)));
        Assert.NotNull(v.Plug);

        Plug(false);
        Attack(sim, 5, [foe], [v]);
        Assert.True(Driven(v));
    }

    /// <summary>
    /// The developer's setting is over the stance while it is not on its own choice.
    /// </summary>
    [Fact]
    public void TheConsolesSettingIsOverTheStance()
    {
        using var sim = Fight();
        var v = Manned(sim, GunCar);
        v.CombatStance = CombatStance.Off;
        Assert.True(CombatSetting.Of(v).Off);

        sim.InTick(world => sim.Vehicles.Combat.Set(world, v, new CombatSetting(false, CombatMode.GroundRange)));
        Assert.Equal(new CombatSetting(false, CombatMode.GroundRange), CombatSetting.Of(v));

        sim.InTick(world => sim.Vehicles.Combat.Set(world, v, CombatSetting.Auto));
        Assert.True(CombatSetting.Of(v).Off);
        v.CombatStance = CombatStance.Evade;
        Assert.Equal(new CombatSetting(false, CombatMode.GroundAvoid), CombatSetting.Of(v));
    }

    /// <summary>
    /// No speed limit holds in the AI's hands: the fight goes the same way with one.
    /// </summary>
    [Fact]
    public void TheCombatAiDrivesTheSameWhateverTheSpeedLimit()
    {
        List<Vector3> Fought(SpeedLimit limit)
        {
            using var sim = Fight();
            var v = Manned(sim, GunCar);
            sim.Send(tick => new SetSpeedLimit(v.Id, limit) { Tick = tick });
            sim.RunSeconds(1);
            var foe = sim.AddCharacter(100, 100);
            var way = new List<Vector3>();
            Attack(sim, 12, [foe], [v], () =>
            {
                Assert.False(VehicleOrders.Ordered(v));
                way.Add(v.Position);
            });

            Assert.True(Driven(v));
            return way;
        }

        var free = Fought(SpeedLimit.Max);
        Assert.True(free.Max(at => Vector3.Distance(free[0], at)) > 50, "it hardly moved");
        Assert.Equal(free, Fought(SpeedLimit.Quarter));
    }

    /// <summary>
    /// A rider in a fight of its own in a car that stands: it gets out to fight, but told to keep out of fights it stays, in an open seat too.
    /// </summary>
    [Theory]
    [InlineData(TestVehicles.Car, CombatStance.Auto, false)]
    [InlineData(TestVehicles.Car, CombatStance.Evade, true)]
    [InlineData(TestVehicles.Car, CombatStance.Off, true)]
    [InlineData(TestVehicles.Bike, CombatStance.Auto, false)]
    [InlineData(TestVehicles.Bike, CombatStance.Off, true)]
    [InlineData(TestVehicles.Boat, CombatStance.Off, true)]
    public void RidersInAFightGetOutOfAStandingOneOnlyLeftToThemselves(string kind, CombatStance stance, bool stays)
    {
        bool sea = kind == TestVehicles.Boat;
        using var sim = new SimWorld(definitions: Definitions, combat: true, lakeBed: sea ? -100 : null);
        var v = Manned(sim, kind, sea ? FlatGround.LakeCentre.X : 0, passenger: kind != TestVehicles.Bike);
        Stand(sim, v, stance);
        sim.RunSeconds(VehicleExits.GraceSeconds + 1);
        var riders = v.Riders.Where(r => !r.IsNone).ToArray();
        for (int tick = 0; tick < 5 / sim.World.TickSeconds; tick++)
            sim.InTick(_ =>
            {
                foreach (var rider in riders) Cold(sim, rider).InCombat = true;
            });

        Assert.Equal(stays ? riders : [], v.Riders.Where(r => !r.IsNone));
    }

    /// <summary>
    /// The player's own word is done whatever the stance: out of the seat, at somebody, away.
    /// </summary>
    [Theory]
    [InlineData(CombatStance.Evade)]
    [InlineData(CombatStance.Off)]
    public void ThePlayersOrdersAreCarriedOutUnderAnyStance(CombatStance stance)
    {
        using var sim = Fight();
        var v = Manned(sim, TestVehicles.Car, passenger: true);
        var other = Manned(sim, TestVehicles.Car, 400, passenger: true);
        foreach (var car in new[] { v, other }) Stand(sim, car, stance);
        sim.RunSeconds(VehicleExits.GraceSeconds + 1);
        var foe = sim.AddCharacter(150, 150);
        var (leaving, attacking) = (v.Riders[Passenger], other.Riders[Passenger]);

        sim.Send(tick => new LeaveVehicleOrder([leaving]) { Tick = tick });
        sim.Send(tick => new AttackOrder([attacking], foe) { Tick = tick, Picked = true });
        Attack(sim, 6, [foe], [v, other]);
        Assert.True(v.Riders[Passenger].IsNone);
        Assert.True(other.Riders[Passenger].IsNone);
        Assert.False(v.Driver.IsNone || other.Driver.IsNone);

        var goal = v.Position + new Vector3(0, 0, -1500);
        sim.Send(tick => new MoveOrder([v.Driver], goal) { Tick = tick });
        Attack(sim, 1, [foe], [v]);
        Assert.True(VehicleOrders.Ordered(v));
        Attack(sim, 30, [foe], [v]);
        Assert.True(Vector2.Distance(new(v.Position.X, v.Position.Z), new(goal.X, goal.Z)) < (stance == CombatStance.Off ? 100 : 1000), $"at {v.Position}");
    }

    /// <summary>
    /// A move order given in the fight is still the player's once the fight is over: driven on by the way it had, not the AI's drive to a place of
    /// its own, and stopped by the player's stop.
    /// </summary>
    [Fact]
    public void AnOrderGivenInAFightIsStillThePlayersAfterIt()
    {
        using var sim = Fight();
        var v = Manned(sim, GunCar);
        sim.RunSeconds(1);
        var foe = sim.AddCharacter(150, 150);
        Attack(sim, 4, [foe], [v]);
        Assert.True(Driven(v));

        var goal = new Vector3(0, SimWorld.Ground, -20000);
        sim.Send(tick => new MoveOrder([v.Driver], goal) { Tick = tick });
        Attack(sim, 1, [foe], [v]);
        Assert.True(v.Combat is { Engaged: true } && v.Route.Goal == goal);
        int seconds = 0;
        for (; v.Combat is { Engaged: true } && seconds < 120; seconds++)
        {
            sim.RunSeconds(1);
            Assert.True(VehicleOrders.Ordered(v), $"no order of the player's any more after {seconds} s");
        }

        Assert.InRange(seconds, 1, 119);
        Assert.Equal(goal, v.Route.Goal);
        sim.Send(tick => new StopVehicle(v.Id) { Tick = tick });
        sim.RunSeconds(8);
        Assert.True(v.Route.Goal is null && v.GroundSpeed < 1, $"still at {v.GroundSpeed}");
    }

    /// <summary>
    /// One of a group attacked while another is told to do nothing: that one stays, and its mates fight on, for it too.
    /// </summary>
    [Fact]
    public void MembersOfDifferentStancesDoNotBreakTheGroupForTheOthers()
    {
        using var sim = Fight();
        var group = new[] { Manned(sim, GunCar), Manned(sim, GunCar, 120), Manned(sim, GunCar, 240) };
        foreach (var v in group) v.Convoy = 7;
        Stand(sim, group[0], CombatStance.Off);
        Stand(sim, group[1], CombatStance.Evade);
        sim.RunSeconds(1);
        var from = group[0].Position;
        var foe = sim.AddCharacter(-150, 100);
        var modes = new HashSet<(int, CombatMode)>();
        float moved = 0;

        // Only the one that does nothing is attacked.
        Attack(sim, 10, [foe], [group[0]], () =>
        {
            for (int i = 0; i < group.Length; i++)
                if (group[i].Combat is { Engaged: true } state) modes.Add((i, state.Mode));
            moved = MathF.Max(moved, Vector3.Distance(group[0].Position, from));
        });

        Assert.Equal([(1, CombatMode.GroundAvoid), (2, CombatMode.GroundRange)], modes.Where(m => m.Item2 != CombatMode.None).Order());
        Assert.True(moved < 30, $"it went {moved}");
        Assert.All(group, v => Assert.False(v.Driver.IsNone));

        // The fight over, they go back to their places and are free again.
        sim.RunSeconds(40);
        Assert.All(group, v => Assert.False(v.Combat is { Engaged: true } or { Fighting: true }));
    }
}
