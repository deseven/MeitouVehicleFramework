using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A mesh drawn with the vehicle's body (the chassis, a seat): its file, placed in the vehicle's space at <see cref="Offset"/> (its own origin there)
/// turned by <see cref="Rotation"/>.
/// </summary>
public sealed record VehiclePart(string Mesh)
{
    /// <summary>
    /// Where the mesh's origin sits in the vehicle's space (units; x right, y up, z forward).
    /// </summary>
    public Vector3 Offset { get; init; }
    /// <summary>
    /// The mesh's turn in the vehicle's space.
    /// </summary>
    public Quaternion Rotation { get; init; } = Quaternion.Identity;
    /// <summary>
    /// The mesh's size factor.
    /// </summary>
    public float Scale { get; init; } = 1;
    /// <summary>
    /// How the part moves with the vehicle (null: fixed to the body): a steering wheel, a tiller, a propeller, a pedal.
    /// </summary>
    public PartMotion? Motion { get; init; }
}

/// <summary>
/// What moves a <see cref="VehiclePart"/>.
/// </summary>
public enum PartInput : byte
{
    /// <summary>
    /// The steering, -1 (full lock left) to 1 (full lock right).
    /// </summary>
    Steer,
    /// <summary>
    /// The throttle, 0 to 1.
    /// </summary>
    Throttle,
    /// <summary>
    /// The brake, 0 to 1.
    /// </summary>
    Brake,
    /// <summary>
    /// The ramp, 0 (stowed) to 1 (down).
    /// </summary>
    Ramp,
    /// <summary>
    /// The way travelled along the vehicle's length (units, growing ahead and falling astern, without end): what a propeller or a
    /// track's wheel turns by.
    /// </summary>
    Travel,
    /// <summary>
    /// The engine's turning (crank turns, growing without end while it runs, at the speed the engine is heard at): a fan, a flywheel. One that turns only
    /// with its wheels (<see cref="EngineSoundDefinition.Direct"/>) turns on and back with them, whether it runs or not, and all it drives by one crank.
    /// </summary>
    Engine,
    /// <summary>
    /// A hull's screw's shaft (turns, growing ahead and falling astern, without end): screw <see cref="PartMotion.Screw"/> turning as it works
    /// (<see cref="VehicleSnapshot.Screws"/>), at <see cref="PartMotion.Rpm"/> full ahead and no slower than its idle while in gear; standing
    /// with the engine stopped or out of gear, and running up and down rather than at once.
    /// </summary>
    Screw,
    /// <summary>
    /// A hull's rudder (radians, a turn about the vehicle's up: positive takes its trailing edge toward -x): the angle it is
    /// at (<see cref="VehicleSnapshot.Rudder"/>), an outboard motor's or a long-tail's swing too.
    /// </summary>
    Rudder,
    /// <summary>
    /// Where the vehicle's drawbar points (radians, a turn about the vehicle's up: positive toward +x): at the hitch it is coupled to, or as it was left.
    /// A drawbar that steers turns its front axle, and all that turns with that, by it; any other's is always 0.
    /// </summary>
    DrawbarTurn,
    /// <summary>
    /// How far the vehicle's drawbar is raised from where it is modelled (radians, positive: its eye is higher; the axis is then -x): up or down to the
    /// hitch it is coupled to, 0 while it is not. A drawbar that turns too is raised first (<see cref="PartMotion.Then"/>).
    /// </summary>
    DrawbarTilt,
    /// <summary>
    /// Whether another vehicle tows this one (0 or 1; <see cref="PartMotion.Rate"/> gives it its time): a jack folded up, a prop let down.
    /// </summary>
    Coupled,
}

/// <summary>
/// A part's motion, drawn only: the part turns about <see cref="Axis"/> through <see cref="Pivot"/> by <see cref="Turn"/> for each
/// unit of its <see cref="Input"/> and is moved by <see cref="Slide"/> for each. A wreck's parts lie as at 0.
/// </summary>
public sealed record PartMotion(PartInput Input)
{
    /// <summary>
    /// The point the part turns about, in the vehicle's space (units).
    /// </summary>
    public Vector3 Pivot { get; init; }
    /// <summary>
    /// The axis it turns about, in the vehicle's space.
    /// </summary>
    public Vector3 Axis { get; init; } = Vector3.UnitY;
    /// <summary>
    /// The turn for one unit of the input (radians).
    /// </summary>
    public float Turn { get; init; }
    /// <summary>
    /// The move for one unit of the input, in the vehicle's space (units).
    /// </summary>
    public Vector3 Slide { get; init; }
    /// <summary>
    /// For <see cref="PartInput.Ramp"/>: which of the vehicle's ramps drives it (an index into <see cref="VehicleDefinition.Ramps"/>).
    /// </summary>
    public int Ramp { get; init; }
    /// <summary>
    /// For <see cref="PartInput.Screw"/>: which of the hull's screws turns it (0 its main one, <see cref="WaterHull.Screw"/>, then the
    /// others in their order), and how fast its shaft turns at full ahead (turns a minute: a big screw turns slowly, a small one fast).
    /// </summary>
    public int Screw { get; init; }
    public float Rpm { get; init; }
    /// <summary>
    /// How many times the part repeats itself round its turn (a screw's blades; 0: not counted): it is drawn turning no more than a share
    /// of that a frame, past which it would seem to stand or turn backwards.
    /// </summary>
    public int Blades { get; init; }
    /// <summary>
    /// The fastest the part follows its input (units of the input a second; 0: at once): a rudder's steering gear.
    /// </summary>
    public float Rate { get; init; }
    /// <summary>
    /// A motion that carries the part after this one (null: none): a screw turning on its shaft and swung with its outboard motor.
    /// </summary>
    public PartMotion? Then { get; init; }
}
