using System.Globalization;
using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One tick of a column of hulls (<see cref="Sail"/>). The members share the leader's planned route (<see cref="HullRoute"/>) and one formation
/// (<see cref="HullFormation"/>), measured back along the route from its head. They set off one at a time (<see cref="SetOff"/>): the
/// leader at once; each next hull of the column once the one before it is in its place and its own has come up to it; a flanker once the
/// hull it flanks is in its place. Each makes all the speed it has until it is in its place (the leader's: the foremost, far enough ahead
/// for the next one's place to have reached that one); from then the leader keeps to <see cref="AssemblyShare"/> of the slowest member's
/// speed. Those whose turn has not come lie still, closed water for the others' ways (the route was searched round them). A hull under way
/// comes to its place and keeps it (<see cref="Keep"/>); none runs up on another (<see cref="KeepClear"/>). Once all are in their places
/// the formation is formed: from then on its head is where the slowest member is, which sails as fast as it goes, eases off while one is
/// behind its place, and waits for one far behind (<see cref="Pace"/>). At the route's end each hull stops at its own place.
/// </summary>
internal sealed class HullColumn
{
    /// <summary>
    /// How far ahead a hull's path is laid (units, and seconds of its speed), and how far the water beside the route is looked at past the
    /// formation's half width.
    /// </summary>
    const float PathAhead = 500, PathSeconds = 15, RoomMore = 40;

    /// <summary>
    /// How fast a flanker tucks in astern of its hull where the water is narrow and comes out again (per second), how far ahead it
    /// looks for that (seconds of the formation's speed, and units), how much more water it wants before it comes out (units), how
    /// much water past its own width a hull keeps to its side, and how far along the route a hull's own place is off its slot (a share
    /// of the gap astern).
    /// </summary>
    const float WideRate = 0.1f, WideSeconds = 12, WideAhead = 150, WideMore = 20, SeaRoom = 10;

    /// <summary>
    /// The pace: how far behind its place a hull may be, past what its own speed makes up in <see cref="CatchSeconds"/>, before the
    /// slowest one eases off (units), over how much more it comes down to
    /// <see cref="LagShare"/> of its speed, from how far behind it slows further and where it waits, how fast its share changes (per
    /// second), and the seconds it waits before the one behind counts as stuck.
    /// </summary>
    const float LagFree = 60, LagSpan = 400, LagShare = 0.5f, LagWait = 1000, LagStop = 1500, ShareRate = 0.05f, StrandSeconds = 120, CatchSeconds = 10;

    /// <summary>
    /// Keeping its place: how much faster than the formation a hull goes per unit behind its place (per second), no faster than it
    /// stops for its place again on this braking (units per second squared: far behind it makes all the speed it has), how much
    /// slower ahead of it at most (units per second), the share of the formation's speed it keeps ahead of its place, the gap it keeps
    /// behind another of its column in its water (units) and how much faster than that one it may close per unit of gap past it (per
    /// second).
    /// </summary>
    const float StationGain = 0.12f, CloseEase = 2, MostCloser = 60, AheadShare = 0.5f, ClearGap = 40, ClearRate = 0.3f;

    /// <summary>
    /// Coming to its place: how far off its line a hull finds a way of its own to it (units past its half width) and how near it
    /// follows the line again, how far ahead of it along the line it heads at least (or 1.5 of its length), the seconds of the formation's
    /// speed it heads ahead of its place, how far that point moves before it searches again, and the seconds it finds its own way after
    /// backing off something.
    /// </summary>
    const float JoinFar = 120, JoinNear = 50, JoinAhead = 200, JoinSeconds = 8, JoinMove = 120, JoinAfterStuck = 8;

    /// <summary>
    /// How near the route's end the formation's head counts as there, and how far past its last place and half its length a hull's
    /// path is laid (units).
    /// </summary>
    const float EndNear = 150, PastEnd = 40;

    /// <summary>
    /// The lanes (<see cref="Lane"/>): how far behind its place along the route past its own length a flanker takes the outer lane
    /// (units), how near its place it comes in, how near its place astern a crossing flanker goes over, and how fast a hull's line
    /// slides sideways (a share of its speed, and the least speed counted).
    /// </summary>
    const float WaitOut = 150, WaitIn = 60, CrossNear = 50, LaneShare = 0.3f, LaneLeast = 20;

    /// <summary>
    /// Coming together: the share of the slowest member's speed the leader keeps to until all are in their places, and how near
    /// its place a hull counts as in it (units). Arriving: how hard a hull brakes to its last place (units per second squared), how
    /// near it the slowest speed it comes in at applies, that speed, the water between two hulls of the column at the route's end,
    /// and over how much of the way to it they close up to that (units).
    /// </summary>
    const float AssemblyShare = 0.5f, FormedGap = 80, ArriveEase = 2, ArriveNear = 8, ArriveCreep = 4, ArriveGap = 150, CloseOver = 1500;

    /// <summary>
    /// How far off the route a hull of the column takes its flankers with it at most (units), over how long (s), and how near the
    /// route its line must be for its flankers to come in beside it.
    /// </summary>
    const float DriftMost = 250, DriftSeconds = 3, SettledNear = 30;

    /// <summary>
    /// The length (units) of the line laid ahead of a leader steered by hand, and the seconds over which the formation's speed follows its
    /// head's.
    /// </summary>
    const float PinnedLine = 5000, SpeedSeconds = 2;

    /// <summary>
    /// How near its place across the route (units) a flanker is abreast of it, the share of the slowest member's speed under which the
    /// formation counts as stalled, the share of its own speed a hull finding its own way at least keeps to, how far ahead along the
    /// line it heads at least (its lengths), the seconds between trace lines, and the distance (units) that stands for no end to a path.
    /// </summary>
    const float AbreastNear = 5, StrandShare = 0.02f, OwnCapShare = 0.3f, JoinLengths = 1.5f, TraceEvery = 5, FarBeyond = 1e6f;

    readonly VehicleColumn _column;
    readonly Vehicle _leader;
    readonly Func<float, float, float>? _terrain;
    readonly float _dt;
    readonly Dictionary<Vehicle, HullFormation.Slot> _layout;
    /// <summary>
    /// The route's length, the depth every member has water in, and how far to each side the water is looked at (units).
    /// </summary>
    readonly float _length, _depth, _most;
    /// <summary>
    /// The member the others keep their places by: the slowest (of several, the largest), which sails the route as fast as it goes.
    /// </summary>
    readonly Vehicle _slowest;
    /// <summary>
    /// By row (<see cref="HullFormation.Slot.Rank"/>): how much longer it is for its flankers tucked in astern, and how far off the route
    /// to its right its hull of the column sails (units).
    /// </summary>
    readonly float[] _stretch, _drift;
    /// <summary>
    /// How far behind the head the last hull ends (units).
    /// </summary>
    float _deepest;
    /// <summary>
    /// How far the hindmost is behind what its speed makes up, which one that is, and whether all are in their places.
    /// </summary>
    float _worst;
    Vehicle? _hindmost;
    bool _formed = true;

    HullColumn(VehicleColumn column, Vehicle leader, Dictionary<Vehicle, HullFormation.Slot> layout, Func<float, float, float>? terrain, float dt)
    {
        (_column, _leader, _layout, _terrain, _dt) = (column, leader, layout, terrain, dt);
        _length = column.Pinned ? float.MaxValue : column.Arc[^1];
        _depth = column.Members.Max(m => HullPassage.HoldOf(m).Depth);
        _most = layout.Values.Max(s => MathF.Abs(s.Side)) + column.Members.Max(m => m.Definition.Size.X) / 2 + SeaRoom + RoomMore;
        _slowest = column.Members.OrderBy(v => v.Ceiling).ThenByDescending(v => v.Definition.Size.X * v.Definition.Size.Z).ThenBy(v => v.Id.Value).First();
        _stretch = new float[layout.Values.Max(s => s.Rank) + 1];
        _drift = new float[_stretch.Length];
    }

    /// <summary>
    /// The column's tick. While they wait for steam (<see cref="Vehicle.Awaits"/>) nothing of it goes on, nor any of its clocks: only the route is
    /// taken.
    /// </summary>
    internal static void Sail(VehicleColumn column, Vehicle leader, Func<float, float, float>? terrain, float dt)
    {
        if (leader.Awaits && column.Routed || !TakeRoute(column, leader) || leader.Awaits) return;

        if (column.Layout is null || column.Layout.Count != column.Members.Count || column.Members.Any(v => !column.Layout.ContainsKey(v)))
            (column.Layout, column.Sequence) = HullFormation.Layout(column, column.Members.ToDictionary(v => v, v => column.State(v).Across),
                column.Pinned ? null : column.Members.ToDictionary(v => v, v => column.State(v).Arc));

        new HullColumn(column, leader, column.Layout, terrain, dt).Step();
    }

    /// <summary>
    /// The column's route taken from the leader's own way once that is found (again after each new order), or, while the leader is
    /// steered by hand, a line ahead of it; false while there is none yet (everyone lies still, and nobody searches a way of its own).
    /// With a new route the formation is laid out.
    /// </summary>
    static bool TakeRoute(VehicleColumn column, Vehicle leader)
    {
        var route = leader.Route;
        column.Pinned = route.Steering && route.Goal is not null;
        if (column.Pinned)
        {
            var at = Flat(leader.Position);
            var ahead = Nose(leader);
            HullRoute.Lay(column, [at, at + ahead * PinnedLine]);
            column.Routed = false;
            if (column.Layout is null) (column.Layout, column.Sequence) = HullFormation.Layout(column, column.Members.ToDictionary(v => v, _ => 0f), null);
            foreach (var state in column.Followers.Values) state.At = 0;

            return true;
        }

        // The leader let go of the helm and lies where it was brought: so do the others.
        if (!column.Routed && VehicleColumns.Done(leader))
        {
            foreach (var v in column.Members.Skip(1))
                if (!VehicleColumns.Done(v)) v.Route.Arrive(v);

            return false;
        }

        bool fresh = !route.Trailing && route.Chase is null && route.Path.Count > 1 && !route.Stale && route.Request == 0;
        if (!fresh && column.Routed) return true;
        if (!fresh)
        {
            foreach (var v in column.Members.Skip(1))
            {
                v.Route.Trail([v.Position], [], FarBeyond);
                column.Followers[v].Cap = 0;
            }

            return false;
        }

        HullRoute.Lay(column, [.. route.Path.Skip(Math.Max(0, route.Next - 1)).Select(Flat)]);
        var across = new Dictionary<Vehicle, float>();
        var arcs = new Dictionary<Vehicle, float>();
        foreach (var v in column.Members)
        {
            var state = column.State(v);
            state.At = 0;
            (arcs[v], across[v]) = HullRoute.Along(column, Flat(v.Position), ref state.At);
            (state.Started, state.Own, state.Joined, state.Cross, state.Aside, state.Farthest, state.Still) = (false, false, false, false, 0, float.MinValue, 0);
        }

        (column.Layout, column.Sequence) = HullFormation.Layout(column, across, arcs);
        (column.Routed, column.Speed, column.Stranded) = (true, 0, 0);
        RouteTrace.Write($"column route {column.Trail.Count} points, {column.Arc[^1]:0} long; "
            + string.Join(", ", column.Members.Select(v => $"{v.Definition.Id}#{v.Id.Value} side {column.Layout[v].Side:0} back {column.Layout[v].Back:0} makes {v.Ceiling:0}")));
        return true;
    }

    void Step()
    {
        LookRound();
        _column.Clock += _dt;
        var pace = PlaceHead();
        foreach (var v in _column.Members)
        {
            if (_layout[v].Side == 0 || VehicleColumns.Done(v)) continue;

            // The hull it flanks is still sliding over to the column's line: the flanker keeps to the outer lane until it is there.
            var flanked = _column.Sequence.FirstOrDefault(m => _layout[m].Rank == _layout[v].Rank);
            bool settled = flanked is null || VehicleColumns.Done(flanked) || MathF.Abs(_column.State(flanked).Line) < SettledNear;
            Lane(v, _column.State(v), _drift[_layout[v].Rank], settled);
        }

        SetOff();
        foreach (var v in _column.Members)
            if (!VehicleColumns.Done(v)) Drive(v, _column.State(v), pace);

        KeepClear();
        _column.Formed |= _formed;
        _column.LeaderCap = _column.Head.Cap;
        _column.Stretch = _worst;
        if (!_column.Pinned) Pace();

        if (RouteTrace.On) Trace(pace);
    }

    /// <summary>
    /// Where each is, whether a flanker has the water for its side over the stretch ahead, and what that makes of the formation.
    /// </summary>
    void LookRound()
    {
        foreach (var v in _column.Members)
        {
            var f = _column.State(v);
            var slot = _layout[v];
            (f.Arc, f.Across) = HullRoute.Along(_column, Flat(v.Position), ref f.At);
            if (slot.Side != 0)
            {
                float room = float.MaxValue, needed = MathF.Abs(slot.Side) + v.Definition.Size.X / 2 + SeaRoom + (f.Wide < 1 ? WideMore : 0);
                for (float arc = f.Arc; arc <= f.Arc + WideAhead + _column.Speed * WideSeconds; arc += HullRoute.Step)
                    room = MathF.Min(room, slot.Side > 0 ? Water(arc).Right : Water(arc).Left);

                float wide = room >= needed ? 1 : 0;
                f.Wide = f.Started ? f.Wide + Math.Clamp(wide - f.Wide, -WideRate * _dt, WideRate * _dt) : wide;
            }
            else f.Wide = 1;

            // Its line starts where it is.
            if (!f.Started || !f.Released) f.Line = WithinLanes(f.Across);
            f.Started = true;
            _stretch[slot.Rank] = MathF.Max(_stretch[slot.Rank], (1 - f.Wide) * slot.Tuck);

            // The flankers of a hull of the column keep their places by where it sails, not by where it should: beside the route by
            // as much as it is.
            if (slot.Side == 0 && slot.Rank > 0 && f.Released)
            {
                f.Drift += (Math.Clamp(f.Across, -DriftMost, DriftMost) - f.Drift) * MathF.Min(1, _dt / DriftSeconds);
                _drift[slot.Rank] = f.Drift;
            }
        }

        _deepest = _layout.Values.Max(s => s.Back) + _stretch.Sum() + _column.Members.Max(m => m.Definition.Size.Z) + HullFormation.TuckGap;
    }

    (float Left, float Right) Water(float arc) => _terrain is null ? (_most, _most) : HullRoute.Room(_column, _terrain, arc, _depth, _most);

    /// <summary>
    /// <paramref name="across"/> the route, as far as the formation's lanes go.
    /// </summary>
    float WithinLanes(float across) => Math.Clamp(across, -_most - HullFormation.FlankGap, _most + HullFormation.FlankGap);

    /// <summary>
    /// How far behind the formation's head <paramref name="v"/>'s place is now (units).
    /// </summary>
    float Back(Vehicle v)
    {
        var slot = _layout[v];
        if (_column.State(v).Cross) return _deepest + v.Definition.Size.Z / 2;   // crossing to its side: astern of them all

        // Coming to the route's end they close up: each gap of the column down to ArriveGap.
        float back = slot.Back + (1 - _column.State(v).Wide) * slot.Tuck - slot.Rank * (HullFormation.AsternGap - ArriveGap) * _column.Close;
        // A row lies farther back by what the rows ahead of it are stretched: their flankers tucked in astern.
        for (int r = 0; r < slot.Rank; r++) back += _stretch[r];

        // Its distance to the one ahead sways, its own way; not the slowest one's, by which the others keep their places (they
        // would all sway as one).
        return v != _slowest ? back + HullFormation.Sway / 2 * HullFormation.AsternGap * DriverHabits.Wave(v, 6, _column.Clock) : back;
    }

    /// <summary>
    /// How far to the route's right its place is now (units): a flanker's distance to the hull it flanks sways too.
    /// </summary>
    float Side(Vehicle v, VehicleColumn.Follower f)
    {
        var slot = _layout[v];
        return slot.Side == 0 ? 0 : (slot.Side + MathF.Sign(slot.Side) * HullFormation.Sway * slot.Play * DriverHabits.Wave(v, 9, _column.Clock)) * f.Wide + _drift[slot.Rank];
    }

    /// <summary>
    /// Puts the formation's head where the hull it goes by has it, and says which one that is: the leader while they come together, then
    /// the slowest (steered by hand: the leader).
    /// </summary>
    Vehicle PlaceHead()
    {
        var pace = _column.Pinned || !_column.Formed ? _leader : _slowest;
        if (VehicleColumns.Done(pace)) (_column.Reference, _column.Speed) = (_length, 0);
        else
        {
            _column.Reference = MathF.Min(_length, _column.State(pace).Arc + Back(pace));
            _column.Speed += (MathF.Max(0, pace.GroundSpeed) - _column.Speed) * MathF.Min(1, _dt / SpeedSeconds);
        }

        _column.Ending = _length - _column.Reference < EndNear;
        _column.Close = Math.Clamp(1 - (_length - _column.Reference - EndNear) / CloseOver, 0, 1);

        // The leader's place: the foremost of them all, with the next one's place come up to that one (its turn comes at once).
        // Until it is there it makes its own speed: it has not joined the column yet either.
        var second = _column.Sequence.Skip(1).FirstOrDefault(v => _column.Members.Contains(v) && !VehicleColumns.Done(v));
        _column.Led |= _column.Formed || _column.Members.All(v => v == _leader || _column.State(v).Arc < _column.State(_leader).Arc)
            && (second is null || _column.State(second).Arc <= _column.Reference - Back(second) + WaitIn);
        return pace;
    }

    /// <summary>
    /// One hull that is not there yet: its path and its cap, or that it lies still; done once it is at its last place.
    /// </summary>
    void Drive(Vehicle v, VehicleColumn.Follower f, Vehicle pace)
    {
        // Steered by hand, the leader is the formation's head and goes as it is steered.
        if (_column.Pinned && v == _leader)
        {
            (f.Cap, f.Behind, f.Place, f.Joined, f.Own) = (float.MaxValue, 0, 0, true, false);
            return;
        }

        float back = Back(v);
        v.Route.Lying = !f.Released;
        if (!f.Released)
        {
            // Its turn has not come: it lies where it is.
            v.Route.Trail([v.Position], [], FarBeyond);
            (f.Cap, f.Place, f.Behind, f.Own, f.Joined, f.Still, _formed) = (0, _column.Reference - back, _column.Reference - back - f.Arc, false, false, 0, false);
            if (RouteTrace.On) f.Spot = Flat(v.Position);
            return;
        }

        // Its lane, and its line: it slides over to the lane as it goes, it does not turn across.
        // (The outer lane too lies beside where the flanked hull sails, not where it should.)
        float wanted = f.Aside != 0 ? f.Aside * (_most - RoomMore + HullFormation.FlankGap + v.Definition.Size.X / 2) + _drift[_layout[v].Rank]
            : Side(v, f);
        // On a way of its own it is on its line again as soon as it is within the formation's lanes: from there it slides in.
        if (f.Own && f.Rejoin <= 0) f.Line = WithinLanes(f.Across);
        float slide = LaneShare * MathF.Max(v.GroundSpeed, LaneLeast) * _dt;
        f.Line += Math.Clamp(wanted - f.Line, -slide, slide);
        float lag = Keep(v, f, _column.Reference - back, _length - back, f.Line);
        _formed &= f.Joined && MathF.Abs(f.Behind) < FormedGap;
        if (v == pace) f.Cap = _column.Led ? _slowest.Ceiling * _column.Share : v.Ceiling;
        else
        {
            // What it makes up by itself within CatchSeconds is nothing to slow for.
            lag -= MathF.Max(0, v.Ceiling - _slowest.Ceiling) * CatchSeconds;
            if (lag > _worst) (_worst, _hindmost) = (lag, v);
        }

        // To its last place it comes in slowly, and is done there, or where it got no farther once the head is there.
        float left = _length - back - f.Arc;
        f.Cap = MathF.Min(f.Cap, left > ArriveNear ? MathF.Sqrt(2 * ArriveEase * left) : left > 0 ? ArriveCreep : 0);
        f.Count(_dt);

        bool there = MathF.Abs(left) < VehicleColumn.DoneGap && !f.Own, stopped = _column.Ending && f.Still > VehicleColumn.DoneSeconds;
        if ((there || stopped) && v.GroundSpeed < VehicleColumn.DoneSpeed) v.Route.Arrive(v);
    }

    void Trace(Vehicle pace)
    {
        if ((_column.TraceClock += _dt) < TraceEvery) return;

        _column.TraceClock = 0;
        RouteTrace.Write(string.Create(CultureInfo.InvariantCulture,
            $"column head {_column.Reference:0}/{_length:0} speed {_column.Speed:0.0} share {_column.Share:0.00}{(_column.Formed ? " formed" : "")}{(_column.Ending ? " ending" : "")}: ")
            + string.Join(", ", _column.Members.Select(v => { var f = _column.State(v); return string.Create(CultureInfo.InvariantCulture,
                $"{v.Definition.Id}#{v.Id.Value}{(v == pace ? "*" : "")} {(VehicleColumns.Done(v) ? "done" : Mode(f))} behind {f.Behind:0} off {f.Across - f.Line:0} v{v.GroundSpeed:0.0} c{MathF.Min(f.Cap, 999):0}"); })));
    }

    /// <summary>
    /// How a hull comes to its place now, for the trace.
    /// </summary>
    internal static string Mode(VehicleColumn.Follower f) => !f.Released ? "wait" : f.Own ? "own" : f.Cross ? "cross" : f.Aside != 0 ? "aside" : "line";

    /// <summary>
    /// Whose turn it is to set off (engine choice): the leader at once; each next hull of the column once the one before it is in
    /// its place (the leader: the foremost of them all, <see cref="VehicleColumn.Led"/>) and its own place has come up to within
    /// <see cref="WaitIn"/> of it (one that lies ahead of its place waits for it: under way it would cut in ahead of the one before;
    /// one that lies behind sets off at once and makes all the speed it has), so they leave the others in the column's order and
    /// nobody has to pass anybody; a flanker once the hull it flanks is in its place and its own place has come up to within
    /// <see cref="WaitIn"/> of it (one that lies ahead waits for it, one that lies behind sets off at once). Steered by hand, or with the
    /// head at the route's end, all of them.
    /// </summary>
    void SetOff()
    {
        var sequence = _column.Sequence.Where(_column.Members.Contains).ToList();
        bool all = _column.Pinned || _column.Ending;
        for (int k = 0; k < sequence.Count; k++)
        {
            var f = _column.State(sequence[k]);
            if (k == 0 || all || VehicleColumns.Done(sequence[k])) f.Released = true;
            if (f.Released) continue;

            // The one before it is in its place (the leader: the foremost of them all), and its own place has come up to it.
            var before = _column.State(sequence[k - 1]);
            bool placed = VehicleColumns.Done(sequence[k - 1]) || before.Released && (k == 1 ? _column.Led : before.Joined && MathF.Abs(before.Behind) < FormedGap);
            if (!placed || f.Arc > _column.Reference - Back(sequence[k]) + WaitIn) break;

            f.Released = true;
        }

        // A flanker: once the hull it flanks is in its place (one of those astern of the column: once all of the column is under way).
        bool under = sequence.All(v => _column.State(v).Released);
        foreach (var v in _column.Members)
        {
            var f = _column.State(v);
            if (sequence.Contains(v) || f.Released) continue;

            var flanked = sequence.FirstOrDefault(m => _layout[m].Rank == _layout[v].Rank);
            bool ready = flanked is null ? under : VehicleColumns.Done(flanked) || _column.State(flanked) is { Released: true, Joined: true } row && MathF.Abs(row.Behind) < FormedGap;
            f.Released = all || ready && f.Arc <= _column.Reference - Back(v) + WaitIn;
        }
    }

    /// <summary>
    /// Which lane a flanker sails in (engine choice): its own, beside its place, or the outer one at the formation's side
    /// (<see cref="VehicleColumn.Follower.Aside"/>), where nothing of the formation lies in its way. Behind its place by more than its
    /// length + <see cref="WaitOut"/> it comes up in the outer lane, and comes in when its place is within <see cref="WaitIn"/>
    /// abreast; it keeps to the outer lane too while the hull it flanks is not on the column's line yet (not <paramref name="settled"/>).
    /// One on the wrong side of the hull it flanks takes that side when its other side is free, changes places with its fellow when both
    /// are, and else crosses astern of them all: its place lies there (<see cref="Back"/> says so) until the formation has passed it, then
    /// it goes over to its own side's outer lane and comes up.
    /// </summary>
    void Lane(Vehicle v, VehicleColumn.Follower f, float beside, bool settled)
    {
        var slot = _layout[v];
        float rel = f.Across - beside, here = rel >= 0 ? 1 : -1;
        float ahead = f.Arc - (_column.Reference - Back(v));
        if (f.Cross)
        {
            if (ahead < CrossNear || here == MathF.Sign(slot.Side)) (f.Cross, f.Aside) = (false, MathF.Sign(slot.Side));
            return;
        }

        if (!settled) f.Aside = f.Aside != 0 ? f.Aside : here;
        else if (MathF.Abs(ahead) < WaitIn) f.Aside = 0;
        else if (f.Aside == 0 && ahead < -(v.Definition.Size.Z + WaitOut)) f.Aside = here;

        if (MathF.Abs(rel) < AbreastNear || here == MathF.Sign(slot.Side) || f.Aside == MathF.Sign(slot.Side)) return;

        var fellow = _column.Members.FirstOrDefault(m => m != v && _layout[m].Rank == slot.Rank && _layout[m].Side * slot.Side < 0);
        if (fellow is null) _layout[v] = slot with { Side = -slot.Side };
        else if (!_column.State(fellow).Cross && MathF.Sign(_column.State(fellow).Across - beside) == MathF.Sign(slot.Side))
            (_layout[v], _layout[fellow]) = (slot with { Side = -slot.Side }, _layout[fellow] with { Side = -_layout[fellow].Side });
        else (f.Cross, f.Aside) = (true, here);
    }

    /// <summary>
    /// The share of the slowest member's speed the formation's head keeps to:
    /// <see cref="AssemblyShare"/> while they come together; formed, all of it with nobody behind its place, less the farther the
    /// _hindmost is behind past <see cref="LagFree"/>, down to <see cref="LagShare"/>. For one behind by <see cref="LagWait"/> and
    /// more it slows further and waits. The share changes slowly: nobody's speed swings with it. Once it has waited
    /// <see cref="StrandSeconds"/>, the one behind is not coming: its order ends as stuck, which stops the convoy.
    /// </summary>
    void Pace()
    {
        float wanted = _worst < LagWait
            ? 1 - (1 - LagShare) * Math.Clamp((_worst - LagFree) / LagSpan, 0, 1)
            : LagShare * Math.Clamp(1 - (_worst - LagWait) / (LagStop - LagWait), 0, 1);
        if (!_column.Formed) wanted = MathF.Min(wanted, AssemblyShare);
        _column.Share += Math.Clamp(wanted - _column.Share, -ShareRate * _dt, ShareRate * _dt);
        _column.Stranded = _column.Share < StrandShare && !_column.Ending ? _column.Stranded + _dt : 0;
        if (_column.Stranded < StrandSeconds || _hindmost is null) return;

        RouteTrace.GiveUp(_hindmost, "left behind by its convoy");
        _hindmost.Route.Fail(RouteFailure.Stuck);
    }

    /// <summary>
    /// One hull's tick. Its place is <paramref name="place"/> along the route (at the route's end: <paramref name="last"/>) and
    /// <paramref name="side"/> to its right. Near its line it follows the route ahead of it, off to its side as far as the water lets
    /// it, at the formation's speed, faster or slower by how far it is off its place. Farther than <see cref="JoinFar"/> off its
    /// line (until within <see cref="JoinNear"/>), behind the route's start, or after backing off something, it searches a way of its own
    /// to a point of its line ahead of its place and sails that as fast as it goes. How far behind its place it is, with its way to its
    /// line (units): what the slowest eases off for.
    /// </summary>
    float Keep(Vehicle v, VehicleColumn.Follower f, float place, float last, float side)
    {
        var route = v.Route;
        float half = v.Definition.Size.X / 2;
        float off = MathF.Abs(f.Across - side);
        (f.Place, f.Behind) = (place, place - f.Arc);

        Vector3 Line(float arc)
        {
            var (on, along) = HullRoute.On(_column, arc);
            var (left, right) = Water(arc);
            float room = MathF.Max(0, (side > 0 ? right : left) - half - SeaRoom);
            var p = on + new Vector2(along.Y, -along.X) * (MathF.Sign(side) * MathF.Min(MathF.Abs(side), room));
            return new Vector3(p.X, v.Position.Y, p.Y);
        }

        f.Rejoin = MathF.Max(0, f.Rejoin - _dt);
        if (route.Reversing > 0) f.Rejoin = JoinAfterStuck;
        if (RouteTrace.On) f.Spot = Flat(Line(place));

        // Behind the route's start there is no route, only the line its first stretch lies on, which nobody searched: from there
        // a hull finds its own way to the route.
        f.Own = off > half + (f.Own ? JoinNear : JoinFar) || f.Rejoin > 0 || f.Arc < 0;
        f.Joined = !f.Own && f.Aside == 0 && !f.Cross;
        if (f.Own)
        {
            float to = MathF.Min(MathF.Max(f.Arc + MathF.Max(JoinAhead, JoinLengths * v.Definition.Size.Z), place + (f.Behind > 0 ? _column.Speed * JoinSeconds : 0)), last);
            to = MathF.Max(to, MathF.Min(HullRoute.Step, last));
            var point = Line(to);
            route.LeaveTrail();
            if (route.Chase is not { } chased || Vector3.Distance(chased, point) > JoinMove)
            {
                route.Chase = point;
                route.Stale = route.Path.Count > 0;
            }

            f.Cap = f.Behind > 0 ? float.MaxValue : MathF.Max(_column.Speed * AheadShare, v.Ceiling * OwnCapShare);
            return MathF.Max(0, f.Behind) + off / 2;
        }

        // Behind its place it closes as fast as it can stop for it again: it has not joined the column until it is there.
        float closing = f.Behind > 0 ? MathF.Min(f.Behind * StationGain, MathF.Sqrt(2 * CloseEase * f.Behind)) : MathF.Max(f.Behind * StationGain, -MostCloser);
        f.Cap = MathF.Max(_column.Speed * AheadShare, _column.Speed + closing);
        if (_column.Speed < 1) f.Cap = MathF.Max(0, closing);

        // The path ends past its last place: the driver holds half a length short of a path's end, the column stops it at the place.
        float end = MathF.Min(f.Arc + HullRoute.Step + MathF.Max(PathAhead, v.GroundSpeed * PathSeconds), last + v.Definition.Size.Z / 2 + PastEnd);
        var points = new List<Vector3>();
        for (float arc = MathF.Min(f.Arc + HullRoute.Step, end); ; arc = MathF.Min(arc + HullRoute.Step, end))
        {
            points.Add(Line(arc));
            if (arc >= end) break;
        }

        route.Trail(points, [], FarBeyond);
        return MathF.Max(0, f.Behind);
    }

    /// <summary>
    /// No hull runs up on another of its column: behind one that is ahead of it along the route and in its water across it (both half
    /// widths and <see cref="SeaRoom"/>) and near it in fact, it goes no faster than that one, plus <see cref="ClearRate"/> of the gap
    /// between them past <see cref="ClearGap"/>. Not behind one whose place is behind its own, nor behind one whose turn has not come: that
    /// one lies still until the others have passed it, closed water their ways are searched round (queued behind it, the leader stopped
    /// for good and with it the column).
    /// </summary>
    void KeepClear()
    {
        foreach (var v in _column.Members)
        {
            var f = _column.State(v);
            if (VehicleColumns.Done(v)) continue;

            foreach (var other in _column.Members)
            {
                if (other == v) continue;

                var ahead = _column.State(other);
                if (!ahead.Released && !VehicleColumns.Done(other)) continue;

                float gap = ahead.Arc - f.Arc - (other.Definition.Size.Z + v.Definition.Size.Z) / 2;
                // Not behind one in its own lane whose place is behind its own (it waits there for its place to come up, and is gone
                // round, HullEvasion: or the two wait for each other); behind one still on its way out of the lane, it waits.
                bool queued = f.Aside != 0 && ahead.Aside == f.Aside;   // one outer lane: as they come
                if (ahead.Place < f.Place && !VehicleColumns.Done(other) && !queued && ahead.Joined) continue;
                if (ahead.Arc <= f.Arc || MathF.Abs(ahead.Across - f.Across) > (other.Definition.Size.X + v.Definition.Size.X) / 2 + SeaRoom) continue;
                if (Vector2.Distance(Flat(v.Position), Flat(other.Position)) > gap + other.Definition.Size.Z + v.Definition.Size.Z) continue;

                f.Cap = MathF.Min(f.Cap, MathF.Max(0, other.GroundSpeed + (gap - ClearGap) * ClearRate));
            }
        }
    }
}
