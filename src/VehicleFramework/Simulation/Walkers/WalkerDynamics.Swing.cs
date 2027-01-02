using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A walking walker's foot in the air: where its step goes (<see cref="Gait.Aim"/>) and its way there (<see cref="Gait.Swing"/>).
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// How far over a swinging foot's bottom the ground may be before it is caught (units).
    /// </summary>
    const float CatchSlack = 0.5f;
    /// <summary>
    /// The share of its step a foot is caught by what stands in its way up to (later it lands on it).
    /// </summary>
    const float CatchUntil = 0.5f;
    /// <summary>
    /// The share of a step it lifts in before it goes forward, and the share it goes forward in.
    /// </summary>
    const float LiftShare = 0.1f, MoveShare = 0.8f;
    /// <summary>
    /// The same for a run that leaves the ground, whose foot has time: carried forward all the way through its step.
    /// </summary>
    const float LeapLift = 0.04f, LeapMove = 0.96f;
    /// <summary>
    /// How far a stepping foot trails behind where it left and reaches out past where it lands, to leave and touch the ground at rest on it
    /// (shares of the way it is carried from its hip in the step), and how much of the body's speed it is at rest for there.
    /// </summary>
    const float LeaveOut = 0.09f, LandOut = 0.25f, LandMatch = 0.85f;
    /// <summary>
    /// The highest of x (1 - x) (1 - x).
    /// </summary>
    const float TrailPeak = 4f / 27;
    /// <summary>
    /// How fast a foot comes back to its step's way (in what is left of the step), and the fastest it is lifted and let down over it (units per
    /// second).
    /// </summary>
    const float WayBack = 3, LiftRate = 250;
    /// <summary>
    /// The gliding step's lift over a step (its highest, 1, a quarter into it), and the longest pause between two steps that is none (seconds).
    /// </summary>
    const float GlideArc = 256f / 27, NoPause = 1e-3f;
    /// <summary>
    /// The share of a step over which a foot's lift comes in.
    /// </summary>
    const float LiftEase = 0.15f;
    /// <summary>
    /// Running: how early in the step a foot is highest (the power its progress is raised to: the heel kicks up behind before the foot swings
    /// ahead).
    /// </summary>
    const float RunKick = 0.85f;
    /// <summary>
    /// Backing: how much higher it lifts its stepping foot.
    /// </summary>
    const float BackLift = 1.5f;
    /// <summary>
    /// How far under its hip a stepping leg's knee stays at least, as a share of its thigh.
    /// </summary>
    const float KneeUnder = 0.2f;
    /// <summary>
    /// A swinging foot's tilt running (radians): toes down as it leaves the ground, up before it lands, the share of the step it turns
    /// from one to the other at, and the share of those it tilts walking.
    /// </summary>
    const float ToeDown = 0.35f, ToeUp = 0.2f, ToeTurn = 0.55f, WalkToes = 0.35f;
    /// <summary>
    /// How far a step puts a foot in toward the body's middle from under its hip (a share of the hip's way out from it) and out from
    /// under it (a share of its stride).
    /// </summary>
    const float InnerShare = 0.5f, OuterShare = 0.6f;
    /// <summary>
    /// How far a step carries a foot across at most, in strides.
    /// </summary>
    const float SideTravel = 1.5f;
    /// <summary>
    /// How far a stepping leg is kept from its full length where it lands (a share of it: the leg reaches its aim with its knee still bent).
    /// </summary>
    const float Comfort = 0.96f;
    /// <summary>
    /// Stepping down: the share of its leg's length a foot is aimed within, and in how many cuts its step is shortened toward its hip (and one
    /// up a wall toward where it began).
    /// </summary>
    const float DownReach = 0.95f;
    const int DownCuts = 4;
    /// <summary>
    /// How far apart two feet's soles are kept, as a share of their sizes (<see cref="Gait.Apart"/>).
    /// </summary>
    const float FootClear = WalkerDefinition.FootClear;
    /// <summary>
    /// The balance a footing costs: a trip on what a foot doesn't step over (at full speed; a share of it standing), a foot put down off
    /// the ground's plane by more than <see cref="RoughFree"/> of its leg (per leg length past it, at full speed; half standing) and a foot that
    /// finds no ground in its reach (per second).
    /// </summary>
    const float TripCost = 0.6f, TripStanding = 0.3f, RoughFree = 0.15f, RoughCost = 2.5f, HangCost = 0.6f;
    /// <summary>
    /// What a foot that comes down and does not reach the ground costs its balance (all of it), and from how far into its
    /// step it finds that out.
    /// </summary>
    const float MissCost = 1.5f, MissFrom = 0.3f;

    readonly partial struct Gait
    {
        /// <summary>
        /// A swinging foot at <paramref name="progress"/> of its step, <paramref name="clock"/> seconds on: its aim (where its hip will be
        /// halfway through its next stand) moved until late in the step, lifted and carried there. What stands in its way higher than it lifts
        /// catches it early in the step, and it comes down where it was; later it lands on it.
        /// </summary>
        float Swing(int i, float progress, float clock)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            if (state.Blocked)
            {
                // Another vehicle stood in its way: it comes down where it is, on that or beside it, and the machine trips over it.
                state.Blocked = false;
                Trouble(TripCost * float.Lerp(TripStanding, 1, Going), Drain.Trip);
                Land(i, state.Foot with { Y = GroundAt(state.Foot, Over(i, state.Foot.Y))?.Y ?? state.Foot.Y }, state.Yaw);
                return float.MaxValue;
            }

            var aim = Aim(i);
            walk.Aims[i] = aim.At;
            float leaps = _rhythm.Leaps, run = _rhythm.Run, high = walker.StepHeight + walker.RunLift * run * walker.Reach(leg);
            // Gliding in, it is highest a quarter into the step and carried on low; stomping, highest in the middle (earlier running).
            float glide = GlideArc * MathF.Pow(1 - progress, 3) * progress;
            float stomp = MathF.Sin(MathF.PI * MathF.Pow(progress, float.Lerp(1, RunKick, run)));
            // Eased off the ground: lifted at once, it jumped up in the first moment of its step.
            float arc = float.Lerp(glide, stomp, MathF.Max(walker.Stomp, leaps));
            // Backing, it lifts its foot higher and highest in the middle of the step: carried low, its heel caught the ground on its
            // way and tripped it on every slope from 23 degrees (gliding ahead, its toes went on over it).
            if (walk.Speed < 0) (arc, high) = (MathF.Max(arc, stomp), high * BackLift);
            float lift = high * arc * Smooth(MathF.Min(1, progress / LiftEase));

            // Where the hip will be when it lands, and how high over the aim that leaves it with the knee still bent.
            var level = _frame.Velocity.Linear with { Y = 0 };
            // The hip where the aim takes it to be (turning with it), not straight on: off its aim, it pulled the body down suddenly.
            var hip = Hip(i) + aim.Under - Place(i, _frame.Yaw);
            float off = Flat(hip - aim.At).Length(), comfort = Comfort * walker.Reach(leg);
            float highest = aim.At.Y + leg.Ankle + MathF.Sqrt(MathF.Max(0, comfort * comfort - off * off)) - (Hip(i).Y - _frame.Origin.Y);
            // The body goes on along the slope until then.
            float rest = state.Lasts - state.Swung;
            var on = Onward(rest).Way;
            if (_stands) highest -= Vector2.Dot(walk.Lies, new Vector2(on.X, on.Z));
            // The body comes down to that evenly over the rest of the step: held to it from the step's start, going down a slope
            // it sat down as each step began and stood up again on the foot it landed.
            float leapt = Leapt, body = _frame.Origin.Y - leapt;
            if (body > highest && rest > dt) highest += (body - highest) * (rest - dt) / rest;
            highest += leapt;
            var (at, along) = Course(state, aim.At, level, state.Swung);
            // Its way moved under it (another foothold, a step cut short, a knock), it does not leap onto it but comes to it over what is left of
            // its step; nor does its lift leap with what it steps over or its knee has room for.
            var had = state.Foot - Course(state, aim.At, level, state.Swung - clock).At;
            lift = MathF.Max(lift, Over(state.From, aim.At, at) - at.Y);
            lift = Tucked(i, at, lift);
            var foot = at + Flat(had) * MathF.Max(0, 1 - WayBack * clock / MathF.Max(rest, clock));
            foot.Y += Math.Clamp(lift, had.Y - LiftRate * dt, had.Y + LiftRate * dt);
            at.Y += lift;
            float yaw = state.FromYaw + Turn(aim.Yaw - state.FromYaw) * along;

            float under = GroundAt(at, Over(i, at.Y))?.Y ?? float.MinValue;
            if (under > at.Y + CatchSlack)
            {
                // Caught: early in the step it trips and comes down where it was; late, it lands on what it met.
                if (progress < CatchUntil) Trouble(TripCost * float.Lerp(TripStanding, 1, Going), Drain.Trip);
                var stop = progress < CatchUntil ? state.Foot : at;
                Land(i, stop with { Y = under }, progress < CatchUntil ? state.Yaw : yaw);
                return highest;
            }

            foot.Y = MathF.Max(foot.Y, GroundAt(foot, Over(i, at.Y))?.Y ?? foot.Y);
            (state.Foot, state.Yaw, state.Normal) = (foot, yaw, Tilted(state.Normal, Pitched(_frame.Up, yaw, progress, run, state.Push), AnkleSettles / Slow(walker) * clock));
            // Coming down over ground further under its hip than its leg is long, however low its standing legs let the body
            // down by then (judged by where the hip is now, every step down a slope was a miss), it steps into nothing and goes
            // over the way it went, now: carried on to the end of its step, it left the foot that stood far behind first.
            if (!_stands && progress >= MissFrom && Lowest(i, rest) - aim.At.Y - leg.Ankle > walker.Reach(leg) * Overstretch)
            {
                (state.Swings, walk.Aims[i]) = (false, null);
                if (!Drops()) Trouble(MissCost, Drain.Miss);
            }
            else if (progress >= 1) Land(i, aim.At, aim.Yaw);
            return highest;
        }

        /// <summary>
        /// Where the step of <paramref name="state"/> to <paramref name="aim"/> has its foot <paramref name="swung"/> seconds into it, not yet
        /// lifted, over a body that goes at <paramref name="level"/> now, and how far along it is (0 to 1). From where it left to its aim, both as they
        /// lie from its hip (carried on with the body): from where they lie on the ground, a fast runner's foot trailed past its reach and then went
        /// far ahead of its hip, at its aim before its hip came near. Still on the ground as it leaves and lands: it trails a little early in the
        /// step and reaches out and is drawn back late; carried on with the body to the end, it stopped dead as it touched down. Only as far as its
        /// leg has room for (<see cref="LeaveOut"/>, <see cref="LandOut"/>), so the faster it goes the shorter it takes.
        /// </summary>
        (Vector3 At, float Along) Course(in LegState state, Vector3 aim, Vector3 level, float swung)
        {
            float leaps = _rhythm.Leaps, lasts = MathF.Max(state.Lasts, ShortestSwing), progress = Math.Clamp(swung / lasts, 0, 1);
            float along = Smooth(Math.Clamp((progress - float.Lerp(LiftShare, LeapLift, leaps)) / float.Lerp(MoveShare, LeapMove, leaps), 0, 1));
            var gone = state.From + level * (progress * lasts);
            var comes = aim - Onward(lasts * (1 - progress)).Way;
            float carried = Flat(comes - gone).Length() / MathF.Max(level.Length() * lasts * TrailPeak, 1e-3f);
            float trail = Trail(progress, LeaveOut * carried) - LandMatch * Trail(1 - progress, LandOut * carried / LandMatch);
            var at = Vector3.Lerp(gone, comes, along) - level * (lasts * trail);
            at.Y = float.Lerp(state.From.Y, aim.Y, along);
            return (at, along);
        }

        /// <summary>
        /// How far (in shares of a step) a foot is off the way it is carried, <paramref name="off"/> of the step from its end of it, to be at rest
        /// there on the ground its body goes over: over <paramref name="takes"/> of the step.
        /// </summary>
        static float Trail(float off, float takes)
        {
            takes = MathF.Min(takes, 1);
            float x = off / MathF.Max(takes, 1e-3f);
            return x >= 1 ? 0 : takes * x * (1 - x) * (1 - x);
        }

        /// <summary>
        /// A swinging foot's sole's up at <paramref name="progress"/> of its step: its toes go down as it leaves the ground (from the
        /// <paramref name="push"/> it left with), then up before it lands, and flat as it lands; the more so the more it runs (<see cref="ToeDown"/>, <see cref="ToeUp"/>).
        /// </summary>
        static Vector3 Pitched(Vector3 up, float yaw, float progress, float run, float push)
        {
            float scale = float.Lerp(WalkToes, 1, run);
            float angle = progress < ToeTurn
                ? MathF.Max(push * (1 - progress / ToeTurn), scale * ToeDown * MathF.Sin(MathF.PI * progress / ToeTurn))
                : -scale * ToeUp * MathF.Sin(MathF.PI * (progress - ToeTurn) / (1 - ToeTurn));
            var toes = new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
            toes = Vector3.Normalize(toes - up * Vector3.Dot(toes, up));
            return Vector3.Normalize(up * MathF.Cos(angle) + toes * MathF.Sin(angle));
        }

        /// <summary>
        /// How much of <paramref name="lift"/> a stepping foot at <paramref name="at"/> (not yet lifted) takes: no more than leaves
        /// its knee under its hip (<see cref="KneeUnder"/>). A leg folded short by a high step under a low body, its knee
        /// came up beside the body and into it (a knee that bends backward, behind it).
        /// </summary>
        float Tucked(int i, Vector3 at, float lift)
        {
            var leg = walker.Legs[i];
            if (!(lift > 0)) return lift;
            if (leg.Knee == KneeBend.Outward) return MathF.Min(lift, MathF.Max(0, Hip(i).Y - leg.Ankle - at.Y));

            var hip = Hip(i);
            var way = KneeWay(leg, _frame.Pose.Orientation);
            float under = hip.Y - KneeUnder * leg.Thigh;
            if (Knee(lift) <= under) return lift;

            float low = 0, high = lift;
            for (int pass = 0; pass < 5; pass++)
            {
                float mid = (low + high) / 2;
                if (Knee(mid) <= under) low = mid;
                else high = mid;
            }

            return low;

            float Knee(float raised)
            {
                var reach = at + new Vector3(0, raised + leg.Ankle, 0) - hip;
                float far = Math.Clamp(reach.Length(), MathF.Abs(leg.Thigh - leg.Shin) + 0.1f, leg.Thigh + leg.Shin - 0.1f);
                var down = Vector3.Normalize(reach);
                var bend = way - down * Vector3.Dot(way, down);
                if (bend.LengthSquared() < 1e-6f) return hip.Y;

                float cos = Math.Clamp((leg.Thigh * leg.Thigh + far * far - leg.Shin * leg.Shin) / (2 * leg.Thigh * far), -1, 1);
                return (hip + down * (leg.Thigh * cos) + Vector3.Normalize(bend) * (leg.Thigh * MathF.Sqrt(1 - cos * cos))).Y;
            }
        }

        /// <summary>
        /// Where a swinging foot lands and its heading there: its place under the hip as it will be its landing share into the foot's next
        /// stand (<see cref="WalkerDefinition.Landing"/>: halfway walking, less running; the body's motion and turn carried on until then),
        /// no further from the hip's place at landing than its stride lets it.
        /// </summary>
        (Vector3 At, float Yaw, Vector3 Under) Aim(int i)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            float seconds = state.Lasts, stand = _rhythm.Stance;
            // What is truly left: a step ends within a physics step past its time, and taken as none left then, its aim leapt ahead.
            float left = seconds - state.Swung;
            float turn = Vector3.Dot(_frame.Velocity.Angular, Vector3.UnitY);
            var (on, velocity, _) = Onward(left);
            float yaw = _frame.Yaw;
            var landing = Place(i, yaw + turn * left) + on;
            // Ahead by the way it goes in its share of a stand (half walking, less running: it lands near under the hip and pushes off
            // far behind); braking, and always across, by as far as puts it over the foot when it gets
            // there (the pendulum's capture point), so it stops there instead of swaying on.
            float catching = MathF.Sqrt(MathF.Max(1, _frame.Pose.Position.Y - state.From.Y) / VehiclePhysics.Gravity);
            var forward = new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
            var right = Vector3.Cross(Vector3.UnitY, forward);
            float reach = float.Lerp(stand * walker.Landing(leg, _rhythm.Run), catching, Math.Clamp(input.Brake, 0, 1));
            var ahead = Flat(Place(i, yaw + turn * (left + stand / 2)) - Place(i, yaw + turn * left))
                + forward * (Vector3.Dot(velocity, forward) * reach) + right * (Vector3.Dot(velocity, right) * catching);
            float most = walker.Ahead(leg, _rhythm.Run) * _share;
            if (ahead.Length() > most) ahead = Vector3.Normalize(ahead) * most;
            // Across, a foot steps out no further than half its stride and in no further than its share of the way to the middle: the
            // legs don't cross.
            float side = MathF.Sign(leg.Hip.X), across = Vector3.Dot(ahead, right) * side;
            float limited = Math.Clamp(across, -InnerShare * MathF.Abs(leg.Hip.X), OuterShare * walker.Stride(leg));
            ahead += right * ((limited - across) * side);

            // A step carries the foot along no further than twice from as far behind its hip to as far ahead as a step puts it and on by
            // what its pace covers in the step (cut to just that, a fast runner's every landing fell short and its feet drifted behind
            // it), and across no further than its stride and half again.
            var at = landing + ahead;
            var travel = Flat(at - state.From);
            float onward = Vector3.Dot(travel, forward), sideways = Vector3.Dot(travel, right);
            float longest = 2 * (most + walker.Behind(leg, _rhythm.Run) * _share) + MathF.Max(walker.Pace, velocity.Length()) * seconds, widest = SideTravel * walker.Stride(leg);
            at = state.From + forward * Math.Clamp(onward, -longest, longest) + right * Math.Clamp(sideways, -widest, widest);
            at = Apart(i, at, forward, right);
            at.Y = GroundAt(at, state.From.Y + walker.StepHeight + walker.Reach(leg))?.Y ?? state.From.Y;
            if (_stands && Foothold(i, at, on, forward, right) is { } found) return (found, yaw + leg.Toes + turn * (left + stand / 2), landing);

            // Never up a wall: where the ground at its aim stands higher over where the foot left than it could climb, the step
            // ends short of it, at worst where it began.
            for (int cut = 1; cut <= DownCuts && at.Y > state.From.Y + Climbable(v.Definition, Flat(at - state.From).Length()); cut++)
            {
                at = Vector3.Lerp(at, state.From, cut / (float)DownCuts);
                at.Y = cut == DownCuts ? state.From.Y : GroundAt(at, state.From.Y + walker.StepHeight + walker.Reach(leg))?.Y ?? state.From.Y;
            }

            // Down a slope it steps shorter: no further ahead than its leg reaches the ground from as low as its standing legs let
            // the hip down. At its full stride every step down a steep slope came down out of reach, and it fell.
            float low = Lowest(i, left) - leg.Ankle, within = walker.Reach(leg) * DownReach;
            // From the hip itself as it will be: the foot's place under it lies off it on a slope.
            var over = Hip(i) + on;
            for (int cut = 1; cut <= DownCuts && Fits(at) is false; cut++)
            {
                var nearer = Vector3.Lerp(at, over, cut / (float)DownCuts);
                nearer.Y = GroundAt(nearer, state.From.Y + walker.StepHeight + walker.Reach(leg))?.Y ?? state.From.Y;
                if (Fits(nearer) || cut == DownCuts && nearer.Y > at.Y) at = nearer;
            }

            // Beside an edge it comes down on, where all of its sole stands: on the edge its foot flickered from one ground to the other.
            if (!_stands)
            {
                var kept = state.Marked ? state.Mark : Vector3.Zero;
                float aside = Whole(physics, v.Id.Value, leg, at, forward, Hip(i).Y, walker.AnkleTilt, ref kept);
                (state.Mark, state.Marked) = (kept, kept != Vector3.Zero);
                if (aside != 0)
                {
                    var beside = at + forward * aside;
                    beside.Y = GroundAt(beside, state.From.Y + walker.StepHeight + walker.Reach(leg))?.Y ?? state.From.Y;
                    if (Fits(beside) && beside.Y <= state.From.Y + Climbable(v.Definition, Flat(beside - state.From).Length())) at = beside;
                }
            }

            return (at, yaw + leg.Toes + turn * (left + stand / 2), landing);

            bool Fits(Vector3 spot) => spot.Y >= low || Flat(spot - over).LengthSquared() + (low - spot.Y) * (low - spot.Y) <= within * within;
        }

        /// <summary>
        /// Where leg <paramref name="i"/> puts its foot instead of <paramref name="at"/> to keep it off the feet of the legs before
        /// and behind it: where its sole would come within their sizes of one of them as that stands now, it lands beside it, out
        /// to its own side. Aimed by its own hip alone, a long stride put a hind foot into the fore leg of its side. Put down
        /// short of the other foot instead, it stood too far behind its hip and its leg ran out of length.
        /// </summary>
        Vector3 Apart(int i, Vector3 at, Vector3 forward, Vector3 right)
        {
            var leg = walker.Legs[i];
            for (int k = 0; k < walk.Legs.Length; k++)
            {
                var other = walker.Legs[k];
                if (k == i || !walk.Legs[k].Planted || leg.Hip.Z + leg.Splay.Y == other.Hip.Z + other.Splay.Y || !Meets(i, k)) continue;

                var off = Flat(at - walk.Legs[k].Foot);
                float across = Vector3.Dot(off, right), along = Vector3.Dot(off, forward);
                float wide = FootClear * (leg.Sole.X + other.Sole.X) / 2, far = FootClear * (leg.Sole.Y + other.Sole.Y) / 2;
                if (MathF.Abs(across) >= wide || MathF.Abs(along) >= far) continue;

                float side = MathF.Sign(leg.Hip.X + leg.Splay.X - other.Hip.X - other.Splay.X);
                // Feet in one line: in toward the hip for a splayed leg (out, it ran out of length), out for one under its hip.
                if (side == 0) side = leg.Splay.X != 0 ? -MathF.Sign(leg.Splay.X) : MathF.Sign(leg.Hip.X);
                at += right * (wide * side - across);
            }

            return at;
        }

        /// <summary>
        /// Whether the feet of legs <paramref name="i"/>, on its way to where it lands, and <paramref name="k"/> stand on the ground at the same time.
        /// Where one step follows the other without a pause, a foot that leaves before this one lands and one that lands after this one left are out
        /// of its way: avoided all the same, they sent it aside on every running step, and back the moment they left.
        /// </summary>
        bool Meets(int i, int k)
        {
            var (state, other) = (walk.Legs[i], walk.Legs[k]);
            if (_rhythm.Pause > NoPause || !state.Swings || !other.Planted && !other.Swings) return true;

            float lands = state.Lasts - state.Swung;
            if (!other.Planted) return MathF.Abs(other.Lasts - other.Swung - lands) < _rhythm.Stance;

            int turn = (walker.Legs[k].Group - walk.Next + walker.Groups) % walker.Groups;
            return (turn + 1) * _rhythm.Step - walk.Phase > lands;
        }

        /// <summary>
        /// The lowest the hip of leg <paramref name="i"/> gets by the time its foot lands, <paramref name="left"/> seconds on: as low as the knees of
        /// the standing legs bend (<see cref="WalkerDefinition.Fold"/>), no higher than it is. A runner's body goes on down from there, along the
        /// slope and falling freely, from the middle of the last stand before that foot lands.
        /// </summary>
        float Lowest(int i, float left)
        {
            float low = float.MinValue, origin = _frame.Origin.Y, hip = Hip(i).Y;
            bool leaps = _rhythm.Air > 0;
            for (int k = 0; k < walk.Legs.Length; k++)
            {
                var (state, leg) = (walk.Legs[k], walker.Legs[k]);
                float? ankle = state.Planted ? Ankle(leg, state).Y : leaps && k != i && state.Swings && state.Lasts - state.Swung < left ? walk.Aims[k]?.Y + leg.Ankle : null;
                if (ankle is { } at) low = MathF.Max(low, at + walker.Rise(leg, walker.Fold) - (Hip(k).Y - origin));
            }

            var level = _frame.Velocity.Linear;
            float drop = VehiclePhysics.Gravity / 2, down = MathF.Min(0, Vector2.Dot(grade, new Vector2(level.X, level.Z)));
            if (low == float.MinValue) return leaps ? hip + MathF.Min(walk.Lift * left - drop * left * left, down * left - Leapt) : hip;

            low = MathF.Min(hip, low + hip - origin);
            float falls = leaps ? MathF.Min(left, _rhythm.Stance / 2 + _rhythm.Air) : 0;
            return low + down * falls - drop * falls * falls;
        }
    }
}
