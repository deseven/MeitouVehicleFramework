using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Which feet step and when (<see cref="Gait.Step"/>), and what the standing ones do: push off, slide, are let go as their legs run out of length.
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// The speed under which it stands whatever its capture point (units per second), how far off its place under the hip a foot stands before it steps again
    /// (a share of its stride) and how far turned from the body (radians).
    /// </summary>
    const float StillSpeed = 2, OffPlace = 0.5f, OffTurn = 0.15f;
    /// <summary>
    /// How much more than its full length a standing leg stretches before its foot comes off the ground.
    /// </summary>
    const float Overstretch = 1.04f;
    /// <summary>
    /// How far stretched a runner's leg takes off, whatever the time (a share of its full length).
    /// </summary>
    const float Straight = 0.995f;
    /// <summary>
    /// How far stretched a standing leg (a share of its length) steps out of its turn, on a walker of more than two groups.
    /// </summary>
    const float DueStretch = 0.96f;
    /// <summary>
    /// A standing foot pushing off (radians its heel lifts, walking and running fully), and from how far behind its hip (a share of half its
    /// travel; under 0, ahead) it starts.
    /// </summary>
    const float WalkPush = 0.8f, RunPush = 0.6f, PushFrom = -0.1f;
    /// <summary>
    /// What a foot pushing off and one landing do to the body, walking and running fully, the more the faster it goes: how far it bounces
    /// (a share of its leg's length), nods (radians) and rolls over the landing foot (radians), and how much of its speed it surges by.
    /// </summary>
    const float WalkBounce = 0.02f, RunBounce = 0.03f, WalkNod = 0.02f, RunNod = 0.03f, WalkRoll = 0.02f, RunRoll = 0.03f,
        WalkSurge = 0.05f, RunSurge = 0.06f;
    /// <summary>
    /// The most a step bounces the body: as far as it falls back in the step at this share of gravity.
    /// </summary>
    const float BounceG = 0.35f;
    /// <summary>
    /// A catch step: how soon the foot in the air comes down when the last standing leg runs out of length (seconds), and the share
    /// of its length past which that leg is torn off all the same.
    /// </summary>
    const float CatchSeconds = 0.1f, Torn = 1.2f;
    /// <summary>
    /// How much faster its steps go at most for a standing foot left behind, and how far past its room (a share of it) that is reached.
    /// </summary>
    const float MostHurry = 2, HurryOver = 0.3f;
    /// <summary>
    /// The shortest a step is taken to last (seconds).
    /// </summary>
    const float ShortestSwing = 0.05f;

    /// <summary>
    /// The feet's stepping in one physics step: the feet in the air carried on toward where they land, the feet that hang let down, and a
    /// new step started when the last one's time and pause are over and the walker moves, turns or stands askew. Running, the next step
    /// starts before the last one lands.
    /// </summary>
    readonly partial struct Gait(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground,
        in BodyFrame frame, DriveInput input, Vector2 grade, float dt)
    {
        readonly BodyFrame _frame = frame;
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
            float halfway = MathF.Abs(Onward(_rhythm.Swing / 2).Speed), seconds = Rhythm.At(walker, halfway, walk.Asked, _share).Swing;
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

            if (Steps(due, stepping) is not { } group) return highest;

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
            if (due >= 0)
                for (int i = 0; i < walk.Legs.Length; i++)
                    if (walk.Legs[i].Swings && walker.Legs[i].Group != group) Hasten(ref walk.Legs[i], MathF.Max(CatchSeconds, _rhythm.Air));

            (walk.Swinging, walk.Phase, walk.Next) = (group, 0, (group + 1) % walker.Groups);
            Kick(group, 1);
            return highest;
        }

        /// <summary>
        /// The group whose feet step now (null: none): the one <paramref name="due"/> (a leg of it ran out of length; -1: none), else the next in turn
        /// once the last step's time and pause are over (none is still <paramref name="stepping"/>, but running) and there is a need to (<see cref="Wants"/>).
        /// </summary>
        int? Steps(int due, bool stepping)
        {
            // On more than two groups a foot left so far behind that its leg is nearly straight steps out of its turn at once: waiting for it, it held the body down as it went on (speeding up, its turn comes too late).
            if (walker.Groups > 2)
            {
                float most = DueStretch;
                for (int i = 0; i < walk.Legs.Length; i++)
                {
                    if (!walk.Legs[i].Planted) continue;

                    float stretch = Vector3.Distance(Hip(i), Ankle(walker.Legs[i], walk.Legs[i])) / walker.Reach(walker.Legs[i]);
                    if (stretch > most) (most, due) = (stretch, walker.Legs[i].Group);
                }

                if (!OthersHold(due)) due = -1;
            }

            if (due < 0 && (walk.Phase < _rhythm.Step || stepping && _rhythm.Pause >= 0 || !Wants())) return null;

            int group = due >= 0 ? due : walk.Next;
            // Never all feet up but running: a group steps only while another one stands, or steps itself.
            bool others = false, busy = false;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                var state = walk.Legs[i];
                if (walker.Legs[i].Group != group) others |= state.Planted || state.Swings;
                else busy |= state.Swings;
            }

            // Stepping in turn however few stood (a step out of its turn just before), one on more than two groups was left on one foot.
            return !others || busy || walker.Groups > 2 && !OthersHold(group) ? null : group;
        }

        /// <summary>
        /// Whether two feet beside those of <paramref name="group"/> stand: what one on more than two groups keeps down for any step.
        /// </summary>
        bool OthersHold(int group)
        {
            int stand = 0;
            for (int i = 0; i < walk.Legs.Length; i++)
                if (walk.Legs[i].Planted && walker.Legs[i].Group != group) stand++;
            return stand >= 2;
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

        Vector3 Hip(int i) => _frame.World(walker.Legs[i].Hip);

        (Vector3 Way, Vector3 Velocity, float Speed) Onward(float seconds) => WalkerDynamics.Onward(walk, _frame, seconds);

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

        TopHit? GroundAt(Vector3 point, float over) => physics.Floor(point.X, point.Z, over, v.Id.Value);

        /// <summary>
        /// From how high the ground under a foot of leg <paramref name="i"/> at <paramref name="height"/> is looked for: from its hip, the leg between
        /// the two has no room under a roof. From just over the foot, the inside of a rock counted as room under its top, and the foot went into it.
        /// </summary>
        float Over(int i, float height) => MathF.Max(height + walker.StepHeight, Hip(i).Y);
    }
}
