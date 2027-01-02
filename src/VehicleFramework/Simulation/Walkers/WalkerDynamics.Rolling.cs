using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A fallen walker on its way onto its belly: its legs drawn in (<see cref="Tucked"/>), the way it rolls and the room for it (<see cref="Way"/>), and the
/// rolling itself (<see cref="Rolling"/>). What it then does is in the part about getting up (<see cref="Rise"/>).
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// The share of <see cref="WalkerDefinition.RiseSeconds"/> its legs are drawn in for (standing up has the rest), and how much of that time passes
    /// while they press into the ground.
    /// </summary>
    const float TuckShare = 0.27f, TuckWaits = 0.25f;
    /// <summary>
    /// How near its hip a foot is drawn at most (a share of the nearest it stands at, <see cref="WalkerDefinition.Fold"/>), and how far over its hip a
    /// knee that bends outward then is (a share of its thigh).
    /// </summary>
    const float TuckFold = 0.5f, TuckKnee = 0.42f;
    /// <summary>
    /// How far its up is off the ground's at most when it lies on its belly, and how near the way it will stand its legs take it over while it still only
    /// heaves itself on (radians).
    /// </summary>
    const float BellyTilt = 25 * MathF.PI / 180, BellyNear = 8 * MathF.PI / 180;
    /// <summary>
    /// How fast it heaves itself over an edge (a share of the turn a pendulum as long as its weight is far from the edge swings with), how soon it turns so
    /// fast, and how long it lies on a side it came to rest on first (seconds).
    /// </summary>
    const float RollHeave = 0.27f, RollEase = 0.4f, RollPause = 0.25f;
    /// <summary>
    /// The turn under which it has come to rest on a side (radians per second), and the longest it rolls before it gives up (seconds).
    /// </summary>
    const float RollRest = 0.05f, RollLongest = 20;
    /// <summary>
    /// How fast the line it rolls about comes to lie along the ground (per second of the gap), and the fastest (radians per second).
    /// </summary>
    const float RollLevel = 3, RollLevelMost = 0.5f;
    /// <summary>
    /// The fastest it is lifted onto what comes up under it, a leg it draws in or the ground, let down after what goes and pushed off a wall (units per
    /// second).
    /// </summary>
    const float RollRide = 40;
    /// <summary>
    /// The least part of an axis of its body that must lie along the ground for it to roll about it.
    /// </summary>
    const float RollFlat = 0.5f;
    /// <summary>
    /// What a turn of a radian costs beside what it lifts its weight on the way (heights of its body): down a slope it would else rather roll over its back
    /// than back onto its feet.
    /// </summary>
    const float RollFar = 0.4f;
    /// <summary>
    /// How much higher than it lies it rolls at most (a share of the way there): with level ground on top it went up the wall of a gully.
    /// </summary>
    const float RollClimb = 0.5f;
    /// <summary>
    /// The room it needs to roll: what stands higher over the ground than this (units), up to <see cref="RoomTall"/> more, over this share of its width; and
    /// the steps it is looked for in (units): ground that goes further up or down in one than it is long is a wall or a drop.
    /// </summary>
    const float RoomOver = 12, RoomTall = 14, RoomWide = 0.8f, RoomStep = 12;
    /// <summary>
    /// The axes of its body it rolls about, either way round (<see cref="WalkState.RollWay"/> counts them from 1).
    /// </summary>
    internal static readonly Vector3[] RollAxes = [Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitX];

    [ThreadStatic] static WalkerLump? t_lump;

    static WalkerLump Lying => t_lump ??= new WalkerLump();

    /// <summary>
    /// <paramref name="leg"/> drawn in: its foot straight under its hip, flat, as near as its knee folds with its thigh about level. So it lies under the
    /// body as it rolls, and on its belly it squats on its feet where it will stand.
    /// </summary>
    static LegPose Tucked(WalkerDefinition walker, LegDefinition leg)
    {
        float near = Crouched(walker, leg, TuckKnee, 0);
        return new LegPose(new Vector3(0, -near, 0), Folds(leg), Quaternion.CreateFromAxisAngle(Vector3.UnitY, leg.Toes));
    }

    /// <summary>
    /// How far under its hip the ankle of a folded <paramref name="leg"/> is at least (units), standing <paramref name="out_"/> units the way its knee bends:
    /// its thigh is level then, or its knee, bending outward, <paramref name="raised"/> of its thigh over its hip.
    /// </summary>
    static float Crouched(WalkerDefinition walker, LegDefinition leg, float raised, float out_)
    {
        raised = leg.Knee == KneeBend.Outward ? raised * leg.Thigh : 0;
        float shin = out_ - MathF.Sqrt(leg.Thigh * leg.Thigh - raised * raised);
        float near = MathF.Sqrt(MathF.Max(0, leg.Shin * leg.Shin - shin * shin)) - raised;
        return MathF.Max(near, MathF.Max(MathF.Abs(leg.Thigh - leg.Shin) + 1, TuckFold * walker.Fold * walker.Reach(leg)));
    }

    /// <summary>
    /// The way the knee of a drawn-in <paramref name="leg"/> bends (vehicle space, level): as <see cref="KneeWay"/>, and out over its foot's place for one
    /// that bends outward.
    /// </summary>
    static Vector3 Folds(LegDefinition leg) => leg.Knee switch
    {
        KneeBend.Backward => -Vector3.UnitZ,
        KneeBend.Outward => leg.Splay.LengthSquared() > 1e-3f ? Vector3.Normalize(new Vector3(leg.Splay.X, 0, leg.Splay.Y)) : new Vector3(leg.Hip.X < 0 ? -1 : 1, 0, 0),
        _ => Vector3.UnitZ,
    };

    /// <summary>
    /// The ground a walker lies on at <paramref name="at"/>: the up of the plane through what lies round there, and that plane's height there. What
    /// rises as a wall counts no higher than ground it could step on.
    /// </summary>
    static (Vector3 Up, float Height) Bed(Vehicle v, VehiclePhysics physics, Vector3 at)
    {
        var d = v.Definition;
        float apart = (d.Size.X + d.Size.Z) / 4;
        if (physics.Floor(at.X, at.Z, at.Y, v.Id.Value) is not { } under) return (Vector3.UnitY, at.Y - VehicleFitting.Stance(d));

        var plane = new GroundPlane();
        for (int k = 0; k < 9; k++)
        {
            var off = new Vector2(k % 3 - 1, k / 3 - 1) * apart;
            float height = k == 4 ? under.Y : physics.Floor(at.X + off.X, at.Z + off.Y, at.Y, v.Id.Value)?.Y ?? under.Y;
            plane.Add(off, MathF.Min(height - under.Y, Climbable(d, off.Length())));
        }

        var (grade, middle, _) = plane.Fit(Vector2.Zero, 1);
        return (Vector3.Normalize(new Vector3(-grade.X, 1, -grade.Y)), under.Y + middle);
    }

    /// <summary>
    /// The way <paramref name="lump"/>, its legs drawn in, rolls onto its belly from where it lies with its centre of mass at <paramref name="centre"/>:
    /// of its body's axes that lie along the ground, either way round, the one that takes the least effort (<see cref="RollFar"/>) to lie on its belly
    /// on the ground it comes to, with nothing in its way and ground it gets up on (<paramref name="level"/>) at the end. 0: it lies on its belly;
    /// null: it has nowhere to roll.
    /// </summary>
    static int? Way(Vehicle v, VehiclePhysics physics, WalkerLump lump, Vector3 centre, Quaternion turn, Func<Vector3, bool> level)
    {
        var (up, ground) = Bed(v, physics, centre);
        if (Vector3.Dot(Vector3.Transform(Vector3.UnitY, turn), up) > MathF.Cos(BellyTilt)) return 0;

        var ways = new List<(float Effort, int Way, Vector3 Along, float Goes, float Ahead)>(RollAxes.Length);
        for (int k = 0; k < RollAxes.Length; k++)
        {
            Vector3 axis = Vector3.Transform(RollAxes[k], turn), flat = WalkerLimbs.Square(axis, up);
            if (Vector3.Dot(axis, flat) < RollFlat) continue;

            var laid = WalkerLimbs.Swung(axis, flat, 1, Vector3.Zero) * turn;
            Vector3 along = Vector3.Cross(flat, up), over = Vector3.Transform(Vector3.UnitY, laid);
            float angle = MathF.Atan2(-Vector3.Dot(over, along), Vector3.Dot(over, up)), turned = angle + (angle < 0 ? MathF.Tau : 0);
            float turns = turned, climbs = 0, steep = 0;
            var (lift, goes, ahead) = lump.Rolled(laid, along, up, turns);
            for (int pass = 1; pass < WayPasses; pass++)
            {
                // Where the ground it comes to rises more it lies on its belly sooner, where that falls away later.
                var (there, height) = Bed(v, physics, centre + along * goes);
                (turns, climbs, steep) = (MathF.Max(0, turned + Rises(up, along) - Rises(there, along)), MathF.Max(0, height - ground - along.Y * goes), (height - ground) / MathF.Max(goes, 1));
                (lift, goes, ahead) = lump.Rolled(laid, along, up, turns);
            }

            if (steep <= RollClimb) ways.Add((lift + climbs + RollFar * v.Definition.Size.Y * turns, k + 1, along, goes, ahead));
        }

        foreach (var way in ways.OrderBy(w => w.Effort).ThenBy(w => w.Way))
        {
            float wide = way.Way <= 2 ? v.Definition.Size.Z : v.Definition.Size.X;
            if (level(centre + way.Along * way.Goes) && Free(v, physics, centre with { Y = ground }, way.Along, way.Goes, way.Ahead, RoomWide * wide)) return way.Way;
        }

        return null;

        static float Rises(Vector3 plane, Vector3 toward) => MathF.Atan2(-(plane.X * toward.X + plane.Z * toward.Z), plane.Y * new Vector2(toward.X, toward.Z).Length());
    }

    /// <summary>
    /// Whether nothing is in the way of what rolls <paramref name="goes"/> units <paramref name="along"/> the ground from <paramref name="at"/> and then
    /// reaches <paramref name="ahead"/> further, over a width of <paramref name="wide"/>: no wall or vehicle, and no drop before it lies. It is looked for
    /// step by step over the ground as it lies there: over the plane it lies on alone, any rising ground beside a hollow was a wall.
    /// </summary>
    static bool Free(Vehicle v, VehiclePhysics physics, Vector3 at, Vector3 along, float goes, float ahead, float wide)
    {
        var half = new Vector3(1, RoomTall / 2, wide / 2);
        float far = goes + ahead;
        int steps = Math.Max(1, (int)MathF.Ceiling(far / RoomStep));
        for (int i = 0; i < steps; i++)
        {
            var next = at + along * (far / steps);
            // As far as the scene's ground is built.
            if (physics.Floor(next.X, next.Z, next.Y + RoomOver, v.Id.Value) is not { } ground) return true;
            float rises = ground.Y - next.Y;
            if (MathF.Abs(rises) > RoomStep && far * i / steps < goes) return false;

            next.Y += Math.Clamp(rises, -RoomStep, RoomStep);
            var way = next - at;
            float length = way.Length();
            way /= length;
            var up = WalkerLimbs.Square(Bed(v, physics, at + Vector3.UnitY * RoomOver).Up, way);
            if (physics.Room(half, new RigidPose(at + up * (RoomOver + RoomTall / 2), WalkerLimbs.Turn(way, up, Vector3.Cross(way, up))), way, length, v.Id.Value) is not null) return false;

            at = next;
        }

        return true;
    }

    /// <summary>
    /// One step of drawing its legs in and rolling onto its belly, from where the last one left it (<see cref="WalkState.RiseFrom"/>,
    /// <see cref="WalkState.RiseTurn"/>); returns where its origin is and how it is turned.
    /// </summary>
    static (Vector3 Origin, Quaternion Turn) Rolling(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground, float dt)
    {
        var d = v.Definition;
        int id = v.Id.Value;
        var (origin, turn) = (walk.RiseFrom, walk.RiseTurn);
        var centre = origin + Vector3.Transform(d.CentreOfMass, turn);
        var (up, _) = Bed(v, physics, centre);
        Span<LegPose> limbs = stackalloc LegPose[walk.Legs.Length];
        var lump = Lying;
        bool drawn;
        Vector3 aside;
        float low, seconds = TuckShare * MathF.Max(walker.RiseSeconds, 0.1f), lifts = RollRide * dt;
        for (float time = dt; ; time *= TuckWaits)
        {
            float share = Left(walk.Rise / seconds, (walk.Rise + time) / seconds);
            drawn = share >= 1;
            for (int i = 0; i < limbs.Length; i++)
            {
                var tucked = Tucked(walker, walker.Legs[i]);
                limbs[i] = drawn ? tucked : LegPose.Of(walker.Legs[i], walk.Legs[i], origin, turn).Toward(tucked, share);
            }

            lump.Shape(d, limbs);
            (low, aside, _) = lump.Lay(physics, id, centre, turn, up);
            // Its legs wait where they press into the ground faster than it is lifted off it.
            if (time < dt || drawn || low > -2 * lifts && aside.LengthSquared() < 4 * lifts * lifts)
            {
                walk.Rise += drawn ? dt : time;
                break;
            }
        }

        bool stands;
        if (walk.RollWay == 0)
        {
            var over = Vector3.Transform(Vector3.UnitY, turn);
            turn = Quaternion.Normalize(WalkerLimbs.Swung(over, up, Evened(Vector3.Dot(over, up)), Vector3.Zero) * turn);
            (low, aside, _) = lump.Lay(physics, id, centre, turn, up);
            stands = drawn;
        }
        else
        {
            Vector3 axis = Vector3.Transform(RollAxes[walk.RollWay - 1], turn), flat = WalkerLimbs.Square(axis, up);
            if (flat == Vector3.Zero) flat = axis;
            var along = Vector3.Cross(flat, up);
            float spin = walk.RollSpin, inertia = Spread(d, walk.RollWay);
            var pivot = lump.Furthest(along) ?? -up;
            var arm = Arm(pivot);
            float pull = VehiclePhysics.Gravity * Vector3.Cross(arm, flat).Y / (inertia + arm.LengthSquared());
            float push = RollHeave * MathF.Sqrt(VehiclePhysics.Gravity / MathF.Max(arm.Length(), 1));
            if (!drawn) spin = MathF.Max(0, spin + pull * dt);   // its legs hold it from rolling back
            else if (spin > 0 || pull > 0 || walk.RollStill >= RollPause) spin = MathF.Max(spin + pull * dt, MathF.Min(spin + push / RollEase * dt, push));
            else walk.RollStill += dt;

            // Over the point it stands on, and the line it rolls about laid along the ground.
            var step = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(flat, spin * dt) * WalkerLimbs.Swung(axis, flat, Evened(Vector3.Dot(axis, flat)), Vector3.Zero));
            var stood = Vector3.Transform(pivot, step);
            centre += pivot - stood;
            turn = Quaternion.Normalize(step * turn);
            (low, aside, _) = lump.Lay(physics, id, centre, turn, up);
            var next = lump.Furthest(along) ?? stood;
            bool landed = Vector3.Dot(next - stood, along) > 1;
            if (landed && spin > 0)
            {
                // What turns it about the edge it landed on is what is left of its turn.
                Vector3 before = Arm(stood), after = Arm(next);
                spin *= MathF.Max(0, (inertia + Vector3.Dot(before, after)) / (inertia + after.LengthSquared()));
                (spin, walk.RollStill) = (spin < RollRest ? 0 : spin, 0);
            }

            walk.RollSpin = spin;
            var over = Vector3.Transform(Vector3.UnitY, turn);
            // It landed on its belly or rests on it, or it comes past the way it will stand (where it only heaves itself on, a little before that).
            stands = drawn && ((landed || spin == 0) && Vector3.Dot(over, up) > MathF.Cos(BellyTilt) || ToGo() is var left && left > -BellyTilt && left < (spin <= push ? BellyNear : 0));

            // From the point to its weight, square to the line it rolls about.
            Vector3 Arm(Vector3 point) => flat * Vector3.Dot(point, flat) - point;
            // The turn that is left to how it will stand (radians; under 0: it is beyond it).
            float ToGo()
            {
                var rest = Upward(walker, up, Yaw(turn));
                return MathF.Atan2(Vector3.Dot(Vector3.Cross(over, rest), flat), Vector3.Dot(over, rest));
            }
        }

        float far = aside.Length();
        centre += far > lifts ? aside * (lifts / far) : aside;
        centre.Y -= Math.Clamp(low, -lifts, lifts);
        origin = centre - Vector3.Transform(d.CentreOfMass, turn);
        (walk.RiseFrom, walk.RiseTurn) = (origin, turn);
        for (int i = 0; i < limbs.Length; i++) limbs[i].Put(walker.Legs[i], ref walk.Legs[i], origin, turn);
        if (stands)
        {
            (walk.Stage, walk.Rise, walk.RollStill) = (RiseStage.Stands, 1e-4f, 0);
            for (int i = 0; i < limbs.Length; i++) (walk.Legs[i].From, walk.Legs[i].FromYaw, walk.Legs[i].Toes) = (walk.Legs[i].Foot, walk.Legs[i].Yaw, default);
            Upright(v, walker, walk, physics, ground, centre, Yaw(turn), stays: true);
        }
        // Stuck between things it was not planned with.
        else if (walk.Rise > RollLongest) (walk.Rise, walk.Lain) = (0, 0);

        return (origin, turn);

        float Evened(float cos) => MathF.Acos(Math.Clamp(cos, -1, 1)) is var off && off > 1e-4f ? MathF.Min(off * RollLevel, RollLevelMost) * dt / off : 0;
    }

    /// <summary>
    /// How its mass lies about the axis of its body that <paramref name="way"/> rolls it about: its inertia by its mass (units squared).
    /// </summary>
    static float Spread(VehicleDefinition d, int way)
    {
        var size = d.MassSize ?? d.Size;
        return ((way <= 2 ? size.X * size.X : size.Z * size.Z) + size.Y * size.Y) / 12;
    }
}
