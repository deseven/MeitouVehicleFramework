using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Population;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A destroyed vehicle blows up (<see cref="BlastDefinition"/>), under its body at a random
/// point of its footprint's middle part, a big one several times in quick succession over its body: the body is pushed up there, a little aslant (by its mass a car flies or rolls, a heavy hull
/// is bumped); every rider is hurt and thrown out in a random direction; whoever stands on its deck or near it is hurt and knocked
/// away, and the vehicles on its deck or near it are pushed and damaged, both by their distance from the point. Serial phases.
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
    /// The least and the spread of the random factor on a push and a fling (0.7 to 1.3), and the least of the one on a character's injury
    /// (0.5 to 1.5).
    /// </summary>
    const float ForceLeast = 0.7f, ForceSpread = 0.6f, InjuryLeast = 0.5f;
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
        Bystanders(world, blast, point, thrown);
        Others(world, system, physics, v, blast, point, impulse, first ? DeckShare : 0);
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
        body.ApplyImpulse(way * (MathF.Min(impulse, maxSpeed * v.Mass) * 10), point - body.Pose.Position);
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
            VehicleRiders.Throw(world, v, s, slot, cold, at, fling, FlightFalls.Down(world, at, fling.Y, d.Crashes.ThrownSeconds));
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
            float share = MathF.Max(least, Share(blast, Vector3.Distance(at, point)));
            if (share < LeastShare) continue;

            Injure(world, slot, cold, blast, share, Rng.Key(id), 0);
            VehicleDecks.Knock(world, v, slot, cold, Away(world, Rng.Key(id), at, point) * (blast.Fling * share));
        }
    }

    /// <summary>
    /// Whoever else is within the blast's reach (on foot, on no deck, not one of the <paramref name="thrown"/>): hurt by its distance,
    /// knocked out and thrown away from the point.
    /// </summary>
    void Bystanders(World world, BlastDefinition blast, Vector3 point, HashSet<CharacterId> thrown)
    {
        var table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            ref var hot = ref table.Next[slot];
            if (!hot.Alive || hot.Dormant || table.Cold(slot) is not { Riding: null, Deck: null } cold) continue;

            float share = Share(blast, Vector3.Distance(hot.Position, point));
            if (share < LeastShare || thrown.Contains(table.IdOf(slot))) continue;

            ulong key = Rng.Key(table.IdOf(slot));
            Injure(world, slot, cold, blast, share, key, KnockOutSeconds);
            if (cold.Medical is { Incapacitated: true }) cold.Launch = Away(world, key, hot.Position, point) * (blast.Fling * share);
        }
    }

    /// <summary>
    /// The other vehicles within reach of the point (from their body's nearest side), and those on the blown one's deck
    /// (<paramref name="least"/> at least): let go, pushed away from the point and up, and damaged, by their share.
    /// </summary>
    void Others(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, BlastDefinition blast, Vector3 point, float impulse, float least)
    {
        foreach (var other in system.All.ToArray())
        {
            if (other == v) continue;

            var half = other.Definition.Size / 2;
            var local = Vector3.Transform(point - other.Position, Quaternion.Conjugate(other.Rotation));
            var nearest = other.Position + Vector3.Transform(Vector3.Clamp(local, -half, half), other.Rotation);
            float share = Share(blast, Vector3.Distance(nearest, point));
            if (other.Carrier?.Vehicle == v.Id || VehicleLoads.OnDeck(other, v)) share = MathF.Max(share, least);
            if (share < LeastShare) continue;

            system.Loose(world, other);
            Push(physics, other, nearest, Away(world, (ulong)other.Id.Value, other.Position, point), impulse * share * OtherPush, blast.MaxSpeed * share);
            system.Hurt(world, other, blast.Damage * share);
        }
    }

    /// <summary>
    /// The blast's share at <paramref name="distance"/> from its point: 1 there, falling to 0 at its reach, faster near the end.
    /// </summary>
    static float Share(BlastDefinition blast, float distance)
    {
        float left = Math.Clamp(1 - distance / blast.Reach, 0, 1);
        return left * left;
    }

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
    /// <paramref name="share"/> of the blast's damage to the character in <paramref name="slot"/> (rolls 0 and 1 of
    /// <paramref name="key"/>), each kind times 0.5 to 1.5, and a knockout of <paramref name="seconds"/>.
    /// </summary>
    void Injure(World world, int slot, CharacterCold cold, BlastDefinition blast, float share, ulong key, float seconds)
    {
        var damage = new HitDamage(blast.Cut * share * (InjuryLeast + Roll(world, key, 0)), blast.Blunt * share * (InjuryLeast + Roll(world, key, 1)), 0);
        VehicleInjuries.Hurt(world, data, slot, cold, damage, blast.Parts, seconds);
    }

    /// <summary>
    /// The blast's roll <paramref name="which"/> for <paramref name="key"/> (a vehicle's id or a character's key) this tick, 0 to 1.
    /// </summary>
    float Roll(World world, ulong key, ulong which) => Rng.Float(Rng.Hash(world.Seed, key ^ Salt, rolls, (ulong)world.Tick * 8 + which));
}
