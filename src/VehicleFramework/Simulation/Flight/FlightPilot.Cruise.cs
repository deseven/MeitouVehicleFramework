using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// On a leg (<see cref="Cruise"/>): the way, the speed and the height to its goal, to its place in a wedge, or by the player's held button.
/// </summary>
internal static partial class FlightPilot
{
    /// <summary>
    /// How near its goal (units) and how slow (units per second) it has arrived.
    /// </summary>
    const float ArriveRadius = 30, ArriveSpeed = 40;
    /// <summary>
    /// How far its goal must be for its nose to turn to it (units): nearer, a helicopter drifts there as it stands.
    /// </summary>
    const float NoseReach = 2 * ArriveRadius;
    /// <summary>
    /// Flown by hand: how far the point asks for its full speed (units) and how near it asks for none.
    /// </summary>
    const float ManualFull = 600, ManualNear = 25;
    /// <summary>
    /// A wedge's follower: the speed toward its place per unit off it (per second), and the speed (units per second) under which it
    /// keeps its nose where it is.
    /// </summary>
    const float SlotGain = 0.3f, SlotShare = 0.3f, SlotTurn = 25;
    /// <summary>
    /// How fast the speed the ground and the things ahead hold it to lets up (units per second squared).
    /// </summary>
    const float LimitEase = 25;
    /// <summary>
    /// How much the ceiling and the tallest thing in mind come down per unit flown (100 m over 2 km).
    /// </summary>
    const float HoldFall = 0.05f;
    /// <summary>
    /// An airship turning onto its goal: how far off its nose the goal lies (radians) before that holds its speed, the share of
    /// the speed its turn rate allows on that arc it keeps to, and the least (units per second).
    /// </summary>
    const float ArcFrom = 0.1f, ArcShare = 0.6f, ArcLeast = 4;
    /// <summary>
    /// How it turns its nose toward the way before it sets off: the cosine of the turn from which it starts to move, the span of cosines
    /// over which its speed comes up to full, and the share of its speed it keeps at the least.
    /// </summary>
    const float FaceFrom = 0.2f, FaceSpan = 0.6f, FaceLeast = 0.1f;
    /// <summary>
    /// How far before the end of a leg it starts to look for its spot (units), to fly straight to it.
    /// </summary>
    const float SpotAhead = 2500;

    /// <summary>
    /// On its way: straight at the goal, slowing to stop there and for ground it cannot climb over in time; there, it hovers, and in
    /// <see cref="FlightMode.Land"/> looks for its spot. Flown by hand (<see cref="VehicleRoute.Steering"/>) it never arrives and slows for
    /// nothing: the farther the point the faster (<see cref="Power"/>), and when the orders end it stops where it is (<see cref="LetGo"/>).
    /// </summary>
    static void Cruise(World world, VehicleSystem system, VehiclePhysics physics, Vehicle v, FlightState f, float dt)
    {
        var d = v.Definition;
        var flight = d.Flight!;
        var route = v.Route;
        if (route.Goal is not { } goal)
        {
            Stay(v, f);
            return;
        }

        if (route.Steering && route.SinceOrder > PlayerMoves.ClickSeconds)
        {
            LetGo(v, f);
            return;
        }

        // To land at the end of its leg it picks its spot on the way in and flies straight to that: looking only once it hovered
        // over the point, it stopped there, waited for the look and crept over to the spot.
        if (f.Mode == FlightMode.Land && !route.Steering)
        {
            if (f.Spot is null && Flat(goal - v.Position).Length() < SpotAhead && (f.SpotClock -= dt) <= 0)
                Look(world, system, physics, v, f, goal);
            if (f.Spot is { } spot) goal = spot with { Y = goal.Y };
        }

        var to = Flat(goal - v.Position);
        float far = to.Length();
        var way = far > 1 ? to / far : Heading(v);
        float speed;
        if (route.Steering) speed = v.Makes * Power(far);
        else
        {
            if (far < ArriveRadius && v.GroundSpeed < ArriveSpeed)
            {
                Arrive(v, f, goal);
                return;
            }

            speed = MathF.Min(v.Makes, FlightBrakes.StopSpeed(v, MathF.Max(0, far - ArriveRadius / 2)));
        }

        // In a wedge behind its leader: at that one's velocity, and toward its place off it by a part of its own speed at most; its
        // nose the way the leader goes, so it does not swing as it closes up or falls back.
        if (f.Slot is { } slot)
        {
            var fix = Flat(slot - v.Position) * SlotGain;
            float most = SlotShare * d.TopSpeed;
            if (fix.Length() > most) fix *= most / fix.Length();

            var ask = f.SlotVelocity + fix;
            speed = MathF.Min(ask.Length(), v.Makes);
            way = speed > 1 ? Vector2.Normalize(ask) : Heading(v);
            var nose = f.SlotVelocity.Length() > SlotTurn ? f.SlotVelocity : speed > SlotTurn ? ask : Heading(v);
            f.Yaw = MathF.Atan2(nose.X, nose.Y);
        }
        else
        {
            // Its nose leads: it sets off once it has turned most of the way.
            if (far > NoseReach) f.Yaw = MathF.Atan2(way.X, way.Y);
            float facing = MathF.Cos(f.Yaw - v.Yaw);
            speed *= Math.Clamp((facing - FaceFrom) / FaceSpan, FaceLeast, 1);

            // An airship comes round only as fast as its nose turns: no faster than takes it onto its goal on the arc from here
            // (faster, the goal lay inside its turning circle and it flew round it for good).
            if (flight.Gas is not null && !route.Steering)
            {
                float turn = MathF.Abs(MathF.Asin(Math.Clamp(way.X * MathF.Cos(v.Yaw) - way.Y * MathF.Sin(v.Yaw), -1, 1)));
                if (facing < 0) turn = MathF.PI - turn;
                if (turn > ArcFrom) speed = MathF.Min(speed, MathF.Max(ArcLeast, ArcShare * flight.TurnRate * far / (2 * MathF.Sin(MathF.Min(turn, MathF.PI / 2)))));
            }
        }

        float climb = ClimbRate(v);
        var (floor, limit, around) = FlightSight.Level(world, system, physics, v, way, climb);
        f.Pressed = limit < FlightBends.BendNeeds * speed;
        f.Limit = limit;
        if (f.Slot is not null)
        {
            // A follower goes up for tall things when its leader does, and as high as any of them needs: the wedge is one.
            f.Raises = f.LeaderRaises;
            f.TallFloor = MathF.Max(f.TallFloor, f.FlockTall);
        }
        else
        {
            // Something as high as it flies that it (or one it leads) cannot climb over in time: rather than slow down for the
            // climb it bends round it where a way to one side is free, and does not go up for it. Where none is free, or it has
            // bent round several lately (a forest), it goes up, and the ceiling then keeps it there.
            float tall = f.TallFloor;
            bool pressed = f.Pressed;
            foreach (var other in f.Flock ?? [])
                (tall, pressed, limit) = (MathF.Max(tall, other.Flight!.TallFloor), pressed || other.Flight.Pressed, MathF.Min(limit, other.Flight.Limit));

            float flown = v.GroundSpeed * dt;
            f.Dodges = MathF.Max(0, f.Dodges - flown / FlightBends.DodgeForget);
            var bent = route.Steering ? null : FlightBends.Bend(world, v, f, way, climb, speed, pressed);
            f.Raises = f.Dodges > FlightBends.DodgeMost || pressed && bent is null;
            f.TallFloor = tall;
            if (bent is { } aside)
            {
                var (beside, held, _) = FlightSight.Level(world, system, physics, v, aside, climb);
                (way, floor, limit, around, f.TallFloor) = (aside, MathF.Max(floor, beside), held, Vector2.Zero, tall);
                f.Yaw = MathF.Atan2(way.X, way.Y);
            }
        }

        if (f.Raises) floor = MathF.Max(floor, f.TallFloor);

        // What holds it back lets go only gently: a limit that came and went as the things ahead were learned (a cell of the
        // survey, a look's hit) had it brake hard and then throw its nose down to speed up again, over and over while it climbed.
        // Flown by hand it climbs for what lies ahead but slows for nothing: that is the player's to do (user).
        f.LimitCap = route.Steering ? float.MaxValue : FlightSight.Eased(v, f.LimitCap, limit, LimitEase, dt);
        speed = MathF.Min(MathF.Min(speed, f.LimitCap), MathF.Min(v.SpeedCap, f.WedgeCap));

        // A wedge's follower trusts its leader's sight (the leader sees for them all, as wide as they fly): alone on its flank,
        // where the scene is built later, it fell to a crawl by itself, dropped far behind and raced back, again and again.
        // Flown by hand it is the player who looks ahead.
        speed = FlightSight.Within(world, system, physics, v, way, speed, looks: f.Slot is null && !route.Steering, dt);

        // The long look: flown by hand along its nose's way, else as far as its goal.
        floor = MathF.Max(floor, FlightSight.Ahead(world, system, v, f, far > 1 ? to / far : way, route.Steering ? FlightSight.FarLook : far, climb));

        // The ceiling: up at once to what the ground and the things ahead ask, down only slowly as it flies on, so a forest or a
        // range of hills is flown over at one height, and a valley behind a mountain is come down into gently.
        float moved = v.GroundSpeed * dt;
        f.Hold = floor >= f.Hold ? floor : MathF.Max(floor, f.Hold - HoldFall * moved);
        f.Tall = MathF.Max(0, f.Tall - HoldFall * moved);

        (f.AskedChange, f.AskedSpeed) = (f.AskedChange + MathF.Abs(speed - f.AskedSpeed), speed);
        var (off, rate) = Wander(world, v, f, dt);
        // An airship only bobs: asked to wander over the ground too, its propeller ran up and down with every wave.
        f.Velocity = way * speed + (flight.Gas is null ? Flat(rate) : Vector2.Zero) + around;
        f.Rise = Rise(v, f.Hold + off.Y);

        // An airship makes no way sideways: its nose goes wherever it is to go (round a thing, to its place in a wedge).
        if (flight.Gas is not null && f.Velocity.Length() > NoseSpeed) f.Yaw = MathF.Atan2(f.Velocity.X, f.Velocity.Y);
    }

    /// <summary>
    /// The course <see cref="Cruise"/> flies it on by hand to <paramref name="goal"/> (<see cref="VehicleSnapshot.Course"/>): its nose turned to the
    /// point, or drifting to a near one, which an airship can't.
    /// </summary>
    internal static SteeredCourse? Course(Vehicle v, FlightState f, Vector3 goal)
    {
        var to = Flat(goal - v.Position);
        float far = to.Length(), power = Power(far);
        if (f.Slot is not null || power <= 0) return null;

        var way = to / far;
        return new SteeredCourse(far > NoseReach || v.Definition.Flight!.Gas is not null ? Heading(v) : way, way) { Power = power };
    }

    /// <summary>
    /// How hard it is flown by hand with the point <paramref name="far"/> off its middle, as a share of what it makes:
    /// <see cref="VehicleDriver"/>'s rule, on a scale of its own (<see cref="ManualFull"/>).
    /// </summary>
    static float Power(float far) => far < ManualNear ? 0 : MathF.Min(1, far / ManualFull);
}
