namespace VehicleFramework.Vehicles;

/// <summary>
/// What a hull makes of its power and its helm on calm water, worked out of its definition and its mass: the water's resistance to its way, its stops, its
/// turns. What its drivers and planners count on, and what its forces (<see cref="HullPlane"/>) follow where they say so.
/// </summary>
internal static partial class HullDynamics
{
    /// <summary>
    /// The resistance law (<see cref="Resistance"/>): the share of the shaft power the empirical laws give that is the water's resistance
    /// times the speed (a working hull's propulsive efficiency); the Admiralty coefficient of a blunt hull and what a fine entrance adds to it
    /// (Δ^⅔ V³ / P, tonnes, knots, kW); Crouch's constant of a blunt hull and what a fine entrance adds (mph over √(hp / lb)); the hull speed
    /// over the root of the waterline length (knots, metres); and the wall: from <see cref="WallFrom"/> of the hull speed the power a
    /// displacing hull needs grows by <see cref="Wall"/> times the fourth power of the share past it. Calibrated on the stock hulls' targets and
    /// real craft (a 41 m, 600 t trawler on 1,190 kW at 13 kn; a 6 m, 1.7 t runabout on 149 kW at 40 kn; a 15 ft skiff; a 12.8 m, 12.8 t hull on
    /// 110 kW at 7.5 kn, 91% of its hull speed).
    /// </summary>
    const double Propulsive = 0.65, AdmiraltyBlunt = 110, AdmiraltyFine = 400, CrouchBlunt = 100, CrouchFine = 240, HullSpeed = 2.43,
        WallFrom = 0.7, Wall = 1000;
    /// <summary>
    /// Knots and miles an hour in metres a second, pounds in a kilogram and watts in a horsepower.
    /// </summary>
    const double Knot = 0.514444, Mile = 0.44704, Pounds = 2.20462, Horsepower = 745.7;
    /// <summary>
    /// The least <see cref="WaterHull.TurnLengths"/> the turn rate is worked out with.
    /// </summary>
    const float MinTurnLengths = 0.1f;
    /// <summary>
    /// The throttle from which the screw's wash turns the hull in full, and the share of that wash going astern (the screw then pulls the water
    /// off the rudder).
    /// </summary>
    const float WashThrottle = 0.04f, AsternWash = 0.35f;

    /// <summary>
    /// The water's resistance to a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms going <paramref name="speed"/> units a
    /// second along its length on calm water (a force in the world's units), from what it is: its displacement, its waterline length and its
    /// form's entrance (<see cref="HullForm.Entrance"/>: a fine bow is the better hull), times its <see cref="WaterHull.Drag"/>. Whichever of two
    /// laws needs the less power: displacing, the Admiralty relation (power as its displacement to the ⅔ and the speed's cube) with a wall
    /// near its hull speed (2.43 √L knots), set by its length; planing, Crouch's (power as its weight and the speed's square), which a light,
    /// powerful hull reaches past the hump between them. Each law gives the shaft power, of which <see cref="Propulsive"/> is the water's.
    /// </summary>
    public static float Resistance(VehicleDefinition d, float speed, float mass)
    {
        if (!(speed > 0 && mass > 0)) return 0;

        var hull = d.Hull ?? new WaterHull();
        double entrance = Math.Clamp((hull.Form ?? new HullForm()).Entrance, 0, 1);
        double metres = speed / 10.0, knots = metres / Knot, length = Math.Max(HullShape.Of(d).Length / 10.0, 0.1);
        double past = Math.Max(0, knots / (HullSpeed * Math.Sqrt(length)) - WallFrom);
        double displacing = Math.Pow(mass / 1000.0, 2.0 / 3) * knots * knots * knots / (AdmiraltyBlunt + AdmiraltyFine * entrance)
            * (1 + Wall * past * past * past * past) * 1000;
        double crouch = metres / Mile / (CrouchBlunt + CrouchFine * entrance), planing = mass * Pounds * crouch * crouch * Horsepower;
        return (float)(Propulsive * Math.Min(displacing, planing) / metres * 10 * hull.Drag);
    }

    /// <summary>
    /// The speed the hull makes at full throttle on <paramref name="watts"/> weighing <paramref name="mass"/> kilograms (units per second): where
    /// its drive meets the water's resistance (<see cref="TopSpeeds.Hull"/>). An engine's top speed is that very speed on its full power with
    /// its design mass; a paddled hull's is the pace given it, which its paddlers may not reach and never pass.
    /// </summary>
    public static float Attainable(VehicleDefinition d, float watts, float mass)
    {
        float makes = TopSpeeds.Hull(d, watts, mass: mass);
        return d.Power.Source == PowerSource.Manual ? MathF.Min(makes, d.TopSpeed) : makes;
    }

    /// <summary>
    /// The seconds a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms on <paramref name="watts"/> takes from rest to
    /// <paramref name="speed"/> (units per second) at full throttle, at most: its screws coming up to full, then their push from rest against the
    /// water it moves along with it. What its driver waits before it counts it stuck.
    /// </summary>
    public static float Gathering(VehicleDefinition d, float mass, float watts, float speed)
    {
        float push = watts > 0 && mass > 0 ? HullScrew.Thrust(d, watts, 0) / HullInertia.Along(mass) : 0;
        return ResponseOf(d) + (push > 0 ? speed / push : 0);
    }

    /// <summary>
    /// The least deceleration (units per second squared) a hull of <paramref name="mass"/> kilograms on <paramref name="watts"/> stops
    /// from any speed up to its top speed going <paramref name="way"/> (1 ahead, -1 astern) with its brake full on: its screws' push from rest
    /// against that way, with the water it moves along with it, the least at the end of the stop where the resistance is gone; no less than its
    /// <see cref="VehicleDefinition.Braking"/>. Its screws come to it only after <see cref="StopLag"/>. What the drivers plan its stops by.
    /// </summary>
    public static float Stopping(VehicleDefinition d, float mass, float watts, float way)
    {
        var hull = d.Hull ?? new WaterHull();
        if (!(watts > 0 && mass > 0)) return d.Braking;

        return MathF.Max(d.Braking, HullScrew.Thrust(d, watts, 0) * (way > 0 ? hull.Astern : 1) / HullInertia.Along(mass));
    }

    /// <summary>
    /// The seconds a hull of <paramref name="d"/> under way loses to its screw before it stops at <see cref="Stopping"/>: back to idle from full
    /// and on to full the other way, as much as it goes on at its speed (half the second leg's).
    /// </summary>
    public static float StopLag(VehicleDefinition d) => 1.5f * ResponseOf(d);

    /// <summary>
    /// How far (units) a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms on <paramref name="watts"/> going
    /// <paramref name="speed"/> ahead goes on with its screws put full astern: on at its speed while they come round (<see cref="StopLag"/>),
    /// then at its least deceleration (<see cref="Stopping"/>); its resistance shortens it.
    /// </summary>
    internal static float StopDistance(VehicleDefinition d, float mass, float watts, float speed)
    {
        float a = Stopping(d, mass, watts, 1);
        return MathF.Abs(speed) * StopLag(d) + speed * speed / (2 * MathF.Max(a, 1e-3f));
    }

    /// <summary>
    /// The seconds a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms on <paramref name="watts"/> takes to lie stopped from
    /// <paramref name="speed"/> on calm water, at most: its screws coming round (<see cref="StopLag"/>), its least deceleration
    /// (<see cref="Stopping"/>) and its screws back to idle.
    /// </summary>
    internal static float StopSeconds(VehicleDefinition d, float mass, float watts, float speed) =>
        StopLag(d) + MathF.Abs(speed) / MathF.Max(Stopping(d, mass, watts, 1), 1e-3f) + ResponseOf(d);

    /// <summary>
    /// The turn rate (radians a second, unsigned) a hull of <paramref name="d"/> is described with going <paramref name="along"/> on
    /// <paramref name="throttle"/>: its way through the water turns it on an arc <see cref="WaterHull.TurnLengths"/> of its lengths wide, the
    /// screw's wash on its rudder by <see cref="WaterHull.Wash"/> of its <see cref="WaterHull.TurnRate"/> (a third of that astern), and as much
    /// lying still where it turns on the spot (<see cref="TurnsOnSpot"/>), whichever is more, and never faster than its turn rate. What its
    /// helmsman asks of the rudder, not what the rudder makes (<see cref="SteadyTurn"/>).
    /// </summary>
    internal static float Described(VehicleDefinition d, WaterHull hull, float along, float throttle)
    {
        float flow = MathF.Min(hull.TurnRate, MathF.Abs(along) / (MathF.Max(hull.TurnLengths, MinTurnLengths) * d.Size.Z));
        float wash = hull.TurnRate * hull.Wash * MathF.Min(1, MathF.Abs(throttle) / WashThrottle) * (throttle < 0 ? AsternWash : 1);
        float spot = TurnsOnSpot(d) ? hull.TurnRate * hull.Wash : 0;
        return MathF.Max(flow, MathF.Max(wash, spot));
    }

    /// <summary>
    /// The steady turn rate (radians a second) of a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms going
    /// <paramref name="speed"/> (units a second) with its helm hard over and its screws holding that speed, no faster than its helmsman asks
    /// (<see cref="Described"/>): its rudders against the water's hold on its sway and turn (<see cref="HullPlane"/>). What its arcs are planned
    /// with.
    /// </summary>
    public static float SteadyTurn(VehicleDefinition d, float mass, float speed) => HullPlane.Turning(d, mass, speed).Rate;

    /// <summary>
    /// The radius (units) of the steady turn of a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms going
    /// <paramref name="speed"/> (<see cref="SteadyTurn"/>; infinite: it does not turn).
    /// </summary>
    internal static float TurnRadius(VehicleDefinition d, float mass, float speed) =>
        SteadyTurn(d, mass, speed) is var rate && rate > 0 ? speed / rate : float.PositiveInfinity;

    /// <summary>
    /// The seconds a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms going <paramref name="speed"/> (units a second:
    /// what it makes, <see cref="Attainable"/>) takes to come round a half turn with its helm hard over, from a straight run (its turn
    /// growing to its steady one, <see cref="SteadyTurn"/>). What its driver waits before it counts an order astern as getting nowhere.
    /// </summary>
    public static float HalfTurn(VehicleDefinition d, float mass, float speed) => HullPlane.Turning(d, mass, speed).Half;

    /// <summary>
    /// Whether <paramref name="d"/> turns lying still with no way on: by its thrusters, or its screws apart.
    /// </summary>
    internal static bool TurnsOnSpot(VehicleDefinition d) => d.Medium == VehicleMedium.Water && (HullThrust.Fitted(d) || ScrewsApart(d));

    /// <summary>
    /// The steady turn (radians a second) of a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms on
    /// <paramref name="watts"/> lying still (0: it does not turn so), no faster than its helmsman asks.
    /// </summary>
    internal static float SpotTurn(VehicleDefinition d, float mass, float watts)
    {
        if (!TurnsOnSpot(d)) return 0;
        var hull = d.Hull ?? new WaterHull();
        return MathF.Min(hull.TurnRate * hull.Wash, HullPlane.Spot(d, mass, watts));
    }

    /// <summary>
    /// Whether <paramref name="d"/> goes sideways (side thrusters fitted).
    /// </summary>
    internal static bool Strafes(VehicleDefinition d) => d.Medium == VehicleMedium.Water && HullThrust.Fitted(d);

    /// <summary>
    /// The steady sideways speed (units a second) of a hull of <paramref name="d"/> weighing <paramref name="mass"/> kilograms on calm water
    /// with its thrusters full across, its heading held (0: it does not go sideways).
    /// </summary>
    internal static float StrafeSpeed(VehicleDefinition d, float mass) => Strafes(d) ? HullPlane.Strafe(d, mass) : 0;
}
