using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Vehicles carried on another's closed deck: a vehicle with no deck of its own whose wheels stand on a
/// deck vehicle with a ramp, its deck closed (<see cref="VehicleDeckNav.Open"/> false), is fixed there in the carrier's space: held (kinematic),
/// touching the carrier no more, and put each step where the carrier has it, moving as that point does. It is let go, a body again with that
/// motion, once the deck opens, the carrier tilts past its deck's limit (as the passengers are thrown, <see cref="DeckDefinition.TiltLimit"/>) or
/// the carrier is gone. Let go on an open deck it still stands on the carrier (<see cref="Vehicle.Under"/>): parked there, it is held only while
/// the carrier is, and it is taken on again when the deck closes under it. Serial phases.
/// </summary>
internal static class VehicleLoads
{
    /// <summary>
    /// Before the step: <paramref name="v"/> taken on by the closed deck it stands on, or let go by its carrier.
    /// </summary>
    public static void Check(VehicleSystem system, VehiclePhysics physics, Vehicle v)
    {
        if (v.Carrier is { } mount)
        {
            var holder = system.Find(mount.Vehicle);
            if (Keeps(holder)) return;

            LetGo(physics, v);

            // Only the ramp came down: it still stands on that deck. A held body's wheels do not look again, so without this it would stay held
            // where it was let go once the carrier drove off.
            if (holder is not null && Upright(holder)) v.Under = holder.Id.Value;
            return;
        }

        if (v.Definition.Deck is not null || v.Airborne) return;

        // Held, its wheels do not look at what they stand on, and that is not saved: one parked on a deck when the game was saved was
        // left hanging in the air as its carrier drove off. The deck it stands over is found from where it is.
        if (v.Under == 0 && v.Held) v.Under = system.All.FirstOrDefault(c => c != v && c.Definition.Deck is not null && Over(v, c) && SitsOn(v, c))?.Id.Value ?? 0;
        if (v.Under == 0) return;
        if (system.Find(new VehicleId(v.Under)) is { } carrier && Keeps(carrier) && SitsOn(v, carrier)) Mount(physics, v, carrier);
    }

    /// <summary>
    /// Lets <paramref name="v"/> go where it stands (its carrier no longer keeps it, or it is put elsewhere); what it stood on is forgotten until its
    /// wheels find it again (held, it last saw the carrier).
    /// </summary>
    public static void LetGo(VehiclePhysics physics, Vehicle v)
    {
        if (v.Carrier is null) return;

        v.Carrier = null;
        v.Under = 0;
        physics.SetCarrier(v.Body, 0);
        if (!v.Held) return;

        // Still held (parked on the deck that opened), it keeps the carrier's motion for when it is let loose: left on its kinematic
        // body, the last of the carrier's settling moved it on for good, through the deck and whatever stood beside it.
        var body = physics.Simulation.Bodies[v.Body];
        v.Kept = body.Velocity;
        body.Velocity = default;
    }

    /// <summary>
    /// After the step, before <paramref name="v"/> is read back: its body put where its carrier has it, moving as the carrier's body moves that point.
    /// </summary>
    public static void Carry(VehicleSystem system, VehiclePhysics physics, Vehicle v)
    {
        if (v.Carrier is not { } mount || system.Find(mount.Vehicle) is not { } carrier) return;

        var under = physics.Simulation.Bodies[carrier.Body].Pose;
        var turn = under.Orientation;
        var origin = under.Position - Vector3.Transform(carrier.Definition.CentreOfMass, turn) + Vector3.Transform(mount.Local, turn);
        var rotation = Quaternion.Normalize(turn * mount.Turn);
        var centre = origin + Vector3.Transform(v.Definition.CentreOfMass, rotation);

        var motion = physics.Simulation.Bodies[carrier.Body].Velocity;
        var body = physics.Simulation.Bodies[v.Body];
        body.Pose = new RigidPose(centre, rotation);
        body.Velocity = new BodyVelocity(motion.Linear + Vector3.Cross(motion.Angular, centre - under.Position), motion.Angular);
    }

    /// <summary>
    /// Whether <paramref name="carrier"/> holds what stands on its deck: it has a deck and a ramp, the deck is closed, it is not tilted past the
    /// deck's limit and it is not destroyed (a wreck lets them go).
    /// </summary>
    static bool Keeps(Vehicle? carrier)
    {
        if (carrier is not { Destroyed: false, Definition: { Deck: not null, Ramp: not null } }) return false;

        bool open = carrier.RampOpen;
        return !open && Upright(carrier);
    }

    /// <summary>
    /// Whether <paramref name="carrier"/>'s deck is not tilted past its limit.
    /// </summary>
    static bool Upright(Vehicle carrier) =>
        carrier.Definition.Deck is { } deck && Vector3.Transform(Vector3.UnitY, carrier.Rotation).Y >= MathF.Cos(deck.TiltLimit);

    /// <summary>
    /// How far (degrees) a vehicle may lean against a deck and still be taken on by it.
    /// </summary>
    const float LevelDegrees = 10;

    /// <summary>
    /// Whether <paramref name="v"/> stands on <paramref name="carrier"/>'s deck to be taken on: within <see cref="LevelDegrees"/> of the deck's
    /// level and its middle over the deck (one hanging half off the edge after a tilt, a wheel still on the deck, was fixed there in the air).
    /// </summary>
    static bool SitsOn(Vehicle v, Vehicle carrier)
    {
        var deckUp = Vector3.Transform(Vector3.UnitY, carrier.Rotation);
        var up = Vector3.Transform(Vector3.UnitY, v.Rotation);
        if (Vector3.Dot(deckUp, up) < MathF.Cos(LevelDegrees * MathF.PI / 180)) return false;

        var deck = carrier.Definition.Deck!;
        var local = Vector3.Transform(v.Position - carrier.Position, Quaternion.Conjugate(carrier.Rotation));
        return deck.Holds(local with { Y = deck.FloorOr(new Vector2(local.X, local.Z)) });
    }

    /// <summary>
    /// Whether <paramref name="v"/>'s origin is at the height of something standing on <paramref name="carrier"/>'s deck: from its floor there up to
    /// its own body's height above it.
    /// </summary>
    static bool Over(Vehicle v, Vehicle carrier)
    {
        var local = Vector3.Transform(v.Position - carrier.Position, Quaternion.Conjugate(carrier.Rotation));
        float above = local.Y - carrier.Definition.Deck!.FloorOr(new Vector2(local.X, local.Z));
        return above >= -Reach && above <= v.Definition.Size.Y + Reach;
    }

    /// <summary>
    /// Whether <paramref name="v"/> is on <paramref name="carrier"/>'s deck, however it leans: at the height of something standing
    /// there, its middle over the deck.
    /// </summary>
    internal static bool OnDeck(Vehicle v, Vehicle carrier)
    {
        if (carrier.Definition.Deck is not { } deck || !Over(v, carrier)) return false;

        var local = Vector3.Transform(v.Position - carrier.Position, Quaternion.Conjugate(carrier.Rotation));
        return deck.Holds(local with { Y = deck.FloorOr(new Vector2(local.X, local.Z)) });
    }

    /// <summary>
    /// The slack of <see cref="Over"/> (units).
    /// </summary>
    const float Reach = 10;

    /// <summary>
    /// <paramref name="v"/> fixed on <paramref name="carrier"/>'s deck where it stands now.
    /// </summary>
    static void Mount(VehiclePhysics physics, Vehicle v, Vehicle carrier)
    {
        var back = Quaternion.Conjugate(carrier.Rotation);
        v.Carrier = new DeckMount(carrier.Id, Vector3.Transform(v.Position - carrier.Position, back), Quaternion.Normalize(back * v.Rotation));
        physics.SetCarrier(v.Body, carrier.Id.Value);
    }
}
