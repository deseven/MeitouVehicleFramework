using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

/// <summary>
/// A crank drawn frame by frame and the game's audio, which asks for the sound in blocks and plays each a little later: what a voice that beats in step
/// with its crank has to do with.
/// </summary>
sealed class DrawnCrank
{
    const int Block = 4095;
    const double Frame = 1 / 60.0;
    /// <summary>
    /// The seconds one buffer of the audio's output lasts: a block is asked for as one runs out, so now earlier, now later.
    /// </summary>
    const double Buffer = 1024 / 44100.0;

    readonly List<double> _times = [0], _turns = [];

    /// <summary>
    /// How many turns it has made (and had at first) when what is heard at <paramref name="at"/> seconds is heard.
    /// </summary>
    public double Turns(double at)
    {
        int i = Math.Clamp(_times.BinarySearch(at) is >= 0 and var hit ? hit : ~_times.BinarySearch(at), 1, _times.Count - 1);
        return double.Lerp(_turns[i - 1], _turns[i], (at - _times[i - 1]) / (_times[i] - _times[i - 1]));
    }

    /// <summary>
    /// Draws and plays <paramref name="seconds"/>: the crank turns as fast as <paramref name="speed"/> says (turns a second of game time at a time), in a
    /// game that runs <paramref name="pace"/> times as fast as the clock. <paramref name="frame"/> gets the rpm and the place, <paramref name="block"/> the
    /// samples to make and when the first is heard. Frames last a 60th of a second but for those <paramref name="length"/> says otherwise of.
    /// </summary>
    public static DrawnCrank Play(double seconds, Func<double, double> speed, Action<float, float> frame, Action<int, double> block, double pace = 1,
        double first = 0.13, Func<int, double>? length = null)
    {
        var drawn = new DrawnCrank();
        drawn._turns.Add(first);
        double now = 0, due = Buffer, place = first;
        for (int blocks = 0, frames = 0; now < seconds;)
        {
            if (now > due)
            {
                block(Block, blocks * (double)Block / Sound.Rate + Buffer / 2 + CrankPhase.Ahead);
                blocks++;
                due = Math.Ceiling(blocks * (double)Block / Sound.Rate / Buffer + 0.5) * Buffer;
                continue;
            }

            double turning = speed(now);
            frame((float)Math.Abs(turning * 60), (float)(place - Math.Floor(place)));
            double lasts = length?.Invoke(frames++) ?? Frame;
            now += lasts;
            place += turning * pace * lasts;
            drawn._times.Add(now);
            drawn._turns.Add(place);
        }

        return drawn;
    }
}
