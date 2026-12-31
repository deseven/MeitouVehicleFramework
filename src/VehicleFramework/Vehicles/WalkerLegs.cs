using System.Numerics;
using BepuPhysics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Population;
using Meitou.Simulation.Ragdolls;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a walker's legs meet, once a tick after the physics step (serial): each leg is three boxes, its thigh, its shin and its sole,
/// where it is drawn (a standing walker's) or where its bodies are (a fallen one's, <see cref="WalkerLimbs"/>), each moving as its leg
/// does. A character a box drives into (<see cref="VehicleCollisions.Push"/>: one that walks into a leg is not met) is hit as by a body
/// (<see cref="CharacterImpacts"/>): hurt by the box's speed, a little by chance, more under a sole that comes down on it (the
/// machine's weight, whatever the speed), knocked out and thrown by the box. Another vehicle a standing walker's box drives into, or
/// that drives into it, is struck as two masses meet (the whole machine behind a standing leg, a leg's share behind a stepping one):
/// it is pushed off (a parked one let go for it), the walker takes the same push against its balance (<see cref="WalkerDynamics"/> reads what was done to its
/// body), both count as touched for their crashes (<see cref="VehicleCrashes"/>), and a stepping foot the other does not give way to
/// comes down where it is (<see cref="LegState.Blocked"/>); one a foot stands on is crushed by the weight on it. The boxes are also in the ragdoll scene (<see cref="MovingObstacles"/>),
/// each an obstacle of its own. A leg's speed is taken from where its foot was a tick before: not saved, a walker just loaded meets
/// nothing for a tick. A standing walker's legs are no bodies of the vehicles' scene: kinematic ones push whatever they meet as if the
/// walker weighed no end, and nothing pushes back.
/// </summary>
internal sealed class WalkerLegs(PopulationData? data, RngPurpose rolls)
{
    /// <summary>
    /// The least speed a box drives into something at to strike it (units per second), a character's height (units), and how far
    /// beyond the walker's legs a character or a vehicle is looked at.
    /// </summary>
    const float Creep = 3, CharacterHeight = 18, ReachMargin = 10;
    /// <summary>
    /// How far down the contact's normal points for a sole to count as coming down on a character, and how many times a hit's damage
    /// that does.
    /// </summary>
    const float StompNormal = -0.5f, Crush = 6;
    /// <summary>
    /// A hit's damage is its figure times this least to this least plus the spread, by chance.
    /// </summary>
    const float DamageLeast = 0.6f, DamageSpread = 0.8f;
    /// <summary>
    /// The share of a box's sliding speed a struck character takes, and the ticks before the same walker hits the same character again.
    /// </summary>
    const float Grip = 0.3f;
    const long Cooldown = 30;
    /// <summary>
    /// How springy a leg's hit on a vehicle is, and the share of the closing speed the hit must give the other for a stepping foot to
    /// go on: less, the other stands in its way.
    /// </summary>
    const float Bounce = 0.3f, GivesWay = 0.5f;
    /// <summary>
    /// How near a body's top a sole's bottom is to stand on it (units), and the share of its health a second a vehicle loses under a
    /// foot for each time its own weight the load is past it.
    /// </summary>
    const float StandsWithin = 3, CrushRate = 1.5f;
    /// <summary>
    /// The numbers a walker's boxes have as obstacles: no more than this many to a walker.
    /// </summary>
    const int MostBoxes = 64;

    /// <summary>
    /// A box of a leg: where it is, its half size, how it moves (its middle's speed and its spin), its leg and whether it is the sole.
    /// </summary>
    readonly record struct Box(Vector3 Centre, Quaternion Rotation, Vector3 Half, Vector3 Linear, Vector3 Angular, int Leg, bool Sole)
    {
        public Vector3 At(Vector3 point) => Linear + Vector3.Cross(Angular, point - Centre);
    }

    readonly Dictionary<(int Vehicle, CharacterId Character), long> _hits = [];
    /// <summary>
    /// Each walker's feet and its body's place at its last tick, and that tick.
    /// </summary>
    readonly Dictionary<int, (long Tick, Vector3[] Feet)> _were = [];
    /// <summary>
    /// Each walker's obstacles' boxes (one part each), as many as it has in the ragdoll scene.
    /// </summary>
    readonly Dictionary<int, MovingObstacles.Part[][]> _placed = [];
    readonly List<Box> _boxes = [];

    /// <summary>
    /// The number of remembered hits (for the state hash).
    /// </summary>
    public int Count => _hits.Count;

    /// <summary>
    /// One walker's legs this tick: what they strike, and where they are for the ragdolls.
    /// </summary>
    public void Step(World world, VehicleSystem system, Vehicle v, IReadOnlyList<Vehicle> vehicles, VehiclePhysics physics)
    {
        if (v.Definition.Walker is not { } walker || v.Walk is not { } walk || walk.Legs.Length != walker.Legs.Count || v.Carrier is not null)
        {
            if (_were.ContainsKey(v.Id.Value) || _placed.ContainsKey(v.Id.Value)) Forget(world, v.Id);
            return;
        }

        var body = physics.Simulation.Bodies[v.Body];
        Boxes(world, v, walker, walk, body);
        if (!v.Held && v.Definition.Impacts is { } impacts) Characters(world, v, walker, body, impacts);
        if (!v.Held && !walk.Fallen && !walk.Toppling) Others(world, system, v, walker, walk, vehicles, physics, body);
        Obstacles(world, v);
    }

    /// <summary>
    /// How fast at most (units a second, straight at its surface) <paramref name="v"/>'s body, going on as <paramref name="motion"/> has it, runs
    /// into a leg of the held <paramref name="walker"/> within <paramref name="seconds"/>; 0 when it doesn't. Its legs are no bodies, and meet
    /// others only once it is let go.
    /// </summary>
    public static float Closing(Vehicle walker, Vehicle v, in BodyVelocity motion, float seconds, VehiclePhysics physics)
    {
        if (walker.Definition.Walker is not { } d || walker.Walk is not { } walk || walk.Legs.Length != d.Legs.Count) return 0;

        float most = 0, speed = motion.Linear.Length();
        if (speed < Creep) return 0;

        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var leg = d.Legs[i];
            var state = walk.Legs[i];
            var (upper, lower) = (state.Upper, state.Lower);
            if (!state.Jointed) (upper, lower, _, _, _) = WalkerLimbs.Bones(leg, state, walker.Position + Vector3.Transform(leg.Hip, walker.Rotation), walker.Rotation);
            float thick = WalkerLimbs.Thickness(leg) / 2;
            most = MathF.Max(most, MathF.Max(Into(upper, leg.Thigh, motion), Into(lower, leg.Shin, motion)));

            float Into(RigidPose bone, float length, in BodyVelocity motion) =>
                physics.Meets(new Vector3(thick, length / 2, thick), bone, -motion.Linear / speed, speed * seconds, v.Id.Value) is not var (_, _, normal) ? 0
                    : normal == Vector3.Zero ? speed : MathF.Abs(Vector3.Dot(motion.Linear, normal));
        }

        return most;
    }

    /// <summary>
    /// The walker's boxes now, into <see cref="_boxes"/>.
    /// </summary>
    void Boxes(World world, Vehicle v, WalkerDefinition walker, WalkState walk, BodyReference body)
    {
        _boxes.Clear();
        bool known = _were.TryGetValue(v.Id.Value, out var were) && were.Tick == world.Tick - 1 && were.Feet.Length == walk.Legs.Length;
        var feet = were.Feet is { } had && had.Length == walk.Legs.Length ? had : new Vector3[walk.Legs.Length];
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var leg = walker.Legs[i];
            ref var state = ref walk.Legs[i];
            float thick = WalkerLimbs.Thickness(leg) / 2;
            var sole = new Vector3(leg.Sole.X, WalkerLimbs.Tall(leg), leg.Sole.Y) / 2;
            if (state.Jointed)
            {
                _boxes.Add(new Box(state.Upper.Position, state.Upper.Orientation, new Vector3(thick, leg.Thigh / 2, thick), state.UpperMotion.Linear,
                    state.UpperMotion.Angular, i, false));
                var shin = new Box(state.Lower.Position, state.Lower.Orientation, new Vector3(thick, leg.Shin / 2, thick), state.LowerMotion.Linear,
                    state.LowerMotion.Angular, i, false);
                _boxes.Add(shin);
                var lies = WalkerLimbs.SoleBox(leg, state.Foot, state.Normal, state.Yaw);
                _boxes.Add(new Box(lies.Position, lies.Orientation, sole, shin.At(lies.Position), shin.Angular, i, true));
            }
            else
            {
                var hip = v.Position + Vector3.Transform(leg.Hip, v.Rotation);
                var (upper, lower, foot, normal, _) = WalkerLimbs.Bones(leg, state, hip, v.Rotation);
                // The hip goes with the body, the ankle with the foot, the knee between them.
                var top = v.Held ? Vector3.Zero : body.Velocity.Linear + Vector3.Cross(body.Velocity.Angular, hip - body.Pose.Position);
                // A standing foot is at rest: put down, it came there in one tick from wherever its step had it.
                var low = known && !v.Held && !state.Planted ? (state.Foot - feet[i]) / world.TickSeconds : Vector3.Zero;
                var knee = (top + low) / 2;
                _boxes.Add(Bone(upper, new Vector3(thick, leg.Thigh / 2, thick), top, knee, i));
                _boxes.Add(Bone(lower, new Vector3(thick, leg.Shin / 2, thick), knee, low, i));
                var stands = WalkerLimbs.SoleBox(leg, foot, normal, state.Yaw);
                _boxes.Add(new Box(stands.Position, stands.Orientation, sole, low, Vector3.Zero, i, true));
            }

            feet[i] = state.Foot;
        }

        _were[v.Id.Value] = (world.Tick, feet);

        // A bone whose upper end moves at one speed and its lower end at another.
        static Box Bone(RigidPose pose, Vector3 half, Vector3 top, Vector3 bottom, int leg)
        {
            var along = Vector3.Transform(Vector3.UnitY, pose.Orientation);
            return new Box(pose.Position, pose.Orientation, half, (top + bottom) / 2, Vector3.Cross(along, top - bottom) / (2 * half.Y), leg, false);
        }
    }

    /// <summary>
    /// The characters the boxes drive into, in slot order: each hit by the first box that does.
    /// </summary>
    void Characters(World world, Vehicle v, WalkerDefinition walker, BodyReference body, CharacterImpacts impacts)
    {
        var table = world.Characters;
        float reach = Reach(v, walker);
        // Standing with nobody driving, its steps only square its feet: they spare its riders' side (anyone, with nobody aboard). Its pilot
        // just out beside it was knocked out by such a step.
        bool idle = v.Driver.IsNone && v.Walk is { Fallen: false, Toppling: false };
        for (int s = 0; s < table.HighWater; s++)
        {
            ref var hot = ref table.Next[s];
            if (!hot.Alive || table.Cold(s) is not { Riding: null, Deck: null, Medical.Incapacitated: false } cold) continue;
            if (Vector2.Distance(new(hot.Position.X, hot.Position.Z), new(v.Position.X, v.Position.Z)) > reach) continue;
            if (idle && Spared(world, v, cold)) continue;

            var key = (v.Id.Value, table.IdOf(s));
            if (_hits.TryGetValue(key, out long last) && world.Tick - last < Cooldown) continue;

            float radius = Combat.CombatSteering.Radius(cold);
            for (int b = 0; b < _boxes.Count; b++)
            {
                var box = _boxes[b];
                if (Contact(box, hot.Position, radius) is not var (point, normal)) continue;

                float push = VehicleCollisions.Push(box.At(point), table.Previous[s].Velocity, normal);
                if (push < Creep) continue;

                _hits[key] = world.Tick;
                Hit(world, v, body, impacts, s, cold, box, b, point, normal, push);
                break;
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="cold"/> is of a faction one of <paramref name="v"/>'s riders is of, or nobody rides it.
    /// </summary>
    static bool Spared(World world, Vehicle v, CharacterCold cold)
    {
        bool anyone = false;
        foreach (var rider in v.Riders)
        {
            if (!world.Characters.TryResolveNext(rider, out int slot) || world.Characters.Cold(slot) is not { } aboard) continue;

            anyone = true;
            if (aboard.Faction == cold.Faction) return true;
        }

        return !anyone;
    }

    /// <summary>
    /// Where a character standing at <paramref name="at"/> meets <paramref name="box"/>: the box's point nearest it and the normal from
    /// there toward it (the way the box moves there for one inside it); null where it is clear of the box or the box stands still on it.
    /// </summary>
    static (Vector3 Point, Vector3 Normal)? Contact(in Box box, Vector3 at, float radius)
    {
        var back = Quaternion.Conjugate(box.Rotation);
        Span<float> heights = [radius, CharacterHeight / 2, CharacterHeight - radius];
        foreach (float height in heights)
        {
            var local = Vector3.Transform(at + new Vector3(0, height, 0) - box.Centre, back);
            var nearest = Vector3.Clamp(local, -box.Half, box.Half);
            var away = local - nearest;
            if (away.LengthSquared() > radius * radius) continue;

            var point = box.Centre + Vector3.Transform(nearest, box.Rotation);
            if (away.LengthSquared() > 1e-4f) return (point, Vector3.Normalize(Vector3.Transform(away, box.Rotation)));

            var going = box.At(point);
            if (going.LengthSquared() > 1) return (point, Vector3.Normalize(going));
        }

        return null;
    }

    /// <summary>
    /// A box strikes the character in <paramref name="slot"/> at <paramref name="push"/> along <paramref name="normal"/>.
    /// </summary>
    void Hit(World world, Vehicle v, BodyReference body, CharacterImpacts impacts, int slot, CharacterCold cold, in Box box, int number, Vector3 point,
        Vector3 normal, float push)
    {
        v.StruckTick = world.Tick;
        cold.Strike = new RagdollStrike(box.Centre, box.Rotation, box.Half, box.Centre, box.At(point), box.Angular, impacts.Bounce, Grip, impacts.Lift)
        {
            Obstacle = Carrier(v.Id, number),
        };

        float mass = v.Mass, person = MathF.Max(VehicleWeights.Person(cold), 1);
        var level = normal with { Y = 0 };
        if (!v.Held) body.ApplyImpulse(-level * ((1 + impacts.Bounce) * push * mass * person / (mass + person)), Vector3.Zero);

        // Under a sole coming down the machine's weight does it, however slowly.
        bool under = box.Sole && normal.Y < StompNormal;
        float momentum = MathF.Min(mass, impacts.HeavyMass) * (under ? MathF.Max(push, impacts.MinSpeed) * Crush : push);
        float chance = Rng.Float(Rng.Hash(world.Seed, Rng.Key(world.Characters.IdOf(slot)), rolls, (ulong)world.Tick * 4 + 3));
        float scale = momentum / CharacterImpacts.ReferenceMomentum * (DamageLeast + DamageSpread * chance);
        bool death = VehicleInjuries.Hurt(world, data, slot, cold, new HitDamage(impacts.Cut * scale, impacts.Blunt * scale, 0), impacts.Parts,
            impacts.KnockOutSeconds);
        if (CombatTrace.On)
        {
            CombatTrace.Impact(world, v, slot, v.Walk?.Striking == box.Leg ? CombatTrace.Part.Kick : box.Sole ? CombatTrace.Part.Sole : CombatTrace.Part.Leg, push,
                v.Held ? 0 : (1 + impacts.Bounce) * push * person / (mass + person), (impacts.Cut + impacts.Blunt) * scale, death, body.Velocity.Linear.Length());
        }

        VehicleCollisions.Blame(world, v, slot, death);
        if (RouteTrace.On)
        {
            RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"leg {v.Definition.Id}#{v.Id.Value} tick {world.Tick} hit character {world.Characters.IdOf(slot)} with box {number} ({(under ? "from above" : "from its side")}) at {push:0} damage x{scale:0.00} {(death ? "dead" : cold.Medical is { Incapacitated: true } ? "down" : "up")}"));
        }
    }

    /// <summary>
    /// The other vehicles a standing walker's boxes meet over the next tick, in the vehicles' order.
    /// </summary>
    void Others(World world, VehicleSystem system, Vehicle v, WalkerDefinition walker, WalkState walk, IReadOnlyList<Vehicle> vehicles,
        VehiclePhysics physics, BodyReference body)
    {
        float reach = Reach(v, walker), tick = world.TickSeconds;
        foreach (var other in vehicles)
        {
            if (other == v || other.Carrier is not null) continue;
            if (Vector3.Distance(other.Position, v.Position) > reach + other.Definition.Radius) continue;

            var theirs = physics.Simulation.Bodies[other.Body];
            for (int b = 0; b < _boxes.Count; b++)
            {
                var box = _boxes[b];
                if (box.Sole && walk.Legs[box.Leg].Planted && Stands(box, other))
                {
                    Press(world, system, v, walk, other, box.Centre);
                    continue;
                }

                var moving = other.Held ? Vector3.Zero : theirs.Velocity.Linear + Vector3.Cross(theirs.Velocity.Angular, box.Centre - theirs.Pose.Position);
                var closing = box.Linear - moving;
                float speed = closing.Length();
                if (speed < Creep) continue;

                var way = closing / speed;
                if (physics.Meets(box.Half, new RigidPose(box.Centre, box.Rotation), way, speed * tick, other.Id.Value) is not var (far, point, normal)) continue;

                // Already in it (a foot standing on it): out through its nearest side, whichever way the two move.
                if (far <= 0 || normal.LengthSquared() < 0.5f) (point, normal) = (box.Centre, -Out(other, box.Centre));
                else if (Vector3.Dot(normal, way) < 0) normal = -normal;
                float push = Vector3.Dot(closing, normal);
                if (push < Creep) continue;

                ref var state = ref walk.Legs[box.Leg];
                // The whole machine stands behind a standing leg; a stepping one has its own weight.
                float mine = state.Planted ? v.Mass : v.Mass * WalkerLimbs.MassShare / walk.Legs.Length;
                float share = other.Mass / (mine + other.Mass);
                float impulse = (1 + Bounce) * mine * share * push;
                // A parked one is let go for the push, as for a blast's.
                if (other.Held) system.Loose(world, other);
                theirs.Awake = true;
                theirs.ApplyImpulse(normal * impulse, point - theirs.Pose.Position);

                body.ApplyImpulse(-(normal with { Y = 0 }) * impulse, Vector3.Zero);
                physics.Touch(v.Body, other.Id.Value, point, push);
                physics.Touch(other.Body, v.Id.Value, point, push);
                if (state.Swings && (1 + Bounce) * (1 - share) < GivesWay) state.Blocked = true;
                if (RouteTrace.On)
                {
                    RouteTrace.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"leg {v.Definition.Id}#{v.Id.Value} tick {world.Tick} hit {other.Definition.Id}#{other.Id.Value} with box {b} ({(state.Planted ? "standing" : "stepping")}) at {push:0} impulse {impulse:0}{(state.Blocked ? " blocked" : "")}"));
                }
            }
        }
    }

    /// <summary>
    /// Whether a sole stands on <paramref name="other"/>'s body box: its middle over the box's footprint, its bottom at the box's top.
    /// </summary>
    static bool Stands(in Box sole, Vehicle other)
    {
        var local = Vector3.Transform(sole.Centre - other.Position, Quaternion.Conjugate(other.Rotation));
        var half = other.Definition.Size / 2;
        return MathF.Abs(local.X) <= half.X + sole.Half.X && MathF.Abs(local.Z) <= half.Z + sole.Half.Z
            && MathF.Abs(local.Y - sole.Half.Y - half.Y) <= StandsWithin;
    }

    /// <summary>
    /// A foot stands on <paramref name="other"/> at <paramref name="at"/>: under more than its own weight (the walker's on its standing feet) it
    /// is crushed, losing <see cref="CrushRate"/> of its health a second for each time its own weight the load is past it.
    /// </summary>
    static void Press(World world, VehicleSystem system, Vehicle v, WalkState walk, Vehicle other, Vector3 at)
    {
        int standing = Math.Max(1, walk.Legs.Count(l => l.Planted));
        float over = v.Mass / standing / MathF.Max(other.Mass, 1) - 1;
        if (over <= 0) return;

        system.Hurt(world, other, other.Definition.Health * MathF.Min(1, CrushRate * over * world.TickSeconds), DamageCause.Press, other: v.Id.Value,
            at: VehicleDecks.Local(other, at));
    }

    /// <summary>
    /// The way out of <paramref name="other"/>'s body box from <paramref name="point"/> in it: its nearest side's normal (world, unit).
    /// </summary>
    static Vector3 Out(Vehicle other, Vector3 point)
    {
        var local = Vector3.Transform(point - other.Position, Quaternion.Conjugate(other.Rotation));
        var left = other.Definition.Size / 2 - Vector3.Abs(local);
        var side = left.X <= left.Y && left.X <= left.Z ? new Vector3(MathF.Sign(local.X), 0, 0)
            : left.Y <= left.Z ? new Vector3(0, MathF.Sign(local.Y), 0) : new Vector3(0, 0, MathF.Sign(local.Z));
        if (side == Vector3.Zero) side = Vector3.UnitY;
        return Vector3.Transform(side, other.Rotation);
    }

    /// <summary>
    /// The boxes in the ragdoll scene, each an obstacle of its own (they turn against each other, an obstacle's parts do not).
    /// </summary>
    void Obstacles(World world, Vehicle v)
    {
        if (world.SystemOf<RagdollSystem>() is not { } ragdolls) return;

        int count = v.Definition.Impacts is null ? 0 : Math.Min(_boxes.Count, MostBoxes);
        if (!_placed.TryGetValue(v.Id.Value, out var placed) || placed.Length != count)
        {
            for (int b = count; b < (placed?.Length ?? 0); b++) ragdolls.Obstacles.Remove(Carrier(v.Id, b));
            var parts = new MovingObstacles.Part[count][];
            for (int b = 0; b < count; b++) parts[b] = b < (placed?.Length ?? 0) ? placed![b] : [new MovingObstacles.Part(Vector3.Zero, _boxes[b].Half * 2)];
            _placed[v.Id.Value] = placed = parts;
        }

        for (int b = 0; b < count; b++)
        {
            var box = _boxes[b];
            if (Vector3.DistanceSquared(placed[b][0].Size, box.Half * 2) > 0.01f) placed[b] = [new MovingObstacles.Part(Vector3.Zero, box.Half * 2)];
            var carrier = Carrier(v.Id, b);
            ragdolls.Obstacles.Set(carrier, placed[b], box.Centre, box.Rotation, box.Linear, box.Angular);
            ragdolls.Obstacles.SetUnrest(carrier, new MovingObstacles.Unrest(0, 1, false, box.Linear.LengthSquared() > 1));
        }
    }

    /// <summary>
    /// How far from the walker's middle its legs reach, with a margin.
    /// </summary>
    internal static float Reach(Vehicle v, WalkerDefinition walker) => v.Definition.Radius + walker.Legs.Max(walker.Reach) + ReachMargin;

    /// <summary>
    /// The obstacle of a walker's box <paramref name="number"/>: an id no vehicle has.
    /// </summary>
    static Meitou.Simulation.Carriers.CarrierId Carrier(VehicleId id, int number) => new(id.Carrier.Owner, -(id.Value * MostBoxes + number + 1));

    /// <summary>
    /// Forgets <paramref name="id"/>'s legs (it was removed, or is no walker any more): its obstacles, its feet and its hits.
    /// </summary>
    public void Forget(World world, VehicleId id)
    {
        _were.Remove(id.Value);
        if (_placed.Remove(id.Value, out var placed) && world.SystemOf<RagdollSystem>() is { } ragdolls)
            for (int b = 0; b < placed.Length; b++) ragdolls.Obstacles.Remove(Carrier(id, b));

        foreach (var key in _hits.Keys.Where(k => k.Vehicle == id.Value).ToArray()) _hits.Remove(key);
    }

    /// <summary>
    /// Forgets the hits older than the cooldown.
    /// </summary>
    public void Forget(long tick)
    {
        foreach (var key in _hits.Where(h => tick - h.Value >= Cooldown).Select(h => h.Key).ToArray()) _hits.Remove(key);
    }
}
