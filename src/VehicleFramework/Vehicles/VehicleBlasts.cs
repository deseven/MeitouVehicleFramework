using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Population;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A destroyed vehicle blows up (<see cref="BlastDefinition"/>), under its body at a random
/// point of its footprint's middle part, a big one several times in quick succession over its body: the body is pushed up there, a little aslant (by its mass a car flies or rolls, a heavy hull
/// is bumped); every rider is hurt and thrown out in a random direction; whoever stands on its deck or near it is hurt and knocked
/// away, and the vehicles on its deck or near it are pushed and damaged, both by their distance from the point. A shell's burst
/// (<see cref="Burst"/>) is the same blast at a point of its own, with no vehicle of its own, and a building between it and a bystander or a
/// vehicle shelters that one (<see cref="BuildingCover"/>). Serial phases.
/// </summary>
internal sealed class VehicleBlasts(PopulationData? data, RngPurpose rolls)
{
    /// <summary>
    /// The share of the body's half width and half length the point lies within (a blast is no point: at a corner it would spin a
    /// car several turns a second), and how far from straight up the push may lean (radians).
    /// </summary>
    const float Inner = 0.4f, Lean = 0.35f;
    /// <summary>
    /// The least share of the first blast for what stands on the blown vehicle's deck, the share under which a bystander feels nothing, the
    /// share of the push another vehicle gets at the point, and how long one knocked down by it is out (seconds).
    /// </summary>
    const float DeckShare = 0.3f, LeastShare = 0.05f, OtherPush = 0.5f, KnockOutSeconds = 5;
    /// <summary>
    /// The share of the game's debug explosion at its radius, as for the characters it strikes.
    /// </summary>
    const float DebugEdge = 0.35f;
    /// <summary>
    /// Sets the blast's rolls apart from the crashes' (they share a purpose).
    /// </summary>
    const ulong Salt = 0xB1A57_0000_0000UL;

    /// <summary>
    /// The seconds between two blasts of one vehicle, least and most.
    /// </summary>
    const float GapLeast = 0.15f, GapMost = 0.45f;
    /// <summary>
    /// The share of the body's half width and half length a later blast lies within, and of its half height above or below its middle.
    /// </summary>
    const float Outer = 0.85f, High = 0.6f;
    /// <summary>
    /// The least and the spread of the random factor on a push and a fling (0.7 to 1.3).
    /// </summary>
    const float ForceLeast = 0.7f, ForceSpread = 0.6f;
    /// <summary>
    /// The least and the spread of the angle a rider is thrown up at (degrees), and how far beside an air vehicle's body its seat's side is (units).
    /// </summary>
    const float RiseLeast = 35, RiseSpread = 35, SeatSideGap = 3;

    /// <summary>
    /// <paramref name="v"/> was destroyed: its first blast, and the rest of them set to follow (<see cref="BlastDefinition.Count"/>).
    /// </summary>
    public void Blast(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v)
    {
        if (v.Definition.Explosion is not { } blast) return;

        v.WreckedTick = world.Tick;
        v.BlastFloor = new BlastFloor(v.Position.X, v.Position.Z, world.Walkability.TerrainHeight);
        v.BlastsLeft = blast.Count(v.Definition.Size) - 1;
        One(world, system, physics, v, blast, first: true);
    }

    /// <summary>
    /// Each tick: a big wreck's next blast when its time has come.
    /// </summary>
    public void Step(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v)
    {
        if (v.BlastsLeft <= 0 || world.Tick < v.NextBlast || v.Definition.Explosion is not { } blast) return;

        v.BlastsLeft--;
        One(world, system, physics, v, blast, first: false);
    }

    /// <summary>
    /// One blast. The <paramref name="first"/> is under the body's middle part and throws the riders out; a later one is anywhere
    /// over the body, at a height of its own. Each pushes the body from under its place by the vehicle's push over the square root
    /// of the number of blasts, and does the rest in full round its own place.
    /// </summary>
    void One(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, BlastDefinition blast, bool first)
    {
        var d = v.Definition;
        var half = d.Size / 2;
        ulong key = (ulong)v.Id.Value;
        float spread = first ? Inner : Outer;
        float x = (Roll(world, key, 0) * 2 - 1) * half.X * spread, z = (Roll(world, key, 1) * 2 - 1) * half.Z * spread;
        // Pushed from under the body as it lies: its roof's side when it is on its back.
        bool upright = Vector3.Transform(Vector3.UnitY, v.Rotation).Y >= 0;
        var under = v.Position + Vector3.Transform(new Vector3(x, upright ? -half.Y : half.Y, z), v.Rotation);
        // Where it is seen, heard and felt: in the body, the first at its middle height.
        var point = v.Position + Vector3.Transform(new Vector3(x, first ? 0 : (Roll(world, key, 6) * 2 - 1) * half.Y * High, z), v.Rotation);
        float lean = Roll(world, key, 2) * Lean, turn = Roll(world, key, 3) * MathF.Tau;
        var way = new Vector3(MathF.Sin(lean) * MathF.Cos(turn), MathF.Cos(lean), MathF.Sin(lean) * MathF.Sin(turn));
        float impulse = blast.Push(d.Mass) * (ForceLeast + ForceSpread * Roll(world, key, 4)) / MathF.Sqrt(blast.Count(d.Size));
        var before = v.Velocity;

        (v.BlastTick, v.BlastPoint) = (world.Tick, point);
        v.NextBlast = world.Tick + Math.Max(1, (long)((GapLeast + (GapMost - GapLeast) * Roll(world, key, 7)) / world.TickSeconds));
        var thrown = first ? Riders(world, system, v, blast, before) : [];
        Deck(world, v, blast, point, first ? DeckShare : 0);
        system.Loose(world, v);
        Push(physics, v, under, way, impulse, blast.MaxSpeed);
        Bystanders(world, blast, point, thrown, -1, null, sheltered: at => system.Armour.Between(point, at, burst: true) is not null);
        Others(world, system, physics, v, blast, point, impulse, first ? DeckShare : 0);
    }

    /// <summary>
    /// A shell's burst at <paramref name="point"/> (<see cref="VehicleShells"/>): whoever stands within its reach is hurt, knocked out and
    /// thrown as by a vehicle's blast (own side included), and the vehicles within it are pushed and damaged, all by their distance; a victim not
    /// of the <paramref name="shooter"/>'s faction (a slot; -1: nobody) blames it as for a blow (<see cref="Combat.CombatSystem.ModBlow"/>).
    /// Those riding a vehicle or on its deck are sheltered by it, whoever and whatever has a building of <paramref name="cover"/> between it and
    /// the point by that (null: no buildings), and a bystander behind an armour plate by the plate. <paramref name="key"/> sets its rolls apart. The
    /// characters it struck, with their shares of it.
    /// </summary>
    public List<(int Slot, float Share)> Burst(World world, VehicleSystem system, VehiclePhysics? physics, BlastDefinition blast, Vector3 point,
        int shooter, ulong key, BuildingCover? cover = null)
    {
        var struck = new List<(int Slot, float Share)>();
        Func<Vector3, bool>? sheltered = cover is null ? null : at => cover.Shelters(world, point, at);
        Bystanders(world, blast, point, [], shooter, struck, key, at => sheltered?.Invoke(at) == true || system.Armour.Between(point, at, burst: true) is not null);
        if (physics is not null) Others(world, system, physics, null, blast, point, blast.Impulse, 0, sheltered);
        return struck;
    }

    /// <summary>
    /// The game's debug explosion (the console's <c>explode</c>, "explode-click"), which itself strikes characters only: the vehicles within its
    /// radius of its point on the ground, their plates first, take its damage by their distance and are pushed as much less or more than by a
    /// destroyed vehicle's blast as it does less or more damage. One with numbers that are none does nothing, as in the game.
    /// </summary>
    public void Debug(World world, VehicleSystem system, VehiclePhysics physics, DebugExplode explosion)
    {
        if (!float.IsFinite(explosion.At.X) || !float.IsFinite(explosion.At.Y) || !float.IsFinite(explosion.Radius) || !float.IsFinite(explosion.Damage)
            || explosion.Radius <= 0 || explosion.Damage <= 0)
            return;

        var usual = BlastDefinition.Default;
        var blast = usual with
        {
            Reach = explosion.Radius, Damage = explosion.Damage, Edge = DebugEdge, Impulse = usual.Impulse * explosion.Damage / usual.Damage,
        };
        var point = new Vector3(explosion.At.X, world.Walkability.TerrainHeight(explosion.At.X, explosion.At.Y), explosion.At.Y);
        Others(world, system, physics, null, blast, point, blast.Impulse, 0);
    }

    /// <summary>
    /// <paramref name="impulse"/> (N·s) on <paramref name="v"/>'s body at <paramref name="point"/> along <paramref name="way"/>, no
    /// more than gives it <paramref name="maxSpeed"/> (m/s).
    /// </summary>
    static void Push(VehiclePhysics physics, Vehicle v, Vector3 point, Vector3 way, float impulse, float maxSpeed)
    {
        var body = physics.Simulation.Bodies[v.Body];
        if (body.Kinematic) return;

        // 10 units a metre.
        body.Awake = true;
        HullInertia.Strike(v, body, way * (MathF.Min(impulse, maxSpeed * v.Mass) * 10), point - body.Pose.Position);
    }

    /// <summary>
    /// Every rider takes the whole blast and is thrown out over the body (an air vehicle's by its seat's side), on from the vehicle's
    /// motion in a direction of its own, 35 to 70 degrees up; its fall hurts it too (<see cref="FlightFalls"/>). Who was thrown.
    /// </summary>
    HashSet<CharacterId> Riders(World world, VehicleSystem system, Vehicle v, BlastDefinition blast, Vector3 before)
    {
        var table = world.Characters;
        var d = v.Definition;
        var thrown = new HashSet<CharacterId>();
        for (int s = 0; s < v.Riders.Length; s++)
        {
            var id = v.Riders[s];
            if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { } cold) continue;

            thrown.Add(id);
            ulong key = Rng.Key(id);
            Injure(world, slot, cold, blast, 1, key, 0);
            var place = d.Seats[s];
            var over = v.Flight is null ? place.Position + new Vector3(0, d.Size.Y, 0)
                : place.Position with { X = (place.Side == 0 ? -1 : place.Side) * (d.Size.X / 2 + SeatSideGap) };
            var at = v.Position + Vector3.Transform(over, v.Rotation);
            float turn = Roll(world, key, 2) * MathF.Tau, rise = (RiseLeast + RiseSpread * Roll(world, key, 3)) * MathF.PI / 180;
            var fling = before + new Vector3(MathF.Cos(rise) * MathF.Cos(turn), MathF.Sin(rise), MathF.Cos(rise) * MathF.Sin(turn))
                * (blast.Fling * (ForceLeast + ForceSpread * Roll(world, key, 4)));
            VehicleRiders.Throw(world, v, s, slot, cold, at, fling, FlightFalls.Down(world, at, fling.Y, d.Crashes.ThrownSeconds), LeaveReason.Blast);
            system.Falls.Add(world, id, at, fling.Y);
        }

        return thrown;
    }

    /// <summary>
    /// Those on the deck: hurt by their distance from the point (<paramref name="least"/> at least: the first blast shakes the whole
    /// deck, a later one is felt only near it) and knocked off their feet, away from it and up.
    /// </summary>
    void Deck(World world, Vehicle v, BlastDefinition blast, Vector3 point, float least)
    {
        var table = world.Characters;
        foreach (var id in v.Aboard.ToArray())
        {
            if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { } cold) continue;

            var at = table.Next[slot].Position;
            float share = MathF.Max(least, blast.Share(Vector3.Distance(at, point)));
            if (share < LeastShare) continue;

            Injure(world, slot, cold, blast, share, Rng.Key(id), 0);
            VehicleDecks.Knock(world, v, slot, cold, Away(world, Rng.Key(id), at, point) * (blast.Fling * share));
        }
    }

    /// <summary>
    /// Whoever else is within the blast's reach (on foot, on no deck, not one of the <paramref name="thrown"/>, its chest not
    /// <paramref name="sheltered"/>): hurt by its distance, knocked out and thrown away from the point.
    /// </summary>
    void Bystanders(World world, BlastDefinition blast, Vector3 point, HashSet<CharacterId> thrown, int shooter,
        List<(int Slot, float Share)>? struck, ulong salt = 0, Func<Vector3, bool>? sheltered = null)
    {
        var table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            ref var hot = ref table.Next[slot];
            if (!hot.Alive || hot.Dormant || table.Cold(slot) is not { Riding: null, Deck: null } cold) continue;

            float share = blast.Share(Vector3.Distance(hot.Position, point));
            if (share < LeastShare || thrown.Contains(table.IdOf(slot))) continue;
            if (sheltered?.Invoke(hot.Position + new Vector3(0, BuildingCover.Chest, 0)) == true) continue;

            ulong key = Rng.Key(table.IdOf(slot)) ^ salt;
            bool died = Injure(world, slot, cold, blast, share, key, share >= blast.KnockOutShare ? KnockOutSeconds : 0);
            if (cold.Medical is { Incapacitated: true }) cold.Launch = Thrown(world, key, hot.Position, point, blast, share);
            struck?.Add((slot, share));
            Blame(world, shooter, slot, cold, died);
        }
    }

    /// <summary>
    /// A burst's <paramref name="shooter"/> (-1: nobody) is the attacker of a victim not of its own faction, as for a blow.
    /// </summary>
    static void Blame(World world, int shooter, int victim, CharacterCold cold, bool died)
    {
        var table = world.Characters;
        if (shooter < 0 || shooter == victim || !table.Next[shooter].Alive || table.Cold(shooter) is not { } by || by.Faction == cold.Faction) return;

        world.SystemOf<Combat.CombatSystem>()?.ModBlow(world, shooter, victim, died);
    }

    /// <summary>
    /// The other vehicles within reach of the point (from their body's nearest side, unless that is <paramref name="sheltered"/>), and those on
    /// the blown one's deck (<paramref name="least"/> at least): let go, pushed away from the point and up, and damaged, by their share; one behind an
    /// armour plate leaves the damage to its plates (<see cref="VehicleArmour.Burst"/>).
    /// </summary>
    void Others(World world, VehicleSystem system, VehiclePhysics physics, Vehicle? v, BlastDefinition blast, Vector3 point, float impulse, float least,
        Func<Vector3, bool>? sheltered = null)
    {
        foreach (var other in system.All.ToArray())
        {
            if (other == v) continue;

            var half = other.Definition.Size / 2;
            var local = Vector3.Transform(point - other.Position, Quaternion.Conjugate(other.Rotation));
            var nearest = other.Position + Vector3.Transform(Vector3.Clamp(local, -half, half), other.Rotation);
            float share = blast.Share(Vector3.Distance(nearest, point));
            bool aboard = v is not null && (other.Carrier?.Vehicle == v.Id || VehicleLoads.OnDeck(other, v));
            if (aboard) share = MathF.Max(share, least);
            if ((share < LeastShare && other.Definition.Plates.Count == 0) || sheltered?.Invoke(nearest) == true) continue;

            // The plates may stand far above the body the share is by.
            bool spared = !aboard && !other.Destroyed && system.Armour.Burst(world, other, blast, point, LeastShare);
            if (share < LeastShare) continue;

            system.Loose(world, other);
            Push(physics, other, nearest, Away(world, (ulong)other.Id.Value, other.Position, point), impulse * share * OtherPush, blast.MaxSpeed * share);
            if (!spared) system.Hurt(world, other, blast.Damage * share, DamageCause.Blast);
        }
    }

    /// <summary>
    /// The speed a bystander at <paramref name="at"/> is thrown at by a blast at <paramref name="point"/> of which it takes
    /// <paramref name="share"/> (units a second): away from the point and up (<see cref="Away"/>), its fling times the share.
    /// </summary>
    internal Vector3 Thrown(World world, ulong key, Vector3 at, Vector3 point, BlastDefinition blast, float share) =>
        Away(world, key, at, point) * (blast.Fling * share);

    /// <summary>
    /// The way a body at <paramref name="at"/> is thrown from <paramref name="point"/>: level away from it (any way for one right over
    /// it) and as much up, a unit vector.
    /// </summary>
    Vector3 Away(World world, ulong key, Vector3 at, Vector3 point)
    {
        var flat = (at - point) with { Y = 0 };
        float turn = Roll(world, key, 5) * MathF.Tau;
        flat = flat.LengthSquared() > 1 ? Vector3.Normalize(flat) : new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn));
        return Vector3.Normalize(flat + Vector3.UnitY);
    }

    /// <summary>
    /// <paramref name="share"/> of the blast's damage to the character in <paramref name="slot"/> (rolls 0 and 1 of <paramref name="key"/>, each
    /// kind times 1 ± its variation; an engulfing blast's on every part through armour and toughness, the armour's cover by <see cref="Cover"/>), and a
    /// knockout of <paramref name="seconds"/>. Whether it died.
    /// </summary>
    bool Injure(World world, int slot, CharacterCold cold, BlastDefinition blast, float share, ulong key, float seconds)
    {
        var damage = Damage(blast, share, Roll(world, key, 0), Roll(world, key, 1));
        if (CombatTrace.On) CombatTrace.Harmed(world, slot, CombatTrace.Harm.Blast);
        if (!blast.Engulfs) return VehicleInjuries.Hurt(world, data, slot, cold, damage, blast.Parts, seconds);

        return VehicleInjuries.Engulf(world, data, slot, cold, damage, seconds, k => Cover(world, key, k));
    }

    /// <summary>
    /// Sets the armour's cover rolls apart from the blast's other rolls of a character.
    /// </summary>
    const ulong CoverSalt = 0xC0_7E00_0000UL;

    /// <summary>
    /// The cover roll <paramref name="which"/> (a part's and an armour piece's) of the character of <paramref name="key"/> this tick, 0 to 1.
    /// </summary>
    float Cover(World world, ulong key, int which) =>
        Rng.Float(Rng.Hash(world.Seed, key ^ Salt ^ CoverSalt, rolls, ((ulong)world.Tick << 10) + (ulong)which));

    /// <summary>
    /// <paramref name="share"/> of <paramref name="blast"/>'s cut and blunt, each times 1 ± its variation by its roll (0 to 1): what a body (or each
    /// part of it, <see cref="BlastDefinition.Engulfs"/>) takes before armour and toughness.
    /// </summary>
    internal static HitDamage Damage(BlastDefinition blast, float share, float cutRoll, float bluntRoll)
    {
        float Rolled(float roll) => 1 + blast.Variation * (2 * roll - 1);
        return new HitDamage(blast.Cut * share * Rolled(cutRoll), blast.Blunt * share * Rolled(bluntRoll), 0);
    }

    /// <summary>
    /// The blast's roll <paramref name="which"/> for <paramref name="key"/> (a vehicle's id or a character's key) this tick, 0 to 1.
    /// </summary>
    float Roll(World world, ulong key, ulong which) => Rng.Float(Rng.Hash(world.Seed, key ^ Salt, rolls, (ulong)world.Tick * 8 + which));
}
