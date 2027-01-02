using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Population;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's body meeting characters, for a definition with <see cref="VehicleDefinition.Impacts"/>,
/// once a tick after the physics step (serial). A character standing (not down, not in a seat) whose footprint circle overlaps the body
/// box is met at the speed the body itself drives into it (<see cref="Push"/>): its own motion at the contact along the contact's
/// normal, less what the character moves away at. A character that walks or runs into a body is not met, whatever its speed: the
/// body applies no force to it. Below the definition's least speed a vehicle no heavier than its heavy mass stops against the
/// character (that part of its motion taken out); faster, or heavier (run over, as at the least speed at least), the character takes
/// the damage the hit's momentum gives (the mass counted up to the heavy mass), is knocked out and its ragdoll starts from the body's
/// motion where it met each of its parts (<see cref="Ragdolls.RagdollStrike"/>, thrown with the impacts' bounce and lift), the vehicle
/// loses the momentum it gives (a hit of the two masses as springy as <see cref="CharacterImpacts.Bounce"/>: a car is slowed by each
/// one it hits and stopped by a crowd, a 40 t body hardly) and its driver is taken for the attacker. The same character is not hit
/// again by the same vehicle for a second.
/// </summary>
internal sealed class VehicleCollisions(PopulationData? data)
{
    /// <summary>
    /// The share of the body's sliding speed across the contact a struck body takes, and the least speed a heavy body drives into a
    /// character at to run it over (units per second: one that only drifts does not).
    /// </summary>
    const float Grip = 0.3f, Creep = 3;
    /// <summary>
    /// A character's height for the overlap (units) and how far below the body's bottom a character still meets it.
    /// </summary>
    const float CharacterHeight = 18, Below = 4;
    /// <summary>
    /// The ticks before the same vehicle hits the same character again.
    /// </summary>
    const long Cooldown = 30;
    /// <summary>
    /// How far beyond the vehicle's radius a character is looked at (units).
    /// </summary>
    const float ReachMargin = 10;

    readonly Dictionary<(int Vehicle, CharacterId Character), long> _hits = [];

    /// <summary>
    /// The number of remembered hits (for the state hash).
    /// </summary>
    public int Count => _hits.Count;

    /// <summary>
    /// One vehicle's contacts with characters this tick, in slot order.
    /// </summary>
    public void Step(World world, Vehicle v, VehiclePhysics physics)
    {
        if (v.Definition.Impacts is not { } impacts || v.Held) return;

        var body = physics.Simulation.Bodies[v.Body];
        if (body.Velocity.Linear.LengthSquared() < 1) return;

        var table = world.Characters;
        float reach = v.Definition.Radius + ReachMargin;
        for (int s = 0; s < table.HighWater; s++)
        {
            ref var hot = ref table.Next[s];
            if (!hot.Alive || table.Cold(s) is not { Riding: null, Deck: null, Medical.Incapacitated: false } cold) continue;
            if (Vector2.Distance(new(hot.Position.X, hot.Position.Z), new(v.Position.X, v.Position.Z)) > reach) continue;
            if (Contact(v, hot.Position, Combat.CombatSteering.Radius(cold)) is not { } normal) continue;

            Meet(world, v, body, impacts, s, cold, normal);
        }
    }

    /// <summary>
    /// The contact's normal (horizontal, from the body toward the character) when the character's footprint circle at <paramref name="at"/> overlaps
    /// the body box and its height range the box's; null otherwise.
    /// </summary>
    static Vector3? Contact(Vehicle v, Vector3 at, float radius)
    {
        var local = BodySpace.Local(v, at);
        var half = v.Definition.Size / 2;
        if (Overlap(half, local, radius) is not { } away) return null;

        // Inside the box: out through the nearer side.
        if (away.LengthSquared() < 1e-6f)
            away = half.X - MathF.Abs(local.X) < half.Z - MathF.Abs(local.Z) ? new(MathF.Sign(local.X) + 1e-3f, 0) : new(0, MathF.Sign(local.Z) + 1e-3f);

        var normal = Vector3.Transform(new Vector3(away.X, 0, away.Y), v.Rotation);
        normal.Y = 0;
        return normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : null;
    }

    /// <summary>
    /// From the nearest point of a body box of half size <paramref name="half"/> to the middle of a character's footprint circle at
    /// <paramref name="local"/> of its space, seen from above, when they overlap and the character's height range the box's; null otherwise.
    /// </summary>
    static Vector2? Overlap(Vector3 half, Vector3 local, float radius)
    {
        if (local.Y > half.Y || local.Y + CharacterHeight < -half.Y - Below) return null;

        var nearest = new Vector2(Math.Clamp(local.X, -half.X, half.X), Math.Clamp(local.Z, -half.Z, half.Z));
        var away = new Vector2(local.X, local.Z) - nearest;
        return away.LengthSquared() > radius * radius ? null : away;
    }

    /// <summary>
    /// Whether the body of <paramref name="d"/>, standing as <paramref name="stand"/>, would overlap a character of footprint <paramref name="radius"/> at
    /// <paramref name="at"/>.
    /// </summary>
    internal static bool Meets(VehicleDefinition d, in Stand stand, Vector3 at, float radius) =>
        Overlap(d.Size / 2, Vector3.Transform(at - stand.Position, Quaternion.Conjugate(stand.Rotation)), radius) is not null;

    /// <summary>
    /// The body meets the character in <paramref name="slot"/> along <paramref name="normal"/>: nothing unless the body drives into it, a
    /// stop below the least speed, else a hit.
    /// </summary>
    void Meet(World world, Vehicle v, BepuPhysics.BodyReference body, CharacterImpacts impacts, int slot, CharacterCold cold, Vector3 normal)
    {
        var table = world.Characters;
        var at = table.Next[slot].Position;
        var velocity = body.Velocity.Linear + Vector3.Cross(body.Velocity.Angular, at - body.Pose.Position);
        float push = Push(velocity, table.Previous[slot].Velocity, normal);
        if (push <= 0) return;

        var key = (v.Id.Value, table.IdOf(slot));
        if (_hits.TryGetValue(key, out long last) && world.Tick - last < Cooldown) return;

        float mass = v.Mass, person = MathF.Max(VehicleWeights.Person(cold), 1);
        bool heavy = mass > impacts.HeavyMass;
        if (push < impacts.MinSpeed && !heavy)
        {
            body.ApplyImpulse(-normal * push * mass, Vector3.Zero);
            return;
        }

        if (push < Creep) return;

        _hits[key] = world.Tick;
        v.StruckTick = world.Tick;
        cold.Strike = StrikeOf(v, body, impacts);
        float exchange = (1 + impacts.Bounce) * push * mass * person / (mass + person);
        body.ApplyImpulse(-normal * exchange, Vector3.Zero);
        float momentum = MathF.Min(mass, impacts.HeavyMass) * MathF.Max(push, impacts.MinSpeed);
        bool death = Hurt(world, slot, cold, momentum / CharacterImpacts.ReferenceMomentum, impacts);
        if (CombatTrace.On)
            CombatTrace.Impact(world, v, slot, CombatTrace.Part.Body, push, exchange / mass, (impacts.Cut + impacts.Blunt) * momentum / CharacterImpacts.ReferenceMomentum, death, body.Velocity.Linear.Length());
        Blame(world, v, slot, death);
    }

    /// <summary>
    /// The speed a body drives into a character at (units per second; 0 or less: it does not): the body's own motion at the contact
    /// (<paramref name="body"/>) along <paramref name="normal"/> (from the body toward the character), less the character's own
    /// (<paramref name="character"/>) while that takes it away. The character's motion toward the body never adds: one that bumps
    /// into a body that does not come at it meets no force from it.
    /// </summary>
    internal static float Push(Vector3 body, Vector3 character, Vector3 normal) =>
        Vector3.Dot(body, normal) - MathF.Max(0, Vector3.Dot(character, normal));

    /// <summary>
    /// The body as it strikes (before it loses the hit's momentum), for the character's ragdoll.
    /// </summary>
    static Ragdolls.RagdollStrike StrikeOf(Vehicle v, BepuPhysics.BodyReference body, CharacterImpacts impacts)
    {
        var pose = body.Pose;
        var centre = pose.Position - Vector3.Transform(v.Definition.CentreOfMass, pose.Orientation);
        return new Ragdolls.RagdollStrike(centre, pose.Orientation, v.Definition.Size / 2, pose.Position, body.Velocity.Linear, body.Velocity.Angular,
            impacts.Bounce, Grip, impacts.Lift) { Obstacle = v.Id.Carrier };
    }

    /// <summary>
    /// The hit's damage, the impacts' times <paramref name="scale"/> (its momentum over the reference's), shared over their number of body parts,
    /// then a knockout of at least their seconds for one still standing (<see cref="VehicleInjuries.Hurt"/>). Whether it died.
    /// </summary>
    bool Hurt(World world, int slot, CharacterCold cold, float scale, CharacterImpacts impacts) =>
        VehicleInjuries.Hurt(world, data, slot, cold, new HitDamage(impacts.Cut * scale, impacts.Blunt * scale, 0), impacts.Parts,
            impacts.KnockOutSeconds);

    /// <summary>
    /// The driver of the vehicle, or of the one that tows it, is taken for the hit character's attacker (<see cref="Combat.CombatSystem.ModBlow"/>); a
    /// vehicle without one blames nobody.
    /// </summary>
    internal static void Blame(World world, Vehicle v, int slot, bool death)
    {
        if (v.Head.Driver is not { IsNone: false } who || !world.Characters.TryResolveNext(who, out int driver)) return;

        world.SystemOf<Combat.CombatSystem>()?.ModBlow(world, driver, slot, death);
    }

    /// <summary>
    /// Forgets the hits of <paramref name="vehicle"/> (it was removed) and those older than the cooldown.
    /// </summary>
    public void Forget(long tick, VehicleId vehicle = default)
    {
        foreach (var key in _hits.Where(h => h.Key.Vehicle == vehicle.Value || tick - h.Value >= Cooldown).Select(h => h.Key).ToArray())
            _hits.Remove(key);
    }
}
