using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The run of a walker whose legs carry it: when its walk goes over into it and back (<see cref="Running"/>), and the run itself (<see cref="Run"/>), here
/// its order of things, its speed and which feet carry it.
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// The shares of the speed it runs from (<see cref="RunGait.From"/>): where its walk's joints begin to be followed and a run ends with all its feet down, where it ends with one still in
    /// the air, and where it takes over from the walk without waiting for a foot to come down.
    /// </summary>
    const float RunNears = 0.8f, RunEnds = 0.45f, RunAnyway = 1.3f;
    /// <summary>
    /// Driven by hand: where its run ends with a foot still in the air (as <see cref="RunEnds"/>: over an edge at a crawl its legs still take it down), and how much faster than its walk's steps
    /// follow the ground down it counts as while it runs there, so that it goes on doing so.
    /// </summary>
    const float RunEndsByHand = 0.1f, Hurries = 1.3f;
    /// <summary>
    /// How fast it comes down on the slope it runs on for its legs to be stopping it still (units per second).
    /// </summary>
    const float RunSinks = 20;

    /// <summary>
    /// One step of the run of a walker whose legs carry it (<see cref="WalkerDefinition.Strides"/>), if it runs now; else its walk goes on, its joints followed as it comes near to a run.
    /// </summary>
    static bool Running(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground, BodyReference body, in BodyFrame frame, DriveInput input,
        float power, in Ground under, float dt)
    {
        if (!walker.Strides) return false;

        float from = RunGait.From(walker);
        // By hand nothing slows it (user): where the ground goes down faster than its walk's steps follow, a run's quicker ones take it on. One that stands by itself lets itself down over an
        // edge at a crawl.
        bool hurries = input.ByHand && walk.Speed > (WalkerStance.Stands(walker) ? RunEnds * from : 0)
            && walk.Speed * (walk.Run is { On: true } ? Hurries : 1) > Steady(v, walker, walk, under, walk.Speed, walker.Pace);
        if (walk.Run is null && walk.Speed < RunNears * from && !hurries) return false;

        var run = walk.Run ??= new RunState(walk.Legs.Length);
        if (!run.On) Follow(walker, walk, run, frame, dt);
        bool runs = Runs(walker, walk, run, from, hurries, input.ByHand ? RunEndsByHand : RunEnds);
        run.Drops = false;
        if (runs)
        {
            if (!run.On) TakeOver(walker, walk, run, Vector2.Dot(under.Grade, Level(frame.Forward)));
            new Run(v, walker, walk, physics, ground, body, frame, input, power, under, dt).Step();
            return true;
        }

        if (run.On) HandBack(walker, walk, run, frame);
        else if (walk.Speed < RunNears * from && !hurries) walk.Run = null;
        return false;
    }

    /// <summary>
    /// Whether it runs from now on: taken over from its walk as a foot comes down, handed back with all of them on the ground, or with one in the air under <paramref name="ends"/> of the speed
    /// it runs from. Never in the middle of a landing: its walk would have it at its height at once.
    /// </summary>
    static bool Runs(WalkerDefinition walker, WalkState walk, RunState run, float from, bool hurries, float ends)
    {
        bool stands = false, all = true;
        foreach (var leg in walk.Legs) (stands, all) = (stands | leg.Planted, all & leg.Planted);
        if (!stands) return run.On;
        if (run.On) return hurries || walk.Speed > RunNears * from || walk.Speed > ends * from && !all || Sinks(walk, run, MathF.Sqrt(RunGait.SizeOf(walker)));

        return run.Drops || hurries && run.Came || walk.Speed > from && (run.Came || walk.Speed > RunAnyway * from);
    }

    /// <summary>
    /// Whether its legs are still stopping it: it comes down faster than the ground under it does.
    /// </summary>
    static bool Sinks(WalkState walk, RunState run, float slow) => walk.Lift - run.Grade * walk.Speed < -RunSinks * slow;

    /// <summary>
    /// Its legs' joints as they stand and swing in its walk, for a run to go on from, and whether a foot has just come down and with it all of its group.
    /// </summary>
    static void Follow(WalkerDefinition walker, WalkState walk, RunState run, in BodyFrame frame, float dt)
    {
        var forward = Level(frame.Forward);
        var along = new Vector3(forward.X, 0, forward.Y);
        var across = Vector3.Transform(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, frame.Yaw));
        int came = -1;
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            var (leg, state) = (walker.Legs[i], walk.Legs[i]);
            ref var mine = ref run.Legs[i];
            var (turn, side) = LegJoints.Of(leg, state, frame.World(leg.Hip), along, across);
            if (mine.Turn != Vector4.Zero)
            {
                (mine.Turning, mine.Side.Y) = ((turn - mine.Turn) / dt, (side - mine.Side.X) / dt);
                if (state.Planted && !mine.Stood) came = leg.Group;
            }

            (mine.Turn, mine.Side.X, mine.Stood) = (turn, side, state.Planted);
        }

        run.Came = came >= 0;
        for (int i = 0; i < walk.Legs.Length; i++) run.Came &= walker.Legs[i].Group != came || walk.Legs[i].Planted;
    }

    /// <summary>
    /// Takes its walk over into a run on a slope of <paramref name="grade"/> ahead.
    /// </summary>
    static void TakeOver(WalkerDefinition walker, WalkState walk, RunState run, float grade)
    {
        float ahead = float.MinValue, most = Run.MostTurning / MathF.Sqrt(RunGait.SizeOf(walker));
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            ref var state = ref walk.Legs[i];
            ref var mine = ref run.Legs[i];
            (mine.Turning, mine.Bed) = (Vector4.Clamp(mine.Turning, new Vector4(-most), new Vector4(most)), Vector3.UnitY);
            state.Marked = false;
            if (!state.Planted)
            {
                mine.Gone = Math.Clamp(state.Swung / MathF.Max(state.Lasts, ShortestSwing), 0, 0.9f);
                continue;
            }

            // The one that came down last carries it: it stands the furthest ahead.
            float at = LegJoints.Ankle(walker.Legs[i], mine.Turn).Z;
            if (at > ahead) (run.Beat, ahead) = (walker.Legs[i].Group, at);
        }

        // The others of its group are still to come down.
        for (int i = 0; i < walk.Legs.Length; i++) run.Legs[i].Due = !walk.Legs[i].Planted && walker.Legs[i].Group == run.Beat;
        (run.On, run.Came, run.Grade, run.Phase, run.Pace) = (true, false, Math.Clamp(grade, -1, 1), 0.1f, 1.5f / MathF.Sqrt(RunGait.SizeOf(walker)));
    }

    /// <summary>
    /// Hands its run back to the walk, whose next step is that of the legs that have stood the longest; one that lies along the ground goes on from how it lies now.
    /// </summary>
    static void HandBack(WalkerDefinition walker, WalkState walk, RunState run, in BodyFrame frame)
    {
        if (WalkerStance.Stands(walker)) walk.Lies = Slope(frame.Up);
        for (int i = 0; i < walk.Legs.Length; i++)
        {
            ref var state = ref walk.Legs[i];
            (state.Swings, state.Bend) = (false, Vector3.Zero);
            if (state.Planted) continue;

            (state.Lasts, state.Swung, state.Swings) = (walker.Swing, run.Legs[i].Gone * walker.Swing, true);
            (state.From, state.FromYaw) = (state.Foot, state.Yaw);
        }

        (walk.Swinging, walk.Next, walk.Phase, walk.Run) = (run.Beat, 1 - run.Beat, LongestPhase, null);
    }

    /// <summary>
    /// A run whose legs carry the body, one physics step at a time. The foot that comes down takes the body over it: its leg gives under the weight, pushes it on and up with its heel coming
    /// up, and leaves as far behind as it reaches; the next foot comes down a moment later. What the body does follows from the feet that stand, so its rise and fall, its nod and its roll
    /// are of its weight on them; a body moved up and down by its gait with the feet put under it (the walk's way) seemed to glide over the ground at a run's speed (user).
    /// <para>
    /// Every foot has its own ground. Each comes down where there is some in its reach, on as much of its sole as finds room, and one that finds none keeps its leg as it is until there is
    /// some, while the others go on; with no foot left on the ground it flies on as it went (user). Nothing here slows it, picks its way or saves it: that is its driver's to do (user). It
    /// falls when its legs are folded and don't stop it.
    /// </para>
    /// <para>
    /// A foot in the air is turned there by its leg's joints (<see cref="FootWay"/>), whose turning changes only so fast: put where it should be at every step, a foothold that changed on the
    /// way made it leap. Its legs take turns by their groups as in its walk (user: no gallop, no hopping on one leg).
    /// </para>
    /// <para>
    /// Its figures are for legs of five metres (<see cref="RunGait"/>), as there.
    /// </para>
    /// </summary>
    partial struct Run(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground, BodyReference body, in BodyFrame frame, DriveInput input, float power,
        in Ground under, float dt)
    {
        const float G = VehiclePhysics.Gravity, Degree = MathF.PI / 180;
        /// <summary>
        /// The seconds the next foot may be late before the one that stands holds on, and how much further it does (a share of its leg), unless that one finds nothing with so much of its way
        /// gone; how far behind its hip a foot is let go that has helped to stop a fall and carries it no more (a share of its leg).
        /// </summary>
        const float Waits = 0.05f, HoldsOn = 0.08f, NearlyDown = 0.7f, LetGo = 0.25f;
        readonly RunState _run = walk.Run!;
        readonly BodyFrame _frame = frame;
        readonly Ground _under = under;
        readonly bool _four = walk.Legs.Length == 4;
        readonly float _reach = walker.Reach(walker.Legs[0]), _size = RunGait.SizeOf(walker), _slow = MathF.Sqrt(RunGait.SizeOf(walker)), _yaw = frame.Yaw;
        readonly Vector2 _forward = Level(frame.Forward);
        readonly Vector3 _middle = frame.Pose.Position, _along = new(Level(frame.Forward).X, 0, Level(frame.Forward).Y);
        readonly Quaternion _heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, frame.Yaw);
        readonly Vector3 _across = Vector3.Transform(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, frame.Yaw));
        /// <summary>
        /// Its speed, its rise (units per second), the slope it runs on and that of the ground across it.
        /// </summary>
        float _speed, _lift, _grade, _tilting;
        Vector3 _slides;
        RunGait _gait;
        /// <summary>
        /// Whether no foot carries it; and of its hips over the feet that do how far they are ahead of them, how high over their ankles and how far ahead of its middle (units).
        /// </summary>
        bool _air;
        float _x, _h, _arm;
        /// <summary>
        /// How long the stand under way is over already and how long it still lasts (seconds).
        /// </summary>
        float _past, _leaves;
        /// <summary>
        /// The way from one foothold to the next (units) and how much higher than the one it stands on the next ones are.
        /// </summary>
        float _step;
        Vector4 _rises;
        /// <summary>
        /// What moves the body up (units per second each second), and how much higher its hips are and how fast they rise as the feet that carry it leave.
        /// </summary>
        float _pull, _higher, _thrown;
        /// <summary>
        /// In how many seconds the next foot meets the ground, and whether it fell already at the last step.
        /// </summary>
        float _lands;
        bool _fell;
        Vector3 _linear;
        /// <summary>
        /// The group that carries it and whether none does as this step's feet are moved, and whether its nod and its roll start from another place in the step than they left off.
        /// </summary>
        int _carries;
        bool _flying, _anew;

        public void Step()
        {
            Drive();
            Leave();
            Foresee();
            if (!Carry()) return;

            Time();
            Sway();
            (_carries, _flying) = (_run.Beat, _air);
            for (int i = 0; i < walk.Legs.Length; i++)
                if (walk.Legs[i].Planted) Stand(i);
                else Swing(i);
            Rock();
        }

        readonly int Self => v.Id.Value;

        readonly float Weight => float.Lerp(0.5f, 1, _gait.Run);

        readonly int Group(int i) => walker.Legs[i].Group;

        readonly float After(int i) => _gait.After(walker, walker.Legs[i]);

        /// <summary>
        /// The share of the way to something it goes in this step that it goes to at <paramref name="rate"/> per second, and what is left of something that dies away so.
        /// </summary>
        readonly float Toward(float rate) => 1 - MathF.Exp(-rate / _slow * dt);

        readonly float Left(float rate) => MathF.Exp(-rate / _slow * dt);

        readonly float Beside(Vector3 at) => Vector3.Dot(at - _middle, _across);

        /// <summary>
        /// Which side the group that carries it stands on (-1, 1; 0: both).
        /// </summary>
        readonly float Sided()
        {
            float side = 0;
            int legs = 0;
            foreach (var leg in walker.Legs)
                if (leg.Group == _run.Beat) (side, legs) = (side + MathF.Sign(leg.Hip.X), legs + 1);
            return side / legs;
        }

        /// <summary>
        /// Its speed and its turn: only a foot on the ground drives it, brakes it or turns it.
        /// </summary>
        void Drive()
        {
            bool stands = false;
            foreach (var leg in walk.Legs) stands |= leg.Planted;
            float before = walk.Speed;
            if (stands) Driven();
            else walk.Speed -= TopSpeeds.Along(v.Definition) * walk.Speed * walk.Speed / v.Mass * dt;
            walk.Pull += ((walk.Speed - before) / dt - walk.Pull) * Toward(3);
            if (stands)
            {
                Turning(walker, walk, input, dt);
                Slip(v, walker, walk, dt);
            }

            _speed = MathF.Max(walk.Speed, 1);
            _slides = Slides();
            // The slope is that of the line through its footholds: the ground ahead over an edge is none of it. Coming down, that of the ground under it.
            if (_run.Falls) _run.Grade += (Math.Clamp(Vector2.Dot(_under.Grade, _forward), -1, 1) - _run.Grade) * Toward(6);
            _grade = _run.Grade;
            _tilting = Math.Clamp(Vector2.Dot(_under.Grade, new Vector2(_across.X, _across.Z)), -1, 1);
            _gait = RunGait.At(walker, _speed, _grade, walk.Pull);
            _lift = walk.Lift;
        }

        /// <summary>
        /// Its slide (<see cref="WalkState.Slide"/>) along the ground it stands on: the body and the feet that stand go with it as one.
        /// </summary>
        readonly Vector3 Slides()
        {
            if (walk.Slide == Vector2.Zero) return Vector3.Zero;

            float down = 0;
            int standing = 0;
            foreach (var leg in walk.Legs)
                if (leg.Planted) (down, standing) = (down + Vector2.Dot(leg.Slope, walk.Slide), standing + 1);
            return new Vector3(walk.Slide.X, down / Math.Max(1, standing), walk.Slide.Y);
        }

        /// <summary>
        /// Its speed on its standing feet: as its walk's (<see cref="WalkerDynamics.Drive"/>), with nothing to hold it back but its power, its load and the ground.
        /// </summary>
        void Driven()
        {
            var d = v.Definition;
            float cost = Cost(d, walk), speed = walk.Speed, top = Fastest(d, walker), drag = TopSpeeds.Along(d) * speed * speed / v.Mass;
            float throttle = Math.Clamp(input.Throttle, -1, 1);
            // Pushed only while a foot stands, it gets there as fast as if it were pushed all the time.
            var gait = RunGait.At(walker, MathF.Max(speed, 1), 0, 0);
            float more = gait.Step / gait.Carry;
            if (throttle > 0)
            {
                float pull = power * VehicleDynamics.UnitsPerWatt / (MathF.Max(speed, TopSpeeds.PullSpeed(d)) * v.Mass);
                float climb = Climb(Vector2.Dot(_under.Grade, new Vector2(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw)))), gain = pull - cost - drag - climb;
                if (gain > 0) gain = speed >= top ? 0 : throttle * MathF.Min(walker.Acceleration, gain);
                v.DriveWork += Math.Clamp(gain + cost + drag + climb, 0, pull) * more * v.Mass * speed / VehicleDynamics.UnitsPerWatt * dt;
                speed += gain * more * dt;
            }

            float slowing = ((throttle <= 0 ? cost + drag : 0) + Math.Clamp(input.Brake, 0, 1) * d.Braking) * more * dt;
            walk.Speed = MathF.Max(0, speed - slowing);
        }

        /// <summary>
        /// Lets go of the feet whose stand is over, and finds where its hips are over those that carry it.
        /// </summary>
        void Leave()
        {
            // With the next foot nowhere near the ground yet, the one that stands holds on further than its stride goes. With nothing under that one as its step ends it lets go in its time, else
            // it held the body up over the drop until it was stretched.
            float soon = RunGait.Never * _slow, gone = 1;
            bool comes = false;
            for (int i = 0; i < walk.Legs.Length; i++)
                if (Group(i) != _run.Beat && !walk.Legs[i].Planted) (soon, gone, comes) = (MathF.Min(soon, _run.Legs[i].Meets), MathF.Min(gone, _run.Legs[i].Gone), true);
            bool nothing = comes && gone > NearlyDown && soon > (1 - gone) * MathF.Max(_gait.Swing, LeastSwing * _slow) + Waits * _slow;
            float behind = _gait.Behind + (soon > _gait.Fly + Waits * _slow && !nothing ? HoldsOn * _reach : 0);
            // Still stopping a fall it pushes on for as long as it reaches.
            bool leaves = (_gait.Fly > 0.01f * _slow || nothing) && !Sinks(walk, _run, _slow);

            int standing = Standing(behind, leaves, out int others);
            if (standing == 0 && others > 0)
            {
                // The feet that carried it have left, the last ones still stand: they carry it on.
                (_run.Beat, _anew, _run.Phase) = (1 - _run.Beat, true, MathF.Min(_run.Phase, 0.5f));
                standing = Standing(behind, leaves, out _);
            }

            _air = standing == 0;
            if (!_air) (_x, _h, _arm, _run.Stood) = (_x / standing, _h / standing, _arm / standing, _run.Stood + dt);
            _past = _air ? 0 : MathF.Max(0, (_x + _gait.Ahead) / _speed - _gait.Carry);
            _run.Aloft = _air ? _run.Aloft + dt : _past;
        }

        /// <summary>
        /// Sums up where its hips are over the feet that carry it, once those are let go that are <paramref name="behind"/> (if one <paramref name="leaves"/> at all before the next stands) or
        /// whose legs don't reach the ground any more. How many are left, and how many of the group before them still stand, their heels coming up.
        /// </summary>
        int Standing(float behind, bool leaves, out int others)
        {
            bool carried = true;
            for (int i = 0; i < walk.Legs.Length; i++) carried &= Group(i) != _run.Beat || walk.Legs[i].Planted;
            int standing = others = 0;
            (_x, _h, _arm) = (0, 0, 0);
            for (int i = 0; i < walk.Legs.Length; i++)
            {
                ref var state = ref walk.Legs[i];
                if (!state.Planted) continue;

                var leg = walker.Legs[i];
                var hip = _frame.World(leg.Hip);
                var ankle = Drawn(leg, state with { Push = 0 });
                var off = hip - ankle;
                float ahead = Vector3.Dot(off, _along);
                bool old = Group(i) != _run.Beat;
                Pushes(leg, ahead, off.Y, 0, MathF.Min(Highest(state), state.Push + HeelTurns / _slow * dt), out bool tooFar);
                if (tooFar || (old ? ahead >= _gait.Behind : ahead >= behind && leaves) || old && _run.Caught && carried && ahead > LetGo * _reach)
                {
                    LetGoOf(i);
                    continue;
                }

                if (old)
                {
                    others++;
                    continue;
                }

                // The height of its hips' middle over the ground in the middle under it: across a slope one side's feet stand higher than the other's.
                float over = _frame.World(leg.Hip with { X = 0 }).Y - ankle.Y + _tilting * Beside(ankle);
                (_x, _h, _arm, standing) = (_x + ahead + _speed * After(i), _h + over, _arm + Vector3.Dot(hip - _middle, _along), standing + 1);
            }

            return standing;
        }

        readonly void LetGoOf(int i)
        {
            ref var state = ref walk.Legs[i];
            var (at, up) = Sole(walker.Legs[i], state);
            (state.Foot, state.Normal, state.Planted, state.Rests, state.Swings, state.Push) = (at, up, false, 0, true, 0);
            ref var mine = ref _run.Legs[i];
            (mine.Gone, mine.Meets, mine.Due, mine.Over, mine.Aim, mine.Bed) = (0, MathF.Max(_gait.Swing, LeastSwing * _slow), false, 0, Vector3.Zero, Vector3.UnitY);
        }
    }
}
