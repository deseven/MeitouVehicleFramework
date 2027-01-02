using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Items;
using Meitou.Data.Fcs;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A car with weapon stations in the world with the game's combat, its driver and a gunner aboard and somebody to shoot at (<see cref="Scene"/>):
/// what the tests of weapons share. The bolts' flight and hits are the engine's and not looked at here: a shot counts once the game took it.
/// </summary>
static class WeaponScenes
{
    public const string GunCar = "test-gun-car";
    public const int Driver = 0, Passenger = 1;
    /// <summary>
    /// How far ahead of the car a target stands, and how far the short gun reaches (units).
    /// </summary>
    public const float Ahead = 400, ShortRange = 250;

    public static readonly GunDefinition Gun = new() { Range = 800, ShotSpeed = 3000, Interval = 0.5f, Tolerance = 5, Ammo = [TestVehicles.Ammo.Id] };
    public static readonly CarriageDefinition Pintle = new() { Left = 1, Right = 1, Up = 0.6f, TurnRate = 3 };

    /// <summary>
    /// The gun on a pintle of its own that turns a radian each way, drawing <paramref name="draw"/>.
    /// </summary>
    public static WeaponDefinition Pintled(GunDefinition gun, float draw = 0) =>
        GunWeapon.Of(gun) with { Carriage = Pintle, Draw = draw, Muzzle = new Vector3(0, 0, 3) };

    /// <summary>
    /// A mount with <paramref name="weapon"/> built in, facing ahead over the car's middle, worked by <paramref name="operator"/>.
    /// </summary>
    public static WeaponStationDefinition Mount(string id, WeaponDefinition weapon, WeaponOperator @operator) =>
        new(id, new Vector3(0, 5, 0), 0) { Operator = @operator, Places = [new WeaponPlace(Vector3.Zero) { Weapon = weapon }], Targeting = Nearest.Instance };

    /// <summary>
    /// An arm on a carriage of its own carrying the gun and one that reaches less, worked by the passenger.
    /// </summary>
    public static readonly WeaponStationDefinition Arm = new("arm", new Vector3(0, 5, 0), 0)
    {
        Operator = WeaponOperator.Seat(Passenger),
        Carriage = Pintle,
        Places =
        [
            new WeaponPlace(new Vector3(-1, 0, 0)) { Weapon = GunWeapon.Of(Gun) },
            new WeaponPlace(new Vector3(1, 0, 0)) { Weapon = GunWeapon.Of(Gun with { Range = ShortRange }) },
        ],
        Targeting = Nearest.Instance,
    };

    public static readonly WeaponStationDefinition PassengerGun = Mount("gun", Pintled(Gun), WeaponOperator.Seat(Passenger));

    /// <summary>
    /// <see cref="PassengerGun"/> on the game's choice of target.
    /// </summary>
    public static readonly WeaponStationDefinition GameGun = PassengerGun with { Targeting = null };

    /// <summary>
    /// The second kind of ammunition a gun of <see cref="Belted"/> takes, after the first.
    /// </summary>
    public const string Belt = "test-belt";

    /// <summary>
    /// The gun taking the test rounds first and then the belts.
    /// </summary>
    public static readonly GunDefinition Belted = Gun with { Ammo = [TestVehicles.Ammo.Id, Belt] };

    /// <summary>
    /// The passenger's gun with <see cref="Belted"/>'s two kinds of ammunition.
    /// </summary>
    public static readonly WeaponStationDefinition BeltedGun = Mount("gun", Pintled(Belted), WeaponOperator.Seat(Passenger));

    /// <summary>
    /// An arm of two guns that both reach, on the game's choice of target, drawing 2 and 3.
    /// </summary>
    public static readonly WeaponStationDefinition Pair = Arm with
    {
        Places =
        [
            new WeaponPlace(new Vector3(-1, 0, 0)) { Weapon = GunWeapon.Of(Gun) with { Draw = 2 } },
            new WeaponPlace(new Vector3(1, 0, 0)) { Weapon = GunWeapon.Of(Gun) with { Draw = 3 } },
        ],
        Targeting = null,
    };

    public static readonly WeaponStationDefinition FreePair = Pair with { Places = [.. Pair.Places.Select(p => p with { Weapon = p.Weapon! with { Draw = 0 } })] };

    /// <summary>
    /// The nearest live character not riding a vehicle: a target choice that needs neither senses nor factions.
    /// </summary>
    public sealed class Nearest : IWeaponTargeting
    {
        public static readonly Nearest Instance = new();

        public int Choose(StationTick tick)
        {
            var table = tick.World.Characters;
            int best = -1;
            float nearest = float.MaxValue;
            for (int s = 0; s < table.HighWater; s++)
            {
                if (s == tick.Slot || !table.Previous[s].Alive || table.Cold(s) is not { Riding: null }) continue;

                float d = Vector3.DistanceSquared(table.Previous[s].Position, tick.Position);
                if (d < nearest) (best, nearest) = (s, d);
            }

            return best;
        }
    }

    public static readonly ShellDefinition Rocket = new("test-rocket");
    public static readonly TestSalvo Salvoes = new(Rocket) { Ammo = [TestVehicles.Ammo.Id] };
    public static readonly CarriageDefinition Lofted = new() { Left = 1, Right = 1, Up = 1, TurnRate = 3 };

    public static WeaponStationDefinition Salvo(TestSalvo salvo, IWeaponTargeting? targeting) =>
        Mount("rockets", salvo.Weapon() with { Carriage = Lofted }, WeaponOperator.Seat(Passenger)) with { Targeting = targeting };

    public static readonly WeaponStationDefinition RocketStation = Salvo(Salvoes, Nearest.Instance);

    public static Dictionary<string, VehicleDefinition> Definitions(WeaponStationDefinition[] stations, int loads) => new(TestVehicles.All)
    {
        [GunCar] = TestVehicles.CarDefinition with
        {
            Id = GunCar, Weapons = stations, Seats = [.. TestVehicles.CarDefinition.Seats.Select((s, i) => s with { LoadsWeapons = i == loads })],
            Inventory = new InventoryDefinition(4, 4), AmmoStore = new AmmoStoreDefinition(6, 6),
        },
    };

    public static CharacterCold Cold(SimWorld sim, CharacterId id)
    {
        Assert.True(sim.World.Characters.TryResolveNext(id, out int slot));
        return sim.World.Characters.Cold(slot)!;
    }

    /// <summary>
    /// <paramref name="count"/> rounds of ammunition as one item.
    /// </summary>
    public static ItemInstance Rounds(SimWorld sim, int count, string? record = null)
    {
        var item = record is null ? VehicleComponents.Item(sim.Vehicles.Factory, TestVehicles.Ammo)
            : new ItemInstance { Record = record, Name = record, Type = FcsRecordType.Item, Width = 1, Height = 1 };
        (item.Charges, item.MaxCharges) = (count, count);
        return item;
    }

    public static int Count(Inventory? inventory, string? record = null) =>
        Ammunition.Count(inventory, record ?? TestVehicles.Ammo.Id);

    /// <summary>
    /// Puts <paramref name="items"/> into the scene's ammo store in one tick.
    /// </summary>
    public static void Load(Scene range, params ItemInstance[] items) =>
        range.Sim.InTick(_ => Assert.All(items, item => Assert.True(range.V.AmmoStore!.Add(item))));

    public static StationView Shown(SimWorld sim, VehicleId car, int station = 0) => sim.Vehicles.View(sim.World, car)!.Stations[station];

    public static WeaponView Shown(Scene range, int weapon = 0) => Shown(range.Sim, range.Car).Weapons[weapon];

    public static int Shots(Scene range, string station, int weapon = 0) => range.Station(station).Weapons[weapon].Shots;

    public static WeaponState Rockets(Scene range) => range.Station("rockets").Weapons[0];

    /// <summary>
    /// Two more hostiles beside the scene's target at (0, <paramref name="z"/>): a crowd of three within the burst's reach.
    /// </summary>
    public static void Crowd(Scene range, float z)
    {
        range.Hostile(-20, z);
        range.Hostile(20, z);
    }

    /// <summary>
    /// A world with the car armed with <paramref name="stations"/> at the origin facing +z, its driver and passenger seated (both of the player's,
    /// able to be knocked out, with lasting ids) and a character standing at (<paramref name="x"/>, <paramref name="z"/>);
    /// the rider of seat <paramref name="loads"/> loads its weapons by hand (-1: nobody does).
    /// </summary>
    public sealed class Scene : IDisposable
    {
        public SimWorld Sim { get; }
        public VehicleId Car { get; }
        public CharacterId Driver { get; }
        public CharacterId Gunner { get; }
        public CharacterId Target { get; }

        public Scene(WeaponStationDefinition[] stations, float x = 0, float z = Ahead, byte[]? save = null, int loads = -1)
        {
            Sim = new SimWorld(definitions: Definitions(stations, loads), combat: true, save: save);
            Driver = Person(-20, 0);
            Gunner = Person(-20, 10);
            Target = Person(x, z, player: false);
            if (save is not null)
            {
                Car = Sim.Vehicles.All[0].Id;
                return;
            }

            Car = Sim.Spawn(GunCar);
            Assert.True(Sim.Seat(Car, Driver, WeaponScenes.Driver));
            Assert.True(Sim.Seat(Car, Gunner, Passenger));
        }

        /// <summary>
        /// Another character not of the player's standing at (<paramref name="x"/>, <paramref name="z"/>).
        /// </summary>
        public CharacterId Hostile(float x, float z) => Person(x, z, player: false);

        /// <summary>
        /// Puts <paramref name="who"/> at (<paramref name="x"/>, <paramref name="z"/>) at once.
        /// </summary>
        public void Move(CharacterId who, float x, float z) => Sim.InTick(world =>
        {
            Assert.True(world.Characters.TryResolveNext(who, out int slot));
            world.Characters.Next[slot].Position = new Vector3(x, Sim.Walk.GroundHeight(x, z), z);
        });

        CharacterId Person(float x, float z, bool player = true)
        {
            var id = Sim.AddCharacter(x, z, player);
            Cold(Sim, id).Medical = new MedicalState([]);
            Sim.World.LastingIds.GetOrGive(id);
            return id;
        }

        public Vehicle V => Sim.Get(Car);

        public StationState Station(string id) => Array.Find(V.Stations, s => s.Id == id)!;

        public void Arm(CharacterId who, int rounds) => Sim.InTick(_ => Assert.True(Cold(Sim, who).Inventory!.Add(Rounds(Sim, rounds))));

        public void Stock(int rounds) => Sim.InTick(_ => Assert.True(V.Inventories[0].Add(Rounds(Sim, rounds))));

        public void Load(int rounds, string? record = null) => Sim.InTick(_ => Assert.True(V.AmmoStore!.Add(Rounds(Sim, rounds, record))));

        /// <summary>
        /// Sets a switch of weapon <paramref name="weapon"/> of station <paramref name="id"/> at the next tick.
        /// </summary>
        public void Switch(string id, int weapon, WeaponSwitch of, bool on) => Sim.Send(tick => new SetWeaponSwitch(Car, id, weapon, of, on) { Tick = tick });

        /// <summary>
        /// The player's attack order to <paramref name="who"/> at the next tick.
        /// </summary>
        public void Attack(CharacterId who, CharacterId target) =>
            Sim.Send(tick => new AttackOrder([who], target) { Tick = tick, Picked = true });

        public string? Unarmed => MechSight.Unarmed(Sim.World, V);

        public void Dispose() => Sim.Dispose();
    }
}
