using System.Numerics;
using BepuPhysics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a walker that gets up is at (<see cref="WalkerDynamics.Rise"/>).
/// </summary>
internal enum RiseStage
{
    /// <summary>
    /// It draws its legs in and rolls onto its belly.
    /// </summary>
    Rolls,
    /// <summary>
    /// On its belly it stands up from the squat its drawn-in legs have it in.
    /// </summary>
    Stands,
    /// <summary>
    /// One that collapsed (<see cref="WalkerDefinition.Collapses"/>) and lies between its feet: it sets them under it and stands up.
    /// </summary>
    Gathers,
}

/// <summary>
/// How a walker that is down gets up by itself (user): still lying it draws its legs in under its belly (<see cref="Tucked"/>), rolls over its own
/// edges along the ground until it lies on them, and stands up from that squat. It is carried all the way, not simulated, but it goes as its
/// weight has it: it rolls over what of it touches the ground furthest that way, and that point stays where it is; it heaves itself up slowly until
/// its weight is over that point, and from there falls onto its next side, where landing takes most of its turn. It rolls the way that costs it the
/// least and has room (<see cref="Way"/>), over its back too where that is the only one.
/// Turned upright on the spot while its feet were set under it, it hung in the air, and on its back it could not get up at all.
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
    /// How soon its legs stop what is left of its turn once it has landed on its feet (seconds).
    /// </summary>
    const float RollGive = 0.3f;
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
    /// The share of the slope its feet hold on that it gets up on at most (<see cref="Gets"/>).
    /// </summary>
    const float RiseHold = 0.55f;

    /// <summary>
    /// Standing up from its squat (shares of the time): until when it is brought level over its feet, from when it goes up, and until when the feet are set
    /// right that landed further than <see cref="RiseSlide"/> units off where they will stand, lifted by <see cref="SquatLift"/> step heights; and how far
    /// over its hip a knee that bends outward comes at most (a share of its thigh).
    /// </summary>
    const float SquatLevel = 0.35f, SquatUp = 0.15f, SquatSet = 0.5f, RiseSlide = 3, SquatLift = 0.7f, SquatKnee = 0.6f;
    /// <summary>
    /// One that collapsed (shares of the time): until <see cref="RiseTurned"/> its body is turned upright and brought over its feet, as low as
    /// its knees bend, while its feet are set under it a group at a time (from <see cref="RiseFeetFrom"/> on); then it stands up.
    /// <see cref="RiseBump"/> of its body's height is how far it is lifted over the straight way while it turns, so that it does
    /// not go through the ground, and <see cref="RiseLift"/> step heights how high a foot is lifted on its way.
    /// </summary>
    const float RiseTurned = 0.55f, RiseFeetFrom = 0.1f, RiseBump = 0.2f, RiseLift = 2;
    /// <summary>
    /// How often its stand is worked out anew for the ground its feet then come down on (<see cref="Upright"/>), and its way for the ground it then
    /// comes to (<see cref="Way"/>).
    /// </summary>
    const int UprightPasses = 3, WayPasses = 3;

    /// <summary>
    /// The axes of its body it rolls about, either way round (<see cref="WalkState.RollWay"/> counts them from 1).
    /// </summary>
    internal static readonly Vector3[] RollAxes = [Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitX];

    /// <summary>
    /// The steepest <paramref name="type"/> of ground <paramref name="d"/> gets up on (rise over run): a share of what its feet hold on there and its
    /// weight stays between them on. Drawn in under it they carry it on a narrower stand than walking.
    /// </summary>
    internal static float Gets(VehicleDefinition d, GroundType type) => RiseHold * MathF.Min(Hold(d, type), Steepest(d));

    /// <summary>
    /// <paramref name="leg"/> drawn in: its foot straight under its hip, flat, as near as its knee folds with its thigh about level. So it lies under the
    /// body as it rolls, and on its belly it squats on its feet where it will stand.
    /// </summary>
    static Limb Tucked(WalkerDefinition walker, LegDefinition leg)
    {
        float near = Crouched(walker, leg, TuckKnee, 0);
        return new Limb(new Vector3(0, -near, 0), Folds(leg), Quaternion.CreateFromAxisAngle(Vector3.UnitY, leg.Toes));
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
    /// The turn <paramref name="share"/> of the way from <paramref name="from"/> to <paramref name="to"/> (unit vectors); about <paramref name="over"/>
    /// where they are opposite.
    /// </summary>
    static Quaternion Swung(Vector3 from, Vector3 to, float share, Vector3 over)
    {
        var axis = Vector3.Cross(from, to);
        float sin = axis.Length(), cos = Vector3.Dot(from, to);
        if (sin > 1e-4f) return Quaternion.CreateFromAxisAngle(axis / sin, MathF.Atan2(sin, cos) * share);

        return cos > 0 || over.LengthSquared() < 1e-6f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(over), MathF.PI * share);
    }

    /// <summary>
    /// How much of what is left of a way eased in and out is gone from <paramref name="from"/> to <paramref name="to"/> (shares of its time): taken step
    /// by step it needs no memory of where it began.
    /// </summary>
    static float Left(float from, float to)
    {
        if (to >= 1) return 1;

        float gone = Smooth(MathF.Max(from, 0));
        return (Smooth(to) - gone) / (1 - gone);
    }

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
    static int? Way(Vehicle v, VehiclePhysics physics, Lump lump, Vector3 centre, Quaternion turn, Func<Vector3, bool> level)
    {
        var (up, ground) = Bed(v, physics, centre);
        if (Vector3.Dot(Vector3.Transform(Vector3.UnitY, turn), up) > MathF.Cos(BellyTilt)) return 0;

        var ways = new List<(float Effort, int Way, Vector3 Along, float Goes, float Ahead)>(RollAxes.Length);
        for (int k = 0; k < RollAxes.Length; k++)
        {
            Vector3 axis = Vector3.Transform(RollAxes[k], turn), flat = WalkerLimbs.Square(axis, up);
            if (Vector3.Dot(axis, flat) < RollFlat) continue;

            var laid = Swung(axis, flat, 1, Vector3.Zero) * turn;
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
    /// Whether a fallen walker can get up from how it lies: on its belly or with room to roll onto it, and on ground it gets up on by
    /// <paramref name="level"/> where it does. With <paramref name="starts"/> it starts to, and its legs are no bodies any more.
    /// </summary>
    public static bool Rise(Vehicle v, VehiclePhysics physics, VehicleDynamics.Surfaces ground, Func<Vector3, bool> level, bool starts)
    {
        if (v.Walk is not { Fallen: true } walk || v.Definition.Walker is not { } walker) return false;

        var body = physics.Simulation.Bodies[v.Body];
        var frame = new Frame(v.Definition, body.Pose, body.Velocity);
        var turn = frame.Pose.Orientation;
        // One that collapsed lies between its feet and needs no rolling.
        bool gathers = walker.Collapses && !walk.Legs[0].Jointed && !Fallen(walker, turn);
        int way = 0;
        if (!gathers)
        {
            Span<Limb> limbs = stackalloc Limb[walker.Legs.Count];
            for (int i = 0; i < limbs.Length; i++) limbs[i] = Tucked(walker, walker.Legs[i]);
            Lying.Shape(v.Definition, limbs);
            if (Lying.Lay(physics, v.Id.Value, frame.Pose.Position, turn, Bed(v, physics, frame.Pose.Position).Up).Wedged) return false;
            if (Way(v, physics, Lying, frame.Pose.Position, turn, level) is not { } rolls) return false;

            way = rolls;
        }

        if (!starts) return true;

        v.Limbs?.Remove(physics);
        v.Limbs = null;
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            ref var leg = ref walk.Legs[i];
            (leg.From, leg.FromYaw, leg.Planted, leg.Swings, leg.Jointed, leg.Locked, leg.Push, leg.Rests, leg.Blocked) = (leg.Foot, leg.Yaw, false, false, false, false, 0, 0, false);
        }

        (walk.Rise, walk.RiseFrom, walk.RiseTurn) = (1e-4f, frame.Origin, turn);
        (walk.Stage, walk.RollWay, walk.RollSpin, walk.RollStill) = (gathers ? RiseStage.Gathers : RiseStage.Rolls, way, 0, 0);
        (walk.Toppling, walk.Balance, walk.Stagger, walk.Speed, walk.Pull, walk.Turn, walk.Striking, walk.StrikeAsk) = (false, 0, Vector2.Zero, 0, 0, 0, -1, null);
        if (gathers) Upright(v, walker, walk, physics, ground, frame.Pose.Position, VehicleRecovery.Heading(turn), stays: false);
        return true;
    }

    /// <summary>
    /// One step of getting up: its body is carried along its way (not by physics: it is set there) and its legs with it.
    /// </summary>
    static void Rising(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground, BodyReference body, float dt)
    {
        var (origin, turn) = walk.Stage == RiseStage.Rolls ? Rolling(v, walker, walk, physics, ground, dt) : StandingUp(v, walker, walk, physics, ground, dt);
        body.Pose = new RigidPose(origin + Vector3.Transform(v.Definition.CentreOfMass, turn), turn);
        body.Velocity = default;
        body.Awake = true;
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
        Span<Limb> limbs = stackalloc Limb[walk.Legs.Length];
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
                limbs[i] = drawn ? tucked : Limb.Of(walker.Legs[i], walk.Legs[i], origin, turn).Toward(tucked, share);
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
            turn = Quaternion.Normalize(Swung(over, up, Evened(Vector3.Dot(over, up)), Vector3.Zero) * turn);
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
            var step = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(flat, spin * dt) * Swung(axis, flat, Evened(Vector3.Dot(axis, flat)), Vector3.Zero));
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

    /// <summary>
    /// Works out how a walker that gets up will stand, heading <paramref name="yaw"/>, as its gait carries one that stands still there: with its weight over
    /// <paramref name="at"/>, or over its feet where they are now (<paramref name="stays"/>). Where its origin is (<see cref="WalkState.RiseTo"/>), its
    /// heading (<see cref="WalkState.RiseYaw"/>), the slope its body lies along (<see cref="WalkState.Lies"/>) and its feet's places
    /// (<see cref="LegState.Mark"/>).
    /// </summary>
    static void Upright(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground, Vector3 at, float yaw, bool stays)
    {
        var d = v.Definition;
        bool stands = WalkerStance.Stands(walker);
        var forward = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
        var rhythm = Rhythm.At(walker, 0);
        var had = walk.Legs.ToArray();
        float height = at.Y;
        for (int pass = 0; pass < UprightPasses; pass++)
        {
            var frame = new Frame(d, new RigidPose(at with { Y = height }, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)), default);
            var under = Under(v, walker, physics, frame, forward);
            if (pass == 0 || !stands) walk.Lies = stands ? under.Grade : Leans(walker, under.Grade, forward);
            frame = new Frame(d, frame.Pose with { Orientation = Along(walk.Lies, yaw) }, default);
            if (stands) walk.Stance = WalkerStance.On(d, Turned(walk.Lies, forward));
            var gait = new Gait(v, walker, walk, physics, ground, frame, default, under.Grade, 0);
            var plane = new GroundPlane();
            var off = Vector3.Zero;
            float wanted = float.MinValue, most = float.MaxValue;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                gait.Set(i, null);
                var foot = walk.Legs[i].Foot;
                plane.Add(new Vector2(foot.X - at.X, foot.Z - at.Z), foot.Y - at.Y);
                off += (had[i].Foot - foot) / had.Length;
                var (asks, reaches) = Carried(walker, i, walk.Legs[i], frame, forward, rhythm);
                (wanted, most) = (MathF.Max(wanted, asks), MathF.Min(most, reaches));
            }

            if (stands)
            {
                (walk.Lies, float middle, _) = plane.Fit(under.Grade, PlaneHold);
                walk.Stance = WalkerStance.On(d, Turned(walk.Lies, forward));
                height = MathF.Max(at.Y + middle + walk.Stance.Over * MathF.Sqrt(1 + walk.Lies.LengthSquared()), Clear(v, physics, frame, forward));
            }
            else height = MathF.Min(wanted, most) + (frame.Pose.Position.Y - frame.Origin.Y);

            if (stays && pass < UprightPasses - 1) at += Flat(off);
        }

        for (int i = 0; i < had.Length; i++) walk.Legs[i] = had[i] with { Mark = walk.Legs[i].Foot };
        var turn = Along(walk.Lies, yaw);
        (walk.RiseTo, walk.RiseYaw) = (at with { Y = height } - Vector3.Transform(d.CentreOfMass, turn), yaw);
    }

    /// <summary>
    /// The up of <paramref name="walker"/>'s body where it stands heading <paramref name="yaw"/> on ground whose up is <paramref name="up"/>.
    /// </summary>
    static Vector3 Upward(WalkerDefinition walker, Vector3 up, float yaw)
    {
        if (WalkerStance.Stands(walker)) return up;

        var slope = Leans(walker, new Vector2(-up.X, -up.Z) / up.Y, new Vector2(MathF.Sin(yaw), MathF.Cos(yaw)));
        return Vector3.Normalize(new Vector3(-slope.X, 1, -slope.Y));
    }

    /// <summary>
    /// The slope the body of one that balances over its feet stands along on ground of <paramref name="grade"/>, heading <paramref name="forward"/>
    /// (<see cref="Carry"/>).
    /// </summary>
    static Vector2 Leans(WalkerDefinition walker, Vector2 grade, Vector2 forward)
    {
        var across = new Vector2(forward.Y, -forward.X);
        float rising = Vector2.Dot(grade, forward), tilting = Vector2.Dot(grade, across);
        bool long_ = walker.ForeAndAft;
        return forward * (rising * (long_ ? 1 : PitchShare) - (long_ ? 0 : Math.Clamp(rising, -MostHill, MostHill) * HillLean)) + across * (tilting * RollShare);
    }

    /// <summary>
    /// The turn of a body that heads <paramref name="yaw"/> and lies along <paramref name="slope"/> (world, rise per unit along x and z).
    /// </summary>
    static Quaternion Along(Vector2 slope, float yaw)
    {
        var up = Vector3.Normalize(new Vector3(-slope.X, 1, -slope.Y));
        var ahead = Vector3.Normalize(new Vector3(MathF.Sin(yaw), slope.X * MathF.Sin(yaw) + slope.Y * MathF.Cos(yaw), MathF.Cos(yaw)));
        return WalkerLimbs.Turn(Vector3.Cross(up, ahead), up, ahead);
    }

    /// <summary>
    /// One step of standing up to where <see cref="Upright"/> has it: from its squat, brought level over its feet, which are set right where they will
    /// stand, and then straight up; one that collapsed sets its feet under it a group at a time first. At the end its gait takes over as if it had stood
    /// there. Returns where its origin is and how it is turned.
    /// </summary>
    static (Vector3 Origin, Quaternion Turn) StandingUp(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground, float dt)
    {
        var d = v.Definition;
        bool squats = walk.Stage == RiseStage.Stands;
        float seconds = MathF.Max(walker.RiseSeconds, 0.1f) * (squats ? 1 - TuckShare : 1), before = walk.Rise / seconds;
        walk.Rise += dt;
        float s = MathF.Min(1, walk.Rise / seconds), set = squats ? SquatLevel : RiseTurned, from = squats ? SquatUp : RiseTurned;
        float turned = Smooth(Math.Clamp(s / set, 0, 1)), raised = Smooth(Math.Clamp((s - from) / (1 - from), 0, 1));
        var stood = Along(walk.Lies, walk.RiseYaw);
        var final = new Frame(d, new RigidPose(walk.RiseTo + Vector3.Transform(d.CentreOfMass, stood), stood), default);
        if (WalkerStance.Stands(walker)) walk.Stance = WalkerStance.On(d, Turned(walk.Lies, Level(final.Forward)));

        float drop = float.MaxValue;
        for (int i = 0; i < walker.Legs.Count; i++)
        {
            var leg = walker.Legs[i];
            if (squats)
            {
                var ankle = Vector3.Transform(walk.Legs[i].Mark + Vector3.UnitY * leg.Ankle - walk.RiseTo, Quaternion.Conjugate(stood)) - leg.Hip;
                drop = MathF.Min(drop, -ankle.Y - Crouched(walker, leg, SquatKnee, Vector3.Dot(ankle, Folds(leg))));
            }
            else drop = MathF.Min(drop, walker.Rise(leg, WalkerStance.Stands(walker) ? walk.Stance.Stand : walker.Stand) - walker.Rise(leg, walker.Fold));
        }

        var crouch = walk.RiseTo - Vector3.UnitY * MathF.Max(0, drop);
        var at = Vector3.Lerp(walk.RiseFrom, crouch, turned);
        if (!squats) at += Vector3.UnitY * (RiseBump * d.Size.Y * MathF.Sin(MathF.PI * turned));
        at = Vector3.Lerp(at, walk.RiseTo, raised);
        var turn = Quaternion.Normalize(Quaternion.Slerp(walk.RiseTurn, stood, turned));
        if (squats && walk.RollWay > 0)
        {
            // What was left of its turn as it landed on its feet carries it on over them a little, until its legs have stopped it.
            var give = Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Transform(RollAxes[walk.RollWay - 1], walk.RiseTurn)),
                walk.RollSpin * walk.Rise * MathF.Exp(-walk.Rise / RollGive));
            var under = Vector3.Zero;
            foreach (var leg in walk.Legs) under += leg.Mark / walk.Legs.Length;
            (at, turn) = (under + Vector3.Transform(at - under, give), Quaternion.Normalize(give * turn));
        }

        var gait = new Gait(v, walker, walk, physics, ground, final, default, Vector2.Zero, dt);
        int groups = Math.Max(1, walker.Groups);
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            float first = squats ? 0 : RiseFeetFrom, window = ((squats ? SquatSet : set) - first) / groups, begins = first + window * Math.Clamp(leg.Group, 0, groups - 1);
            // A foot that lands where it will stand settles there at once, the others are set right in their groups' turn.
            float far = Flat(state.From - state.Mark).Length();
            bool lands = squats && far <= RiseSlide;
            if (lands) (begins, window) = (0, SquatUp);
            // Its knee comes over from the way it folded to the way its gait has it.
            if (squats) state.Bend = Vector3.Transform(Vector3.Lerp(Folds(leg), KneeWay(leg, Quaternion.Identity), raised), turn);
            float p = Math.Clamp((s - begins) / window, 0, 1), last = Math.Clamp((before - begins) / window, 0, 1);
            if (last >= 1 || p <= 0 && !squats) continue;

            var normal = state.Normal;
            gait.Set(i, state.Mark);
            (state.Planted, state.Marked) = (lands || p >= 1, false);
            if (p >= 1)
            {
                if (!squats) state.Bend = default;
                continue;
            }

            float along = Smooth(p), lift = lands ? 0 : (squats ? SquatLift : RiseLift) * walker.StepHeight * MathF.Sin(MathF.PI * p);
            state.Foot = Vector3.Lerp(state.From, state.Foot, along) + Vector3.UnitY * lift;
            state.Yaw = state.FromYaw + Turn(state.Yaw - state.FromYaw) * along;
            if (!squats) state.Bend = Vector3.Lerp(state.Bend, KneeWay(leg, turn), Left(last, p));
            normal = Vector3.Lerp(normal, state.Normal, Left(last, p));
            state.Normal = normal.LengthSquared() > 1e-6f ? Vector3.Normalize(normal) : Vector3.UnitY;
            state.Rests = 0;
            if (!squats) continue;

            // No nearer to its hip than its leg folds, as its body comes down over it.
            var ankle = Vector3.Transform(Ankle(leg, state) - at, Quaternion.Conjugate(turn)) - leg.Hip;
            float over = ankle.Y + Crouched(walker, leg, SquatKnee, Vector3.Dot(ankle, Folds(leg)));
            if (over > 0) state.Foot.Y -= over / Vector3.Transform(Vector3.UnitY, turn).Y;
            if (physics.Floor(state.Foot.X, state.Foot.Z, at.Y, v.Id.Value) is { } under) state.Foot.Y = MathF.Max(state.Foot.Y, under.Y);
        }

        if (s < 1) return (at, turn);

        for (int i = 0; i < walk.Legs.Length; i++) walk.Legs[i].Bend = default;
        (walk.Fallen, walk.Rise, walk.Lain, walk.Rises, walk.Phase, walk.Swinging, walk.Set, walk.Lift, walk.Surge, walk.Rocking) =
            (false, 0, 0, false, LongestPhase, -1, Vector3.Zero, 0, 0, Vector3.Zero);
        // Only one that stands by itself keeps a slope to lie along.
        if (!WalkerStance.Stands(walker)) walk.Lies = Vector2.Zero;
        v.Crash.Clear();
        return (at, turn);
    }

    readonly partial struct Gait
    {
        /// <summary>
        /// Lays the sole of leg <paramref name="i"/> on the ground at <paramref name="place"/> (null: where it stands under the body as it is).
        /// </summary>
        public void Set(int i, Vector3? place)
        {
            float yaw = _frame.Yaw;
            var at = place ?? Place(i, yaw);
            Lay(i, at with { Y = GroundAt(at, _frame.Origin.Y)?.Y ?? _frame.Origin.Y - VehicleFitting.Stance(v.Definition) }, yaw + walker.Legs[i].Toes);
        }
    }
}
