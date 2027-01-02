using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A line from a point on a vehicle's body to a far end, as a semi-hard leash: free while the point is within <see cref="Reach"/> of the end,
/// then pulling the point back along the line, the pull growing from nothing (no jerk at the limit: it rises with the square of the stretch over
/// <see cref="Give"/>, then as a stiff spring of <see cref="Period"/> for the body's mass), damped along the line while stretched and never
/// pushing; and a line that drags (<see cref="Drag"/>: a chain lying on a bed) damps the point's motion at
/// any stretch; the two together at most <see cref="MostPull"/> g. The pull acts at the point, so it also turns the body (a hull lying to a chain at its bow swings
/// round to it). A <see cref="Level"/> line measures and pulls across the world's horizontal plane only: a chain lying on a bed, whose depth is
/// taken up by the scope it was paid out with; one with a <see cref="Slope"/> pulls the point down as well, by that share of its pull (a chain
/// running down to the bed from a hull). Past <see cref="Yield"/> the pull is at its bound: a far end that can give (an anchor dragged over the
/// bed) is moved by the caller so the line stretches no further. The far end is a fixed point of the world (an anchor on the bed); a line to another body (a
/// crane's load) would take the equal and opposite pull at its own point. Pure: <see cref="Pull"/> only works the force out, the caller
/// applies it (a hull with the water's forces, <see cref="HullDynamics"/>).
/// </summary>
/// <param name="Local">The point on the body, in the vehicle's space (units; origin at the body box's middle).</param>
/// <param name="End">The far end, in the world (units).</param>
/// <param name="Reach">How far the point goes from the end freely (units).</param>
internal readonly record struct Tether(Vector3 Local, Vector3 End, float Reach)
{
    /// <summary>
    /// The stretch past <see cref="Reach"/> over which the pull grows in from nothing to the spring's (units).
    /// </summary>
    public float Give { get; init; } = 1;
    /// <summary>
    /// The period the body would swing in on the stretched line, for the mass the pull is worked out with (seconds): the line's stiffness.
    /// </summary>
    public float Period { get; init; } = 4;
    /// <summary>
    /// How damped that swing is along the line (a share of critical).
    /// </summary>
    public float Damping { get; init; } = 0.7f;
    /// <summary>
    /// How much the line damps the point's motion slack or not, as a share of critical for <see cref="Period"/> (0: not at all; a chain dragged
    /// over the bed does).
    /// </summary>
    public float Drag { get; init; }
    /// <summary>
    /// The most the line pulls, in g of the body's mass.
    /// </summary>
    public float MostPull { get; init; } = 1;
    /// <summary>
    /// The stretch past <see cref="Reach"/> at which the line comes bar taut (units; infinite: never): past it the line hardly gives
    /// (<see cref="TautPeriod"/>), so a body that got that far with way on it is snatched to a stop, at most at <see cref="MostPull"/> (a chain's
    /// sag takes up a slow body's way softly; a fast one's it straightens and runs into the line's own stiffness).
    /// </summary>
    public float Taut { get; init; } = float.PositiveInfinity;
    /// <summary>
    /// The period the body would swing in on the line bar taut (seconds): its stiffness past <see cref="Taut"/>.
    /// </summary>
    public float TautPeriod { get; init; } = 0.4f;
    /// <summary>
    /// Whether it measures and pulls across the horizontal plane only.
    /// </summary>
    public bool Level { get; init; }
    /// <summary>
    /// How much a <see cref="Level"/> line pulls the point down for each unit it pulls it across (the tangent of the line's angle down to the
    /// end; 0: not at all).
    /// </summary>
    public float Slope { get; init; }

    /// <summary>
    /// The stretch past <see cref="Reach"/> (units) at which the spring alone pulls a body of <paramref name="mass"/> kilograms at its bound
    /// (<see cref="MostPull"/>): beyond it, a far end that gives (an anchor dragging) moves rather than the line stretching on.
    /// </summary>
    public float Yield(float mass)
    {
        float rate = 2 * MathF.PI / Period, stiffness = mass * rate * rate, give = MathF.Max(Give, 1e-3f), bound = Most(mass);
        float soft = bound < stiffness * give / 2 ? MathF.Sqrt(2 * give * bound / stiffness) : bound / stiffness + give / 2;
        if (soft <= Taut) return soft;

        float hard = 2 * MathF.PI / TautPeriod;
        return Taut + (bound - Spring(Taut, stiffness, give)) / (mass * hard * hard);
    }

    /// <summary>
    /// The soft spring's pull at <paramref name="stretch"/> past the reach: from nothing over the give, then linear.
    /// </summary>
    static float Spring(float stretch, float stiffness, float give) =>
        stiffness * (stretch < give ? stretch * stretch / (2 * give) : stretch - give / 2);

    /// <summary>
    /// The point on the body in the world, for a body of <paramref name="pose"/> whose centre of mass lies at <paramref name="centreOfMass"/> of
    /// the vehicle's space.
    /// </summary>
    public Vector3 Point(RigidPose pose, Vector3 centreOfMass) => pose.Position + Vector3.Transform(Local - centreOfMass, pose.Orientation);

    /// <summary>
    /// How far the point at <paramref name="point"/> lies past the reach (units; 0 or less: slack).
    /// </summary>
    public float Stretch(Vector3 point) => Away(point).Length() - Reach;

    /// <summary>
    /// How taut the line is with the point at <paramref name="point"/>: 0 slack, 1 from the end of the give on.
    /// </summary>
    public float Tension(Vector3 point) => Math.Clamp(Stretch(point) / MathF.Max(Give, 1e-3f), 0, 1);

    /// <summary>
    /// The way the line runs from its end to the point at <paramref name="point"/> (a unit vector; none at the end).
    /// </summary>
    public Vector3 Direction(Vector3 point)
    {
        var away = Away(point);
        float distance = away.Length();
        return distance > 1e-6f ? away / distance : Vector3.Zero;
    }

    /// <summary>
    /// The line's pull on a body of <paramref name="mass"/> kilograms at <paramref name="pose"/> going <paramref name="velocity"/> (its centre of
    /// mass at <paramref name="centreOfMass"/> of the vehicle's space): the force (world, the world's units) and where it acts (world); only its
    /// drag while the line is slack. <paramref name="reduced"/> is the mass the body has at the point along the line (less than its own where
    /// the pull turns it: a hull's bow, <see cref="HullDynamics"/>): a bar-taut line is damped critically for that, not for the whole mass,
    /// which overdamped the point and kicked it back harder than it came.
    /// </summary>
    public (Vector3 Force, Vector3 At) Pull(RigidPose pose, BodyVelocity velocity, Vector3 centreOfMass, float mass, float reduced = float.PositiveInfinity)
    {
        var at = Point(pose, centreOfMass);
        if (!(mass > 0)) return (Vector3.Zero, at);

        float rate = 2 * MathF.PI / Period;
        var moving = velocity.Linear + Vector3.Cross(velocity.Angular, at - pose.Position);
        if (Level) moving.Y = 0;
        var drag = -2 * Drag * mass * rate * moving;
        var away = Away(at);
        float distance = away.Length(), stretch = distance - Reach;
        float most = Most(mass);
        if (!(stretch > 0)) return (Bounded(drag, most), at);

        var line = away / distance;
        float give = MathF.Max(Give, 1e-3f), stiffness = mass * rate * rate;
        float spring = Spring(MathF.Min(stretch, Taut), stiffness, give);
        float damper = 2 * Damping * mass * rate * Vector3.Dot(moving, line) * MathF.Min(1, stretch / give);
        if (stretch > Taut)
        {
            // Bar taut: the line's own stiffness, damped critically, takes the body's way.
            float hard = 2 * MathF.PI / TautPeriod;
            spring += mass * hard * hard * (stretch - Taut);
            damper = 2 * hard * MathF.Sqrt(mass * MathF.Min(mass, reduced)) * MathF.Max(0, Vector3.Dot(moving, line));
        }

        float pull = Math.Clamp(spring + damper, 0, most);
        return (Bounded(drag - line * pull, most) - new Vector3(0, Slope * pull, 0), at);
    }

    /// <summary>
    /// The most the line pulls across on a body of <paramref name="mass"/> kilograms (world units): <see cref="MostPull"/> is its whole tension,
    /// so a line running steeply down (<see cref="Slope"/>) has less of it across (an anchor holds the line however it pulls, and a steep one
    /// breaks it out sooner).
    /// </summary>
    float Most(float mass) => MostPull * VehiclePhysics.Gravity * mass / MathF.Sqrt(1 + Slope * Slope);

    static Vector3 Bounded(Vector3 force, float most)
    {
        float size = force.Length();
        return size > most ? force * (most / size) : force;
    }

    Vector3 Away(Vector3 point)
    {
        var away = point - End;
        if (Level) away.Y = 0;
        return away;
    }
}
