using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What a running walker's body does on the legs that carry it: the line of its footholds ahead, its rise and fall, its sway and its attitude.
/// </summary>
internal static partial class WalkerDynamics
{
    partial struct Run
    {
        /// <summary>
        /// How fast its body follows the line of its footholds (radians per second), and how it is let down before a drop: its hips no lower than this (a share of its leg).
        /// </summary>
        const float Follows = 5.5f, Ducks = 0.5f;
        /// <summary>
        /// How far it sinks into a leg that takes its weight and is heaved up again: a share of the most that leaves its foot on the ground (over 1: it is pushed off harder), at most so many
        /// units, and how much sooner than halfway through the stand it is lowest (user: a heavy machine heaving itself off the ground).
        /// </summary>
        const float Bounces = 1.6f, MostSinks = 1.7f, Early = 0.3f;
        /// <summary>
        /// The hardest it is pushed by the legs of two and of four (g), and how far a hard landing may fold them (a share of their length).
        /// </summary>
        const float PushTwo = 3.1f, PushFour = 5.1f, Deepest = 0.42f;
        /// <summary>
        /// How far it nods as a leg takes its weight and rolls over the leg that carries it (degrees; on four legs a share of that), when in the step it is rolled the most (of the step; two
        /// legs, four), how far it sways over that leg (units), leans into the run (degrees) and is jolted by a foot coming down (radians per second; and by how hard it does, per unit per second).
        /// </summary>
        const float Nods = 3.2f, NodsFour = 0.5f, Rolls = 5, RollsFour = 1.1f, RolledAt = 0.5f, RolledAtFour = 0.28f, Sways = 1.6f, Leans = 4, Jolt = 0.24f, JoltHard = 0.004f;
        /// <summary>
        /// How much of the slope it lies along (ahead and across; on legs fore and aft, on two), and how much of its leaning is left on legs fore and aft: it lies level between them.
        /// </summary>
        const float LiesAhead = 1, LiesAheadTwo = 0.6f, LiesAcross = 0.8f, LiesAcrossTwo = 0.5f, LeansFour = 0.25f;
        /// <summary>
        /// How hard its attitude springs back (radians per second; falling, a share of that), its damping (a share of critical), and the fastest its nod and its roll turn it (radians per second).
        /// </summary>
        const float Springs = 9, SpringsFalling = 0.3f, Damping = 0.7f, MostRocks = 2.5f;
        /// <summary>
        /// The footholds it looks ahead, how many times it looks between two of them for an edge, and how far apart its foresight looks (seconds).
        /// </summary>
        const int Footholds = 3, Between = 5;
        const float Look = 0.05f;
        /// <summary>
        /// Off the seam between two tiles, where a ray finds nothing.
        /// </summary>
        static readonly Vector3 s_offSeam = new(0.37f, 0, 0.23f);

        /// <summary>
        /// How the ground goes on by its next footholds, and the slope of that.
        /// </summary>
        void Foresee()
        {
            _step = MathF.Max(_speed * _gait.Step, 0.3f * _reach);
            if (_air) return;

            LookAhead();
            _run.Grade += (Math.Clamp((Rises(0.4f * _step) - Rises(-0.4f * _step)) / (0.8f * _step), -1, 1) - _run.Grade) * Toward(8);
        }

        /// <summary>
        /// How much higher than the feet it stands on its next footholds are, in the middle under it. A foot whose ground breaks off under its way counts no more, and from the place on where none
        /// has any, the ground goes on level: off an edge it goes as it came.
        /// </summary>
        void LookAhead()
        {
            int n = walk.Legs.Length, many = 0;
            Span<float> fore = stackalloc float[n]; // how far each hip is before the middle
            Span<Vector3> hips = stackalloc Vector3[n];
            Span<bool> gone = stackalloc bool[n];
            gone.Clear();
            float here = 0;
            for (int i = 0; i < n; i++)
            {
                hips[i] = _frame.World(walker.Legs[i].Hip);
                fore[i] = Vector3.Dot(hips[i] - _middle, _along);
                if (Group(i) == _run.Beat && walk.Legs[i].Planted) (here, many) = (here + Under(walk.Legs[i].Foot, fore[i]), many + 1);
            }

            here /= many;
            float last = 0, slope = _run.Rise;
            _rises = Vector4.Zero;
            for (int k = 1; k <= Footholds; k++)
            {
                float on = last + MathF.Min(0, slope) * _step, sum = 0;
                many = 0;
                for (int i = 0; i < n; i++)
                {
                    if (Group(i) != (_run.Beat + k) % 2 || gone[i]) continue;

                    float rise = Ahead(hips[i], fore[i], k * _step - _x) - here, before = last;
                    // An edge deeper than a leg drops at once, a slope as steep over the whole step.
                    gone[i] = !(rise > on - 1.1f * _step - 0.5f * _reach);
                    for (int j = 1; j <= Between && !gone[i] && rise < last - 0.9f * _reach; j++)
                    {
                        float there = j == Between ? rise : Ahead(hips[i], fore[i], (k - 1 + j / (float)Between) * _step - _x) - here;
                        gone[i] = !(there > before - 0.9f * _reach);
                        before = there;
                    }

                    if (!gone[i]) (sum, many) = (sum + rise, many + 1);
                }

                if (many == 0)
                {
                    for (; k <= Footholds; k++) _rises[k] = last;
                    return;
                }

                // Let down before a drop no more than its legs give.
                float next = Math.Clamp(sum / many, on - 0.45f * _reach, last + _step);
                slope = (next - last) / _step;
                _rises[k] = last = next;
            }
        }

        /// <summary>
        /// The height of ground <paramref name="at"/> as it is in the middle under the body, whose hips there are <paramref name="fore"/> before that, on the slope it runs on.
        /// </summary>
        readonly float Under(Vector3 at, float fore) => at.Y - _run.Grade * fore - _tilting * Beside(at);

        /// <summary>
        /// The same of the ground under a hip that has gone <paramref name="far"/> on (NaN: none).
        /// </summary>
        readonly float Ahead(Vector3 hip, float fore, float far)
        {
            var at = hip + _along * far + s_offSeam;
            return physics.Floor(at.X, at.Z, hip.Y, Self) is { } top ? Under(at with { Y = top.Y }, fore) : float.NaN;
        }

        /// <summary>
        /// How high the line through its footholds is over the one it stands on <paramref name="far"/> ahead of its hips.
        /// </summary>
        readonly float Rises(float far)
        {
            float at = (far + _x) / _step;
            if (at < 0) return at * _step * _run.Rise;

            int k = Math.Min((int)at, Footholds - 1);
            return _rises[k] + (_rises[k + 1] - _rises[k]) * (at - k);
        }

        /// <summary>
        /// That line as its hips follow it, <paramref name="later"/> seconds from now: smoothed over what comes, so that it rises before a step up and is let down before a crest, and isn't
        /// thrown off it.
        /// </summary>
        readonly float Smoothed(float later)
        {
            float sum = 0, weight = 0, a = Follows / _slow / MathF.Sqrt(2);
            for (int j = 0; j < 14; j++)
            {
                float t = (j + 0.5f) * 0.08f * _slow, w = MathF.Exp(-a * t) * MathF.Sin(a * t);
                (sum, weight) = (sum + w * Rises(_speed * (later + t)), weight + w);
            }

            return sum / weight;
        }

        /// <summary>
        /// What its legs do to its rise, and where that has its hips as the feet that carry it leave. False: they fold under it, it falls.
        /// </summary>
        bool Carry()
        {
            _pull = -G;
            if (_air) return true;

            float omega = Follows / _slow, a = omega / MathF.Sqrt(2), ahead = Smoothed(0), strongest = _four ? PushFour : PushTwo;
            float gone = Math.Clamp((_x + _gait.Ahead) / MathF.Max(_speed * _gait.Carry, 1), 0, 1);
            _leaves = MathF.Max(0, (_speed * _gait.Carry - _gait.Ahead - _x) / _speed);
            // It gives under its weight as a foot comes down and is pushed up again to the next step, off the ground for as long as that takes.
            var (gives, giving, pushed) = Gives(gone);
            // Before a crest no lower than its legs still work from.
            float wants = _gait.Line + MathF.Max(ahead, Ducks * _reach - _gait.Line), off = _h - gives - wants, slow = _lift - giving;
            _pull = pushed - omega * omega * off - MathF.Sqrt(2) * omega * slow;
            // Up no faster than its weight stops by the time it is there: pushed up out of a crouch it hopped.
            float rising = MathF.Max(0, (ahead - Rises(0)) * a), most = giving + rising + MathF.Sqrt(1.2f * G * MathF.Max(0, _gait.Line + Rises(0) + gives - _h)) + 2 * _slow;
            if (_lift + _pull * dt > most) _pull = MathF.Min(_pull, (most - _lift) / dt);
            // Whatever comes, it is stopped before its legs are folded: a hard fall from the first moment, over all they have. Against the slope it runs on: down a hill the ground falls away with
            // it, up one it comes to meet it.
            float least = Deepest * _reach, sinks = _lift - _grade * _speed, over = _h - _grade * _x, needs = sinks < 0 ? sinks * sinks / (2 * MathF.Max(over - least, 0.5f * _size)) : 0;
            if (needs > G) _pull = MathF.Max(_pull, needs * 1.05f);
            // A bank steeper than its legs lift it over in time takes its speed.
            if (_grade > 0.1f && needs > (strongest - 1) * G) walk.Speed = MathF.Max(0, walk.Speed - MathF.Min(needs - (strongest - 1) * G, 10 * G) * _grade * dt);
            _pull = Math.Clamp(_pull, MathF.Min(-G, pushed), MathF.Max((strongest - 1) * G, pushed));
            if (over < least + 1 * _size && _lift - MathF.Min(_grade, 0.1f) * _speed < -25 * _slow)
            {
                Fold();
                return false;
            }

            float y = _h - gives, rate = slow, look = Look * _slow;
            for (float t = 0; t < _leaves; t += look)
            {
                float step = MathF.Min(look, _leaves - t);
                rate += Math.Clamp(-omega * omega * (y - _gait.Line - MathF.Max(Smoothed(t), Ducks * _reach - _gait.Line + _speed * t * MathF.Min(0, _run.Grade))) - MathF.Sqrt(2) * omega * rate, -G, 4 * G) * step;
                y += rate * step;
            }

            (_higher, _thrown) = (y - _h, rate + G * _gait.Fly / 2);
            return true;
        }

        /// <summary>
        /// How far the body has given with <paramref name="gone"/> of its stand gone (units, under 0), how fast it does and how that changes: down under its weight as the foot comes down, the most
        /// a little before halfway, and pushed up again as fast as the moment in the air takes.
        /// </summary>
        readonly (float Off, float Rate, float Pull) Gives(float gone)
        {
            float carry = _gait.Carry, fly = _gait.Fly, most = MathF.Min(Bounces * G * (carry + fly) * carry / (2 * MathF.PI * MathF.PI), MostSinks * _size);
            float early = gone + Early * gone * (1 - gone), faster = 1 + Early * (1 - 2 * gone);
            var (sin, cos) = MathF.SinCos(MathF.Tau * early);
            return (G * fly * carry / 2 * (gone * gone - gone) - most / 2 * (1 - cos),
                G * fly * (gone - 0.5f) - most / 2 * MathF.Tau * sin * faster / carry,
                G * fly / carry - most / 2 * (MathF.Tau * MathF.Tau * cos * faster * faster - MathF.Tau * sin * 2 * Early) / (carry * carry));
        }

        /// <summary>
        /// Its legs fold under it: it goes over the way it went.
        /// </summary>
        readonly void Fold()
        {
            Disturb(walk, 2, _forward, Drain.Miss);
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                ref var state = ref walk.Legs[i];
                if (!state.Planted) continue;

                var (at, up) = Sole(walker.Legs[i], state);
                (state.Foot, state.Normal, state.Planted, state.Push) = (at, up, false, 0);
            }

            Topple(v, walker, walk, physics, body, _frame, _forward);
        }

        /// <summary>
        /// Its body's velocity: on along its heading, surging a little as its legs brake it and push it on, up and down as they carry it, and over the leg that stands and back.
        /// </summary>
        void Sway()
        {
            _lift += _pull * dt;
            (walk.Lift, walk.Swinging) = (_lift, -1);
            walk.Surge = walk.Surge * Left(4) + (_air ? 0 : 0.25f * (_pull + G) * (_x - (_gait.Behind - _gait.Ahead) / 2) / MathF.Max(_h, 1) * dt);
            float swaying = _run.Falls ? 0 : Sided() * Weight * (Sways * _size) * MathF.PI / _gait.Step * MathF.Cos(MathF.PI * _run.Phase);
            _linear = _along * (walk.Speed + walk.Surge) + new Vector3(walk.Stagger.X, 0, walk.Stagger.Y) + _across * swaying + Vector3.UnitY * _lift + _slides;
        }

        /// <summary>
        /// Its attitude: along the ground, into its run and its pull, its nose down as a leg takes its weight and up as it pushes, rolled over the side that stands. Four legs take turns by sides: the
        /// side that comes down sinks under the weight that falls on it, and is heaved up again.
        /// </summary>
        void Rock()
        {
            float share = MathF.Min(1, _run.Phase * _gait.Step / _gait.Carry), early = _four ? _run.Phase - 0.04f : share + Early * share * (1 - share);
            float nod = Weight * Nods * (_four ? NodsFour : 1) * ((1 - MathF.Cos(MathF.Tau * early)) / 2 - 0.35f);
            float roll = _run.Falls ? 0 : Sided() * Weight * Rolls * (_four ? RollsFour : 1) * MathF.Cos(MathF.PI * (_run.Phase - (_four ? RolledAtFour : RolledAt)));
            var asked = new Vector2(nod, roll);
            if (_anew || _run.Falls != _fell) (_run.Late, _run.Fades) = (_run.Rocks + _run.Rocking * dt - asked, _run.Rocking);
            else
            {
                float fade = 14 / _slow;
                _run.Fades += (-fade * fade * _run.Late - 2 * fade * _run.Fades) * dt;
                _run.Late += _run.Fades * dt;
            }

            (_run.Rocking, _run.Rocks) = ((asked + _run.Late - _run.Rocks) / dt, asked + _run.Late);
            (nod, roll) = (_run.Rocks.X, _run.Rocks.Y);
            bool level = walker.ForeAndAft;
            float leans = (Leans * walker.Lean * _gait.Run + walk.Pull * (PullLean / Degree)) * (level ? LeansFour : 1) + nod;
            // On a long fall it doesn't nod on, its nose goes a little after its way.
            if (_run.Falls) leans = Math.Clamp(-MathF.Atan(_lift / _speed) / Degree * 0.35f, 0, 18);
            var up = Vector3.Normalize(Vector3.UnitY + _along * (leans * Degree - (_run.Falls ? 0 : _grade * (level ? LiesAhead : LiesAheadTwo)))
                + _across * (roll * Degree - _tilting * (level ? LiesAcross : LiesAcrossTwo)));

            var own = Vector3.Normalize(Vector3.UnitY + _along * (nod * Degree) + _across * (roll * Degree));
            var turns = _run.Up == Vector3.Zero || _run.Falls ? Vector3.Zero : Vector3.Cross(_run.Up, own) / dt;
            float fastest = MostRocks / _slow;
            if (turns.Length() > fastest) turns *= fastest / turns.Length();
            _run.Up = own;

            float rock = Springs / _slow, hold = _run.Falls ? SpringsFalling : 1;
            // On its hind legs alone, the ground gone under the others, it goes over its feet: as a box of its height and its length, legs and all.
            if (_four && !_air && MathF.Abs(_arm) > 6 * _size && _run.Stood > (RunGait.ForeAfter + 0.03f) * _slow)
            {
                float tall = VehicleFitting.Stance(v.Definition) + v.Definition.Size.Y / 2, long_ = MathF.Max(v.Definition.Size.Z, walker.Legs.Max(l => l.Hip.Z + l.Sole.Y / 2) - walker.Legs.Min(l => l.Hip.Z - l.Sole.Y / 2));
                hold = SpringsFalling;
                walk.Rocking += Vector3.Cross(Vector3.UnitY, _along) * (-_arm * G / ((tall * tall + long_ * long_) / 12 + _arm * _arm) * dt);
            }

            // Falling, it goes on turning as it did.
            var rocks = walk.Rocking - (_run.Falls ? Vector3.Zero : _run.Turning);
            rocks += (Vector3.Cross(_frame.Up, up) * (rock * rock) - rocks * (2 * Damping * rock)) * (dt * hold) + walk.KickSpin;
            _run.Turning = turns;
            walk.Rocking = (rocks + turns) with { Y = 0 };
            walk.KickSpin = Vector3.Zero;

            (walk.Set, walk.Own) = (_linear, _linear - _along * walk.Speed);
            walk.Stagger *= MathF.Exp(-StaggerFade * dt);
            // Gravity and the angular damping the step will take are given back in advance.
            body.Velocity = new BodyVelocity(_linear + Vector3.UnitY * (G * dt), (walk.Rocking + Vector3.UnitY * walk.Turn) * (1 + VehiclePhysics.AngularDamping * dt));
            body.Awake = true;
        }
    }
}
