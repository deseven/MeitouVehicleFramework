using System.Numerics;
using BepuPhysics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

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
    static bool Running(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground, BodyReference body, in Frame frame, DriveInput input,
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
    static void Follow(WalkerDefinition walker, WalkState walk, RunState run, in Frame frame, float dt)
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
    static void HandBack(WalkerDefinition walker, WalkState walk, RunState run, in Frame frame)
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
    struct Run(Vehicle v, WalkerDefinition walker, WalkState walk, VehiclePhysics physics, VehicleDynamics.Surfaces ground, BodyReference body, in Frame frame, DriveInput input, float power,
        in Ground under, float dt)
    {
        const float G = VehiclePhysics.Gravity, Degree = MathF.PI / 180;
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
        /// The share of its hips' width its feet keep between them running fully.
        /// </summary>
        const float Track = 0.7f;
        /// <summary>
        /// The seconds the next foot may be late before the one that stands holds on, and how much further it does (a share of its leg), unless that one finds nothing with so much of its way
        /// gone; how far behind its hip a foot is let go that has helped to stop a fall and carries it no more (a share of its leg).
        /// </summary>
        const float Waits = 0.05f, HoldsOn = 0.08f, NearlyDown = 0.7f, LetGo = 0.25f;
        /// <summary>
        /// The shortest a foot is in the air, and the quickest it comes down when the ground comes sooner (seconds).
        /// </summary>
        const float LeastSwing = 0.2f, Quickest = 0.24f;
        /// <summary>
        /// How high over what lies in its way the ends of a sole pass (units): coming up and down, and on the way.
        /// </summary>
        const float Clears = 2.5f, ClearsMidway = 5.5f;
        /// <summary>
        /// How fast a foot comes down as it lands (units per second) and how much of the body's speed it goes back against by then (a share).
        /// </summary>
        const float ComesDown = 28, Matches = 0.95f;
        /// <summary>
        /// The fastest a joint turns (radians per second), how fast that changes (each second), how fast an ankle turns in the air and a standing foot's heel comes up (radians per second).
        /// </summary>
        public const float MostTurning = 16;
        const float MostChange = 160, AnkleTurns = 7, HeelTurns = 8;
        /// <summary>
        /// The highest a thigh is lifted whose knee bends forward (degrees: past level, a foot thrown up higher than its hip had its knee turned over), and how far a knee bends at least and
        /// at most (the same).
        /// </summary>
        const float HighestThigh = 95, LeastBend = 6, MostBend = 132;
        /// <summary>
        /// The footholds it looks ahead, how many times it looks between two of them for an edge, and how far apart its foresight looks (seconds).
        /// </summary>
        const int Footholds = 3, Between = 5;
        const float Look = 0.05f;
        /// <summary>
        /// Off the seam between two tiles, where a ray finds nothing.
        /// </summary>
        static readonly Vector3 s_offSeam = new(0.37f, 0, 0.23f);

        readonly RunState _run = walk.Run!;
        readonly Frame _frame = frame;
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
            var response = d.Ground ?? Feet;
            float cost = 0;
            int standing = 0;
            foreach (var leg in walk.Legs)
                if (leg.Planted) (cost, standing) = (cost + response[leg.Ground].Rolling, standing + 1);
            cost = cost / MathF.Max(1, standing) * G;
            float speed = walk.Speed, top = d.Power.Source == PowerSource.Engine ? walker.Pace : MathF.Min(walker.Pace, d.TopSpeed), drag = TopSpeeds.Along(d) * speed * speed / v.Mass;
            float throttle = Math.Clamp(input.Throttle, -1, 1);
            // Pushed only while a foot stands, it gets there as fast as if it were pushed all the time.
            var gait = RunGait.At(walker, MathF.Max(speed, 1), 0, 0);
            float more = gait.Step / gait.Carry;
            if (throttle > 0)
            {
                float pull = power * VehicleDynamics.UnitsPerWatt / (MathF.Max(speed, TopSpeeds.PullSpeed(d)) * v.Mass);
                float grade = Vector2.Dot(_under.Grade, new Vector2(MathF.Sin(v.Yaw), MathF.Cos(v.Yaw))), climb = G * grade / MathF.Sqrt(1 + grade * grade), gain = pull - cost - drag - climb;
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
            (state.Foot, state.Yaw, state.Normal, state.Planted, state.Swings, state.Rests, state.Push, state.Slope) = (at, _yaw + leg.Toes, up, true, false, 0b11111, 0, slope);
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
    }
}
