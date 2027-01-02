using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Dialogue;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// A world with a mod in it that claims vehicles (<see cref="VehicleClaim"/>) and drives them.
/// </summary>
static class Claims
{
    public const string GunCar = "test-claim-car";

    static readonly Dictionary<string, VehicleDefinition> Definitions = new(TestVehicles.All)
    {
        [GunCar] = TestVehicles.CarDefinition with
        {
            Id = GunCar,
            Weapons =
            [
                new WeaponStationDefinition("gun", new Vector3(0, 5, 0), 0)
                {
                    Operator = WeaponOperator.Driver, Targeting = Hostile.Instance,
                    Places = [new WeaponPlace(Vector3.Zero) { Weapon = TestVehicles.Rifle.Weapon! with { Carriage = new CarriageDefinition { TurnRate = 3, Down = 1.4f } } }],
                },
            ],
        },
    };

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

    /// <summary>
    /// A mod's own system, which runs after the vehicles' one: what it does every tick.
    /// </summary>
    public sealed class Mod : ITickSystem
    {
        public Action<World>? Do;

        public void SlowWorld(World world) => Do?.Invoke(world);
    }

    public static (SimWorld Sim, Mod Mod) World(bool lake = false, bool combat = false)
    {
        var sim = new SimWorld(definitions: Definitions, lakeBed: lake ? -100 : null, combat: combat);
        if (combat) sim.World.SystemOf<CombatSystem>()!.Memory = new SquadMemory();
        var mod = new Mod();
        sim.World.AddSystem(mod);
        return (sim, mod);
    }

    public static (Vehicle V, CharacterId Driver) Manned(SimWorld sim, string kind = TestVehicles.Car, float x = 0, float z = 0)
    {
        var v = sim.Get(sim.Spawn(kind, x, z));
        var driver = sim.AddCharacter(x - 40, z, player: true);
        Assert.True(sim.Seat(v.Id, driver, 0));
        sim.RunSeconds(1);
        return (v, driver);
    }

    public static VehicleClaim? Claim(SimWorld sim, Vehicle v, bool ordered = false)
    {
        VehicleClaim? claim = null;
        sim.InTick(world => claim = sim.Vehicles.Claim(world, v.Id, ordered));
        return claim;
    }

    /// <summary>
    /// <paramref name="v"/> claimed by a mod that steers it at <paramref name="point"/> every tick as long as it may.
    /// </summary>
    public static VehicleClaim Steered(SimWorld sim, Mod mod, Vehicle v, Vector3 point, float speed = 40)
    {
        var claim = Claim(sim, v) ?? throw new InvalidOperationException("not given");
        mod.Do = _ => claim.Steer(point, speed);
        return claim;
    }

    public static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));
}
