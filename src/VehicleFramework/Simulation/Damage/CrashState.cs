using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's recent motion for its crashes (<see cref="VehicleCrashes"/>): its body's velocity at the last ticks, the impact under way's peak
/// jolt and the velocity before it. Not saved.
/// </summary>
internal sealed class CrashState
{
    /// <summary>
    /// The ticks the jolt is averaged over (0.1 s at 30 ticks a second).
    /// </summary>
    public const int Window = 3;

    /// <summary>
    /// The last velocities, oldest first once full, and the body's turn and attitude at each.
    /// </summary>
    readonly Vector3[] _ring = new Vector3[Window + 1], _spins = new Vector3[Window + 1];
    readonly Quaternion[] _turns = new Quaternion[Window + 1];
    /// <summary>
    /// How many velocities the ring holds, and where the next goes.
    /// </summary>
    int _count, _next;

    /// <summary>
    /// The impact under way's highest jolt (g; 0: none under way).
    /// </summary>
    public float Peak { get; set; }
    /// <summary>
    /// The jolt measured at the last tick (g; 0 while held or before the window fills), what the bodies lying on the vehicle feel
    /// (<see cref="Ragdolls.MovingObstacles.Unrest"/>).
    /// </summary>
    public float Last { get; set; }
    /// <summary>
    /// The velocity the window started from when the impact under way began.
    /// </summary>
    public Vector3 Before { get; private set; }

    /// <summary>
    /// The velocity <see cref="Window"/> ticks ago.
    /// </summary>
    public Vector3 Oldest => _ring[_next];

    /// <summary>
    /// Adds this tick's velocity; whether the window is full (a velocity <see cref="Window"/> ticks back to compare with).
    /// </summary>
    public bool Push(Vector3 velocity, Vector3 spin, Quaternion rotation)
    {
        (_spins[_next], _turns[_next]) = (spin, rotation);
        _ring[_next] = velocity;
        _next = (_next + 1) % _ring.Length;
        _count = Math.Min(_count + 1, _ring.Length);
        return _count == _ring.Length;
    }

    /// <summary>
    /// The velocity the other vehicle touched (<see cref="Other"/>) had when the impact under way began (zero against a static).
    /// </summary>
    public Vector3 OtherBefore { get; private set; }
    /// <summary>
    /// The other vehicle the body touched last within the window (its id's value; 0: a static or none).
    /// </summary>
    public int Other { get; private set; }
    /// <summary>
    /// Whether the body itself touched something during the impact under way (or within the window before it).
    /// </summary>
    public bool Contact { get; private set; }
    int _sinceTouch = int.MaxValue;
    /// <summary>
    /// What the impact under way was on: where the body closed in on something fastest during it, or in the window before it (a jolt shows only
    /// after the blow).
    /// </summary>
    public Meeting Struck { get; private set; }
    Meeting _met;
    int _sinceMet;

    /// <summary>
    /// This tick's touch of the body (<see cref="VehiclePhysics.TakeTouch"/>).
    /// </summary>
    public void Note(in BodyTouch touch)
    {
        if (touch.Met.Speed >= _met.Speed || _sinceMet >= Window) (_met, _sinceMet) = (touch.Met, 0);
        else _sinceMet++;

        // A body the solver stopped at a wall touches nothing by its contacts' depth, however hard the stop: that it got there counts.
        if (!touch.Touched && touch.Met.Speed <= 0)
        {
            if (_sinceTouch < int.MaxValue) _sinceTouch++;
            if (_sinceTouch > Window) Other = 0;
            return;
        }

        _sinceTouch = 0;
        Other = touch.Touched ? touch.Vehicle : touch.Met.Vehicle;
    }

    /// <summary>
    /// A jolt <paramref name="g"/> past the least: an impact begins (from the window's oldest velocity, and the touched vehicle's
    /// <paramref name="other"/>) or goes on, its peak kept and whether the body touched something.
    /// </summary>
    public void Rise(float g, Vector3 other)
    {
        if (!Rising) (Before, OtherBefore, Contact, Rising, Struck) = (Oldest, other, false, true, default);
        Peak = MathF.Max(Peak, g);
        Contact |= _sinceTouch <= Window;
        if (_met.Speed > Struck.Speed) Struck = _met;
    }

    /// <summary>
    /// Whether an impact is under way (the body's or a seat point's jolt past the least).
    /// </summary>
    public bool Rising { get; private set; }

    /// <summary>
    /// The impact under way is over.
    /// </summary>
    public void End() => (Peak, Rising) = (0, false);

    /// <summary>
    /// The velocity now of the point at <paramref name="arm"/> from the body's centre of mass (body space).
    /// </summary>
    public Vector3 PointNow(Vector3 arm)
    {
        int now = (_next + Window) % _ring.Length;
        return _ring[now] + Vector3.Cross(_spins[now], Vector3.Transform(arm, _turns[now]));
    }

    /// <summary>
    /// The velocity <see cref="Window"/> ticks ago of the point at <paramref name="arm"/> from the body's centre of mass (body space).
    /// </summary>
    public Vector3 PointOldest(Vector3 arm) => _ring[_next] + Vector3.Cross(_spins[_next], Vector3.Transform(arm, _turns[_next]));

    float[] _seatG = [], _seatPeak = [];
    Vector3[] _seatBefore = [];

    /// <summary>
    /// The scratch for this tick's jolt at each of <paramref name="count"/> seats.
    /// </summary>
    public float[] SeatJolts(int count)
    {
        if (_seatG.Length != count) (_seatG, _seatPeak, _seatBefore) = (new float[count], new float[count], new Vector3[count]);
        return _seatG;
    }

    /// <summary>
    /// Seat <paramref name="s"/>'s jolt <paramref name="g"/> during the impact under way (its point at <paramref name="arm"/>), which
    /// <paramref name="fresh"/> began this tick: its peak kept, and the velocity its point had before it.
    /// </summary>
    public void RiseSeat(int s, float g, Vector3 arm, bool fresh)
    {
        if (fresh) (_seatPeak[s], _seatBefore[s]) = (0, PointOldest(arm));
        _seatPeak[s] = MathF.Max(_seatPeak[s], g);
    }

    /// <summary>
    /// Seat <paramref name="s"/>'s peak jolt in the impact under way, and the velocity its point had before it.
    /// </summary>
    public float SeatPeak(int s) => s < _seatPeak.Length ? _seatPeak[s] : 0;

    public Vector3 SeatBefore(int s) => s < _seatBefore.Length ? _seatBefore[s] : Before;

    /// <summary>
    /// Whether the velocities it holds are a standing walker's, without its gait's own motion.
    /// </summary>
    public bool Walking { get; set; }

    /// <summary>
    /// Forgets the motion (the body was held, carried or put somewhere): nothing to compare with, no impact under way. What it met stays for the
    /// window: a blow lets a held one go.
    /// </summary>
    public void Clear() => (_count, _next, Peak, Last, Contact, Other, _sinceTouch, Rising) = (0, 0, 0, 0, false, 0, int.MaxValue, false);

    /// <summary>
    /// The body was held at <paramref name="rotation"/> until now and is about to be run into: it stood still, so the blow has something to
    /// compare with.
    /// </summary>
    public void Stood(Quaternion rotation)
    {
        Array.Clear(_ring);
        Array.Clear(_spins);
        Array.Fill(_turns, rotation);
        (_count, _next) = (_ring.Length, 0);
    }
}
