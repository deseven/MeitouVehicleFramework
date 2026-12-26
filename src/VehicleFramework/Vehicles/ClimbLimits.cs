using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The steepest ground a vehicle drives up, by ground type: what its tyres hold as <see cref="VehicleDynamics"/>
/// counts it. On a grade the load moves to the rear wheels by the height of the centre of mass; the driven wheels push with at most the
/// ground's grip times the tyre's times their load, against the grade's pull and every wheel's rolling resistance. A rear-drive car on sand
/// holds about 10 degrees, the same with all wheels driven about 20; the searches took 30 for all and sent it up dunes it spun its wheels on.
/// A walker's are what its feet take (<see cref="WalkerFooting"/>).
/// </summary>
internal static class ClimbLimits
{
    /// <summary>
    /// The share of what the tyres hold a search plans with (a driver's throttle and a bump take the rest), and the least and the most grade
    /// (rise over run; the most is the searches' own steepest ground).
    /// </summary>
    const float Share = 0.85f, Least = 0.05f, Most = 0.577f;
    /// <summary>
    /// From what share of a limit on the ground costs more, and how much more at the limit.
    /// </summary>
    public const float CostFrom = 0.6f, CostAt = 4;

    /// <summary>
    /// The speed a climb is taken at at least (units per second): the engine must push the loaded vehicle up at it.
    /// </summary>
    const float ClimbSpeed = 20;
    /// <summary>
    /// The step (rise over run) the tyres' hold is searched in.
    /// </summary>
    const float GradeStep = 0.01f;
    /// <summary>
    /// A driver's strength a hand-driven vehicle's limits are worked out for.
    /// </summary>
    const float Strength = 50;
    /// <summary>
    /// What ground steeper than the vehicle drives up costs more whichever way it is crossed (down it, along it): a vehicle there cannot
    /// turn back, and one that slips or steers uphill on it stays (a car crossed a 25 degree slope, turned its nose up it and spun its
    /// wheels until its order ended).
    /// </summary>
    public const float RiskCost = 8;

    /// <summary>
    /// The limits of <paramref name="v"/> as it is loaded now (rise over run), by <see cref="GroundType"/>; in a convoy, the least of its
    /// members' (<paramref name="vehicles"/>: all of them), so the way its leader plans is one they all drive.
    /// </summary>
    public static float[] Of(Vehicle v, IReadOnlyList<Vehicle> vehicles)
    {
        var limits = Of(v.Definition, v.Mass);
        if (v.Convoy == 0) return limits;

        foreach (var other in vehicles)
        {
            if (other == v || other.Convoy != v.Convoy || other.Definition.Medium != VehicleMedium.Ground) continue;

            var theirs = Of(other.Definition, other.Mass);
            for (int type = 0; type < limits.Length; type++) limits[type] = MathF.Min(limits[type], theirs[type]);
        }

        return limits;
    }

    /// <summary>
    /// The limits of <paramref name="d"/> weighing <paramref name="mass"/> (rise over run), by <see cref="GroundType"/>: the less of what
    /// its tyres hold (<see cref="Holds"/>) and what its power pushes that mass up at <see cref="ClimbSpeed"/>.
    /// </summary>
    public static float[] Of(VehicleDefinition d, float mass)
    {
        if (d.Walker is not null) return WalkerFooting.Of(d).Limits();

        var response = d.Ground ?? GroundResponse.Default;
        float push = Push(d, mass);
        var limits = new float[GroundResponse.Count];
        for (int type = 0; type < limits.Length; type++)
        {
            var ground = response[(GroundType)type];
            float grade = Least;
            while (grade + GradeStep <= Most && Holds(d, ground, grade + GradeStep)) grade += GradeStep;

            limits[type] = MathF.Max(Least, MathF.Min(grade, push - ground.Rolling) * Share);
        }

        return limits;
    }

    /// <summary>
    /// What the power of <paramref name="d"/> pushes <paramref name="mass"/> with at <see cref="ClimbSpeed"/> (a share of its weight).
    /// </summary>
    static float Push(VehicleDefinition d, float mass) => d.Power.WattsFor(Strength) * VehicleDynamics.UnitsPerWatt / (ClimbSpeed * mass * VehiclePhysics.Gravity);

    /// <summary>
    /// The grade the power of a walker of <paramref name="d"/> weighing <paramref name="mass"/> takes it up on <paramref name="type"/> of ground
    /// (rise over run).
    /// </summary>
    internal static float Pushes(VehicleDefinition d, float mass, GroundType type) =>
        MathF.Max(Least, (Push(d, mass) - (d.Ground ?? WalkerDynamics.Feet)[type].Rolling) * Share);

    /// <summary>
    /// The climb limit under which a ground type is one the vehicle bogs down on (rise over run: 10 degrees), and what such ground
    /// costs more at the least limit.
    /// </summary>
    const float BogFrom = 0.176f, BogCost = 12;

    /// <summary>
    /// What ground of a type the vehicle drives up no steeper than <paramref name="limit"/> costs more for that alone (1: nothing).
    /// With little grip to spare a bump or a soft patch stops it: a rear-drive car, 3 degrees in shallow water, crossed a swamp the
    /// searches took for nearly free and sat in it five times.
    /// </summary>
    public static float Bog(float limit) => limit >= BogFrom ? 1 : 1 + (BogCost - 1) * (BogFrom - MathF.Max(limit, Least)) / (BogFrom - Least);

    /// <summary>
    /// What ground rising <paramref name="grade"/> the way a search goes costs more for <paramref name="limit"/> (1: nothing; infinite: it
    /// is not driven up).
    /// </summary>
    public static float Cost(float grade, float limit)
    {
        if (grade > limit) return float.PositiveInfinity;
        if (!(grade > 0)) return 1;

        float share = grade / limit;
        return share <= CostFrom ? 1 : 1 + (CostAt - 1) * (share - CostFrom) / (1 - CostFrom);
    }

    /// <summary>
    /// Whether the driven wheels of <paramref name="d"/> hold it nose up on <paramref name="grade"/>: each wheel's load from the body as a
    /// rigid beam on its wheels (shares of the weight across the slope, none below zero), the centre of mass that high above the tyres'
    /// contact.
    /// </summary>
    static bool Holds(VehicleDefinition d, GroundGrip ground, float grade)
    {
        var centre = d.CentreOfMass;
        float height = centre.Y - d.Wheels.Min(w => w.Mount.Y - w.Radius - w.Travel * w.Rest);
        float count = d.Wheels.Count, sum = 0, squares = 0;
        foreach (var wheel in d.Wheels)
        {
            float along = wheel.Mount.Z - centre.Z;
            sum += along;
            squares += along * along;
        }

        // Loads even + tilt x (the wheel's place along the body): they add up to the weight and balance the grade's pull at the centre's height.
        float spread = count * squares - sum * sum;
        float tilt = spread > 1e-3f ? (-grade * height * count - sum) / spread : 0;
        float even = (1 - tilt * sum) / count;
        float push = 0, loads = 0;
        foreach (var wheel in d.Wheels)
        {
            float load = MathF.Max(0, even + tilt * (wheel.Mount.Z - centre.Z));
            loads += load;
            if (wheel.Driven) push += ground.Grip * wheel.Grip * load;
        }

        return loads > 0 && push / loads >= grade + ground.Rolling;
    }
}
