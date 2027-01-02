using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A hull's mass and the water's: its inertia by the ITTC's radii of gyration (<see cref="Of"/>), and the water it moves with it, its
/// added mass (<see cref="Added"/>), which the water's forces are divided by (<see cref="Apply"/>). Bepu's bodies have one mass for every
/// direction, and a hull's added mass is many times more across and up than along it, so the added mass is not the body's: every force of
/// the water on the hull and the weight it floats against are scaled by the body's share of the mass in each of the hull's directions, and so
/// are the blows from outside (<see cref="Strike"/>); the contacts with the ground and other bodies see the hull alone.
/// </summary>
internal static class HullInertia
{
    /// <summary>
    /// The radii of gyration: roll as a share of the beam, pitch and yaw of the length (ITTC 7.5-02-07-04.4).
    /// </summary>
    const float RollRadius = 0.4f, PitchRadius = 0.25f;
    /// <summary>
    /// The added mass along the hull as a share of the water it displaces, the added roll inertia as a share of its own, and the most the
    /// added mass across and up is of what it displaces (the plate values of a flat, shallow hull are for waves far quicker than a boat's).
    /// </summary>
    const float SurgeShare = 0.05f, RollShare = 0.2f, MostShare = 1;

    /// <summary>
    /// A hull's inertia of <paramref name="mass"/> kilograms over the box its mass is spread over: its roll radius
    /// <see cref="RollRadius"/> of its beam, its pitch and yaw radii <see cref="PitchRadius"/> of its length.
    /// </summary>
    public static BodyInertia Of(Vector3 size, float mass)
    {
        float roll = RollRadius * size.X, pitch = PitchRadius * size.Z;
        var tensor = new BepuUtilities.Symmetric3x3
        {
            XX = 1 / (mass * pitch * pitch), YY = 1 / (mass * pitch * pitch), ZZ = 1 / (mass * roll * roll),
        };
        return new BodyInertia { InverseMass = 1 / mass, InverseInertiaTensor = tensor };
    }

    /// <summary>
    /// The water moving with a hull <paramref name="length"/> by <paramref name="beam"/> in the water and <paramref name="draft"/> deep in
    /// it (units), displacing <paramref name="displaced"/> kilograms of water as dense as <paramref name="density"/> (kg a unit³), with a roll
    /// inertia of its own of <paramref name="roll"/>: by strip theory, a plate across (sway: ρπT²/2 a unit of length) and a plate under it
    /// (heave: ρπB²/8), no more than <see cref="MostShare"/> of what it displaces; along it <see cref="SurgeShare"/>; pitch and yaw as the heave
    /// and the sway spread along its length; roll <see cref="RollShare"/> of its own. In the hull's axes (x across, y up, z along); none out of
    /// the water.
    /// </summary>
    public static (Vector3 Linear, Vector3 Angular) Added(float length, float beam, float draft, float displaced, float density, float roll)
    {
        if (!(length > 0 && beam > 0 && draft > 0 && displaced > 0)) return default;

        float most = MostShare * displaced;
        float sway = MathF.Min(most, density * MathF.PI * draft * draft / 2 * length);
        float heave = MathF.Min(most, density * MathF.PI * beam * beam / 8 * length);
        float spread = length * length / 12;
        return (new Vector3(sway, heave, SurgeShare * displaced), new Vector3(heave * spread, sway * spread, RollShare * roll));
    }

    /// <summary>
    /// The water's <paramref name="force"/> and <paramref name="torque"/> (about the centre of mass, world axes) on <paramref name="body"/>
    /// for <paramref name="dt"/> seconds, with <paramref name="added"/> mass: in each of the hull's directions the body takes its share of
    /// the mass, of the water's force and of its own weight (gravity, applied whole by the scene, is given back the rest), and of the torque
    /// by its inertia's share. The added mass is moved by the water's own change of motion in the step, <paramref name="carried"/> (its pitch
    /// rate about the hull's x, its rise, its roll rate about the hull's z; <see cref="HullDynamics"/>): it resists the hull's motion through
    /// the water, not with it (strip theory's diffraction in long waves). Divided into the water's pressure alone, it held the hull back from
    /// every wave it should ride: in a head sea it lagged them by half their height and drove its bow under.
    /// </summary>
    public static void Apply(BodyReference body, Vector3 force, Vector3 torque, (Vector3 Linear, Vector3 Angular) added, float dt, Vector3 carried = default)
    {
        if (added == default)
        {
            body.ApplyLinearImpulse(force * dt);
            body.ApplyAngularImpulse(torque * dt);
            return;
        }

        var turn = body.Pose.Orientation;
        var back = Quaternion.Conjugate(turn);
        var inertia = body.LocalInertia;
        float mass = 1 / inertia.InverseMass;
        var weight = new Vector3(0, -mass * VehiclePhysics.Gravity, 0);
        var share = Share(mass, added.Linear);
        var local = Vector3.Transform(force + weight, back) * dt + added.Linear * Vector3.Transform(new Vector3(0, carried.Y, 0), back);
        body.ApplyLinearImpulse(Vector3.Transform(local * share, turn) - weight * dt);
        var spun = Vector3.Transform(torque, back) * dt + added.Angular * new Vector3(carried.X, 0, carried.Z);
        body.ApplyAngularImpulse(Vector3.Transform(spun * Turning(inertia, added.Angular), turn));
    }

    /// <summary>
    /// A blow from outside on hull <paramref name="v"/>'s <paramref name="body"/>: <paramref name="impulse"/> at <paramref name="offset"/>
    /// from its centre of mass, taken by the hull with the water it moves (<see cref="Vehicle.Added"/>, the last physics step's).
    /// </summary>
    public static void Strike(Vehicle v, BodyReference body, Vector3 impulse, Vector3 offset)
    {
        if (v.Added == default)
        {
            body.ApplyImpulse(impulse, offset);
            return;
        }

        var turn = body.Pose.Orientation;
        var back = Quaternion.Conjugate(turn);
        var inertia = body.LocalInertia;
        var linear = Vector3.Transform(impulse, back) * Share(1 / inertia.InverseMass, v.Added.Linear);
        var angular = Vector3.Transform(Vector3.Cross(offset, impulse), back) * Turning(inertia, v.Added.Angular);
        body.ApplyLinearImpulse(Vector3.Transform(linear, turn));
        body.ApplyAngularImpulse(Vector3.Transform(angular, turn));
    }

    static Vector3 Share(float mass, Vector3 added) => new(mass / (mass + added.X), mass / (mass + added.Y), mass / (mass + added.Z));

    static Vector3 Turning(BodyInertia inertia, Vector3 added)
    {
        var t = inertia.InverseInertiaTensor;
        static float One(float inverse, float more) => inverse > 0 ? 1 / (1 + more * inverse) : 1;
        return new Vector3(One(t.XX, added.X), One(t.YY, added.Y), One(t.ZZ, added.Z));
    }

    /// <summary>
    /// The effective mass along a hull of <paramref name="mass"/> kilograms afloat: with the water it moves along its length (what its
    /// drive and its stops are reckoned with).
    /// </summary>
    public static float Along(float mass) => mass * (1 + SurgeShare);
}
