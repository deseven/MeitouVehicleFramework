using System.Numerics;
using System.Runtime.CompilerServices;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The way of a running walker's foot through the air from now until it lands, as its leg's joints turn (<see cref="LegJoints"/>): folded up under it, its knee ahead, thrown
/// out over where it lands, and down; as its walk hands over a high step, running fully a flatter one. The smoothest curve through those poses that goes on as the joints
/// turn now and lands as asked, so a foothold found or lost on the way bends it and never breaks it.
/// </summary>
internal struct FootWay
{
    /// <summary>
    /// The poses between now and its landing: the share of the way each comes at, and the thigh and the shin in it (degrees), as its walk hands over and running fully, of a knee that
    /// bends forward and of one that bends backward. The last one is over its landing.
    /// </summary>
    static ReadOnlySpan<float> Shares => [0.27f, 0.5f, 0.8f];
    static readonly (Vector4 Walks, Vector4 Runs)[] s_forward = [(new(34, -78, 0, 0), new(8, -71, 0, 0)), (new(66, -46, 0, 0), new(38, -58, 0, 0))];
    static readonly (Vector4 Walks, Vector4 Runs)[] s_backward = [(new(-80, 20, 0, 0), new(-66, 4, 0, 0)), (new(-58, 66, 0, 0), new(-50, 46, 0, 0))];
    /// <summary>
    /// How far its toes hang in the first two (degrees, as its walk hands over and running fully), and how far they are up over its landing.
    /// </summary>
    const float HangsFrom = 28, HangsTo = 22, HangsLessFrom = 14, HangsLessTo = 11, ToesUp = 4;
    /// <summary>
    /// How high over its landing it is thrown out and how far ahead of it (units, as its walk hands over and running fully; running, ahead by a share of what the body goes in the step).
    /// </summary>
    const float HighFrom = 6, HighTo = 7.5f, FarFrom = 3, FarTo = 0.07f;
    /// <summary>
    /// How near now and how near its landing a pose is left out (seconds), how far a leg is stretched on the way at most and how near its hip its foot is drawn up (shares of its length).
    /// </summary>
    const float TooSoon = 0.035f, TooLate = 0.02f, Longest = 0.95f, Nearest = 0.45f;
    const float Degree = MathF.PI / 180;

    const int Most = 5;

    [InlineArray(Most)]
    struct Times
    {
        float _time;
    }

    [InlineArray(Most)]
    struct Turns
    {
        Vector4 _turn;
    }

    Times _at;
    Turns _to, _by;
    readonly int _many = 1;

    /// <summary>
    /// The way of a foot with <paramref name="gone"/> of it gone (0 to 1) and <paramref name="left"/> seconds left, its joints at <paramref name="turn"/> and turning by
    /// <paramref name="turning"/>, to where they are at <paramref name="ends"/> and turn by <paramref name="ending"/>, its ankle at <paramref name="aim"/> from its hip;
    /// <paramref name="over"/> units higher than its gait has it, for what lies in its way.
    /// </summary>
    public FootWay(LegDefinition leg, in RunGait gait, float speed, float swing, float gone, float left, Vector4 turn, Vector4 turning, Vector3 aim, Vector4 ends, Vector4 ending, float over)
    {
        (_at[0], _to[0], _by[0]) = (0, turn, turning);
        var poses = leg.Knee == KneeBend.Backward ? s_backward : s_forward;
        float reach = leg.Thigh + leg.Shin, most = Longest * reach;
        for (int k = 0; k < Shares.Length; k++)
        {
            float t = left * (Shares[k] - gone) / MathF.Max(1 - gone, 1e-3f);
            if (t < TooSoon * gait.Slow || left - t < TooLate * gait.Slow) continue;

            Vector3 pose;
            float pitch;
            if (k == poses.Length)
            {
                pose = aim + new Vector3(0, float.Lerp(HighFrom * gait.Size, HighTo * gait.Size, gait.Run) + 0.5f * over, float.Lerp(FarFrom * gait.Size, FarTo * speed * swing, gait.Run));
                if (pose.Length() > most) pose *= most / pose.Length();
                pitch = -ToesUp * Degree + 0.5f * ends.Z;
            }
            else
            {
                pose = LegJoints.Ankle(leg, Vector4.Lerp(poses[k].Walks, poses[k].Runs, gait.Run) * Degree) + Vector3.UnitY * over;
                pose.Y = MathF.Min(pose.Y, -Nearest * reach);
                pitch = (k == 0 ? float.Lerp(HangsFrom, HangsTo, gait.Run) : float.Lerp(HangsLessFrom, HangsLessTo, gait.Run)) * Degree;
            }

            _at[_many] = t;
            _to[_many++] = new Vector4(LegJoints.To(leg, pose), pitch, k == poses.Length ? 0.5f * ends.W : 0);
        }

        (_at[_many], _to[_many], _by[_many]) = (left, ends, ending);
        _many++;

        // How fast it goes through each pose for its turning to change evenly there: a cubic spline's slopes.
        Times c = default;
        Turns d = default;
        int last = _many - 2;
        for (int i = 1; i <= last; i++)
        {
            float h0 = _at[i] - _at[i - 1], h1 = _at[i + 1] - _at[i], m = 2 * (h0 + h1);
            var right = 3 * (h1 / h0 * (_to[i] - _to[i - 1]) + h0 / h1 * (_to[i + 1] - _to[i])) - h1 * (i == 1 ? _by[0] : d[i - 1]);
            if (i > 1) m -= h1 * c[i - 1];
            if (i == last) right -= h0 * _by[_many - 1];
            (c[i], d[i]) = (h0 / m, right / m);
        }

        for (int i = last; i >= 1; i--) _by[i] = i == last ? d[i] : d[i] - c[i] * _by[i + 1];
    }

    /// <summary>
    /// Its joints and how fast they turn in <paramref name="t"/> seconds.
    /// </summary>
    public readonly (Vector4 Turn, Vector4 Turning) At(float t)
    {
        int k = 0;
        while (k < _many - 2 && t > _at[k + 1]) k++;
        float w = _at[k + 1] - _at[k], u = Math.Clamp((t - _at[k]) / w, 0, 1), u2 = u * u, u3 = u2 * u;
        return ((2 * u3 - 3 * u2 + 1) * _to[k] + (u3 - 2 * u2 + u) * w * _by[k] + (3 * u2 - 2 * u3) * _to[k + 1] + (u3 - u2) * w * _by[k + 1],
            (6 * u2 - 6 * u) / w * (_to[k] - _to[k + 1]) + (3 * u2 - 4 * u + 1) * _by[k] + (3 * u2 - 2 * u) * _by[k + 1]);
    }
}
