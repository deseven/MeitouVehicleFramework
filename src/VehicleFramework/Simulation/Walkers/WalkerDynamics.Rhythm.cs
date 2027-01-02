namespace VehicleFramework.Vehicles;

/// <summary>
/// The rhythm of a walker's steps at its speed (<see cref="Rhythm"/>), and what its body does in it by itself: bounce on its legs, leap from step
/// to step.
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// The share of a step with no foot on the ground from which it is run fully as one that leaves it.
    /// </summary>
    const float LeapFull = 0.4f;

    /// <summary>
    /// A walker's gait at its speed: how far it runs (0: it walks, 1: it runs fully, by its speed between
    /// <see cref="WalkerDefinition.RunFrom"/> and <see cref="WalkerDefinition.RunFull"/>), how long a foot is in the air in a step, the
    /// pause from one step's start to the next's past that (under 0: the next starts before it lands), and how long a foot stands. A foot
    /// stands as long as the body takes to go over it (<see cref="WalkerDefinition.KeepUp"/> of its travel), no longer than its walk's
    /// stance, and the next lands as it leaves; running, its body flies between the two (<see cref="WalkerDefinition.Air"/>, as far as it
    /// runs), in which the feet have time for a long stride.
    /// </summary>
    internal readonly record struct Rhythm(float Run, float Swing, float Pause, float Stance)
    {
        /// <summary>
        /// The time from one step's start to the next's, the part of it no foot is on the ground and the part one is.
        /// </summary>
        public float Step => Swing + Pause;
        public float Air => MathF.Max(0, Step - Stance);
        public float Held => Step - Air;

        /// <summary>
        /// How much it goes as one that leaps from step to step (0: a foot is always down, 1: fully).
        /// </summary>
        public float Leaps => Math.Clamp(Air / (LeapFull * Step), 0, 1);

        public static Rhythm Of(Vehicle v, WalkerDefinition walker, WalkState walk) => At(walker, MathF.Abs(walk.Speed), walk.Asked, Share(walker, walk));

        /// <summary>
        /// The gait of <paramref name="walker"/> at <paramref name="speed"/> and <paramref name="turn"/>, its steps <paramref name="share"/> of their length.
        /// </summary>
        public static Rhythm At(WalkerDefinition walker, float speed, float turn = 0, float share = 1)
        {
            int groups = walker.Groups, others = groups - 1;
            float run = walker.Running(speed);
            float walking = walker.Stance(walker.Swing, walker.Double);
            float stance = speed > 1 ? MathF.Min(walking, WalkerDefinition.KeepUp * share * walker.Travel(run) / speed) : walking;
            // Turning, no longer than leaves each foot inside its room round the body: its steps quicken with its turn (at
            // its walk's rhythm a turn on the spot left the feet of four legs in each other's places).
            if (turn > 1e-3f) stance = MathF.Min(stance, MathF.Max(walker.QuickStance, walker.TurnIn(1) / turn));
            if (walker.Runs) stance = MathF.Max(stance, walker.LeastStance);
            // Its walk's swing with what is left of the stance as pauses; shorter than that, one foot down as the other comes up,
            // and running, all in the air in between. A foot always stands as long as its body goes over it: held to a slow rhythm
            // and the rest of its speed made up in the air, it slid along over legs that did not keep up with the ground.
            float step = (stance >= others * walker.Swing ? walker.Swing + (stance - others * walker.Swing) / groups : stance / others) + run * walker.Air;
            float swing = groups * step - stance;
            return new Rhythm(run, swing, step - swing, stance);
        }
    }

    /// <summary>
    /// The body's way up and down in a run that leaves the ground, at some seconds into a step (<see cref="At"/>): how far it is over the
    /// height it lands and takes off at (units), its rise (units per second) and what changes that (units per second each second). In the air
    /// it goes as a thrown body does; on the legs it lands on it goes down and up again as on a spring, deepest in the middle of their stand,
    /// so that it leaves the ground as fast as it came down.
    /// </summary>
    internal readonly record struct Leap(float Height, float Rise, float Pull)
    {
        public static Leap At(in Rhythm rhythm, float phase)
        {
            float air = rhythm.Air;
            if (air <= 0) return default;

            const float Gravity = VehiclePhysics.Gravity;
            float off = Gravity * air / 2;
            if (phase < air) return new Leap(Gravity * phase * (air - phase) / 2, off - Gravity * phase, -Gravity);

            float quick = MathF.PI / rhythm.Stance;
            var (sin, cos) = MathF.SinCos(quick * MathF.Min(phase - air, rhythm.Stance));
            return new Leap(-off / quick * sin, -off * cos, off * quick * sin);
        }
    }

    /// <summary>
    /// How fast the body bounces on its legs (radians per second): about once a step.
    /// </summary>
    static float Bounce(in Rhythm rhythm) => MathF.Tau / Math.Clamp(rhythm.Swing + rhythm.Pause, QuickestBounce, SlowestBounce);

    /// <summary>
    /// How much of their length its steps keep, standing as it does.
    /// </summary>
    static float Share(WalkerDefinition walker, WalkState walk) => WalkerStance.Stands(walker) ? walk.Stance.Share : 1;
}
