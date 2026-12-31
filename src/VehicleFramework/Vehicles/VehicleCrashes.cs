using System.Numerics;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Population;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's crashes (<see cref="CrashDefinition"/>). The jolt is the body's average acceleration
/// over the last <see cref="CrashState.Window"/> ticks (0.1 s, a crash pulse's length: the bodies are rigid and stop within a tick, a real frame
/// crumples over about that long) less gravity, in g, its part along the body's up counting <see cref="CrashDefinition.VerticalShare"/> (the frame,
/// the tyres and the suspension take vertical loads). An impact runs while the jolt is past the least; when it ends, its peak counts once, the
/// velocity change it stands for at most <see cref="BounceCap"/> times the closing speed it began with (a contact's push-out, the solver's, is no
/// crash): the excess velocity change over the window costs the vehicle health as energy (half its mass times the excess squared, so a heavy
/// body breaks at a smaller jolt) when its body itself touched something during it (through the wheels alone it takes none: they are no
/// bodies, and the frame, tyres and suspension are built for it), and past its riders' least each rider and deck passenger rolls whether it is hurt (blunt damage over two parts) and each
/// passenger standing whether it is knocked down, more likely and harder toward the full jolt. A rider the impact downs is thrown out of an
/// open seat over the body at the speed it had before it and stays in a held one; one who was down already is thrown from an open seat by a lesser jolt too (<see cref="Shake"/>). A held, carried, broken (its hard stop is no crash) or tilt-tested body takes none; a parked one is let go
/// just before a crash into it (<see cref="VehicleSystem.Ram"/>) and takes its share. Serial phases.
/// </summary>
internal sealed class VehicleCrashes(PopulationData? data, RngPurpose rolls)
{
    /// <summary>
    /// One g in units per second squared (10 units a metre).
    /// </summary>
    const float G = 98.1f;
    /// <summary>
    /// How many times the full jolt's damage a rider takes at most (from three times the full jolt's excess on).
    /// </summary>
    const float MaxShare = 3;
    /// <summary>
    /// How many times the closing speed an impact's counted velocity change may be at most: a stop and a full rebound (Meitou's: a wall-like
    /// contact pushing a slow body out at up to its recovery speed threw a 40 t barge crawling at 0.3 m/s at 8 m/s, counted as an 8 g crash).
    /// </summary>
    const float BounceCap = 2;
    /// <summary>
    /// The chance a rider is hurt at the least jolt (it rises to certain at the full one), and the least share of the blunt damage dealt.
    /// </summary>
    const float HurtChanceLeast = 0.25f, HurtChanceSpread = 0.75f, BluntLeast = 0.5f;
    /// <summary>
    /// How far past half the body's width (units) an air vehicle's thrown rider lands beside its seat.
    /// </summary>
    const float AirThrowClearance = 3;
    /// <summary>
    /// The chance that one who is down is thrown from an open seat by the least jolt the vehicle counts (it rises to certain at the riders' least).
    /// </summary>
    const float LimpChanceLeast = 0.25f;

    /// <summary>
    /// The speed (units a second) a dead stop from which jolts a vehicle of <paramref name="d"/> just as much as costs nothing yet
    /// (<see cref="CrashDefinition.MinG"/>), at <paramref name="tick"/> seconds a tick.
    /// </summary>
    public static float LeastSpeed(VehicleDefinition d, float tick) => d.Crashes.MinG * G * CrashState.Window * tick;

    /// <summary>
    /// After the step: <paramref name="v"/>'s jolt this tick (<paramref name="velocity"/> its body's now, a standing walker's without its
    /// gait's own motion: <paramref name="walking"/>); an impact that ended counts. A walker's motion is forgotten when it starts or stops
    /// walking, which changes what its velocity is taken as.
    /// </summary>
    public void Step(World world, VehicleSystem system, Vehicle v, Vector3 velocity, in BodyTouch touch, bool walking = false) =>
        Step(world, system, v, velocity, Vector3.Zero, v.Rotation, touch, walking);

    /// <summary>
    /// <see cref="Step(World, VehicleSystem, Vehicle, Vector3, in BodyTouch, bool)"/> with the body's turn
    /// <paramref name="spin"/> (radians a second) and its <paramref name="rotation"/>: each seat's jolt is its own point's, the turn's share in
    /// it (a seat at the end of a body flipped about its other end is whipped round far harder than the body's centre moves).
    /// </summary>
    public void Step(World world, VehicleSystem system, Vehicle v, Vector3 velocity, Vector3 spin, Quaternion rotation, in BodyTouch touch,
        bool walking = false)
    {
        var state = v.Crash;
        if (state.Walking != walking)
        {
            state.Clear();
            state.Walking = walking;
        }
        state.Note(touch);
        // A broken one's hard stop is no crash; one falling out of the air has none, and its landing counts.
        if (v.Held || v.Broken && !v.Airborne || v.Carrier is not null || v.Tilt is not null)
        {
            state.Clear();
            return;
        }

        if (!state.Push(velocity, spin, rotation)) return;

        float window = CrashState.Window * world.TickSeconds;
        float g = Jolt(v, velocity - state.Oldest, window);
        state.Last = g;
        var seats = v.Definition.Seats;
        var seatG = state.SeatJolts(seats.Count);
        float most = g;
        for (int s = 0; s < seats.Count; s++)
        {
            var arm = seats[s].Position - v.Definition.CentreOfMass;
            seatG[s] = Jolt(v, state.PointNow(arm) - state.PointOldest(arm), window);
            most = MathF.Max(most, seatG[s]);
        }

        if (most >= v.Definition.Crashes.MinG)
        {
            var other = state.Other != 0 ? system.Find(new VehicleId(state.Other))?.Crash.Oldest ?? Vector3.Zero : Vector3.Zero;
            bool fresh = !state.Rising;
            state.Rise(g, other);
            for (int s = 0; s < seats.Count; s++) state.RiseSeat(s, seatG[s], seats[s].Position - v.Definition.CentreOfMass, fresh);
            return;
        }

        if (state.Rising) Impact(world, system, v, state, window);
        state.End();
    }

    /// <summary>
    /// The jolt (g) of a velocity <paramref name="change"/> over <paramref name="window"/> seconds: gravity's share taken out, the part along the
    /// body's up weighed by <see cref="CrashDefinition.VerticalShare"/>.
    /// </summary>
    static float Jolt(Vehicle v, Vector3 change, float window)
    {
        change += new Vector3(0, G * window, 0);
        var up = Vector3.Transform(Vector3.UnitY, v.Rotation);
        float vertical = Vector3.Dot(change, up);
        var flat = change - up * vertical;
        vertical *= v.Definition.Crashes.VerticalShare;
        return MathF.Sqrt(flat.LengthSquared() + vertical * vertical) / window / G;
    }

    /// <summary>
    /// An impact that ended (its peak and the velocities it began from in <paramref name="state"/>, the window <paramref name="window"/> seconds
    /// long): the peak cut to what the closing speed could give (<see cref="BounceCap"/>), then the vehicle's damage when its body touched
    /// something during it, and what it does to those it carries.
    /// </summary>
    void Impact(World world, VehicleSystem system, Vehicle v, CrashState state, float window)
    {
        var crash = v.Definition.Crashes;
        var before = state.Before;
        float closing = (before - state.OtherBefore).Length();
        float peak = MathF.Min(state.Peak, BounceCap * closing / (G * window));
        // A hull settling onto waves that just came under it (a load, coming into view) is no crash unless it hit something.
        if (v.SeaSettle > 0 && !state.Contact) return;

        Seated(world, v, state, window);
        if (peak < crash.MinG) return;

        if (state.Contact)
        {
            float excess = (peak - crash.MinG) * G * window / 10;   // metres per second
            float share = excess / crash.BreakSpeed;
            // The energy grows with the mass: a vehicle laden past its design load takes more, a light one less.
            // At the break speed it breaks: the damage that leaves it broken.
            system.Hurt(world, v, v.Definition.BrokenAt * v.Definition.Health * share * share * v.Mass / v.Definition.DesignMass, DamageCause.Crash,
                other: state.Struck.Vehicle, at: state.Struck.Speed > 0 ? state.Struck.At + v.Definition.CentreOfMass : null);
        }

        if (peak >= crash.RiderMinG) Jolt(world, v, (peak - crash.RiderMinG) / (crash.RiderFullG - crash.RiderMinG), before);
    }

    /// <summary>
    /// What the impact under way did to each seat's rider, by its own seat point's peak jolt and the velocity that point had before it (the
    /// rider goes on at that when thrown), its velocity change at most <see cref="BounceCap"/> times the point's closing speed as the body's.
    /// </summary>
    void Seated(World world, Vehicle v, CrashState state, float window)
    {
        var crash = v.Definition.Crashes;
        var table = world.Characters;
        for (int s = 0; s < v.Riders.Length && s < v.Definition.Seats.Count; s++)
        {
            if (!table.TryResolveNext(v.Riders[s], out int slot) || table.Cold(slot) is not { } cold) continue;

            var before = state.SeatBefore(s);
            float peak = MathF.Min(state.SeatPeak(s), BounceCap * (before - state.OtherBefore).Length() / (G * window));
            if (peak >= crash.RiderMinG) Jolt(world, v, s, slot, cold, (peak - crash.RiderMinG) / (crash.RiderFullG - crash.RiderMinG), before);
            else if (peak >= crash.MinG && crash.RiderMinG > crash.MinG) Shake(world, v, s, slot, cold, (peak - crash.MinG) / (crash.RiderMinG - crash.MinG), before);
        }
    }

    /// <summary>
    /// A jolt under the riders' least (<paramref name="share"/> 0 at the vehicle's least, 1 at theirs) hurts nobody, but may throw one who is
    /// down out of an open seat: nothing holds it and it does not hold on (a chance of <see cref="LimpChanceLeast"/>, rising to certain).
    /// </summary>
    void Shake(World world, Vehicle v, int s, int slot, CharacterCold cold, float share, Vector3 before)
    {
        if (v.Definition.Seats[s].Secured || cold.Medical is not { Incapacitated: true }) return;

        if (Roll(world, v.Riders[s], 3) < LimpChanceLeast + (1 - LimpChanceLeast) * Math.Clamp(share, 0, 1)) ThrowOut(world, v, s, slot, cold, before, LeaveReason.Shake);
    }

    /// <summary>
    /// The jolt of <paramref name="share"/> (0 at the riders' least, 1 at the full, more past it) through the rider of seat <paramref name="s"/>,
    /// whose seat moved at <paramref name="before"/> until it.
    /// </summary>
    void Jolt(World world, Vehicle v, int s, int slot, CharacterCold cold, float share, Vector3 before)
    {
        Injure(world, v, slot, cold, share);
        bool open = !v.Definition.Seats[s].Secured, down = cold.Medical is { Incapacitated: true };
        // One who is down is thrown from an open seat and stays in a held one (where a seat keeps one who is down at all).
        if (down && (open || !VehicleRiders.KeepsDown(v, s)) || open && Roll(world, v.Riders[s], 3) < MathF.Min(1, share))
            ThrowOut(world, v, s, slot, cold, before, LeaveReason.Jolt);
    }

    /// <summary>
    /// The jolt of <paramref name="share"/> (0 at the riders' least, 1 at the full, more past it) through those standing on
    /// <paramref name="v"/>'s deck, who moved at <paramref name="before"/> until it.
    /// </summary>
    void Jolt(World world, Vehicle v, float share, Vector3 before)
    {
        var table = world.Characters;
        foreach (var id in v.Aboard.ToArray())
        {
            if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { } cold) continue;

            Injure(world, v, slot, cold, share);
            if (cold.Medical is { Incapacitated: true } || Roll(world, id, 1) < MathF.Min(1, share)) VehicleDecks.Knock(world, v, slot, cold, before);
        }
    }

    /// <summary>
    /// The rider in <paramref name="slot"/> hurt or not by a jolt of <paramref name="share"/>: hurt with a chance of a quarter plus three quarters
    /// of the share (certain from the full jolt), by the full jolt's blunt damage times the share (growing on past the full jolt, up to
    /// <see cref="MaxShare"/> times it: a harder crash hurts more) times 0.5 to 1.5.
    /// </summary>
    void Injure(World world, Vehicle v, int slot, CharacterCold cold, float share)
    {
        var id = world.Characters.IdOf(slot);
        if (Roll(world, id, 0) >= HurtChanceLeast + HurtChanceSpread * MathF.Min(1, share)) return;

        float blunt = v.Definition.Crashes.RiderBlunt * MathF.Min(MaxShare, share) * (BluntLeast + Roll(world, id, 2));
        if (blunt <= 0) return;

        if (CombatTrace.On) CombatTrace.Harmed(world, slot, CombatTrace.Harm.Crash);
        VehicleInjuries.Hurt(world, data, slot, cold, new HitDamage(0, blunt, 0), 2, 0);
    }

    /// <summary>
    /// The rider in <paramref name="slot"/> falls with a balanced vehicle going at <paramref name="speed"/>: hurt as by a jolt
    /// (<see cref="Injure"/>) whose share is 0 at the balance's safe speed and 1 at its hurt speed.
    /// </summary>
    public void Fall(World world, Vehicle v, BalanceDefinition balance, int slot, CharacterCold cold, float speed)
    {
        float share = (speed - balance.SafeSpeed) / (balance.HurtSpeed - balance.SafeSpeed);
        if (share > 0) Injure(world, v, slot, cold, share);
    }

    /// <summary>
    /// A rider in an open seat the jolt downed or threw (<see cref="SeatDefinition.Secured"/>, a chance of the jolt's share), leaves its seat
    /// over the body (its seat lifted by the body's height: not its exit beside it, which in a head-on hit lies against or in what was hit), down
    /// for <see cref="CrashDefinition.ThrownSeconds"/> at least, flung on at <paramref name="before"/> once its ragdoll starts.
    /// </summary>
    static void ThrowOut(World world, Vehicle v, int seat, int slot, CharacterCold cold, Vector3 before, LeaveReason why)
    {
        var place = v.Definition.Seats[seat];
        // An air vehicle's frame has a rotor over it and nothing beside its seat: its rider goes out by the seat's side.
        var over = v.Flight is null ? place.Position + new Vector3(0, v.Definition.Size.Y, 0)
            : place.Position with { X = (place.Side == 0 ? -1 : place.Side) * (v.Definition.Size.X / 2 + AirThrowClearance) };
        var at = v.Position + Vector3.Transform(over, v.Rotation);
        world.SystemOf<VehicleSystem>()?.Lost(world, v, slot);
        VehicleRiders.Throw(world, v, seat, slot, cold, at, before, FlightFalls.Down(world, at, before.Y, v.Definition.Crashes.ThrownSeconds), why);
    }

    /// <summary>
    /// The crash's roll <paramref name="which"/> for the character <paramref name="id"/> this tick, 0 to 1.
    /// </summary>
    float Roll(World world, CharacterId id, ulong which) =>
        Rng.Float(Rng.Hash(world.Seed, Rng.Key(id), rolls, (ulong)world.Tick * 4 + which));
}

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
