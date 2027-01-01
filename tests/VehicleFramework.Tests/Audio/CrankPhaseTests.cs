using VehicleFramework.Audio;

namespace VehicleFramework.Tests.Audio;

/// <summary>
/// The crank of a voice that beats in step with a drawn one (<see cref="CrankPhase"/>), four beats a turn: in step within a few hundredths of a second, both
/// ways round and at any pace of the game, and with beats that never hurry, whatever it is told.
/// </summary>
public class CrankPhaseTests
{
    const int Beats = 4;

    /// <summary>
    /// The beats it gives: when each is heard and which of the turn's it is.
    /// </summary>
    static List<(double At, int Beat)> Play(double seconds, Func<double, double> speed, out DrawnCrank drawn, double pace = 1,
        Func<int, double>? length = null, Func<double, float, float>? tell = null)
    {
        var phase = new CrankPhase(Sound.Rate, Beats);
        var heard = new List<(double, int)>();
        float rpm = 0;
        double now = 0;
        drawn = DrawnCrank.Play(seconds, t => speed(now = t), (turning, place) =>
        {
            rpm = turning;
            place = tell?.Invoke(now, place) ?? place;
            if (!float.IsNaN(place)) phase.Tell(place);
        }, (samples, at) =>
        {
            phase.Begin(rpm, samples);
            for (int i = 0; i < samples; i++)
                if (phase.Next() is >= 0 and var beat) heard.Add((at + i / (double)Sound.Rate, beat));
        }, pace, length: length);
        return heard;
    }

    /// <summary>
    /// How far a beat heard is from the drawn crank's nearest (seconds).
    /// </summary>
    static double Off(DrawnCrank drawn, double at)
    {
        double beats = drawn.Turns(at) * Beats, speed = Math.Abs(drawn.Turns(at + 0.01) - drawn.Turns(at - 0.01)) * Beats / 0.02;
        return Math.Abs(beats - Math.Round(beats)) / speed;
    }

    [Theory]
    [InlineData(0.5, 1)]
    [InlineData(2.0, 1)]
    [InlineData(-0.8, 1)]
    [InlineData(-3.0, 1)]
    [InlineData(1.5, 2)]
    [InlineData(-0.6, 5)]
    [InlineData(2.0, 0.5)]
    public void ItBeatsInStepWithTheDrawnCrankEitherWayAndAtAnyPaceOfTheGame(double speed, double pace)
    {
        const double Settled = 4, Ends = 12;
        var heard = Play(Ends + 1, _ => speed, out var drawn, pace).Where(b => b.At is > Settled and < Ends).ToList();

        Assert.InRange(heard.Count, (Ends - Settled) * Math.Abs(speed * pace) * Beats - 1, (Ends - Settled) * Math.Abs(speed * pace) * Beats + 1);
        Assert.All(heard, b => Assert.InRange(Off(drawn, b.At), 0, 0.025));
        for (int i = 1; i < heard.Count; i++) Assert.Equal((heard[i - 1].Beat + (speed < 0 ? Beats - 1 : 1)) % Beats, heard[i].Beat);
    }

    /// <summary>
    /// A start from rest is where one sees and hears each beat by itself.
    /// </summary>
    [Fact]
    public void ItKeepsStepThroughAStartAndAStop()
    {
        const double PullsFrom = 1, Stands = 9.5;
        double Speed(double t) => Math.Clamp(Math.Min((t - PullsFrom) * 0.8, (Stands - t) * 1.5), 0, 3);
        var heard = Play(Stands + 2, Speed, out var drawn);

        double passed = Math.Floor(drawn.Turns(Stands) * Beats) - Math.Floor(drawn.Turns(0) * Beats);
        Assert.InRange(heard.Count, passed - 1, passed + 1);
        Assert.All(heard, b => Assert.InRange(b.At, PullsFrom, Stands + 0.1));
        Assert.All(heard.Where(b => b.At < Stands - 0.5), b => Assert.InRange(Off(drawn, b.At), 0, 0.07));
    }

    /// <summary>
    /// A host that tells no crank, or always the same, gets its beats by the rpm.
    /// </summary>
    [Theory]
    [InlineData(float.NaN)]
    [InlineData(0.3f)]
    public void WithoutACrankItBeatsByTheRpmAlone(float told)
    {
        var heard = Play(8, _ => 1.5, out _, tell: (_, _) => told);

        Assert.InRange(heard.Count, 46, 48);
        for (int i = 1; i < heard.Count; i++)
        {
            Assert.InRange(heard[i].At - heard[i - 1].At, 0.99 / 6, 1.01 / 6);
            Assert.Equal((heard[i - 1].Beat + 1) % Beats, heard[i].Beat);
        }
    }

    [Fact]
    public void ACrankThatJumpsIsFollowedWithoutABeatThatHurries()
    {
        const double Speed = 2, Jumps = 4, By = 0.1, Spacing = 1 / (Speed * Beats);
        var heard = Play(10, _ => Speed, out var drawn, tell: (t, place) => t > Jumps ? place + (float)By : place);

        for (int i = 1; i < heard.Count; i++) Assert.InRange(heard[i].At - heard[i - 1].At, Spacing * 0.8, Spacing * 1.25);
        Assert.All(heard.Where(b => b.At > Jumps + 3), b => Assert.InRange(Off(drawn, b.At + By / Speed), 0, 0.03));
    }

    /// <summary>
    /// A frame that takes long hides turns of the crank: it must not be taken for one that runs slower or backwards.
    /// </summary>
    [Fact]
    public void FramesThatTakeLongAreNotHeard()
    {
        const double Speed = 4, Spacing = 1 / (Speed * Beats);
        var heard = Play(10, _ => Speed, out _, length: frame => frame % 40 == 39 ? 0.2 : 1 / 60.0);

        for (int i = 1; i < heard.Count; i++) Assert.InRange(heard[i].At - heard[i - 1].At, Spacing * 0.8, Spacing * 1.25);
    }

    [Fact]
    public void ACrankThatOnlyTremblesAtRestGivesNoBeat()
    {
        int frame = 0;
        Assert.Empty(Play(3, _ => 0, out _, tell: (_, _) => 0.25f + (frame++ % 2 == 0 ? 0.01f : -0.01f)));
    }
}
