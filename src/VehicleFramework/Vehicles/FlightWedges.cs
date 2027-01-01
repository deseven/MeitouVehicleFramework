using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Air vehicles sent together by one move order, flying as a wedge: the leader first, its followers'
/// places behind it and their places where the order points.
/// </summary>
internal sealed class FlightWedge
{
    /// <summary>
    /// Its members by place: the leader, then the rows behind it from left to right.
    /// </summary>
    public readonly List<Vehicle> Members = [];
    /// <summary>
    /// The one the others keep their places off (the first member when it was formed).
    /// </summary>
    public Vehicle Leader = null!;
    /// <summary>
    /// A member taken out of the world on the way (null: none).
    /// </summary>
    public Vehicle? Removed;
    /// <summary>
    /// The speed the leader keeps to now (units per second), eased from tick to tick.
    /// </summary>
    public float Pace;
    public readonly Dictionary<Vehicle, Vector3> Places = [];
}

/// <summary>
/// Air vehicles flying together: the ones one move order sends form a wedge (one ahead,
/// two behind it either side, three behind those), each sent to its place of that wedge at the order's point. On the way a follower
/// keeps its place off the leader (<see cref="FlightState.Slot"/>), the leader keeps to what its slowest member is taken at (what it makes, less by its speed limit) and waits for
/// one that falls behind or is not up yet (<see cref="FlightState.WedgeCap"/>). Any two air vehicles close in the air push each other
/// apart (<see cref="FlightState.Avoid"/>). Not saved: after a load each flies to its own place. Serial phases.
/// </summary>
internal sealed class FlightWedges
{
    /// <summary>
    /// The gap between neighbours of a row and between rows, in the largest lifting rotor's radii: more behind than beside, for the
    /// room a follower needs when the one ahead brakes.
    /// </summary>
    const float GapRadii = 3.4f, RowRadii = 5;
    /// <summary>
    /// The share of its slowest member's speed the leader keeps to (the rest is for the followers to close up with), how far behind
    /// its place a follower may be before the leader slows for it and the distance over which that takes the leader down to
    /// <see cref="WaitShare"/> of its speed (units), and the speed it keeps to while a member is not on its way yet (units per second).
    /// </summary>
    const float LeadShare = 0.85f, LagSlack = 150, LagSpan = 600;
    /// <summary>
    /// How fast the leader's pace comes down and goes up (units per second squared): eased, so it does not answer every sway of a
    /// follower.
    /// </summary>
    const float PaceDown = 80, PaceUp = 25;
    /// <summary>
    /// Keeping apart: the room two keep between their rotors' sweeps (a share of both radii more, and units), the seconds ahead their
    /// places are compared at, the height apart past which they do not meet (units), the speed away per unit too near (per second)
    /// and the most (units per second).
    /// </summary>
    const float ApartShare = 1.15f, ApartMargin = 50, ApartSeconds = 1.5f, ApartHeight = 400, ApartGain = 2.5f, ApartMost = 220;
    /// <summary>
    /// One over the other: the height apart (units) the lower one stays under the upper one and the upper one over the lower one
    /// while their sweeps overlap from above.
    /// </summary>
    const float StackGap = 130;
    /// <summary>
    /// The room past both rotors' sweeps one in the air keeps from one that stands (units).
    /// </summary>
    const float ApartStanding = 10;

    readonly Dictionary<int, FlightWedge> _wedges = [];

    /// <summary>
    /// How many wedges fly (for the state hash).
    /// </summary>
    public int Count => _wedges.Count;

    /// <summary>
    /// The wedge <paramref name="v"/> flies in and its place in it (0: the leader), or null.
    /// </summary>
    public (FlightWedge Wedge, int Place)? Of(Vehicle v) =>
        _wedges.TryGetValue(v.Convoy, out var wedge) && wedge.Members.IndexOf(v) is >= 0 and var place ? (wedge, place) : null;

    /// <summary>
    /// Sends <paramref name="air"/> (two or more air vehicles of convoy <paramref name="convoy"/>) to <paramref name="target"/> as a
    /// wedge pointing the way they go (from their middle): the nearest to the target leads and goes to the point itself, the others
    /// take the rows behind it as they stand, from left to right, each sent to its place. The same ones sent again keep their places.
    /// </summary>
    public void Form(World world, VehicleSystem system, IReadOnlyList<Vehicle> air, Vector3 target, int convoy, bool steer)
    {
        var old = _wedges.FirstOrDefault(w => w.Value.Members.Count == air.Count && air.All(w.Value.Members.Contains));
        if (old.Value is not null) _wedges.Remove(old.Key);
        foreach (var key in _wedges.Where(w => w.Value.Members.Any(air.Contains)).Select(w => w.Key).ToList()) _wedges.Remove(key);

        var middle = air.Aggregate(Vector2.Zero, (sum, v) => sum + Flat(v.Position)) / air.Count;
        var way = Flat(target) - middle;
        var ahead = way.LengthSquared() > 1 ? Vector2.Normalize(way) : Vector2.UnitY;
        var right = new Vector2(ahead.Y, -ahead.X);

        var wedge = new FlightWedge();
        if (old.Value is not null) wedge.Members.AddRange(old.Value.Members);
        else
        {
            var byFront = air.OrderByDescending(v => Vector2.Dot(Flat(v.Position), ahead)).ThenBy(v => v.Id.Value).ToList();
            for (int row = 0, taken = 0; taken < byFront.Count; taken += row + 1, row++)
                wedge.Members.AddRange(byFront.Skip(taken).Take(row + 1).OrderBy(v => Vector2.Dot(Flat(v.Position), right)).ThenBy(v => v.Id.Value));
        }

        float widest = air.Max(v => v.Definition.Flight!.Sweep), gap = GapRadii * widest, behind = RowRadii * widest;
        for (int row = 0, taken = 0; taken < wedge.Members.Count; taken += row + 1, row++)
        {
            int count = Math.Min(row + 1, wedge.Members.Count - taken);
            for (int k = 0; k < count; k++)
            {
                var v = wedge.Members[taken + k];
                var at = Flat(target) + right * (gap * (k - (count - 1) / 2f)) - ahead * (behind * row);
                var place = row == 0 ? target : new Vector3(at.X, world.Walkability.GroundHeight(at.X, at.Y, target.Y), at.Y);
                wedge.Places[v] = place;
                VehicleDeckRoutes.Start(world, system, v, place, steer);
                v.Flight!.Together = target;
            }
        }

        wedge.Leader = wedge.Members[0];
        _wedges[convoy] = wedge;
    }

    /// <summary>
    /// Takes <paramref name="v"/> out of its wedge (it was removed).
    /// </summary>
    public void Forget(Vehicle v)
    {
        foreach (var wedge in _wedges.Values)
            if (wedge.Members.Remove(v) && wedge.Places.Remove(v)) wedge.Removed ??= v;
    }

    /// <summary>
    /// Before the pilots fly: what each air vehicle's pilot is to keep to this tick. A wedge lasts while its leader and one more are
    /// on their way; a member that arrived or got another order has left it. One lost on the way (its pilot gone, broken, falling,
    /// stopped, out of fuel, not able to take off, removed) stops the others where they are, as a convoy's does: returned with the text for
    /// the player. All of them stopped at once is the player's stop, and no loss.
    /// </summary>
    public List<(Vehicle Lost, string Text)> Step(IReadOnlyList<Vehicle> vehicles, float dt, Func<Vehicle, string> who)
    {
        var told = new List<(Vehicle Lost, string Text)>();
        foreach (var v in vehicles)
            if (v.Flight is { } f)
            {
                (f.Slot, f.SlotVelocity, f.WedgeCap, f.Avoid, f.Ceiling, f.Under) = (null, Vector2.Zero, float.MaxValue, Vector2.Zero, float.MaxValue, float.MinValue);
                (f.Flock, f.FlockHalf, f.FlockBehind, f.LeaderRaises, f.FlockTall) = (null, 0, 0, false, float.MinValue);
                if (f.Phase != FlightPhase.Cruise) f.Limit = float.MaxValue;
            }

        foreach (var (convoy, wedge) in _wedges.ToList())
        {
            wedge.Members.RemoveAll(v => v.Convoy != convoy || v.Route.Goal is null && v.Route.Reached);
            var lost = wedge.Removed ?? wedge.Members.FirstOrDefault(Lost);
            if (lost is not null && !wedge.Members.All(v => v.Route.Goal is null))
            {
                foreach (var v in wedge.Members) v.Route.Set(null);

                _wedges.Remove(convoy);
                told.Add((lost, lost.Broken ? Texts.Tr("The flight stopped: {1} is broken.", lost.Definition.Text(lost.Definition.Name))
                    : lost.Driver.IsNone ? Texts.Tr("The flight stopped: {1} lost its pilot.", lost.Definition.Text(lost.Definition.Name))
                    : lost.Lacking is { } lacking ? VehicleSystem.StoppedText(lost, lacking, flight: true)
                    : lost.Plug is not null ? Texts.Tr("The flight stopped: {1} is plugged in.", lost.Definition.Text(lost.Definition.Name))
                    : lost.Flight is { Stuck: true } ? Texts.Tr("The flight stopped: {1} got stuck.", who(lost))
                    : Texts.Tr("The flight stopped: {1} dropped out.", who(lost))));
                continue;
            }

            wedge.Members.RemoveAll(Lost);
            var leader = wedge.Leader;
            if (wedge.Members.Count < 2 || !wedge.Members.Contains(leader))
            {
                _wedges.Remove(convoy);
                continue;
            }

            Lead(wedge, leader, dt);
        }

        Apart(vehicles);
        return told;
    }

    /// <summary>
    /// Whether <paramref name="v"/>, a wedge's member, is no longer on its way without having arrived.
    /// </summary>
    static bool Lost(Vehicle v) =>
        !v.Able || v.Route.Goal is null || v.Flight is not { Phase: not FlightPhase.Falling };

    /// <summary>
    /// The followers' places off <paramref name="leader"/> as it is now, and the speed it keeps to for them.
    /// </summary>
    static void Lead(FlightWedge wedge, Vehicle leader, float dt)
    {
        var to = Flat(wedge.Places[leader] - leader.Position);
        var ahead = to.LengthSquared() > 1 ? Vector2.Normalize(to) : new Vector2(MathF.Sin(leader.Yaw), MathF.Cos(leader.Yaw));
        bool leading = leader.Flight!.Phase == FlightPhase.Cruise;
        float slowest = float.MaxValue, lag = 0;
        bool waiting = false;
        foreach (var v in wedge.Members)
        {
            slowest = MathF.Min(slowest, MathF.Min(v.Makes, v.SpeedCap));
            if (v == leader) continue;

            var slot = leader.Position + wedge.Places[v] - wedge.Places[leader];
            if (v.Flight!.Phase != FlightPhase.Cruise)
            {
                waiting = true;
                continue;
            }

            // Its place is off the leader once that one is on its way; until then it flies to its own place of the order.
            // What the leader asked for last tick, not what it makes yet: a follower brakes with it, not a second after it. Until
            // the leader is on its way a follower that is up waits where it is: off on its own leg it crossed the others' ways.
            if (leading) (v.Flight.Slot, v.Flight.SlotVelocity) = (slot, leader.Flight.Velocity);
            else v.Flight.WedgeCap = 0;
            lag = MathF.Max(lag, Vector2.Dot(Flat(slot - v.Position), ahead));
        }

        // One unit: the leader bends and goes up for them all, as wide and as far back as they fly.
        var across = new Vector2(ahead.Y, -ahead.X);
        var followers = wedge.Members.Where(v => v != leader && v.Flight!.Phase == FlightPhase.Cruise).ToList();
        (leader.Flight.Flock, leader.Flight.FlockHalf, leader.Flight.FlockBehind) = (followers, 0, 0);
        foreach (var v in followers)
        {
            var off = Flat(v.Position - leader.Position);
            leader.Flight.FlockHalf = MathF.Max(leader.Flight.FlockHalf, MathF.Abs(Vector2.Dot(off, across)));
            leader.Flight.FlockBehind = MathF.Max(leader.Flight.FlockBehind, -Vector2.Dot(off, ahead));
            (v.Flight!.LeaderRaises, v.Flight.FlockTall) = (leader.Flight.Raises, leader.Flight.TallFloor);
        }

        // One ceiling for all of them: the highest any of them holds.
        float hold = wedge.Members.Max(v => v.Flight!.Hold), tall = wedge.Members.Max(v => v.Flight!.Tall);
        foreach (var v in wedge.Members)
            if (v.Flight!.Phase == FlightPhase.Cruise) (v.Flight.Hold, v.Flight.Tall) = (hold, tall);

        // It stops for one not up yet or far behind its place, and goes on once that one has closed up.
        float aim = waiting ? 0 : slowest * LeadShare * Math.Clamp(1 - (lag - LagSlack) / LagSpan, 0, 1);
        wedge.Pace = aim < wedge.Pace ? MathF.Max(aim, wedge.Pace - PaceDown * dt) : MathF.Min(aim, wedge.Pace + PaceUp * dt);
        leader.Flight.WedgeCap = wedge.Pace;
    }

    /// <summary>
    /// Any two air vehicles in the air whose rotors' sweeps come too near each other push each other apart over the ground (one
    /// standing only pushes), and while one is over the other the lower one does not rise into it nor the upper one sink onto it.
    /// </summary>
    static void Apart(IReadOnlyList<Vehicle> vehicles)
    {
        for (int i = 0; i < vehicles.Count; i++)
        {
            if (vehicles[i] is not { Flight: { } fa, Carrier: null } a) continue;

            for (int j = i + 1; j < vehicles.Count; j++)
            {
                if (vehicles[j] is not { Flight: { } fb, Carrier: null } b || !fa.Flown && !fb.Flown) continue;
                if (MathF.Abs(a.Position.Y - b.Position.Y) > ApartHeight) continue;

                // As they are, or as they will be shortly: whichever is nearer.
                var now = Flat(a.Position) - Flat(b.Position);
                var off = Flat(a.Position + a.Velocity * ApartSeconds) - Flat(b.Position + b.Velocity * ApartSeconds);
                if (now.Length() < off.Length()) off = now;

                // From one that stands, rotor by rotor and a little: it comes down beside it.
                float room = fa.Flown && fb.Flown ? Room(a, b) : a.Definition.Flight!.Sweep + b.Definition.Flight!.Sweep + ApartStanding;
                float far = off.Length();
                if (far >= room) continue;

                if (now.Length() < room)
                {
                    var (low, high) = a.Position.Y < b.Position.Y ? (a, b) : (b, a);
                    low.Flight!.Ceiling = MathF.Min(low.Flight.Ceiling, high.Position.Y - StackGap);
                    high.Flight!.Under = MathF.Max(high.Flight.Under, low.Position.Y + StackGap);
                }

                // Right over each other: the lower id goes east.
                var away = far > 1 ? off / far : Vector2.UnitX;
                var push = away * MathF.Min(ApartMost, (room - far) * ApartGain);

                // One over its landing spot, or on its way to it, keeps its way: the other one makes room.
                bool aLands = fa.Spot is not null, bLands = fb.Spot is not null;
                if (fa.Flown && !(aLands && !bLands && fb.Flown)) fa.Avoid += aLands == bLands ? push : 2 * push;
                if (fb.Flown && !(bLands && !aLands && fa.Flown)) fb.Avoid -= aLands == bLands ? push : 2 * push;
            }
        }
    }

    /// <summary>
    /// The room two air vehicles keep between their middles in the air (units).
    /// </summary>
    internal static float Room(Vehicle a, Vehicle b) =>
        (a.Definition.Flight!.Sweep + b.Definition.Flight!.Sweep) * ApartShare + ApartMargin;

    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
