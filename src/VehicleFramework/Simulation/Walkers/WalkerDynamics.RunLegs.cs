using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a running walker's legs do: when each foot meets the ground, its heel as it stands, its way through the air and how it comes down.
/// </summary>
internal static partial class WalkerDynamics
{
    partial struct Run
    {
        /// <summary>
        /// The share of its hips' width its feet keep between them running fully.
        /// </summary>
        const float Track = 0.7f;
        /// <summary>
        /// The shortest a foot is in the air, and the quickest it comes down when the ground comes sooner (seconds).
        /// </summary>
        const float LeastSwing = 0.2f, Quickest = 0.24f;
        /// <summary>
        /// The fastest a joint turns (radians per second), how fast that changes (each second), how fast an ankle turns in the air and a standing foot's heel comes up (radians per second).
        /// </summary>
        public const float MostTurning = 16;
        /// <summary>
        /// How high over what lies in its way the ends of a sole pass (units): coming up and down, and on the way.
        /// </summary>
        const float Clears = 2.5f, ClearsMidway = 5.5f;
        /// <summary>
        /// How fast a foot comes down as it lands (units per second) and how much of the body's speed it goes back against by then (a share).
        /// </summary>
        const float ComesDown = 28, Matches = 0.95f;
        const float MostChange = 160, AnkleTurns = 7, HeelTurns = 8;
        /// <summary>
        /// The highest a thigh is lifted whose knee bends forward (degrees: past level, a foot thrown up higher than its hip had its knee turned over), and how far a knee bends at least and
        /// at most (the same).
        /// </summary>
        const float HighestThigh = 95, LeastBend = 6, MostBend = 132;

        /// <summary>
        /// When each foot that comes down next has ground in reach, after what is left of this stand and the moment in the air, or as it falls; and the clock of the step, which runs on faster or
        /// slower to be over as the first of them lands, never jumping.
        /// </summary>
        void Time()
        {
            _lands = RunGait.Never * _slow;
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                if (walk.Legs[i].Planted) continue;

                ref var mine = ref _run.Legs[i];
                bool late = mine.Due;
                if (Group(i) == _run.Beat && !late && !_run.Falls) continue;

                var leg = walker.Legs[i];
                var hip = _frame.World(leg.Hip);
                float after = After(i), quickest = (1 - mine.Gone) * (Quickest * _slow);
                mine.Meets = late && !_air ? Meets(leg, hip, _grade * _speed, 0, MathF.Max(0, after - _run.Stood))
                    : _air ? Meets(leg, hip, _lift, G, MathF.Max(quickest, _gait.Fly - _run.Aloft + after))
                    : _leaves + Meets(leg, hip + _along * (_speed * _leaves) + Vector3.UnitY * _higher, _thrown, G, MathF.Max(quickest - _leaves, _gait.Fly - _past + after));
                if (!late || _air) _lands = MathF.Min(_lands, mine.Meets - after);
            }

            _lands = MathF.Max(_lands, 0);
            _fell = _run.Falls;
            _run.Falls = _air && (_fell || _lands + _run.Aloft > _gait.Fly * 1.6f + 0.2f * _slow);
            _run.Pace = _lands > 0.03f * _slow && _run.Phase < 1 ? _run.Pace + ((1 - _run.Phase) / _lands - _run.Pace) * Toward(25) : _run.Pace * Left(5);
            _run.Phase = MathF.Min(1.4f, _run.Phase + _run.Pace * dt);
        }

        /// <summary>
        /// In how many seconds (at least <paramref name="least"/>; <see cref="RunGait.Never"/>: not soon) a foot has ground in reach whose hip goes on from <paramref name="hip"/>, rising by
        /// <paramref name="rate"/> and falling with <paramref name="falls"/>: well ahead of it, or nearer where the ground falls away.
        /// </summary>
        readonly float Meets(LegDefinition leg, Vector3 hip, float rate, float falls, float least)
        {
            float near = hip.Y + 0.2f * _gait.Line, far = 0.985f * _reach, never = RunGait.Never * _slow;
            hip += s_offSeam;
            for (float t = least; t < (falls > 0 ? never : least + 0.5f * _slow); t += (t < 0.3f * _slow ? 0.01f : 0.04f) * _slow)
            {
                if (falls > 0 && rate - falls * t > _grade * _speed + 3 * _slow) continue;

                float y = hip.Y + rate * t - falls * t * t / 2 - leg.Ankle;
                for (int j = 0; j < 3; j++)
                {
                    float on = _gait.Ahead * (1 - 0.45f * j);
                    var at = hip + _along * (_speed * t + on);
                    if (physics.Floor(at.X, at.Z, near, Self) is { } top && y - top.Y <= MathF.Sqrt(far * far - on * on)) return t;
                }
            }

            return never;
        }

        /// <summary>
        /// Where the hip of <paramref name="leg"/> is after this step.
        /// </summary>
        readonly Vector3 Hip(LegDefinition leg)
        {
            var hip = _frame.World(leg.Hip);
            return hip + (_linear + Vector3.Cross(walk.Rocking, hip - _middle)) * dt;
        }

        /// <summary>
        /// A standing foot: its heel comes up as its hip goes on over it.
        /// </summary>
        readonly void Stand(int i)
        {
            ref var state = ref walk.Legs[i];
            ref var mine = ref _run.Legs[i];
            var leg = walker.Legs[i];
            var hip = Hip(leg);
            state.Foot += _slides * dt;
            var off = hip - Drawn(leg, state with { Push = 0 });
            float on = Vector3.Dot(off, _along), most = Highest(state), least = 0;
            if (on > 0)
            {
                // As high as its leg will need it where it leaves, uphill more: spread over all of its push, or it whipped up at the end.
                float needed = Pushes(leg, _gait.Behind, off.Y + _grade * MathF.Max(0, _gait.Behind - on), 0, most, out _);
                least = MathF.Min(MathF.Max(RunGait.Heel(_gait.Behind / _reach), needed) * RunGait.Raised(on / _gait.Behind, _four ? 0 : RunGait.FlatShare), most);
            }

            float turns = HeelTurns / _slow;
            state.Push += Math.Clamp(Pushes(leg, on, off.Y, least, most, out _) - state.Push, -turns * dt, turns * dt);
            Settle(walker, ref state, dt);
            var (turn, side) = LegJoints.Of(leg, state, hip, _along, _across);
            mine.Turning = Slowed((turn - mine.Turn) / dt);
            (mine.Turn, mine.Side) = (turn, new Vector2(side, Math.Clamp((side - mine.Side.X) / dt, -40 * _slow, 40 * _slow)));
            state.Bend = Vector3.Transform(LegJoints.Knee(leg, turn), _heading);
        }

        /// <summary>
        /// The most a foot's heel is lifted off the ground it stands on (radians): on its way down a hill its toes point down already.
        /// </summary>
        readonly float Highest(in LegState state) => MathF.Max(0.3f, RunGait.MostHeel - MathF.Max(0, MathF.Atan2(Vector3.Dot(state.Normal, _along), state.Normal.Y)));

        /// <summary>
        /// How far its heel is lifted with its hip <paramref name="ahead"/> of its flat foot's ankle and <paramref name="over"/> over it: <paramref name="least"/>, or as much as its leg needs to
        /// reach, up to <paramref name="most"/>. <paramref name="tooFar"/>: it doesn't reach even so.
        /// </summary>
        readonly float Pushes(LegDefinition leg, float ahead, float over, float least, float most, out bool tooFar)
        {
            float Far(float push)
            {
                var (z, y) = LegJoints.OnToes(leg, push);
                return MathF.Sqrt((ahead - z) * (ahead - z) + (over - y) * (over - y));
            }

            tooFar = false;
            float wanted = MathF.Max(RunGait.Stretch(_speed / _slow), 0.9f) * _reach;
            if (ahead <= 0)
            {
                tooFar = MathF.Sqrt(ahead * ahead + over * over) > 1.03f * _reach;
                return 0;
            }

            if (Far(least) <= wanted) return least;
            if (Far(most) > wanted)
            {
                tooFar = Far(most) > _reach;
                return most;
            }

            float low = least, high = most;
            for (int pass = 0; pass < 8; pass++)
            {
                float mid = (low + high) / 2;
                if (Far(mid) > wanted) low = mid;
                else high = mid;
            }

            return high;
        }

        readonly Vector4 Slowed(Vector4 turning) => Vector4.Clamp(turning, new Vector4(-MostTurning / _slow), new Vector4(MostTurning / _slow));

        /// <summary>
        /// A foot in the air: turned on by its leg toward where it comes down, off the ground on its way there, and down on it at last.
        /// </summary>
        void Swing(int i)
        {
            ref var state = ref walk.Legs[i];
            ref var mine = ref _run.Legs[i];
            var leg = walker.Legs[i];
            var hip = Hip(leg);
            if (state.Blocked) Trip(i);
            bool late = mine.Due, next = Group(i) != _carries || late || _run.Falls;
            float swing = MathF.Max(_gait.Swing, LeastSwing * _slow), left = MathF.Max(next ? mine.Meets : _lands + _gait.Step + After(i), 0);
            if (next && (mine.Meets > 2.9f * _slow || _run.Falls && left > (1 - mine.Gone) * swing + 0.02f * _slow))
            {
                // With no ground in reach its leg stops as it is, until there is some.
                mine.Turning *= Left(9);
                mine.Turn += mine.Turning * dt;
                mine.Side.Y *= Left(9);
                mine.Side.X += mine.Side.Y * dt;
            }
            else TurnOn(i, hip, next, swing, left);

            // Its knee neither straightens nor folds all the way.
            float way = leg.Knee == KneeBend.Backward ? -1 : 1, bend = (mine.Turn.X - mine.Turn.Y) * way, bends = Math.Clamp(bend, LeastBend * Degree, MostBend * Degree);
            if (bends != bend) (mine.Turn.X, mine.Turn.Y) = (mine.Turn.X + way * (bends - bend) / 2, mine.Turn.Y - way * (bends - bend) / 2);

            var ankle = LegJoints.Ankle(leg, mine.Turn) with { X = mine.Side.X };
            var (toes, up) = LegJoints.Sole(mine.Turn, _along, _across);
            var foot = hip + Vector3.Transform(ankle, _heading);
            // Never into the ground.
            float deep = 0;
            foreach (float end in (ReadOnlySpan<float>)[leg.SoleAhead - leg.Sole.Y / 2, leg.SoleAhead + leg.Sole.Y / 2])
            {
                var p = foot - up * leg.Ankle + toes * end;
                if (physics.Floor(p.X, p.Z, hip.Y, Self) is { } top && top.Y < hip.Y - 0.15f * _reach) deep = MathF.Max(deep, top.Y - p.Y);
            }

            if (deep > 0)
            {
                ankle.Y = MathF.Min(ankle.Y + deep, MathF.Max(ankle.Y, -0.41f * _reach));
                foot = hip + Vector3.Transform(ankle, _heading);
                var raised = LegJoints.To(leg, ankle);
                (mine.Turn.X, mine.Turn.Y) = (raised.X, raised.Y);
            }

            mine.Turning = Slowed(mine.Turning);
            state.Bend = Vector3.Transform(LegJoints.Knee(leg, mine.Turn), _heading);
            var at = foot - up * leg.Ankle + toes * leg.SoleAhead;
            if (next && mine.Gone > 0.5f && (late || (_flying ? _run.Falls || _lift < _grade * _speed + 3 * _slow : _x > 0.5f * _gait.Behind))
                // Its heel's or its toes' end touches first on a slope steeper than its ankle tilts, over what is looked at under it.
                && Bearing(physics, Self, leg, at, _along, _across, hip.Y - 0.2f * _reach, at.Y - 1.2f * _size - (deep > 0 ? 0.15f * leg.Sole.Y : 0), walker.AnkleTilt, _size) is { } bed
                && (at.Y <= bed.Y + 0.1f * _size || mine.Gone >= 0.999f && (deep > 0 || at.Y <= bed.Y + 1 * _size)))
            {
                Land(i, hip, at with { Y = bed.Y }, up, bed.Slope.Length() > MathF.Tan(walker.AnkleTilt) ? bed.Slope : new Vector2(-bed.Up.X, -bed.Up.Z) / bed.Up.Y);
                return;
            }

            (state.Foot, state.Yaw, state.Normal, state.Swings, state.Lasts, state.Swung) = (at, _yaw + leg.Toes, up, true, swing, mine.Gone * swing);
        }

        /// <summary>
        /// Another vehicle stood in the way of foot <paramref name="i"/> and did not give: the foot is stopped there, and one on two legs trips over it. From there it goes on to its foothold,
        /// over what stopped it if it can.
        /// </summary>
        readonly void Trip(int i)
        {
            var leg = walker.Legs[i];
            ref var mine = ref _run.Legs[i];
            walk.Legs[i].Blocked = false;
            if (!_four) Disturb(walk, TripCost * float.Lerp(TripStanding, 1, MathF.Min(1, _speed / MathF.Max(v.Definition.TopSpeed, 1))), _forward, Drain.Trip);
            var ankle = LegJoints.Ankle(leg, mine.Turn);
            const float Moment = 0.004f;
            mine.Turning = Slowed(new Vector4((LegJoints.To(leg, ankle - Vector3.UnitZ * (_speed * Moment)) - LegJoints.To(leg, ankle)) / Moment, 0, 0));
        }

        /// <summary>
        /// Turns the joints of leg <paramref name="i"/> on for this step, its foot <paramref name="left"/> seconds from the ground: along the way to where it comes down, as fast as they change
        /// their turning.
        /// </summary>
        readonly void TurnOn(int i, Vector3 hip, bool next, float swing, float left)
        {
            ref var mine = ref _run.Legs[i];
            var leg = walker.Legs[i];
            mine.Gone = MathF.Min(1, mine.Gone + dt * (1 - mine.Gone) / MathF.Max(left, dt));
            // Where its hip will be by then, and its foot from there: ahead of it, on what ground there is.
            float higher = _flying ? _lift * left - G * left * left / 2 : left > _leaves ? _higher + _thrown * (left - _leaves) - G * (left - _leaves) * (left - _leaves) / 2 : _higher;
            if (mine.Due && !_flying) higher = _grade * _speed * left;
            float inward = leg.Hip.X * (float.Lerp(1, Track, _gait.Run) - 1), reaches = _gait.Ahead;
            // Coming down hard on all its legs, one foot well ahead and one under it: they leave the ground one after the other.
            if (_run.Falls) reaches = Group(i) == _carries ? 0.05f * _reach : _gait.Ahead * 1.2f;
            var aim = new Vector3(inward, -_gait.Line, reaches);
            var bed = Vector3.UnitY;
            bool seen = true, first = mine.Aim == Vector3.Zero;
            if (next && mine.Gone > 0.25f)
            {
                var then = hip + (_along * _speed + _slides) * left + Vector3.UnitY * higher;
                seen = Tread(leg, then, inward, reaches, out var found, out bed);
                if (seen) aim = Vector3.Transform(found - then, Quaternion.Conjugate(_heading));
            }

            // Its aim goes to a new foothold with the foot, not at once.
            float quick = Toward(mine.Gone > 0.8f ? 30 : 14);
            if (first) (mine.Aim, mine.Bed) = (aim, bed);
            else if (seen) (mine.Aim, mine.Bed) = (Vector3.Lerp(mine.Aim, aim, quick), Vector3.Normalize(Vector3.Lerp(mine.Bed, bed, quick)));
            (aim, bed) = (mine.Aim, mine.Bed);

            // How it lies as it lands, and how it moves then: with the ground, and down.
            var ends = new Vector4(LegJoints.To(leg, aim), MathF.Atan2(Vector3.Dot(bed, _along), bed.Y), MathF.Atan2(Vector3.Dot(bed, _across), bed.Y));
            var near = aim * MathF.Min(1, 0.955f * _reach / aim.Length());
            const float Moment = 0.004f;
            var before = new Vector3(0, -ComesDown * _slow * Weight, -Matches * _speed) * Moment;
            var ending = new Vector4(Vector2.Clamp((LegJoints.To(leg, near) - LegJoints.To(leg, near - before)) / Moment, new Vector2(-12 / _slow), new Vector2(12 / _slow)), 0, 0);
            left = MathF.Max(left, 0.02f * _slow);

            var way = new FootWay(leg, _gait, _speed, swing, mine.Gone, left, mine.Turn, mine.Turning, aim, ends, ending, 0);
            float over = MathF.Min(Over(leg, mine, way, hip, left, next ? higher / left : _grade * _speed), 0.5f * _reach);
            // On two legs it leaves the ground on that way already, or it was dragged over what rises ahead. On four that cost more hard landings than it was worth.
            mine.Over += (over - mine.Over) * (first && !_four ? 1 : Toward(over > mine.Over ? 22 : 8));
            way = new FootWay(leg, _gait, _speed, swing, mine.Gone, left, mine.Turn, mine.Turning, aim, ends, ending, mine.Over);
            var (turn, turning) = way.At(dt);
            // Its foot is light: only its thigh and its shin take their time.
            float most = MostChange / _size;
            var limits = new Vector4(most, most, most, 3 * most);
            var change = Vector4.Clamp((turning - mine.Turning) / dt, -limits, limits);
            mine.Turn += mine.Turning * dt + ((turning - mine.Turning) / dt == change ? turn - mine.Turn - mine.Turning * dt : change * (dt * dt / 2));
            mine.Turning += change * dt;
            mine.Turning.Z = Math.Clamp(mine.Turning.Z, -AnkleTurns / _slow, AnkleTurns / _slow);
            if (leg.Knee != KneeBend.Backward)
            {
                float room = HighestThigh * Degree - mine.Turn.X;
                if (room < 0) mine.Turn.X += room;
                mine.Turning.X = MathF.Min(mine.Turning.X, MathF.Sqrt(3 * most * MathF.Max(room, 0)));
            }

            float pulls = Math.Clamp((6 * (aim.X - mine.Side.X) / left - 4 * mine.Side.Y) / left, -600, 600);
            mine.Side = new Vector2(mine.Side.X + mine.Side.Y * dt + pulls * dt * dt / 2, mine.Side.Y + pulls * dt);
        }

        /// <summary>
        /// How much higher than <paramref name="way"/> has it a foot has to go for both ends of its sole to pass over what lies there (units), its hip rising by <paramref name="rate"/>.
        /// </summary>
        readonly float Over(LegDefinition leg, in RunLeg mine, in FootWay way, Vector3 hip, float left, float rate)
        {
            float needs = 0;
            foreach (float later in (ReadOnlySpan<float>)[0.08f, 0.17f, 0.27f, 0.38f, 0.5f, 0.62f, 0.74f, 0.86f])
            {
                if (later < mine.Gone + 0.03f) continue;

                // How much of its lift it has there.
                float t = left * (later - mine.Gone) / (1 - mine.Gone), up = later < 0.27f ? later / 0.27f : later < 0.5f ? 1 : later < 0.8f ? 1 - (later - 0.5f) * 1.5f : (1 - later) * 2.75f;
                var turn = way.At(t).Turn;
                var ankle = hip + _along * (_speed * t) + Vector3.UnitY * (rate * t) + Vector3.Transform(LegJoints.Ankle(leg, turn) with { X = mine.Side.X }, _heading);
                var (toes, normal) = LegJoints.Sole(turn, _along, _across);
                float clears = MathF.Max(Clears * _size * MathF.Min(1, 4 * up), ClearsMidway * _size * MathF.Min(1, up * up * 1.5f));
                foreach (float end in (ReadOnlySpan<float>)[leg.SoleAhead - leg.Sole.Y / 2, leg.SoleAhead + leg.Sole.Y / 2])
                {
                    var p = ankle - normal * leg.Ankle + toes * end;
                    if (physics.Floor(p.X, p.Z, hip.Y, Self) is { } top && top.Y < hip.Y - 0.15f * _reach) needs = MathF.Max(needs, (top.Y + clears - p.Y) / MathF.Max(up, 0.2f));
                }
            }

            return needs;
        }

        /// <summary>
        /// Where a foot comes down with its hip at <paramref name="hip"/>, <paramref name="ahead"/> of it or, with no ground in reach there, less far: the last step before an edge is still made, on
        /// as much of the foot as finds room (user).
        /// </summary>
        readonly bool Tread(LegDefinition leg, Vector3 hip, float inward, float ahead, out Vector3 ankle, out Vector3 up)
        {
            // On a leg that still bends a little where it can; stretched out it lands stiff.
            for (int pass = 0; pass < 2; pass++)
            {
                float far = (pass == 0 ? 0.962f : 0.985f) * _reach;
                for (float less = 0; less <= (pass == 0 ? 0.5f * ahead : ahead + 0.3f * _reach); less += 2.5f * _size)
                {
                    float on = ahead - less;
                    var place = hip + _along * (on + leg.SoleAhead) + _across * inward;
                    float low = hip.Y - MathF.Sqrt(far * far - on * on) - leg.Ankle;
                    if (Bearing(physics, Self, leg, place, _along, _across, hip.Y - 0.3f * _reach, low, walker.AnkleTilt, _size) is not { } bed) continue;

                    up = bed.Up;
                    ankle = place with { Y = bed.Y } + up * leg.Ankle - Vector3.Normalize(_along - up * Vector3.Dot(_along, up)) * leg.SoleAhead;
                    return true;
                }
            }

            (ankle, up) = (default, Vector3.UnitY);
            return false;
        }

        /// <summary>
        /// The foot of leg <paramref name="i"/> comes down at <paramref name="at"/> on ground of <paramref name="slope"/>, its sole's own up <paramref name="up"/>: it stands, and if it is the
        /// first of its group, that carries the body from now on.
        /// </summary>
        void Land(int i, Vector3 hip, Vector3 at, Vector3 up, Vector2 slope)
        {
            ref var state = ref walk.Legs[i];
            ref var mine = ref _run.Legs[i];
            var leg = walker.Legs[i];
            bool late = mine.Due;
            (state.Foot, state.Yaw, state.Normal, state.Planted, state.Swings, state.Rests, state.Push, state.Slope) = (at, _yaw + leg.Toes, up, true, false, AllRests, 0, slope);
            Settle(walker, ref state, dt);
            state.Ground = ground.At(at, physics.Floor(at.X, at.Z, hip.Y, Self) is { Building: true }, 1 - 1 / MathF.Sqrt(1 + slope.LengthSquared()));
            (mine.Turn, mine.Side.X) = LegJoints.Of(leg, state, hip, _along, _across);
            (mine.Due, mine.Over, mine.Gone) = (false, 0, 1);
            if (!_air && (late || Group(i) == _run.Beat)) return;

            bool hard = _run.Falls;
            _run.Beat = Group(i);
            for (int k = 0; k < walk.Legs.Length; k++)
            {
                bool carries = Group(k) == _run.Beat;
                ref var other = ref _run.Legs[k];
                // One that found no ground in its turn starts anew. After a fall they all come down to carry it.
                if (!carries && !hard && other.Due && !walk.Legs[k].Planted) (other.Gone, other.Aim) = (0, Vector3.Zero);
                other.Due = (carries || hard) && !walk.Legs[k].Planted;
            }

            (_air, _anew, _run.Phase, _run.Pace, _run.Caught, _run.Stood) = (false, true, 0, 1 / _gait.Step, hard, 0);
            var on = at - Vector3.UnitY * (_tilting * Beside(at));
            float far = _run.Foothold is { } last ? Vector3.Dot(on - last, _along) : 0;
            _run.Rise = far > 5 * _size ? Math.Clamp((on.Y - _run.Foothold!.Value.Y) / far, -1, 1) : _grade;
            _run.Foothold = on;
            walk.KickSpin += Vector3.Cross(Vector3.UnitY, _along) * (Jolt / _slow * Weight + MathF.Max(0, -(_lift - _grade * _speed)) * (JoltHard / _size));
        }
    }
}
