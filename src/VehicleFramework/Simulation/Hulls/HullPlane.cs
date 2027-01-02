using System.Numerics;
using System.Runtime.CompilerServices;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A hull's motion in the water's plane: its way along its length (surge), across it (sway) and its turn (yaw), one rigid body with the
/// water it moves (<see cref="HullInertia"/>), every force at its place. Heave, roll and pitch are the water's faces' (<see cref="HullDynamics"/>).
/// <list type="bullet">
/// <item>Screws (<see cref="HullScrew"/>): each an actuator disc on its share of the power at its own place, ahead or astern
/// (<see cref="WaterHull.Astern"/>); two apart turn the hull one ahead and one astern.</item>
/// <item>Rudders: one behind each screw, together as large as the rule for a ship's least rudder (Det Norske Veritas: the hull's length by
/// its draft over a hundred, grown by its beam), each pushing by the normal force of the MMG standard model (Yasukawa and Yoshimura, 2015:
/// ½ρ A f_α U_R² sin α_R, Fujii's lift slope f_α for an aspect ratio of 1.5) in the water passing it: the hull's way and its screw's race
/// (the actuator disc's wake, half grown at the rudder), the hull's drift and turn straightened by the hull (γ_R). So a kick ahead turns a
/// ship lying still. Paddles have no rudder: their stroke swept out to a side steers.</item>
/// <item>The hull: its way resisted as on calm water (<see cref="HullDynamics.Resistance"/>, what its top speed is worked out with); its
/// sway and turn by Clarke, Gedling and Hine's linear derivatives (1983: from its length, beam, draft and fullness, growing with its way)
/// and the cross-flow drag of its length swept sideways (each strip's ½ρ C_D T v|v|, C_D its <see cref="WaterHull.SideDrag"/> over 40),
/// which holds a hull lying still: so it goes sideways hard, turns slowly on the spot, and drifts out of a turn under way.</item>
/// <item>Side thrusters (<see cref="HullThrust"/>), only where a component fits them.</item>
/// </list>
/// The helmsman is a rate servo: it brings the turn rate toward the one asked (<see cref="HullDynamics.Described"/> times the steering; none
/// asked: it holds the heading) with the rudders first, then the thrusters, then the screws apart. A slide (<see cref="DriveInput.Slide"/>)
/// is the exception: its heading is held as an angle by its driver, who asks a turn only to bring back one that drifted, so its helmsman
/// only stops a real turn with none asked (<see cref="SlideTurn"/>; holding the rate, its thrusters spent every step on the waves' yaw and had nothing left to slide with) and
/// the turn leaves <see cref="SlideKept"/> of the side asked to the slide. The water's hold is taken implicitly (a 3 by 3 solve each step), so
/// a small boat's stiff damping never throws it about.
/// </summary>
internal static class HullPlane
{
    const float Rho = 1000, Metre = 10, UnitsPerNewton = 10;
    /// <summary>
    /// The rudders' area (<see cref="DnvShare"/> of the hull's length by its draft, times 1 + <see cref="DnvBeam"/> (B/L)²), their lift slope
    /// (Fujii: 6.13 Λ / (Λ + 2.25) at Λ 1.5), the most the helm puts them over and the angle of attack past which they lift no more.
    /// </summary>
    const float DnvShare = 0.01f, DnvBeam = 25, LiftSlope = 2.45f, HardOver = 35 * MathF.PI / 180, Stall = 40 * MathF.PI / 180;
    /// <summary>
    /// The flow straightening at the rudder (the share of the hull's drift and turn its water still has there, MMG's γ_R) and the share of the
    /// screw's race gain over the way at it (an actuator disc's water gains half of it at the disc, the rest further aft).
    /// </summary>
    const float Straightening = 0.5f, RaceGain = 0.5f;
    /// <summary>
    /// The cross-flow drag of a flat side across (its full ½ρ on its lateral area) is a hull's <see cref="WaterHull.SideDrag"/> over this.
    /// </summary>
    const float FullSide = 40;
    /// <summary>
    /// The strips its length is swept sideways in.
    /// </summary>
    const int Strips = 12;
    /// <summary>
    /// Clarke's least yaw damping (of -N'r / π(T/L)²): a hull that by its form would turn itself still has this.
    /// </summary>
    const float ClarkeLeast = 0.1f;
    /// <summary>
    /// How fast the helmsman brings the turn rate to the one asked where the rudder has the moment for it (per second).
    /// </summary>
    const float TurnResponse = 3;
    /// <summary>
    /// The way (a share of the top speed) under which the helmsman turns its screws apart to turn.
    /// </summary>
    const float SlowWay = 0.35f;
    /// <summary>
    /// The share of the side asked a sliding hull's turn always leaves to the slide.
    /// </summary>
    const float SlideKept = 0.5f;
    /// <summary>
    /// The turn rate (radians a second, half a degree) from which the helmsman of a sliding hull asked for no turn stops it still.
    /// </summary>
    const float SlideTurn = 0.01f;

    /// <summary>
    /// What a hull is in the water's plane, in metres, kilograms and seconds: its waterline length, beam, draft and the middle of its length
    /// from its centre of mass; its cross-flow drag a strip (½ρ C_D T dz) and Clarke's coefficients (each times the way):
    /// <c>Y = -Yv |u| v - Yr u r</c>, <c>N = -Nv u v - Nr |u| r</c>; its rudders' area each.
    /// </summary>
    internal readonly record struct Shape(float Length, float Beam, float Draft, float Middle, float Strip, float Yv, float Yr, float Nv, float Nr, float Rudder);

    internal static Shape ShapeOf(VehicleDefinition d, WaterHull hull, float mass)
    {
        float length = MathF.Max(HullShape.Of(d).Length, 1) / Metre, beam = MathF.Max(d.Size.X, 1) / Metre;
        float draft = HullDynamics.Draft(d, hull, mass) / Metre;
        float fullness = Math.Clamp(d.DesignMass / (Rho * length * beam * MathF.Max(hull.Draft, 1) / Metre), 0.3f, 1);
        float k = Rho / 2 * MathF.PI * draft * draft;
        float yv = k * (1 + 0.4f * fullness * beam / draft);
        float yr = k * length * (-0.5f + 2.2f * beam / length - 0.08f * beam / draft);
        float nv = k * length * (0.5f + 2.4f * draft / length);
        float nr = k * length * length * MathF.Max(ClarkeLeast, 0.25f + 0.039f * beam / draft - 0.56f * beam / length);
        float strip = Rho / 2 * hull.SideDrag / FullSide * draft * length / Strips;
        float rudder = d.Power.Source == PowerSource.Manual ? 0
            : DnvShare * length * MathF.Max(hull.Draft, 1) / Metre * (1 + DnvBeam * beam * beam / (length * length)) / HullScrew.Count(d);
        return new Shape(length, beam, draft, -d.CentreOfMass.Z / Metre, strip, yv, yr, nv, nr, rudder);
    }

    /// <summary>
    /// The hull's own forces across and its turn's moment going (u, v) metres a second with its turn r (radians a second; N, N m), and
    /// their derivatives by v and r: Clarke's and the cross-flow's.
    /// </summary>
    static (float Y, float N, float Yv, float Yr, float Nv, float Nr) Hull(in Shape s, float u, float v, float r)
    {
        float y = -s.Yv * MathF.Abs(u) * v - s.Yr * u * r, n = -s.Nv * u * v - s.Nr * MathF.Abs(u) * r;
        float yv = -s.Yv * MathF.Abs(u), yr = -s.Yr * u, nv = -s.Nv * u, nr = -s.Nr * MathF.Abs(u);
        float dz = s.Length / Strips;
        for (int i = 0; i < Strips; i++)
        {
            float z = s.Middle - s.Length / 2 + (i + 0.5f) * dz, across = v + r * z, f = -s.Strip * across * MathF.Abs(across), slope = -2 * s.Strip * MathF.Abs(across);
            (y, n) = (y + f, n + z * f);
            (yv, yr, nv, nr) = (yv + slope, yr + slope * z, nv + slope * z, nr + slope * z * z);
        }

        return (y, n, yv, yr, nv, nr);
    }

    /// <summary>
    /// A rudder: across x and along z from the centre of mass (m), the water's speed along it (m/s, signed: ahead positive) and its area.
    /// </summary>
    internal readonly record struct Rudder(float X, float Z, float Flow, float Area);

    /// <summary>
    /// The forces of <paramref name="rudders"/> put over <paramref name="angle"/> (radians; positive turns the nose toward +x going ahead) on a
    /// hull going sideways at <paramref name="v"/> and turning at <paramref name="r"/>: along, across and the moment (N, N, N m); and how much
    /// the force across grows with the sideways flow at them (their keel's hold, N per m/s).
    /// </summary>
    static (float X, float Y, float N, float Hold) Rudders(ReadOnlySpan<Rudder> rudders, float angle, float v, float r)
    {
        float x = 0, y = 0, n = 0, hold = 0;
        foreach (var rudder in rudders)
        {
            float flow = MathF.Abs(rudder.Flow), side = Straightening * (v + r * rudder.Z);
            if (flow < 1e-3f && MathF.Abs(side) < 1e-3f) continue;

            float way = rudder.Flow < 0 ? -1 : 1;
            float attack = Math.Clamp(way * angle + MathF.Atan2(side, flow), -Stall, Stall);
            float normal = Rho / 2 * rudder.Area * LiftSlope * (flow * flow + side * side) * MathF.Sin(attack);
            float across = -normal * MathF.Cos(angle), drag = -way * MathF.Abs(normal * MathF.Sin(angle));
            (x, y, n) = (x + drag, y + across, n + rudder.Z * across - rudder.X * drag);
            hold += Rho / 2 * rudder.Area * LiftSlope * Straightening * flow;
        }

        return (x, y, n, hold);
    }

    /// <summary>
    /// The 3 by 3 solve: <paramref name="a"/> times the change is <paramref name="b"/>.
    /// </summary>
    static Vector3 Solve(in Matrix4x4 a, Vector3 b)
    {
        Matrix4x4.Invert(a, out var inverse);
        return new Vector3(
            inverse.M11 * b.X + inverse.M12 * b.Y + inverse.M13 * b.Z,
            inverse.M21 * b.X + inverse.M22 * b.Y + inverse.M23 * b.Z,
            inverse.M31 * b.X + inverse.M32 * b.Y + inverse.M33 * b.Z);
    }

    [ThreadStatic] static Rudder[]? t_rudders;
    [ThreadStatic] static float[]? t_thrust;

    /// <summary>
    /// One step of <paramref name="dt"/> seconds of hull <paramref name="v"/>'s motion in the water's plane (after the faces' forces): its
    /// screws follow its driver's <paramref name="input"/>, its helmsman puts its rudders over, its thrusters push, and the water holds it.
    /// <paramref name="wet"/> is the share of the hull in the water its own forces have, <paramref name="moored"/> whether nothing drives
    /// it (<see cref="HullDynamics.Idle"/>) or it lies at anchor (its screws idle, no thrusters). <paramref name="upright"/> is how much of the
    /// plane's model a hull tipped up on its end or side still takes (<see cref="HullDynamics.Upright"/>): none of it on one lying past it.
    /// </summary>
    public static void Step(Vehicle v, BodyReference body, VehicleDefinition d, WaterHull hull, DriveInput input, float watts, float wet, float dt, bool moored, float upright = 1)
    {
        var s = ShapeOf(d, hull, v.Mass);
        var forward = Flat(Vector3.Transform(Vector3.UnitZ, body.Pose.Orientation));
        var across = new Vector3(forward.Z, 0, -forward.X);
        var velocity = body.Velocity.Linear;
        var spin = body.Velocity.Angular;
        float u = Vector3.Dot(velocity, forward) / Metre, w = Vector3.Dot(velocity, across) / Metre, r = spin.Y;

        // The masses in each direction with the water moved, and the turn's inertia (kg m²).
        float mass = 1 / body.LocalInertia.InverseMass, inverse = body.LocalInertia.InverseInertiaTensor.YY;
        float mu = mass + v.Added.Linear.Z, mw = mass + v.Added.Linear.X;
        float iz = ((inverse > 0 ? 1 / inverse : mass * d.Size.Z * d.Size.Z / 16) + v.Added.Angular.Y) / (Metre * Metre);

        // The screws: each follows its asked share, the helmsman's turn of them apart (last step's) on its throttle.
        int count = HullScrew.Count(d);
        if (v.MoreScrewShares.Length != count - 1) v.MoreScrewShares = new float[count - 1];
        if (t_rudders is null || t_rudders.Length < count) (t_rudders, t_thrust) = (new Rudder[count], new float[count]);
        var rudders = t_rudders.AsSpan(0, s.Rudder > 0 ? count : 0);
        float steer = Math.Clamp(input.Steer, -1, 1);
        // Ahead or astern by its way; turning on the spot with no throttle, by the helm alone: the screws turned apart drift it a little either
        // way, and read as its way that flipped the turn asked back and forth. A slide's turn is the rate itself, and its screws are its
        // driver's for its way along.
        bool slow = MathF.Abs(u) * Metre < SlowWay * MathF.Max(d.TopSpeed, 1);
        float way = input.Slide || input.Throttle == 0 && slow && HullDynamics.TurnsOnSpot(d) ? 1
            : MathF.Abs(u) > 0.1f ? MathF.Sign(u) : input.Throttle < 0 ? -1 : 1;
        float wanted = steer * way * HullDynamics.Described(d, hull, u * Metre, input.Throttle);
        bool apart = !moored && steer != 0 && slow && !input.Slide && HullDynamics.ScrewsApart(d);
        bool free = input.Slide && steer == 0 && MathF.Abs(r) < SlideTurn;
        float twist = apart ? Math.Clamp(2 * (wanted - r) / MathF.Max(MathF.Abs(wanted), 1e-3f), -1, 1) : 0;
        float asked = HullDynamics.Asked(v, d, input, u * Metre, moored);

        float x = 0, y = 0, n = 0, paddles = 0;
        for (int i = 0; i < count; i++)
        {
            var (position, diameter, _) = HullScrew.Of(d, i);
            var at = (position - d.CentreOfMass) / Metre;
            float side = MathF.Abs(at.X) > 0.05f * s.Beam ? -MathF.Sign(at.X) : 0;
            float mine = asked + twist * side * (twist * side > 0 && asked <= 0 ? hull.Astern : 1);
            float share = HullDynamics.Follow(v, d, i, Math.Clamp(mine, -1, 1), dt);
            float push = HullDynamics.Drive(d, hull, i, share, u * Metre, watts) * v.Immersion / UnitsPerNewton;
            t_thrust![i] = push;
            (x, n) = (x + push, n - at.X * push);
            paddles += MathF.Abs(push);
            if (rudders.Length > 0)
            {
                // The rudder behind it: the hull's way, and where its disc covers the rudder's span the screw's race.
                float ahead = MathF.Max(u, 0), flow = u;
                if (push > 0)
                {
                    float race = ahead + RaceGain * (HullScrew.Wash(diameter, push * UnitsPerNewton, ahead * Metre) / Metre - ahead);
                    float covered = MathF.Min(1, diameter / MathF.Max(hull.Draft, 1));
                    float mixed = covered * race + (1 - covered) * u;
                    flow = MathF.Sign(mixed) * MathF.Sqrt(covered * race * race + (1 - covered) * u * u);
                }

                rudders[i] = new Rudder(at.X, at.Z - diameter / Metre / 2, flow, s.Rudder);
            }
        }

        // The driver's brake beyond the screws: the least the definition gives (all of it with the engine stopped), never past a stop. None
        // for a hull nothing drives: a brake nobody works would hold it in place, and nothing does.
        if (input.Brake > 0 && MathF.Abs(u) > 0 && !HullDynamics.Idle(v))
        {
            float against = MathF.Max(0, -x * MathF.Sign(u)), least = input.Brake * d.Braking * mass * v.Immersion / UnitsPerNewton;
            if (least > against) x -= MathF.Sign(u) * MathF.Min(least - against, MathF.Abs(u) / dt * mu);
        }

        // The hull: its way's resistance (resisted in full while half its wetted surface is in: a planing hull runs on a part of it, which
        // its law already counts), Clarke's and the cross-flow's hold across and on the turn, and the water it moves carried round the turn.
        float hold = MathF.Min(1, 2 * wet);
        float resisted = HullDynamics.Resistance(d, MathF.Abs(u) * Metre, v.Mass) / UnitsPerNewton * hold;
        float slope = (HullDynamics.Resistance(d, (MathF.Abs(u) + 0.05f) * Metre, v.Mass) / UnitsPerNewton * hold - resisted) / 0.05f;
        var own = Hull(s, u, w, r);
        x += -MathF.Sign(u) * resisted + (mw - mu) * w * r;
        y += own.Y * wet + (mw - mu) * u * r;
        n += own.N * wet;

        // The thrusters: across at the bow and the stern, the side asked, while the hull is driven.
        float thrust = !moored && v.EngineRuns ? HullThrust.Push(d, u * Metre) * v.Immersion / UnitsPerNewton : 0;
        float bowZ = (HullThrust.Position(d, true).Z - d.CentreOfMass.Z) / Metre, sternZ = (HullThrust.Position(d, false).Z - d.CentreOfMass.Z) / Metre;
        float sideways = thrust > 0 ? Math.Clamp(input.Side, -1, 1) : 0;

        // The rudders amidships (their keel's hold) and the rest, solved implicitly for the step.
        var (rx, ry, rn, rhold) = Rudders(rudders, 0, w, r);
        var passive = new Vector3(x + rx, y + ry + sideways * 2 * thrust, n + rn + sideways * thrust * (bowZ + sternZ));
        float zr = rudders.Length > 0 ? rudders[0].Z : 0;
        var a = new Matrix4x4(
            mu / dt + slope, 0, 0, 0,
            0, mw / dt - own.Yv * wet + rhold, -own.Yr * wet + rhold * zr, 0,
            0, -own.Nv * wet + rhold * zr, iz / dt - own.Nr * wet + rhold * zr * zr, 0,
            0, 0, 0, 1);
        var change = Solve(a, passive);

        // The helmsman: the rate a step toward the one asked, by the rudders, then the thrusters turned apart, then the screws (next step);
        // nothing in a slide with no turn asked.
        float next = r + (wanted - r) * MathF.Min(1, TurnResponse * dt);
        float lacking = next - (r + change.Z);
        float helm = 0, turn = 0;
        Vector3 unit;
        if (rudders.Length > 0)
        {
            var (px, py, pn, _) = Rudders(rudders, HardOver, w, r);
            var (mx, my, mn, _) = Rudders(rudders, -HardOver, w, r);
            unit = new Vector3(px - mx, py - my, pn - mn) / 2;
        }
        else unit = new Vector3(0, 0, paddles * s.Length / 2);

        float gain = Solve(a, unit).Z;
        if (!free && MathF.Abs(gain) > 1e-9f) helm = Math.Clamp(lacking / gain, -1, 1);
        lacking -= helm * gain;
        if (thrust > 0)
        {
            var couple = new Vector3(0, 0, thrust * (bowZ - sternZ));
            float more = Solve(a, couple).Z;
            float most = input.Slide ? 1 - SlideKept * MathF.Abs(sideways) : 1;
            if (!free && MathF.Abs(more) > 1e-9f) turn = Math.Clamp(lacking / more, -most, most);
            // The turn first: what side the thrusters have left after it.
            float room = 1 - MathF.Abs(turn), kept = Math.Clamp(sideways, -room, room);
            passive += new Vector3(0, (kept - sideways) * 2 * thrust, (kept - sideways) * thrust * (bowZ + sternZ)) + turn * couple;
            float pushed = HullThrust.Fade(u * Metre) * v.Immersion * upright;
            (v.BowThrust, v.SternThrust) = ((kept + turn) * pushed, (kept - turn) * pushed);
        }

        if (rudders.Length > 0)
        {
            var (hx, hy, hn, _) = Rudders(rudders, helm * HardOver, w, r);
            passive += new Vector3(hx - rx, hy - ry, hn - rn);
        }
        else passive += helm * unit;

        change = Solve(a, passive);
        v.Rudder = helm * HardOver;
        body.Velocity.Linear += (forward * change.X + across * change.Y) * (Metre * upright);
        // The scene damps every body's spin (VehiclePhysics.AngularDamping), at one rate for every size: the water's hold is the hull's, so
        // the scene's is given back about the up.
        float turned = r + change.Z;
        body.Velocity.Angular = spin + Vector3.UnitY * ((turned * (1 + VehiclePhysics.AngularDamping * dt) - r) * upright);
    }

    static Vector3 Flat(Vector3 v)
    {
        var flat = new Vector3(v.X, 0, v.Z);
        float length = flat.Length();
        return length > 1e-6f ? flat / length : Vector3.UnitZ;
    }

    /// <summary>
    /// A hull's steady turn and how long it takes to come round a half turn, held at a way by its screws with its helm hard over, found by
    /// stepping its sway and turn (<see cref="March"/>): cached by its definition, its mass to a hundredth of its design mass and its way to
    /// half a unit a second, and worked out at the middle of each, so it is the same whatever was asked before.
    /// </summary>
    static readonly ConditionalWeakTable<VehicleDefinition, Dictionary<(int, int), (float Rate, float Half)>> s_turns = new();

    internal static (float Rate, float Half) Turning(VehicleDefinition d, float mass, float speed)
    {
        float unit = MathF.Max(d.DesignMass, 1) / 100;
        var key = ((int)MathF.Round(mass / unit), (int)MathF.Round(MathF.Max(speed, 0) * 2));
        var table = s_turns.GetValue(d, _ => []);
        lock (table)
        {
            if (table.TryGetValue(key, out var known)) return known;
        }

        var found = March(d, key.Item1 * unit, key.Item2 / 2f);
        lock (table) table[key] = found;
        return found;
    }

    /// <summary>
    /// <see cref="Turning"/> worked out: a hull of <paramref name="mass"/> kilograms held at <paramref name="speed"/> (units a second) by its
    /// screws pushing what its way's resistance takes, its helm hard over and its turn held to what its helmsman asks
    /// (<see cref="HullDynamics.Described"/>), stepped from a straight run until it turns steadily, as much of it in the water, moving as much
    /// water with it, as the live step finds of it on calm water (<see cref="HullShape.Afloat"/>).
    /// </summary>
    static (float Rate, float Half) March(VehicleDefinition d, float mass, float speed)
    {
        var hull = d.Hull ?? new WaterHull();
        if (!(speed > 0 && mass > 0)) return (0, 0);

        var s = ShapeOf(d, hull, mass);
        var shape = HullShape.Of(d);
        var under = shape.Afloat(mass);
        var added = shape.Added(under, mass, 0);
        float u = speed / Metre, wet = shape.WetShare(under);
        float mu = mass + added.Linear.Z, mw = mass + added.Linear.X;
        float iz = (1 / VehiclePhysics.InertiaOf(d, mass).InverseInertiaTensor.YY + added.Angular.Y) / (Metre * Metre);
        float ceiling = HullDynamics.Described(d, hull, speed, 1);

        int count = HullScrew.Count(d);
        float push = HullDynamics.Resistance(d, speed, mass) / UnitsPerNewton;
        Span<Rudder> rudders = stackalloc Rudder[s.Rudder > 0 ? count : 0];
        for (int i = 0; i < rudders.Length; i++)
        {
            var (position, diameter, _) = HullScrew.Of(d, i);
            var at = (position - d.CentreOfMass) / Metre;
            float mine = push / count, race = u + RaceGain * (HullScrew.Wash(diameter, mine * UnitsPerNewton, speed) / Metre - u);
            float covered = MathF.Min(1, diameter / MathF.Max(hull.Draft, 1));
            rudders[i] = new Rudder(at.X, at.Z - diameter / Metre / 2, MathF.Sqrt(covered * race * race + (1 - covered) * u * u), s.Rudder);
        }

        float dt = Math.Clamp(s.Length / u / 40, 0.02f, 1), v = 0, r = 0, heading = 0, half = 0;
        for (int step = 0; step < 4000; step++)
        {
            var own = Hull(s, u, v, r);
            var (_, ry, rn, rhold) = rudders.Length > 0 ? Rudders(rudders, HardOver, v, r) : (0, 0, push * s.Length / 2, 0);
            float zr = rudders.Length > 0 ? rudders[0].Z : 0;
            // Mw v' = Y - Mu u r, Iz r' = N, implicit in v and r.
            float a11 = mw / dt - own.Yv * wet + rhold, a12 = -own.Yr * wet + mu * u + rhold * zr;
            float a21 = -own.Nv * wet + rhold * zr, a22 = iz / dt - own.Nr * wet + rhold * zr * zr;
            float b1 = own.Y * wet + ry - mu * u * r, b2 = own.N * wet + rn, det = a11 * a22 - a12 * a21;
            if (!(MathF.Abs(det) > 0)) break;

            float dv = (b1 * a22 - a12 * b2) / det, dr = (a11 * b2 - a21 * b1) / det;
            (v, r) = (v + dv, r + dr);
            if (r > ceiling) r = ceiling;
            heading += r * dt;
            if (half == 0 && heading >= MathF.PI) half = (step + 1) * dt;
            if (half > 0 && MathF.Abs(dr) < 1e-6f * dt) break;
        }

        return (MathF.Max(r, 0), half > 0 ? half : r > 0 ? MathF.PI / r : 0);
    }

    /// <summary>
    /// The steady sideways speed (units a second) of a hull of <paramref name="mass"/> kilograms lying still with its thrusters full across
    /// on calm water: their push against its length's cross-flow drag.
    /// </summary>
    internal static float Strafe(VehicleDefinition d, float mass)
    {
        float push = 2 * HullThrust.Push(d, 0) / UnitsPerNewton;
        if (!(push > 0)) return 0;

        var s = ShapeOf(d, d.Hull!, mass);
        return MathF.Sqrt(push / (s.Strip * Strips)) * Metre;
    }

    /// <summary>
    /// The steady turn (radians a second) of a hull of <paramref name="mass"/> kilograms on <paramref name="watts"/> lying still with no way on:
    /// its thrusters turned apart and its screws apart, one ahead and one astern, against its length's cross-flow drag as it swings.
    /// </summary>
    internal static float Spot(VehicleDefinition d, float mass, float watts)
    {
        var hull = d.Hull ?? new WaterHull();
        var s = ShapeOf(d, hull, mass);
        float moment = HullThrust.Push(d, 0) / UnitsPerNewton * MathF.Abs(HullThrust.Position(d, true).Z - HullThrust.Position(d, false).Z) / Metre;
        if (HullDynamics.ScrewsApart(d) && watts > 0)
        {
            for (int i = 0; i < HullScrew.Count(d); i++)
                moment += MathF.Abs(HullScrew.Of(d, i).Position.X - d.CentreOfMass.X) / Metre * hull.Astern * HullScrew.Thrust(d, i, watts, 0) / UnitsPerNewton;
        }

        float dz = s.Length / Strips, swept = 0;
        for (int i = 0; i < Strips; i++)
        {
            float z = s.Middle - s.Length / 2 + (i + 0.5f) * dz;
            swept += s.Strip * MathF.Abs(z * z * z);
        }

        return moment > 0 && swept > 0 ? MathF.Sqrt(moment / swept) : 0;
    }
}
