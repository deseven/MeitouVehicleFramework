using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

internal static partial class WalkerDynamics
{
    /// <summary>
    /// The feet's stepping in one physics step: the feet in the air carried on toward where they land, the feet that hang let down, and a
    /// new step started when the last one's time and pause are over and the walker moves, turns or stands askew. Running, the next step
    /// starts before the last one lands.
    /// </summary>
    readonly partial struct Gait(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground,
        in Frame frame, DriveInput input, Vector2 grade, float dt)
    {
        readonly Frame _frame = frame;
        readonly Rhythm _rhythm = Rhythm.Of(v, walker, walk);
        /// <summary>
        /// Whether it stands by itself (<see cref="WalkerStance"/>), and how much of their length its steps keep.
        /// </summary>
        readonly bool _stands = WalkerStance.Stands(walker);
        readonly float _share = Share(walker, walk);

        /// <summary>
        /// How far its run has its body over the height it lands at, now.
        /// </summary>
        float Leapt => Leap.At(_rhythm, walk.Phase).Height;

        /// <summary>
        /// How fast it goes as a share of its top speed (0 to 1).
        /// </summary>
        float Going => Math.Clamp(MathF.Abs(walk.Speed) / MathF.Max(v.Definition.TopSpeed, 1), 0, 1);

        Vector2 Way => Level(_frame.Velocity.Linear.LengthSquared() > 1 ? _frame.Velocity.Linear : _frame.Forward);

        /// <summary>
        /// Steps the feet; returns the highest the body's origin may stand for its stepping feet to reach where they land (no limit: the
        /// largest float).
        /// </summary>
        public float Step()
        {
            // A step is timed for the speed it has halfway through it: speeding up, the feet that stand meanwhile ran out of length before it landed.
            float halfway = MathF.Abs(Onward(_rhythm.Swing / 2).Speed), seconds = Rhythm.At(walker, halfway, walk.Asked, _share).Swing, pause = _rhythm.Pause;
            var ask = walk.StrikeAsk;
            walk.StrikeAsk = null;
            Array.Clear(walk.Aims);
            float clock = dt * Hurry();
            walk.Phase = MathF.Min(walk.Phase + clock, LongestPhase);
            Slide();
            int due = Unplant();
            Push();
            for (int i = 0; i < walk.Legs.Length; i++)
                if (!walk.Legs[i].Planted && !walk.Legs[i].Swings) Hang(i);

            bool stepping = false;
            float highest = float.MaxValue;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                ref var state = ref walk.Legs[i];
                if (!state.Swings) continue;

                state.Swung += clock;
                float progress = MathF.Min(state.Swung / MathF.Max(state.Lasts, ShortestSwing), 1);
                if (i == walk.Striking)
                {
                    if (!state.Planted) Striking(i, progress);
                    if (state.Planted || progress >= 1) (state.Swings, walk.Striking) = (false, -1);
                    continue;
                }

                if (!state.Planted) highest = MathF.Min(highest, Swing(i, progress, clock));
                if (state.Planted || progress >= 1) state.Swings = false;
                stepping |= state.Swings;
            }

            // No step while a leg kicks: the others hold it up.
            if (ask is { } target && walk.Striking < 0 && !stepping) Strike(target);
            if (walk.Striking >= 0) return highest;

            // On more than two groups a foot left so far behind that its leg is nearly straight steps out of its turn at once: waiting for it, it held the body down as it went on (speeding up, its turn comes too late).
            bool early = due >= 0;
            if (walker.Groups > 2)
            {
                float most = DueStretch;
                for (int i = 0; i < walk.Legs.Length; i++)
                {
                    if (!walk.Legs[i].Planted) continue;

                    float stretch = Vector3.Distance(Hip(i), Ankle(walker.Legs[i], walk.Legs[i])) / walker.Reach(walker.Legs[i]);
                    if (stretch > most) (most, due) = (stretch, walker.Legs[i].Group);
                }

                // Two of the others stay down for it.
                int stand = 0;
                for (int i = 0; i < walk.Legs.Length; i++)
                    if (walk.Legs[i].Planted && walker.Legs[i].Group != due) stand++;
                if (stand < 2) due = -1;
            }

            if (due < 0 && (walk.Phase < _rhythm.Step || stepping && pause >= 0 || !Wants())) return highest;

            int group = due >= 0 ? due : walk.Next;
            // Never all feet up but running: a group steps only while another one stands, or steps itself.
            bool others = false, busy = false;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                var state = walk.Legs[i];
                if (walker.Legs[i].Group != group) others |= state.Planted || state.Swings;
                else busy |= state.Swings;
            }

            if (!others || busy) return highest;

            // On more than two groups two feet of the others stay down for any step: stepping in turn however few stood (a step
            // out of its turn just before), it was left on one foot.
            if (walker.Groups > 2)
            {
                int stand = 0;
                for (int i = 0; i < walk.Legs.Length; i++)
                    if (walk.Legs[i].Planted && walker.Legs[i].Group != group) stand++;
                if (stand < 2) return highest;
            }

            for (int i = 0; i < walk.Legs.Length; i++)
            {
                if (walker.Legs[i].Group != group) continue;

                ref var leg = ref walk.Legs[i];
                var (foot, normal) = Sole(walker.Legs[i], leg);
                (leg.Foot, leg.Normal) = (foot, normal);
                (leg.From, leg.FromYaw, leg.Planted, leg.Rests, leg.Swings, leg.Swung, leg.Lasts, leg.Marked) = (foot, leg.Yaw, false, 0, true, 0, seconds, false);
                // Where it comes down is known from the next step on: until then it counts about where it stood (Soles).
                walk.Aims[i] = foot + Onward(seconds).Way;
            }

            // Taking off before its time, it lands after its flight all the same.
            if (early)
                for (int i = 0; i < walk.Legs.Length; i++)
                    if (walk.Legs[i].Swings && walker.Legs[i].Group != group) Hasten(ref walk.Legs[i], MathF.Max(CatchSeconds, _rhythm.Air));

            (walk.Swinging, walk.Phase, walk.Next) = (group, 0, (group + 1) % walker.Groups);
            Kick(group, 1);
            return highest;
        }

        /// <summary>
        /// Starts a kick at <paramref name="target"/> (world x, z) with the leg whose hip is nearest it, if it stands still and steady on all
        /// its feet, that leg reaches it, and its body stays over the others' feet without it.
        /// </summary>
        void Strike(Vector2 target)
        {
            if (!Kicks(walker) || MathF.Abs(walk.Speed) > StrikeStill || MathF.Abs(walk.Turn) > StrikeTurn || walk.Balance > StrikeSteady) return;
            foreach (var l in walk.Legs)
                if (!l.Planted || l.Swings) return;

            int best = -1;
            float nearest = float.MaxValue;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                var hip = Hip(i);
                float far = Vector2.Distance(new Vector2(hip.X, hip.Z), target);
                if (far < nearest && far <= walker.Reach(walker.Legs[i])) (best, nearest) = (i, far);
            }

            if (best < 0) return;

            ref var state = ref walk.Legs[best];
            state.Planted = false;
            Soles(walker, walk);
            var centre = _frame.Pose.Position;
            if (Support.Count < 3 || Support.Outside(new Vector2(centre.X, centre.Z)) > 0)
            {
                state.Planted = true;
                Soles(walker, walk);
                return;
            }

            var top = Hip(best);
            var at = new Vector3(target.X, 0, target.Y);
            at.Y = (GroundAt(at, top.Y)?.Y ?? state.Foot.Y) + StrikeHeight;
            float reach = StrikeOut * walker.Reach(walker.Legs[best]), far2 = Vector3.Distance(at, top);
            if (far2 > reach) at = top + (at - top) * (reach / far2);

            (state.From, state.FromYaw, state.Rests, state.Swings, state.Swung, state.Lasts, state.Push) = (state.Foot, state.Yaw, 0, true, 0, StrikeSeconds, 0);
            (walk.Striking, walk.StrikeAt) = (best, at);
        }

        /// <summary>
        /// A kicking foot at <paramref name="progress"/> of its kick: drawn up toward its hip, struck out at its point, and brought back down
        /// where it stood, where it lands at the end; never into the ground nor out of its leg's reach.
        /// </summary>
        void Striking(int i, float progress)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            var hip = Hip(i);
            float reach = walker.Reach(leg);
            var raised = state.From + (hip - state.From) * StrikeDraw + _frame.Up * (StrikeRaise * reach);
            Vector3 at;
            if (progress < StrikeWind) at = Vector3.Lerp(state.From, raised, Smooth(progress / StrikeWind));
            else if (progress < StrikeWind + StrikeBlow) at = Vector3.Lerp(raised, walk.StrikeAt, (progress - StrikeWind) / StrikeBlow);
            else
            {
                float back = Smooth((progress - StrikeWind - StrikeBlow) / (1 - StrikeWind - StrikeBlow));
                at = Vector3.Lerp(walk.StrikeAt, state.From, back) + _frame.Up * (StrikeRaise * reach * MathF.Sin(MathF.PI * back) / 2);
            }

            float far = Vector3.Distance(at, hip);
            if (far > StrikeOut * reach) at = hip + (at - hip) * (StrikeOut * reach / far);
            if (progress < 1 && GroundAt(at, hip.Y) is { } under && under.Y > at.Y) at.Y = under.Y;
            (state.Foot, state.Yaw, state.Normal) = (at, state.FromYaw, _frame.Up);
            if (progress >= 1) Land(i, state.From, state.FromYaw);
        }

        /// <summary>
        /// How much faster than time its steps go: quicker (up to <see cref="MostHurry"/>) while a standing foot is further behind
        /// its place than its step leaves it (<see cref="WalkerDefinition.Behind"/>). Its steps are timed as they start: sped up
        /// under them, it left its standing feet far behind, in the places the next legs' feet step to. Not backing: hurried down a slope, it fell.
        /// </summary>
        float Hurry()
        {
            if (walk.Speed < 1) return 1;

            var way = Way;
            float yaw = _frame.Yaw, over = 0;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                if (!walk.Legs[i].Planted) continue;

                var behind = Flat(Place(i, yaw) - walk.Legs[i].Foot);
                float room = MathF.Max(1, WalkerDefinition.KeepUp * _share * walker.Behind(walker.Legs[i], _rhythm.Run));
                over = MathF.Max(over, (Vector2.Dot(new Vector2(behind.X, behind.Z), way) - room) / (HurryOver * room));
            }

            return 1 + (MostHurry - 1) * Math.Clamp(over, 0, 1);
        }

        /// <summary>
        /// What legs of <paramref name="group"/> pushing off (<paramref name="way"/> 1) or landing (-1) do to the body: up and nose up and
        /// on, or down, nose down, rolled over their side and held back; the more the faster it goes and runs (<see cref="WalkBounce"/>).
        /// </summary>
        void Kick(int group, float way)
        {
            float speed = MathF.Abs(walk.Speed), fastest = MathF.Max(v.Definition.TopSpeed, 1);
            float strength = Math.Clamp(speed / fastest, 0, 1), run = _rhythm.Run, omega = Bounce(_rhythm);
            if (strength <= 0) return;

            float hips = 0, reach = 0;
            int legs = 0;
            for (int i = 0; i < walker.Legs.Count; i++)
                if (walker.Legs[i].Group == group) (hips, reach, legs) = (hips + walker.Legs[i].Hip.X, MathF.Max(reach, walker.Reach(walker.Legs[i])), legs + 1);

            // By the share of its weight the group carries (half: all of it), and its attitude by how far it leans at all: one foot of
            // four stepping nodded and bounced the body as one of two does, four times a cycle.
            strength *= MathF.Min(1, 2f * legs / walker.Legs.Count);
            float spin = walker.Lean;

            var forward = Level(_frame.Forward);
            var along = new Vector3(forward.X, 0, forward.Y) * MathF.Sign(walk.Speed);
            var side = Vector3.Transform(Vector3.UnitX, _frame.Pose.Orientation) with { Y = 0 };
            side = side.LengthSquared() > 1e-8f ? Vector3.Normalize(side) * MathF.Sign(hips) : Vector3.Zero;
            float Share(float walking, float running) => strength * float.Lerp(walking, running, run);

            // No further than gravity brings it back down within a step: quick steps bounce it less. Leaping it goes as a leap has it.
            walk.KickUp += way * (1 - _rhythm.Leaps) * MathF.Min(Share(WalkBounce, RunBounce) * reach, BounceG * VehiclePhysics.Gravity / (omega * omega)) * omega;
            walk.KickSurge += way * Share(WalkSurge, RunSurge) * speed * MathF.Sign(walk.Speed);
            walk.KickSpin -= Vector3.Cross(Vector3.UnitY, along) * (way * Share(WalkNod, RunNod) * omega * spin);
            if (way < 0) walk.KickSpin += Vector3.Cross(Vector3.UnitY, side) * (Share(WalkRoll, RunRoll) * omega * spin);
        }

        /// <summary>
        /// A standing leg stretched past its length (left behind, or the body lifted off it) loses its foot's hold and hangs, while other
        /// feet stand; the last one tears off its footing, and it falls. Returns the group that steps now for it, whatever the time (-1: none): one
        /// left behind by a walker that balances over its feet, or by one that runs from step to step, which takes off as its leg is straight
        /// (speeding up and uphill a stride is over sooner). Waiting for its time, that leg pulled its body down and the other foot stood too long
        /// and ran out as well, at every step.
        /// </summary>
        int Unplant()
        {
            int due = -1;
            bool leaps = _rhythm.Air > 0;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                ref var state = ref walk.Legs[i];
                var leg = walker.Legs[i];
                float far = Vector3.Distance(Hip(i), Ankle(leg, state)) / walker.Reach(leg);
                if (!state.Planted || far <= (leaps ? Straight : Overstretch)) continue;

                bool stand = false, step = false;
                for (int k = 0; k < walk.Legs.Length; k++) (stand, step) = (stand | (k != i && walk.Legs[k].Planted), step | walk.Legs[k].Swings);
                var ahead = Hip(i) - state.Foot;
                bool now = walker.Groups == 2 && (!_stands || leaps && leg.Group == walk.Next) && (stand || leaps && step)
                    && Vector2.Dot(new Vector2(ahead.X, ahead.Z), Way) > 0;
                if (now) due = leg.Group;
                if (far <= Overstretch) continue;

                // One that stands by itself falls by where its weight is, or with no foot on the ground for a while (Tip).
                if (stand || _stands) state.Planted = false;
                else if (!now)
                {
                    // The last one. Left behind by a body that sped up under a step timed for a slower pace, the foot in the air
                    // hurries down to catch it; with none coming, or stretched beyond that (the body cannot go down to it: its
                    // knees bend no further, or it has gone on over an edge), it is torn off its footing and falls.
                    bool caught = false;
                    for (int k = 0; k < walk.Legs.Length && Vector3.Distance(Hip(i), Ankle(leg, state)) <= walker.Reach(leg) * Torn; k++)
                    {
                        ref var other = ref walk.Legs[k];
                        if (!other.Swings) continue;

                        Hasten(ref other, CatchSeconds);
                        caught = true;
                    }

                    if (!caught && !Drops()) Disturb(walk, MissCost, Way, Drain.Torn);
                }
            }

            return due;
        }

        /// <summary>
        /// A foot in the air comes down within <paramref name="seconds"/>, over what is left of its step from where it is in it: its step cut
        /// short instead, it leapt most of the way in one tick.
        /// </summary>
        void Hasten(ref LegState state, float seconds)
        {
            if (state.Lasts - state.Swung <= seconds) return;

            float gone = state.Swung / state.Lasts, lasts = seconds / (1 - gone);
            (state.Swung, state.Lasts) = (gone * lasts, lasts);
        }

        Vector3 Hip(int i) => _frame.World(walker.Legs[i].Hip);

        (Vector3 Way, Vector3 Velocity, float Speed) Onward(float seconds) => WalkerDynamics.Onward(walk, _frame, seconds);

        /// <summary>
        /// Each standing foot's heel lifted as far as its foot is behind its hip past <see cref="PushFrom"/> of half its travel, the more
        /// the faster it goes and runs: it pushes off toward its next step.
        /// </summary>
        void Push()
        {
            var forward = Way;
            float half = MathF.Max(1, walker.Travel(_rhythm.Run) / 2), going = Math.Clamp(MathF.Abs(walk.Speed) / 20, 0, 1);
            float most = going * float.Lerp(WalkPush, RunPush, _rhythm.Run) * MathF.Sign(walk.Speed), turns = PushTurns / Slow(walker);
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                ref var state = ref walk.Legs[i];
                if (!state.Planted) continue;

                Settle(walker, ref state, dt);
                var behind = Hip(i) - state.Foot;
                float u = Vector2.Dot(new Vector2(behind.X, behind.Z), forward) / half;
                // Onto its toes: a foot that points out to its side has none ahead to roll onto.
                float wanted = MathF.Max(0, most * MathF.Max(0, MathF.Cos(walker.Legs[i].Toes)) * Smooth(Math.Clamp((u - PushFrom) / (1 - PushFrom), 0, 1)));
                state.Push += Math.Clamp(wanted - state.Push, -turns * dt, turns * dt);
            }
        }

        /// <summary>
        /// Whether it should step: it is asked to move or turn, it moves, or a foot stands off its place or turned from the body.
        /// </summary>
        bool Wants()
        {
            if (input.Throttle != 0 || input.Steer != 0) return true;
            // Standing, it steps when it can't come to rest over its feet: its capture point (where the pendulum stops) is off them.
            var velocity = _frame.Velocity.Linear with { Y = 0 };
            if (velocity.Length() > StillSpeed)
            {
                var centre = _frame.Pose.Position;
                float tall = MathF.Max(1, centre.Y - walk.Legs.Where(l => l.Planted).Select(l => l.Foot.Y).DefaultIfEmpty(centre.Y).Min());
                var capture = centre + velocity * MathF.Sqrt(tall / VehiclePhysics.Gravity);
                if (Support.Count == 0 || Support.Outside(new Vector2(capture.X, capture.Z)) > 0) return true;
            }

            float yaw = _frame.Yaw;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                var leg = walker.Legs[i];
                var place = Place(i, yaw);
                if (Flat(walk.Legs[i].Foot - place).Length() > OffPlace * walker.Stride(leg)) return true;
                if (MathF.Abs(Turn(walk.Legs[i].Yaw - yaw - leg.Toes)) > OffTurn) return true;
            }

            return false;
        }

        /// <summary>
        /// Where a foot of leg <paramref name="i"/> stands, heading <paramref name="yaw"/>: under its hip, put down behind it on a slope
        /// up ahead and ahead of it on one down (<see cref="HillShift"/>), so that the body stands out over its feet toward the hill. One that
        /// stands by itself has it where its stance puts it (<see cref="WalkerStance.Put"/>).
        /// </summary>
        Vector3 Place(int i, float yaw)
        {
            if (_stands) return Placed(v.Definition, walker, i, walk, _frame.Pose.Position, yaw);

            var place = WalkerDynamics.Place(v.Definition, walker, i, _frame.Pose.Position, yaw);
            var ahead = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
            float rising = Math.Clamp(Vector2.Dot(grade, ahead), -MostHill, MostHill);
            float back = rising * HillShift * walker.HipHeight(walker.Legs[i]);
            return place - new Vector3(ahead.X, 0, ahead.Y) * back;
        }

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

        /// <summary>
        /// A foot that hangs (it lost the ground: stretched past its length, or put down out of its reach) is carried to its place under
        /// the hip as fast as a step carries it, lifted clear of the ground and no lower than the leg reaches, and stands there once the
        /// ground is within its reach.
        /// </summary>
        void Hang(int i)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            var hip = Hip(i);
            var place = Place(i, _frame.Yaw);
            if (_stands)
            {
                // Where it finds a foothold round its place; without one its body comes down toward the ground there (Aims, Lie).
                var forward = new Vector3(MathF.Sin(_frame.Yaw), 0, MathF.Cos(_frame.Yaw));
                state.From = state.Foot;
                if (Foothold(i, place, Vector3.Zero, forward, Vector3.Cross(Vector3.UnitY, forward)) is { } found) place = found;
                if (GroundAt(place, hip.Y) is { } below && hip.Y - below.Y < HangDepth * walker.Reach(leg)) walk.Aims[i] = place with { Y = below.Y };
            }

            var way = Flat(place - state.Foot);
            float fastest = 2 * walker.Stride(leg) / _rhythm.Swing * dt, far = way.Length();
            var at = far > fastest ? state.Foot + way * (fastest / far) : state.Foot + way;
            float lowest = hip.Y - walker.Reach(leg) - leg.Ankle;
            var top = GroundAt(at, hip.Y);
            bool there = far <= fastest;
            at.Y = there || top is not { } under ? lowest : MathF.Max(lowest, under.Y + walker.StepHeight);
            (state.Foot, state.Yaw, state.Normal) = (at, _frame.Yaw + leg.Toes, _frame.Up);
            if (there && top is { } ground && ground.Y >= lowest) Land(i, at with { Y = ground.Y }, _frame.Yaw + leg.Toes);
            // At its place with no ground in its reach: it stands on what it has left.
            else if (there && !Drops()) Trouble(HangCost * dt, Drain.Miss);
        }

        /// <summary>
        /// Puts a foot down at <paramref name="at"/> heading <paramref name="yaw"/> (<see cref="Lay"/>). It stands only where its leg reaches;
        /// else it hangs.
        /// </summary>
        void Land(int i, Vector3 at, float yaw)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            Lay(i, at, yaw);
            state.Push = 0;
            state.Planted = Vector3.Distance(Hip(i), Ankle(leg, state)) <= walker.Reach(leg) * Overstretch;
            walk.Aims[i] = null;
            // Coming down out of its leg's reach (the ground fell away further than its knees let the body down): it steps into
            // nothing and goes over the way it went.
            if (!state.Planted && state.Swings && state.Foot.Y < Hip(i).Y && !Drops()) Trouble(MissCost, Drain.Miss);
            if (state.Planted) Footing(i);
            if (state.Planted && state.Swings) Kick(leg.Group, -1);
        }

        /// <summary>
        /// Lays the sole of leg <paramref name="i"/> on the ground at <paramref name="at"/> heading <paramref name="yaw"/>: on what lies under its
        /// corners and its middle as flat as its ankle tilts (on the highest of them), and finds the points that rest on it, its slope and its type.
        /// </summary>
        void Lay(int i, Vector3 at, float yaw)
        {
            ref var state = ref walk.Legs[i];
            var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
            var half = walker.Legs[i].Sole / 2;
            Span<float> heights = stackalloc float[5];
            Span<Vector2> places = stackalloc Vector2[5];
            bool building = false;
            for (int k = 0; k < 5; k++)
            {
                places[k] = k < 4 ? Corners[k] * half : Vector2.Zero;
                var point = at + Vector3.Transform(new Vector3(places[k].X, 0, places[k].Y), heading);
                var top = GroundAt(point, Over(i, at.Y));
                heights[k] = top?.Y ?? at.Y;
                if (k == 4) building = top is { Building: true };
            }

            // The plane through the five, least squares (the corners lie symmetric round the middle).
            float mean = 0, sx = 0, sz = 0;
            for (int k = 0; k < 5; k++) (mean, sx, sz) = (mean + heights[k] / 5, sx + places[k].X * heights[k], sz + places[k].Y * heights[k]);
            float bx = sx / (4 * half.X * half.X), bz = sz / (4 * half.Y * half.Y);
            float steepness = 1 - Vector3.Normalize(new Vector3(-bx, 1, -bz)).Y;
            float slope = MathF.Sqrt(bx * bx + bz * bz), most = MathF.Tan(walker.AnkleTilt);
            var uphill = Vector3.Transform(new Vector3(bx, 0, bz), heading);
            if (slope > most) (bx, bz) = (bx * most / slope, bz * most / slope);

            float rise = float.MinValue;
            for (int k = 0; k < 5; k++) rise = MathF.Max(rise, heights[k] - (mean + bx * places[k].X + bz * places[k].Y));
            mean += rise;
            byte rests = 0;
            for (int k = 0; k < 5; k++)
                if (heights[k] >= mean + bx * places[k].X + bz * places[k].Y - RestSlack) rests |= (byte)(1 << k);

            var normal = Vector3.Transform(Vector3.Normalize(new Vector3(-bx, 1, -bz)), heading);
            (state.Foot, state.Yaw, state.Normal, state.Rests, state.Slope) = (at with { Y = mean }, yaw, Tilted(state.Normal, normal, AnkleSettles / Slow(walker) * dt), rests, new Vector2(uphill.X, uphill.Z));
            state.Ground = ground.At(state.Foot, building, steepness);
        }

        /// <summary>
        /// The feet that stand go along with its slide (<see cref="WalkState.Slide"/>).
        /// </summary>
        void Slide()
        {
            if (walk.Slide == Vector2.Zero) return;

            for (int i = 0; i < walk.Legs.Length; i++)
            {
                if (!walk.Legs[i].Planted) continue;

                var at = walk.Legs[i].Foot + new Vector3(walk.Slide.X, 0, walk.Slide.Y) * dt;
                Lay(i, at with { Y = GroundAt(at, Over(i, at.Y))?.Y ?? at.Y }, walk.Legs[i].Yaw);
            }
        }

        /// <summary>
        /// What a foot just put down off the ground's plane through the other standing feet (a step up or down, a rock) costs the balance, the
        /// more so the faster it goes.
        /// </summary>
        void Footing(int i)
        {
            if (_stands) return;

            var foot = walk.Legs[i].Foot;
            float off = 0;
            for (int k = 0; k < walk.Legs.Length; k++)
            {
                if (k == i || !walk.Legs[k].Planted) continue;

                var other = walk.Legs[k].Foot;
                off = MathF.Max(off, MathF.Abs(foot.Y - other.Y - Vector2.Dot(grade, new Vector2(foot.X - other.X, foot.Z - other.Z))));
            }

            float rough = off / walker.Reach(walker.Legs[i]) - RoughFree;
            if (rough > 0) Trouble(RoughCost * rough * float.Lerp(0.5f, 1, Going), Drain.Rough);
        }

        /// <summary>
        /// Costs one that balances over its feet <paramref name="amount"/> of its balance for a foot's bad footing (a trip, a step into nothing, a
        /// rough landing, a foot that hangs). One that stands by itself loses it only by where its weight comes to be (<see cref="Tip"/>).
        /// </summary>
        void Trouble(float amount, Drain why)
        {
            if (!_stands) Disturb(walk, amount, Way, why);
        }

        /// <summary>
        /// Whether one that balances over its feet goes on over an edge its step found no ground behind: driven by hand (user), on legs that carry it in a run. They take it on from its next step
        /// (<see cref="Running"/>), as far as they find any. Any other goes over there.
        /// </summary>
        bool Drops()
        {
            if (_stands || !v.Input.ByHand || !walker.Strides || !walk.Legs.Any(l => l.Planted)) return false;

            return (walk.Run ??= new RunState(walk.Legs.Length)).Drops = true;
        }

        TopHit? GroundAt(Vector3 point, float over) => physics.Floor(point.X, point.Z, over, v.Id.Value);

        /// <summary>
        /// From how high the ground under a foot of leg <paramref name="i"/> at <paramref name="height"/> is looked for: from its hip, the leg between
        /// the two has no room under a roof. From just over the foot, the inside of a rock counted as room under its top, and the foot went into it.
        /// </summary>
        float Over(int i, float height) => MathF.Max(height + walker.StepHeight, Hip(i).Y);
    }
}
