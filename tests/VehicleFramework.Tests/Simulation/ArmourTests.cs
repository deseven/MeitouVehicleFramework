using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Simulation;

/// <summary>
/// The armour plates (<see cref="VehicleDefinition.Plates"/>) over the test car's: what they keep from those behind them, what breaks them and what
/// mends them. The car's plates stand along both of its sides, an endless one across its nose.
/// </summary>
public sealed class ArmourTests
{
    const string Armoured = "test-armoured";
    const int Right = 0, Left = 1, Nose = 2;
    const float PlateHealth = 500, Half = 20, Low = -10, High = 40, Side = 12;

    static readonly VehiclePart WholeLook = new("whole.mesh"), DamagedLook = new("damaged.mesh"), BrokenLook = new("broken.mesh");

    static VehicleDefinition Definition { get; } = TestVehicles.CarDefinition with
    {
        Id = Armoured,
        Plates =
        [
            new ArmourPlate(new Vector3(Side, Low, -Half), new Vector3(Side + 1, High, Half), PlateHealth) { Part = WholeLook, Damaged = DamagedLook, Broken = BrokenLook },
            new ArmourPlate(new Vector3(-Side - 1, Low, -Half), new Vector3(-Side, High, Half), PlateHealth),
            new ArmourPlate(new Vector3(-Side, Low, Half), new Vector3(Side, High, Half + 1), float.PositiveInfinity),
        ],
    };

    static SimWorld World(byte[]? save = null, IReadOnlyDictionary<string, VehicleDefinition>? definitions = null) =>
        new(definitions: definitions ?? new Dictionary<string, VehicleDefinition> { [Armoured] = Definition }, save: save);

    /// <summary>
    /// Whether a hit carrying <paramref name="damage"/> (a share each cut, blunt and pierce) is let through to land.
    /// </summary>
    static bool Lands(SimWorld sim, CharacterId attacker, CharacterId victim, float damage, CombatHitSource source = CombatHitSource.Projectile, int sequence = 1)
    {
        var hit = new PendingHit { Source = source, Attacker = attacker, Victim = victim, Sequence = sequence, Packet = new DamagePacket { Cut = damage / 2, Blunt = damage / 4, Pierce = damage / 4 } };
        sim.InTick(world => sim.Vehicles.HitLanding(world, ref hit));
        return !hit.Cancelled;
    }

    [Theory]
    [InlineData(CombatHitSource.Projectile)]
    [InlineData(CombatHitSource.Melee)]
    public void APlateTakesTheHitsOnThoseBehindItUntilItIsBroken(CombatHitSource source)
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Armoured));
        CharacterId archer = sim.AddCharacter(60, 0), rider = sim.AddCharacter(-5, 0);
        // A held seat's rider is out of every blow's reach as it is: for one, the victim stands between the plates.
        if (source == CombatHitSource.Projectile) Assert.True(sim.Seat(v.Id, rider));

        Assert.False(Lands(sim, archer, rider, 300, source, 1));
        Assert.Equal(300, v.PlateDamage[Right], 0.01f);
        Assert.False(Lands(sim, archer, rider, 300, source, 2));
        Assert.Equal(PlateHealth, v.PlateDamage[Right]);

        Assert.True(Lands(sim, archer, rider, 300, source, 3));
        Assert.Equal((0, 0), (v.Damage, v.PlateDamage[Left]));
    }

    [Fact]
    public void APlateCoversThoseInItsShadowAndStopsNobodyWithin()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Armoured));
        CharacterId archer = sim.AddCharacter(60, 0), behind = sim.AddCharacter(-60, 0), aside = sim.AddCharacter(-60, 200), rider = sim.AddCharacter(-30, 0);
        Assert.True(sim.Seat(v.Id, rider));

        Assert.False(Lands(sim, archer, behind, 50, sequence: 1));
        Assert.True(Lands(sim, archer, aside, 50, sequence: 2));
        Assert.True(Lands(sim, rider, archer, 50, sequence: 3));
        Assert.Equal((50, 0), (v.PlateDamage[Right], v.PlateDamage[Left]));
    }

    [Fact]
    public void ABoltStoppedAtTwoBehindAPlateHurtsItOnce()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Armoured));
        CharacterId archer = sim.AddCharacter(60, 0), one = sim.AddCharacter(-30, 0), other = sim.AddCharacter(-50, 0);

        Assert.False(Lands(sim, archer, one, 50, sequence: 7));
        Assert.False(Lands(sim, archer, other, 50, sequence: 7));
        Assert.Equal(50, v.PlateDamage[Right]);
        Assert.False(Lands(sim, archer, other, 50, sequence: 8));
        Assert.Equal(100, v.PlateDamage[Right]);

        // One that breaks the plate is spent as well, though nothing stands before the next one now.
        var within = sim.AddCharacter(-5, 0);
        Assert.False(Lands(sim, archer, one, PlateHealth, sequence: 9));
        Assert.False(Lands(sim, archer, within, 50, sequence: 9));
        Assert.True(Lands(sim, archer, within, 50, sequence: 10));
    }

    [Fact]
    public void APlateTurnsWithItsVehicleAndAnEndlessOneNeverBreaks()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Armoured, yaw: MathF.PI / 2));   // its nose to +X
        CharacterId archer = sim.AddCharacter(60, 0), behind = sim.AddCharacter(-60, 0);

        for (int shot = 1; shot <= 3; shot++) Assert.False(Lands(sim, archer, behind, 10 * PlateHealth, sequence: shot));
        Assert.All(v.PlateDamage, damage => Assert.Equal(0, damage));
    }

    [Fact]
    public void ARampsPlateCoversOnlyWhileTheRampIsUp()
    {
        var ramped = Definition with
        {
            Ramps = [new RampDefinition(new Vector3(0, 0, Half), 10, 20)],
            Plates = [Definition.Plates[Right] with { Ramp = 0 }],
        };
        using var sim = World(definitions: new Dictionary<string, VehicleDefinition> { [Armoured] = ramped });
        var v = sim.Get(sim.Spawn(Armoured));
        CharacterId archer = sim.AddCharacter(60, 0), behind = sim.AddCharacter(-60, 0);

        Assert.False(Lands(sim, archer, behind, 50, sequence: 1));
        v.Ramps[0].Lowered = 0.5f;
        Assert.True(Lands(sim, archer, behind, 50, sequence: 2));
    }

    [Fact]
    public void ABlowOnTheVehicleIsItsPlatesUntilThatIsBroken()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Armoured));
        var side = v.Position + new Vector3(Side, -5, 0);
        var basher = sim.AddCharacter(20, 0);

        bool taken = false;
        sim.InTick(world => taken = sim.Vehicles.Armour.Bashed(world, v, side, 14, PlateHealth, basher));
        Assert.True(taken);
        Assert.Equal(PlateHealth, v.PlateDamage[Right]);
        Assert.NotEqual(long.MinValue, v.Combat?.HurtTick ?? long.MinValue);

        sim.InTick(world => taken = sim.Vehicles.Armour.Bashed(world, v, side, 14, PlateHealth, basher));
        Assert.False(taken);
    }

    [Fact]
    public void ABurstOnAPlateHurtsItAndNeitherTheVehicleNorThoseBehind()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Armoured));
        var blast = new BlastDefinition { Damage = 200, Impulse = 0 };
        var behind = sim.AddCharacter(-Side - 10, 0);
        var point = v.Position + new Vector3(Side + 2, 5, 0);

        List<(int Slot, float Share)> struck = [];
        sim.InTick(world => struck = sim.Vehicles.Burst(world, blast, point, -1, 1));
        Assert.Empty(struck);
        Assert.Equal(0, v.Damage);
        Assert.True(v.PlateDamage[Right] > 0);

        sim.Send(tick => new DamagePlate(v.Id, Right, PlateHealth) { Tick = tick });
        sim.Send(tick => new DamagePlate(v.Id, Left, PlateHealth) { Tick = tick });
        sim.Run(1);
        sim.InTick(world => struck = sim.Vehicles.Burst(world, blast, point, -1, 2));
        Assert.NotEmpty(struck);
        Assert.True(v.Damage > 0);
        Assert.True(sim.World.Characters.TryResolveNext(behind, out _));
    }

    /// <summary>
    /// The game's own debug explosion strikes characters only: the framework has it strike vehicles, their plates first.
    /// </summary>
    [Fact]
    public void TheGamesDebugExplosionHurtsPlatesThenTheVehicleWithinItsRadius()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Armoured));
        var beside = new Vector2(v.Position.X + Side + 6, v.Position.Z);
        void Explode(Vector2 at, float damage) => sim.Send(tick => new DebugExplode(at, Radius: 60, Damage: damage) { Tick = tick });

        Explode(beside + new Vector2(200, 0), 100);
        Explode(beside, float.NaN);
        sim.Run(2);
        Assert.Equal((0, 0), (v.Damage, v.PlateDamage[Right]));

        Explode(beside, 100);
        sim.Run(2);
        Assert.InRange(v.PlateDamage[Right], 35, 100);
        Assert.Equal(0, v.Damage);

        sim.Send(tick => new DamagePlate(v.Id, Right, PlateHealth) { Tick = tick });
        Explode(beside, 100);
        sim.Run(2);
        Assert.InRange(v.Damage, 35, 100);
    }

    [Fact]
    public void PlatesKeepTheirDamageInASaveAndAreMendedAfterTheBody()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Armoured));
        ulong whole = sim.Hash();
        sim.Send(tick => new DamagePlate(v.Id, Right, PlateHealth) { Tick = tick });
        sim.Send(tick => new DamagePlate(v.Id, Left, 100) { Tick = tick });
        sim.Hit(v.Id, 50);
        Assert.NotEqual(whole, sim.Hash());

        using var loaded = World(sim.Save());
        var again = Assert.Single(loaded.Vehicles.All);
        Assert.Equal([PlateHealth, 100, 0], again.PlateDamage);

        VehicleArmour.Mend(again, 60);
        Assert.Equal((0, PlateHealth - 10), (again.Damage, again.PlateDamage[Right]));
        VehicleArmour.Mend(again, 10 * PlateHealth);
        Assert.Equal(0, VehicleArmour.Wear(again));
    }

    [Fact]
    public void ASaveOfOtherPlatesLoadsWithThoseThatFit()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Armoured));
        sim.Send(tick => new DamagePlate(v.Id, Right, 400) { Tick = tick });
        sim.Run(1);

        var weaker = Definition with { Plates = [Definition.Plates[Right] with { Health = 300 }] };
        using var loaded = World(sim.Save(), new Dictionary<string, VehicleDefinition> { [Armoured] = weaker });
        Assert.Equal([300], Assert.Single(loaded.Vehicles.All).PlateDamage);
    }

    [Fact]
    public void AnEngineerMendsAVehicleWhoseArmourAloneIsHurt()
    {
        using var sim = World();
        var v = sim.Get(sim.Spawn(Armoured));
        sim.RunSeconds(1);
        sim.Send(tick => new DamagePlate(v.Id, Right, 20) { Tick = tick });
        sim.Run(1);

        var engineer = sim.AddCharacter(v.Position.X + v.Definition.Size.X, v.Position.Z);
        sim.World.Characters.TryResolveNext(engineer, out int slot);
        sim.World.Characters.Cold(slot)!.Stats = new CharacterStats { [StatsEnumerated.Engineering] = 100 };
        sim.Send(tick => new RepairVehicleOrder([engineer], v.Id) { Tick = tick });
        for (int tick = 0; tick < 900 && v.PlateDamage[Right] > 0; tick++) sim.Run(1);

        Assert.Equal(0, v.PlateDamage[Right]);
    }

    [Fact]
    public void APlateLooksDamagedFromItsShareAndBrokenOnlyAtTheEnd()
    {
        var plate = Definition.Plates[Right];
        Assert.Same(WholeLook, plate.Shown(1));
        Assert.Same(WholeLook, plate.Shown(0.51f));
        Assert.Same(DamagedLook, plate.Shown(0.5f));
        Assert.Same(DamagedLook, plate.Shown(0.01f));
        Assert.Same(BrokenLook, plate.Shown(0));
        Assert.Same(WholeLook, (plate with { Damaged = null }).Shown(0.1f));
    }

    [Fact]
    public void AWrongPlateIsAProblem()
    {
        var plate = Definition.Plates[Right];
        Assert.NotNull((Definition with { Plates = [plate with { Health = 0 }] }).Problem());
        Assert.NotNull((Definition with { Plates = [plate with { Max = plate.Min }] }).Problem());
        Assert.NotNull((Definition with { Plates = [plate with { Ramp = 0 }] }).Problem());
        Assert.Null(Definition.Problem());
    }
}
