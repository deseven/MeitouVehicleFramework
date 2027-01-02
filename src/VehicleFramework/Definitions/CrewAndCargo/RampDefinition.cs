using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The side of a vehicle's deck a ramp is hinged at and lowered from (<see cref="RampDefinition.Side"/>).
/// </summary>
public enum RampSide : byte
{
    /// <summary>
    /// The deck's back edge, lowered backwards (the default).
    /// </summary>
    Back,
    /// <summary>
    /// The deck's front edge, lowered forwards (a landing craft's bow ramp).
    /// </summary>
    Front,
    /// <summary>
    /// The deck's left edge (+x), lowered outwards to port.
    /// </summary>
    Port,
    /// <summary>
    /// The deck's right edge (-x), lowered outwards to starboard.
    /// </summary>
    Starboard,
}

/// <summary>
/// A ramp: a plate hinged along the deck's edge at <see cref="Hinge"/> (its <see cref="Side"/>: the back by default), standing up over the
/// deck's edge when raised and sloping down outwards at <see cref="Lowered"/> when lowered, made longer then until both of its free corners reach
/// the ground (the one over the deeper ground on it, the other a little into the ground; it stays a rectangle). With <see cref="Slides"/> it is
/// stowed flat inside the body instead and slides out before it tilts down; a <see cref="Gate"/> closes the deck's gap while it is stowed, and with
/// <see cref="Kneel"/> the body sinks on its springs as it lowers. Its driver raises and lowers it; the vehicle drives only with all of its ramps
/// fully raised, and a ramp lowers only while the vehicle stands. Its geometry is a back ramp's turned about its hinge by <see cref="Yaw"/>.
/// </summary>
/// <param name="Hinge">The middle of the hinge line in the vehicle's space (on the deck's edge at its side).</param>
/// <param name="Width">The plate's width along its hinge (units): give it the widest vehicle that is to take it and about half a metre each side
/// (one without <see cref="DeckWays.SideGap"/> each side doesn't fit).</param>
/// <param name="Length">The plate's length from the hinge to its free edge (units): before it is made longer to reach the ground, or a sliding
/// plate's whole length.</param>
public sealed record RampDefinition(Vector3 Hinge, float Width, float Length)
{
    /// <summary>
    /// The share of the ramp's time its gate takes to sink, and a sliding plate to slide out, before it tilts.
    /// </summary>
    const float GateShare = 0.15f, SlideShare = 0.45f;

    /// <summary>
    /// The plate's angle below the deck when lowered (radians; it slopes down outwards); a sliding plate's steepest (it tilts only as far as the
    /// ground needs).
    /// </summary>
    public float Lowered { get; init; } = 0.5f;
    /// <summary>
    /// The plate's angle above the deck when raised (radians; a half turn up stands it upright; a sliding plate lies flat instead).
    /// </summary>
    public float Raised { get; init; } = MathF.PI / 2;
    /// <summary>
    /// The seconds the plate takes from raised to lowered or back (its gate's and its slide's included).
    /// </summary>
    public float Seconds { get; init; } = 4;
    /// <summary>
    /// The mesh drawn as the plate, its origin on the hinge line's middle, lying along -z when flat, <see cref="Length"/> long (null: none drawn;
    /// turned to the ramp's side). With an <see cref="Extension"/>, the outer section only.
    /// </summary>
    public string? Mesh { get; init; }
    /// <summary>
    /// The side of the deck it is at.
    /// </summary>
    public RampSide Side { get; init; }
    /// <summary>
    /// Whether the ramp is at the front (<see cref="RampSide.Front"/>): kept for mods written before <see cref="Side"/>; setting it true sets the
    /// side to the front.
    /// </summary>
    public bool AtFront { get => Side == RampSide.Front; init => Side = value ? RampSide.Front : Side; }
    /// <summary>
    /// The ramp's id among the vehicle's, used by orders, the console and saves' readers (null or empty: its side's name in lower case,
    /// <c>back</c>, <c>front</c>, <c>port</c> or <c>starboard</c>).
    /// </summary>
    public string Id { get => _id is { Length: > 0 } id ? id : IdOf(Side); init => _id = value; }
    string? _id;
    /// <summary>
    /// Its name as the player sees it, in English (shown through <see cref="VehicleDefinition.Text"/>): the menu's verbs name it. Empty: the plain
    /// Lower ramp / Raise ramp of a vehicle with one ramp.
    /// </summary>
    public string Name { get; init; } = "";
    /// <summary>
    /// Whether the plate is stowed flat inside the body, its free edge at the hinge (raised: <see cref="Raised"/> unused), slides out its whole
    /// <see cref="Length"/> and then tilts down about the hinge until its free edge reaches the ground (at most <see cref="Lowered"/>): a long,
    /// gentle ramp that does not stand up over the vehicle. Its mesh is drawn at its own length.
    /// </summary>
    public bool Slides { get; init; }
    /// <summary>
    /// A sliding plate drawn in two telescoping sections (null: drawn whole by <see cref="Mesh"/>). Drawn only: the simulated plate stays one
    /// box of its whole length.
    /// </summary>
    public RampExtension? Extension { get; init; }
    /// <summary>
    /// The gate closing the deck's gap at the hinge while the ramp is up (null: none); it sinks into the body before the plate moves.
    /// </summary>
    public RampGate? Gate { get; init; }
    /// <summary>
    /// How far the body sinks on its springs while the ramp lowers (units; 0: not at all), before the plate tilts: the deck nearer the ground, a
    /// gentler ramp. It rises again as the ramp is raised.
    /// </summary>
    public float Kneel { get; init; }

    /// <summary>
    /// The default <see cref="Id"/> of a ramp at <paramref name="side"/>.
    /// </summary>
    public static string IdOf(RampSide side) => side switch
    {
        RampSide.Front => "front",
        RampSide.Port => "port",
        RampSide.Starboard => "starboard",
        _ => "back",
    };

    /// <summary>
    /// The way along the vehicle's z the plate lies from its hinge when flat: -1 at the back, +1 at the front, 0 at a side (use
    /// <see cref="Outward"/>).
    /// </summary>
    public float Out => Side switch { RampSide.Front => 1, RampSide.Back => -1, _ => 0 };

    /// <summary>
    /// The turn about y (radians) from a back ramp's frame to this one's: back 0, front a half turn, port -π/2, starboard +π/2.
    /// </summary>
    public float Yaw => Side switch
    {
        RampSide.Front => MathF.PI,
        RampSide.Port => -MathF.PI / 2,
        RampSide.Starboard => MathF.PI / 2,
        _ => 0,
    };

    /// <summary>
    /// The unit vector in the vehicle's space the flat plate lies along from its hinge (outwards).
    /// </summary>
    public Vector3 Outward => Turned(-Vector3.UnitZ);

    /// <summary>
    /// The unit vector along its hinge line: a back ramp's +x turned with it (<see cref="Across"/> × <see cref="Outward"/> is up).
    /// </summary>
    public Vector3 Across => Turned(Vector3.UnitX);

    /// <summary>
    /// The turn from a back ramp's frame to this one's (<see cref="Yaw"/> about y).
    /// </summary>
    internal Quaternion Facing => Side == RampSide.Back ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitY, Yaw);

    /// <summary>
    /// A vector of a back ramp's frame turned into this ramp's (exact: the quarter turns only swap and negate).
    /// </summary>
    internal Vector3 Turned(Vector3 v) => Side switch
    {
        RampSide.Front => new Vector3(-v.X, v.Y, -v.Z),
        RampSide.Port => new Vector3(-v.Z, v.Y, v.X),
        RampSide.Starboard => new Vector3(v.Z, v.Y, -v.X),
        _ => v,
    };

    /// <summary>
    /// A vector of this ramp's frame turned back into a back ramp's (<see cref="Turned"/> undone).
    /// </summary>
    internal Vector3 Unturned(Vector3 v) => Side switch
    {
        RampSide.Front => new Vector3(-v.X, v.Y, -v.Z),
        RampSide.Port => new Vector3(v.Z, v.Y, -v.X),
        RampSide.Starboard => new Vector3(-v.Z, v.Y, v.X),
        _ => v,
    };

    /// <summary>
    /// A point of the vehicle's space in the ramp's own frame: across its hinge (x), up (y), and how far out from the hinge (-z inwards
    /// positive, as a back ramp's).
    /// </summary>
    internal Vector3 ToRamp(Vector3 local) => Unturned(local - Hinge);

    /// <summary>
    /// A point of the ramp's own frame (<see cref="ToRamp"/>) in the vehicle's space.
    /// </summary>
    internal Vector3 FromRamp(Vector3 frame) => Hinge + Turned(frame);

    /// <summary>
    /// The share of the ramp's travel (0 raised, 1 lowered) by which its gate has sunk.
    /// </summary>
    public float GateEnd => Gate is null ? 0 : GateShare;

    /// <summary>
    /// The share of the ramp's travel at which the plate starts tilting: after its gate and its slide.
    /// </summary>
    public float TiltStart => Slides ? GateEnd + SlideShare : GateEnd;

    /// <summary>
    /// How far a sliding plate has slid out at <paramref name="lowered"/> (units, 0 stowed to <see cref="Length"/>); a plate that only tilts is
    /// always out.
    /// </summary>
    public float Extended(float lowered) => Slides ? Length * Math.Clamp((Math.Clamp(lowered, 0, 1) - GateEnd) / SlideShare, 0, 1) : Length;

    /// <summary>
    /// How far the body has sunk at <paramref name="lowered"/> (units): <see cref="Kneel"/> by the time the plate starts tilting (over the
    /// first half for a ramp that only tilts).
    /// </summary>
    public float Kneeled(float lowered)
    {
        if (Kneel <= 0) return 0;

        float until = TiltStart > 0 ? TiltStart : 0.5f;
        return Kneel * Math.Clamp(lowered / until, 0, 1);
    }

    /// <summary>
    /// The plate at <paramref name="lowered"/> (0 raised, 1 lowered) for its fit (<paramref name="fit"/>: a plate that only tilts, its length as a
    /// share of <see cref="Length"/> when lowered; a sliding one, its lowered angle): its origin (the hinge's end of it, vehicle space), its turn
    /// (positive about x tips its free edge up; then turned to its side, <see cref="Facing"/>) and its length now.
    /// </summary>
    public (Vector3 Origin, Quaternion Turn, float Length) Plate(float lowered, float fit)
    {
        float t = Math.Clamp(lowered, 0, 1);
        Vector3 origin = Hinge;
        float angle, length;
        if (Slides)
        {
            float slid = Math.Clamp((t - GateEnd) / SlideShare, 0, 1);
            float tilted = Math.Clamp((t - TiltStart) / (1 - TiltStart), 0, 1);
            origin += Turned(new Vector3(0, 0, Length * (1 - slid)));
            angle = -fit * tilted;
            length = Length;
        }
        else
        {
            float u = Math.Clamp((t - GateEnd) / (1 - GateEnd), 0, 1);
            angle = Raised + (-Lowered - Raised) * u;
            length = Length * (1 + (fit - 1) * u);
        }

        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle);
        if (Side != RampSide.Back) turn = Facing * turn;
        return (origin, turn, length);
    }

    /// <summary>
    /// The plate's free edge (its middle) in the vehicle's space for <paramref name="lowered"/> and <paramref name="fit"/>.
    /// </summary>
    public Vector3 Edge(float lowered, float fit)
    {
        var (origin, turn, length) = Plate(lowered, fit);
        return origin + Vector3.Transform(new Vector3(0, 0, -length), turn);
    }

    /// <summary>
    /// The gate's origin (its bottom's middle, vehicle space) at <paramref name="lowered"/>: standing on the hinge line just outside it, sunk by
    /// <see cref="RampGate.Sink"/> once the ramp has gone <see cref="GateEnd"/> of its way; null without a gate.
    /// </summary>
    public Vector3? GateAt(float lowered)
    {
        if (Gate is not { } gate) return null;

        float sunk = Math.Clamp(lowered / GateShare, 0, 1);
        return Hinge + Turned(new Vector3(0, -gate.Sink * sunk, -gate.Thickness / 2));
    }

    /// <summary>
    /// What is wrong with the ramp on its own, or null.
    /// </summary>
    internal string? Problem()
    {
        if (!(Width > 0 && Length > 0 && Seconds > 0)) return "A ramp needs a positive width, length and time.";
        if (!(Kneel >= 0) || Slides && !(Lowered > 0) || Gate is { } g && !(g.Height > 0 && g.Thickness > 0 && g.Sink > 0))
            return "A ramp's kneel cannot be negative, a sliding one needs a positive steepest angle, and a gate a positive height, thickness and sink.";
        if (Extension is { } e && (!Slides || !(e.Overlap >= 0 && e.Drop >= 0 && e.OuterLength > e.Overlap && e.OuterLength < Length)))
            return "A ramp's sections need a sliding plate, an outer section longer than their overlap and shorter than the ramp, and no negative overlap or drop.";

        return null;
    }
}

/// <summary>
/// A sliding plate's two telescoping sections as drawn (<see cref="RampDefinition.Extension"/>): the outer one at the free edge
/// (<see cref="RampDefinition.Mesh"/>, <see cref="OuterLength"/> long) and the inner one (<see cref="Mesh"/>, the rest of the ramp's length and
/// the <see cref="Overlap"/>) under it. Both slide out together until the inner one is out of the slot, then the outer one goes on alone.
/// Drawn only: the simulated plate is one box.
/// </summary>
/// <param name="Mesh">The inner section's mesh, as the ramp's (its origin on its hinge-side end's middle, top surface, lying along -z).</param>
/// <param name="OuterLength">The outer section's length (units).</param>
public sealed record RampExtension(string Mesh, float OuterLength)
{
    /// <summary>
    /// How far the sections overlap fully out (units).
    /// </summary>
    public float Overlap { get; init; } = 8;
    /// <summary>
    /// How far under the outer section the inner one is drawn (units).
    /// </summary>
    public float Drop { get; init; } = 3;

    /// <summary>
    /// The inner section's length for a ramp <paramref name="length"/> long.
    /// </summary>
    public float InnerLength(float length) => length - OuterLength + Overlap;

    /// <summary>
    /// Each section's hinge-side end and its free end, as distances from the hinge out along the plate (negative: inside the slot), for the plate
    /// slid <paramref name="extended"/> out (0 to <paramref name="length"/>): the outer's free end at <paramref name="extended"/>; the inner's
    /// with it until the inner is fully out, then its hinge-side end at the hinge.
    /// </summary>
    public ((float From, float To) Outer, (float From, float To) Inner) Sections(float extended, float length)
    {
        float e = Math.Clamp(extended, 0, length), inner = InnerLength(length);
        var outer = (e - OuterLength, e);
        return (outer, e <= inner ? (e - inner, e) : (0, inner));
    }
}

/// <summary>
/// A ramp's gate: a wall across the ramp's whole width standing on its hinge line while the ramp is up, closing the deck's
/// gap (a solid box the other vehicles meet); it sinks into the body before the plate moves and rises after it is stowed.
/// </summary>
/// <param name="Height">Its height above the hinge (units).</param>
public sealed record RampGate(float Height)
{
    /// <summary>
    /// Its thickness along the ramp's way out (units).
    /// </summary>
    public float Thickness { get; init; } = 2;
    /// <summary>
    /// How far it sinks (units): enough for its top to clear the plate sliding out over it.
    /// </summary>
    public float Sink { get; init; }
    /// <summary>
    /// Its mesh, its origin at its bottom's middle, standing up along y, the ramp's width across x (turned to the ramp's side; null: none drawn).
    /// </summary>
    public string? Mesh { get; init; }
}
