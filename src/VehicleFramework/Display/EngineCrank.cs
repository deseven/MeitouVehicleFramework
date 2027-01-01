using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// When a frame is drawn: how far it is from the last snapshot but one to the last (0 to 1), the game seconds between those two, and those from the frame
/// before to this one as drawn (0 while the game is paused).
/// </summary>
readonly record struct DrawnTime(float Alpha, float Between, float Seconds);

/// <summary>
/// The crank of an engine that turns only with what it drives (<see cref="EngineSoundDefinition.Direct"/>): one signed angle for its vehicle, as drawn. The
/// parts geared to it, the beats of its voice and its puffs of steam all read it, so they are in step. It is counted on from what the driven wheels roll
/// from frame to frame, never read off a wheel, whose angle starts again each turn (<see cref="WheelView.Spin"/>): so nothing makes it jump, neither a
/// refit nor a frame that takes long.
/// </summary>
sealed class EngineCrank
{
    /// <summary>
    /// The definition its wheels were last drawn by, and where each driven one stood then (radians).
    /// </summary>
    VehicleDefinition? _drawnBy;
    double[] _drawn = [];

    /// <summary>
    /// How far it has turned in all (turns, growing ahead and falling astern), how far it had a frame ago, and the difference.
    /// </summary>
    public double Turns { get; private set; }
    double _before;
    public double Step => Turns - _before;

    /// <summary>
    /// How fast it turns now (turns a second of game time, negative astern).
    /// </summary>
    public float Speed { get; private set; }

    /// <summary>
    /// Its place within a turn, 0 to 1.
    /// </summary>
    public float Place => (float)(Turns - Math.Floor(Turns));

    /// <summary>
    /// Whether it went past the place of a beat in this frame, either way: they lie where it has turned 0, 1 / <paramref name="beats"/>,
    /// 2 / <paramref name="beats"/> and so on, as the voice's do (<see cref="Audio.CrankPhase"/>).
    /// </summary>
    public bool Beat(int beats) => Math.Floor(Turns * beats) != Math.Floor(_before * beats);

    /// <summary>
    /// A frame on at <paramref name="speed"/> (turns a second).
    /// </summary>
    public void Run(float speed, float seconds)
    {
        _drawnBy = null;
        Turn(speed, speed * seconds);
    }

    /// <summary>
    /// A frame on with its driven wheels, turning <paramref name="direct"/> times for their mean turn, as a differential has it: one that slips counts as it
    /// spins. A skid-steered vehicle's are those of one side: the two turn against each other on the spot, and their mean would stand.
    /// </summary>
    public void Roll(VehicleSnapshot now, VehicleSnapshot? before, DrawnTime time, float direct)
    {
        var wheels = now.Definition.Wheels;
        bool known = ReferenceEquals(_drawnBy, now.Definition) && _drawn.Length == wheels.Count;
        if (!known) (_drawnBy, _drawn) = (now.Definition, new double[wheels.Count]);

        // Another definition is another set of wheels (told by the reference: a record is compared field by field).
        if (!ReferenceEquals(before?.Definition, now.Definition) || before.Wheels.Length != now.Wheels.Length || !(time.Between > 0)) before = null;
        float side = now.Definition.Skid is null ? 0 : wheels.First(w => w.Driven).Mount.X;
        double rate = 0, rolled = 0;
        int count = 0;
        for (int w = 0; w < wheels.Count && w < now.Wheels.Length; w++)
        {
            if (!wheels[w].Driven || wheels[w].Mount.X * side < 0) continue;

            // Between two ticks a small fast wheel rolls more than half a turn, and between two frames of a fast game any does, so its angles alone don't tell
            // how far and which way: it goes about as fast as the vehicle does.
            double spins = now.Speed / wheels[w].Radius, from = now.Wheels[w].Spin;
            if (before is not null)
            {
                from = before.Wheels[w].Spin;
                spins = Nearest(now.Wheels[w].Spin - from, spins * time.Between) / time.Between;
            }

            double drawn = from + (before is null ? 0 : spins * time.Between * time.Alpha);
            rolled += Nearest(drawn - _drawn[w], spins * time.Seconds);
            _drawn[w] = drawn;
            rate += spins;
            count++;
        }

        double turns = direct / (Math.Tau * Math.Max(1, count));
        Turn((float)(rate * turns), known ? rolled * turns : 0);
    }

    void Turn(float speed, double step) => (Speed, _before, Turns) = (speed, Turns, Turns + step);

    /// <summary>
    /// <paramref name="angle"/> with the whole turns that bring it nearest to <paramref name="about"/> (radians).
    /// </summary>
    static double Nearest(double angle, double about) => angle + Math.Tau * Math.Round((about - angle) / Math.Tau);
}
