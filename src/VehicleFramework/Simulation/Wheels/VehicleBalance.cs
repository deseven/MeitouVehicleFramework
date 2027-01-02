using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The balance of a vehicle on wheels in one line (<see cref="BalanceDefinition"/>): nothing in its wheels holds it upright, so its rider
/// does, with a torque about its length that brings its lean to the one wanted: into the turn asked for, by the sideways pull of its speed
/// on that arc (there the ground's push and the tyres' grip pass through its centre of mass, and the torque has nothing to hold), upright
/// standing. The steering follows the lean (<see cref="Lock"/>): it turns only as far as the lean it has holds, and into a lean it
/// did not ask for, which brings it back up at speed; and the fork's trail turns it into a slide (<see cref="Trail"/>). Its brakes take
/// only the grip the lean leaves (<see cref="Tyre.Push"/>). The torque is no more than holds its weight leaning
/// <see cref="BalanceDefinition.Hold"/> (more at a crawl, where the rider's feet come down): pushed further off its balance (struck,
/// landing askew) it tips on. With nobody
/// driving, one left standing is held upright by its stand; one that rolls on or leans has nothing and falls.
/// </summary>
internal static class VehicleBalance
{
    /// <summary>
    /// The squared flat length of the nose's direction under which it points straight up or down: no lean to speak of.
    /// </summary>
    const float StraightUpSquared = 1e-4f;
    /// <summary>
    /// The slowest speed the steering's lock is counted for (units per second).
    /// </summary>
    const float LockFrom = 10;
    /// <summary>
    /// The share of the rider's hold the steering may leave it to carry: the turn is that much off what the lean balances at most.
    /// </summary>
    const float HoldShare = 0.5f;
    /// <summary>
    /// The share of the lean rate it lacks that the rider's push makes up in one step.
    /// </summary>
    const float RateShare = 0.5f;
    /// <summary>
    /// The share of the rider's push counted on to stop a lean that is under way.
    /// </summary>
    const float BrakeShare = 0.5f;
    /// <summary>
    /// The speed ahead (units per second) from which the fork's trail turns it all the way into a slide, less under it.
    /// </summary>
    const float TrailSpeed = 20;

    /// <summary>
    /// How far a body turned by <paramref name="rotation"/> leans to its right of the upright through its length (radians).
    /// </summary>
    public static float Lean(Quaternion rotation)
    {
        var forward = Vector3.Transform(Vector3.UnitZ, rotation);
        var right = Vector3.Cross(Vector3.UnitY, forward);
        if (right.LengthSquared() < StraightUpSquared) return 0;

        right = Vector3.Normalize(right);
        var up = Vector3.Transform(Vector3.UnitY, rotation);
        return MathF.Atan2(Vector3.Dot(up, right), Vector3.Dot(up, Vector3.Cross(forward, right)));
    }

    /// <summary>
    /// Whether a vehicle of <paramref name="d"/> turned by <paramref name="rotation"/> is past its fall tilt (false without a balance).
    /// </summary>
    public static bool Fallen(VehicleDefinition d, Quaternion rotation) =>
        d.Balance is { } balance && Vector3.Transform(Vector3.UnitY, rotation).Y < MathF.Cos(balance.FallTilt);

    /// <summary>
    /// How high the centre of mass is over the tyres' contact with the wheels at rest (units): the arm its weight tips it by.
    /// </summary>
    public static float Arm(VehicleDefinition d) =>
        MathF.Max(1, d.CentreOfMass.Y - d.Wheels.Min(w => w.Mount.Y - w.Radius - w.Travel * (1 - w.Rest)));

    /// <summary>
    /// The sideways pull (units per second squared, positive to the right) of <paramref name="speed"/> on the arc of steering wheels
    /// turned by <paramref name="steer"/>.
    /// </summary>
    static float Pull(VehicleDefinition d, float speed, float steer) => speed * speed * MathF.Tan(steer) / Cornering.Wheelbase(d);

    /// <summary>
    /// The turn of the steering wheels that gives <paramref name="pull"/> (<see cref="Pull"/>) at <paramref name="speed"/>.
    /// </summary>
    static float Turn(VehicleDefinition d, float speed, float pull) => MathF.Atan(pull * Cornering.Wheelbase(d) / (speed * speed));

    /// <summary>
    /// The turns the steering wheels of <paramref name="v"/> are kept between (radians, positive to the right) going at
    /// <paramref name="speed"/> (ahead or backing: the pull of a turn is to the same side) leaning <paramref name="lean"/> to the right: their lock either way, and for a balanced vehicle with
    /// its rider the turns whose pull is within <see cref="HoldShare"/> of the rider's hold of what the lean balances, and no more than
    /// the largest lean holds. So it leans before it turns (a turn ahead of the lean threw it over to the outside), and steers under a
    /// lean it did not ask for.
    /// </summary>
    public static (float Least, float Most) Lock(Vehicle v, float speed, float lean)
    {
        var d = v.Definition;
        if (d.Balance is not { } balance || v.Down || v.Driver.IsNone) return (-d.MaxSteer, d.MaxSteer);

        speed = MathF.Max(MathF.Abs(speed), LockFrom);
        float most = VehiclePhysics.Gravity * MathF.Tan(balance.MaxLean), slack = HoldShare * MathF.Sin(balance.Hold);
        var (sin, cos) = MathF.SinCos(Math.Clamp(lean, -balance.FallTilt, balance.FallTilt));
        float least = Math.Clamp(VehiclePhysics.Gravity * (sin - slack) / cos, -most, most);
        float top = Math.Clamp(VehiclePhysics.Gravity * (sin + slack) / cos, -most, most);
        return (Math.Clamp(Turn(d, speed, least), -d.MaxSteer, d.MaxSteer), Math.Clamp(Turn(d, speed, top), -d.MaxSteer, d.MaxSteer));
    }

    /// <summary>
    /// How far the trail of its fork turns the steering wheels into a slide (radians, positive to the right), beside what its rider asks:
    /// by the angle its rear end slides off its length at, going <paramref name="ahead"/> and <paramref name="aside"/> to the right (units per
    /// second) where its rear wheel touches. Without it nothing caught a rear wheel that had stepped out: the bike went round until its
    /// tyres held again and threw it over to the outside, on flat ground too.
    /// </summary>
    public static float Trail(float ahead, float aside) => ahead > 0 ? MathF.Atan2(aside, MathF.Max(ahead, TrailSpeed)) : 0;

    /// <summary>
    /// The lean its rider wants (radians to the right) going at <paramref name="speed"/> with <paramref name="steer"/> asked of
    /// the steering (-1 .. 1): the one that balances the pull of that turn, within the largest lean. Backing too: it was thrown to
    /// the outside of a turn it backed through upright.
    /// </summary>
    static float Wanted(VehicleDefinition d, BalanceDefinition balance, float speed, float steer)
    {
        float pull = Pull(d, speed, Math.Clamp(steer, -1, 1) * d.MaxSteer);
        return Math.Clamp(MathF.Atan(pull / VehiclePhysics.Gravity), -balance.MaxLean, balance.MaxLean);
    }

    /// <summary>
    /// One step of <paramref name="dt"/> seconds of the balance on <paramref name="body"/>, its driver asking <paramref name="steer"/>
    /// of the steering and the ground bearing on its wheels or not (<paramref name="carried"/>); nothing for a vehicle without one, down or
    /// destroyed.
    /// </summary>
    public static void Step(Vehicle v, BodyReference body, float steer, bool carried, float dt)
    {
        var d = v.Definition;
        if (d.Balance is not { } balance || v.Down || v.Destroyed) return;

        float roll = body.LocalInertia.InverseInertiaTensor.ZZ;
        if (!(roll > 0)) return;

        var velocity = body.Velocity;
        var forward = Vector3.Transform(Vector3.UnitZ, body.Pose.Orientation);
        bool ridden = !v.Driver.IsNone;
        // Off the ground it is brought upright to land on its wheels: leaned on into its turn there, it came down on its side.
        float wanted = ridden && carried ? Wanted(d, balance, Vector3.Dot(velocity.Linear, forward), steer) : 0;
        float off = wanted - Lean(body.Pose.Orientation);
        // The stand holds only one that stands (settling on its springs it does).
        if (!ridden && ((velocity.Linear with { Y = 0 }).Length() > VehicleExits.ExitSpeed || MathF.Abs(off) > balance.Hold)) return;

        // The lean is brought toward the one wanted at a rate, and RateShare of the rate it lacks is made up in the step, as the tyres
        // take out their slip: by the body's own inertia, the least it can turn with (about the line it stands on it is more), so the
        // step never overshoots. A spring and damper on the lean shook a softly sprung one off its stand.
        // A lean to the right is a turn against its forward axis.
        float rate = -Vector3.Dot(velocity.Angular, forward), wantedRate = MathF.Tau * balance.Frequency * off, most = float.MaxValue;
        if (ridden)
        {
            // Under the feet's speed the rider's feet come down and hold more, the more the slower.
            float along = MathF.Abs(Vector3.Dot(velocity.Linear, forward)), arm = Arm(d);
            float feet = along < balance.FeetSpeed ? 1 + (balance.FeetHold - 1) * (1 - along / balance.FeetSpeed) : 1;
            most = v.Mass * VehiclePhysics.Gravity * arm * MathF.Sin(balance.Hold) * feet;
            // No faster than the rider's push stops again within what is left of the way (half of it: the rest holds what else
            // pushes it over): swung from one lean to the other as fast as it went, it went on past the lean it wanted, and down.
            float stops = BrakeShare * most / (1 / roll + v.Mass * arm * arm);
            float fastest = MathF.Sqrt(2 * stops * MathF.Abs(off));
            wantedRate = Math.Clamp(wantedRate, -fastest, fastest);
        }

        float torque = Math.Clamp(RateShare * (wantedRate - rate) / (roll * dt), -most, most);

        body.ApplyAngularImpulse(forward * (-torque * dt));
    }
}
