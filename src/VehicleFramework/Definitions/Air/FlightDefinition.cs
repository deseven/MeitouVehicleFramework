using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How an air vehicle flies. What lifts it is a rotor, unless it has <see cref="Gas"/>. A rotor's lift and climb come from its
/// engine's power (<see cref="VehicleDefinition.Power"/>), the rotor's size and its mass with its load, by the momentum theory of a
/// hovering rotor, and it leans to move; a gas bag's come from its gas, it stays level and its engine only pushes it
/// (<see cref="GasLift"/>). The rest is how its pilot flies it, the same for both.
/// </summary>
public sealed record FlightDefinition
{
    /// <summary>
    /// The air's density (kg/m³), gravity (m/s²) and world units a metre.
    /// </summary>
    const float Air = 1.2f, G = 9.81f, Metre = 10;

    /// <summary>
    /// Gas that lifts it in place of a rotor (null: a rotor): an airship.
    /// </summary>
    public GasLift? Gas { get; init; }
    /// <summary>
    /// The lifting rotor's radius (units): a larger disc lifts more with the same power.
    /// </summary>
    public float RotorRadius { get; init; } = 42;
    /// <summary>
    /// The radius round its <see cref="Hub"/> it keeps clear of everything as it flies, turns and lands (units): its rotor's, or its
    /// gas bag's.
    /// </summary>
    public float Sweep => Gas?.Radius ?? RotorRadius;
    /// <summary>
    /// The share of the engine's power that becomes lift (the rotor's figure of merit, the tail rotor's and the gears' losses taken out).
    /// </summary>
    public float Efficiency { get; init; } = 0.62f;
    /// <summary>
    /// The height it flies at over the ground (units) until the player sets another (<see cref="FlightHeights"/>), and the least it keeps over
    /// anything standing on the ground (buildings, trees, rocks, other vehicles).
    /// </summary>
    public float CruiseHeight { get; init; } = 300;
    public float Clearance { get; init; } = 70;
    /// <summary>
    /// The most it leans to speed up, slow down and turn (radians), and the fastest its nose turns (radians per second).
    /// </summary>
    public float MaxTilt { get; init; } = 0.35f;
    public float TurnRate { get; init; } = 1.2f;
    /// <summary>
    /// The fastest it climbs whatever power it has to spare, the fastest it comes down, and how fast it comes down over the last stretch
    /// before its wheels touch (units per second).
    /// </summary>
    public float MaxClimb { get; init; } = 80;
    public float SinkRate { get; init; } = 35;
    /// <summary>
    /// The fastest it comes down onto its landing spot from high up (units per second): it starts down gently, comes to this while
    /// it has far to go, and slows again for the touch.
    /// </summary>
    public float DescentRate { get; init; } = 90;
    /// <summary>
    /// How deep the water may be where it lands (units; 0: dry ground only): one on tall skids stands in a marsh's shallows, where
    /// dry ground is rare. Water does an air vehicle no harm.
    /// </summary>
    public float Wade { get; init; }
    /// <summary>
    /// How far the ground it lands on may differ in height under it, as a share of its footprint's diagonal (its wheels and its
    /// body's corners): less for a long deck that should stand level.
    /// </summary>
    public float SpotSlope { get; init; } = 0.15f;
    public float TouchRate { get; init; } = 6;
    /// <summary>
    /// The seconds its rotor takes to come up to speed before it lifts off, and to run down.
    /// </summary>
    public float SpoolSeconds { get; init; } = 3;
    /// <summary>
    /// How far it wanders round its line and its height so it does not hang still (units; 0: none): slow waves of its own.
    /// </summary>
    public float Wander { get; init; } = 5;
    /// <summary>
    /// How hard the air knocks it about (units per second squared at its design mass; 0: still air): gusts that push it off its line
    /// and tip it, which its pilot only corrects after they are felt. A machine laden near what it can lift has less to answer with.
    /// </summary>
    public float Gusts { get; init; } = 14;
    /// <summary>
    /// How steadily it flies, 0 to 1: 0 is a machine cobbled together, thrown about by the air and
    /// swaying as its pilot corrects; toward 1 the gusts and its wandering go (by this share) and its attitude follows what the
    /// pilot asks more tightly (up to four times as fast), so it holds its place and its line. A mod sets it for the machine.
    /// </summary>
    public float Steadiness { get; init; }
    /// <summary>
    /// The rotors drawn turning (none: nothing turns).
    /// </summary>
    public IReadOnlyList<RotorDefinition> Rotors { get; init; } = [];
    /// <summary>
    /// The lifting rotor's hub in the vehicle's space: where the lift acts and the height its blades sweep at. A gas bag's: the
    /// middle of its underside (what stands lower may stand under it where it lands).
    /// </summary>
    public Vector3 Hub { get; init; } = new(0, 10, 0);
    /// <summary>
    /// How its blades sound (null: silent).
    /// </summary>
    public RotorSoundDefinition? Sound { get; init; }

    /// <summary>
    /// The most the rotor lifts on <paramref name="watts"/> of engine power, as a force in world units (kg units/s²): a hovering
    /// rotor's, the cube root of twice the air's density times its disc's area times the square of the power it turns into lift.
    /// </summary>
    public float Thrust(float watts)
    {
        float radius = RotorRadius / Metre, area = MathF.PI * radius * radius, power = Efficiency * watts;
        return MathF.Cbrt(2 * Air * area * power * power) * Metre;
    }

    /// <summary>
    /// The engine power (watts) it takes to hover with <paramref name="mass"/> kilograms.
    /// </summary>
    public float HoverPower(float mass)
    {
        float radius = RotorRadius / Metre, area = MathF.PI * radius * radius, weight = mass * G;
        return weight * MathF.Sqrt(weight / (2 * Air * area)) / Efficiency;
    }

    /// <summary>
    /// The least lift over its weight and the least climb (units per second) it takes off with, and the share of its fastest climb
    /// that is climb enough for one whose fastest is slow.
    /// </summary>
    const float LiftMargin = 1.04f, LeastClimb = 4, LeastClimbShare = 0.25f;

    /// <summary>
    /// The least climb it takes off with and counts on (units per second).
    /// </summary>
    public float LeastClimbRate => MathF.Min(LeastClimb, LeastClimbShare * MaxClimb);

    /// <summary>
    /// Whether it leaves the ground with <paramref name="mass"/> kilograms on <paramref name="watts"/>: lift to spare over the
    /// weight and the least climb. The one rule for the pilot (with the mass it has) and for the top speed (with the mass it is
    /// fitted for), so one that takes off always makes way.
    /// </summary>
    public bool TakesOff(float watts, float mass) => Lifts(watts) >= mass * G * Metre * LiftMargin && Climb(watts, mass) >= LeastClimbRate;

    /// <summary>
    /// How fast it climbs with <paramref name="mass"/> kilograms on <paramref name="watts"/> (units per second): the power left over
    /// from hovering lifts its weight, no faster than <see cref="MaxClimb"/>; 0 or less when it cannot hover. With gas: by the lift
    /// it has to spare (<see cref="GasLift.Spare"/>).
    /// </summary>
    public float Climb(float watts, float mass) => Gas is { } gas
        ? MaxClimb * MathF.Min(1, (gas.Lift - mass) / gas.Spare)
        : MathF.Min(MaxClimb, Efficiency * (watts - HoverPower(mass)) / (mass * G) * Metre);

    /// <summary>
    /// The most that lifts it on <paramref name="watts"/> of engine power, as a force in world units (kg units/s²): its rotor's
    /// <see cref="Thrust"/>, or what its gas carries whatever the power.
    /// </summary>
    public float Lifts(float watts) => Gas is { } gas ? gas.Lift * G * Metre : Thrust(watts);

    /// <summary>
    /// The most an airship's propeller pushes it at <paramref name="speed"/> (units per second) on <paramref name="watts"/>, as a
    /// force in world units: a standing propeller's (as <see cref="Thrust"/>, of its own disc), and no more than its power gives at
    /// that speed. 0 without gas.
    /// </summary>
    public float Push(float watts, float speed)
    {
        if (Gas is not { } gas) return 0;

        float radius = gas.PropellerRadius / Metre, power = Efficiency * watts;
        float standing = MathF.Cbrt(2 * Air * MathF.PI * radius * radius * power * power) * Metre;
        return speed > 0 ? MathF.Min(standing, power * Metre * Metre / speed) : standing;
    }
}
