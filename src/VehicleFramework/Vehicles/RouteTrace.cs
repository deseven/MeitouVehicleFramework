using System.Globalization;
using System.Numerics;
using System.Text;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A diagnostics log of the ground vehicles' planning, written to the file the environment's <c>VEHICLE_ROUTE_TRACE</c> names (unset: nothing):
/// each far search's answer, each near search that found no way, each time a vehicle got stuck, and each order given up with the far map
/// round the vehicle (<see cref="CoarsePaths.Describe"/>). It reads only; safe on any thread.
/// </summary>
internal static class RouteTrace
{
    static readonly string? s_path = Environment.GetEnvironmentVariable("VEHICLE_ROUTE_TRACE");
    static readonly Lock s_write = new();
    const float ShownMax = 9999;
    const int ShuffleWindowTicks = 450, ShuffleFlips = 3, ShuffleLogGapTicks = 300, PlanFineMapPoints = 40;

    public static bool On => s_path is { Length: > 0 };

    /// <summary>
    /// Adds a line (a block of lines) with the time.
    /// </summary>
    public static void Write(string text)
    {
        if (!On) return;

        try
        {
            lock (s_write) File.AppendAllText(s_path!, $"{DateTime.Now:HH:mm:ss.fff} {text}\n");
        }
        catch (IOException)
        {
            // A log that cannot be written is left out.
        }
    }

    /// <summary>
    /// What holds the driver of <paramref name="v"/> back now: the speed it wants and each limit on it (units per second; the lowest
    /// is named).
    /// </summary>
    public static void Speed(Vehicle v, float wanted, float corner, float stop, float ground, float bend, bool behind)
    {
        float top = v.Definition.TopSpeed, cap = v.SpeedCap;
        string by = behind ? "turning-round" : wanted >= top ? "top" : wanted == bend ? "bend" : wanted == ground ? (v.Definition.Medium == VehicleMedium.Water ? "sea" : "ground") : wanted == corner ? "steering" : wanted == stop ? "stop" : "cap";
        static float Shown(float value) => MathF.Min(value, ShownMax);
        Write(string.Create(CultureInfo.InvariantCulture,
            $"speed {Name(v)} at={At(v.Position)} speed={v.Speed:0} wanted={Shown(wanted):0} by={by} top={top:0} steering={Shown(corner):0} stop={Shown(stop):0} ground={Shown(ground):0} bend={Shown(bend):0} cap={Shown(cap):0} pitch={MathF.Asin(Math.Clamp(v.Forward.Y, -1, 1)) * 180 / MathF.PI:0} on={(v.Wheels.Length > 0 ? v.Wheels[0].Ground.ToString() : v.Walk is { } walk ? walk.Legs[0].Ground.ToString() : "water")}"));
    }

    /// <summary>
    /// A balanced vehicle (<see cref="BalanceDefinition"/>) or one that tips easily (<see cref="Stability.Across"/>) under way, each tick: its lean and pitch (degrees), what its driver asks,
    /// how far its steering wheels have turned, each wheel's spring (compression over travel; - hanging), whether its body touches
    /// something, and whether it is down.
    /// </summary>
    public static void Balance(Vehicle v, long tick)
    {
        const float Degree = 180 / MathF.PI;
        var wheels = new StringBuilder();
        for (int w = 0; w < v.Wheels.Length; w++)
            wheels.Append(v.Wheels[w].Grounded ? (v.Wheels[w].Compression / v.Definition.Wheels[w].Travel).ToString("0.00", CultureInfo.InvariantCulture) : "-").Append(' ');
        Write(string.Create(CultureInfo.InvariantCulture,
            $"balance {Name(v)} tick={tick} at={At(v.Position)} y={v.Position.Y:0.0} speed={v.Speed:0} lean={VehicleBalance.Lean(v.Rotation) * Degree:0.0} pitch={MathF.Asin(Math.Clamp(v.Forward.Y, -1, 1)) * Degree:0.0} throttle={v.Input.Throttle:0.00} brake={v.Input.Brake:0.00} steer={v.Input.Steer:0.00} turned={(v.Wheels.Length > 0 ? v.Wheels[0].Steer : 0):0.000} springs={wheels}touching={v.Touching} down={v.Down}"));
    }

    /// <summary>
    /// A walker under way (<see cref="WalkerDefinition"/>), each tick: its body (position, heading, pitch and roll in degrees), its own
    /// speed, the time since its last step started, its balance lost and whether it walks, runs, falls or is down, then each leg: its thigh, shin, ankle's height and its sole's
    /// reach ahead, its hip, its foot as drawn with its heading and its sole's up, and whether it stands and steps
    /// (<c>tools/walkplot.py</c> draws it).
    /// </summary>
    public static void Walk(Vehicle v, WalkState walk, long tick)
    {
        const float Degree = 180 / MathF.PI;
        var walker = v.Definition.Walker!;
        var c = CultureInfo.InvariantCulture;
        var text = new StringBuilder();
        var side = Vector3.Transform(Vector3.UnitX, v.Rotation);
        text.Append(c, $"walk {Name(v)} tick={tick} pos={v.Position.X:0.00},{v.Position.Y:0.00},{v.Position.Z:0.00} yaw={v.Yaw:0.0000} pitch={MathF.Asin(Math.Clamp(v.Forward.Y, -1, 1)) * Degree:0.00} roll={MathF.Asin(Math.Clamp(side.Y, -1, 1)) * Degree:0.00} speed={walk.Speed:0.0} phase={walk.Phase:0.000} balance={walk.Balance:0.00} state={(walk.Fallen ? "down" : walk.Toppling ? "falling" : walk.Run is { On: true } ? "runs" : "up")}");
        for (int i = 0; i < walk.Legs.Length && i < walker.Legs.Count; i++)
        {
            var leg = walker.Legs[i];
            var view = WalkerDynamics.View(leg, walk.Legs[i]);
            var hip = v.Position + Vector3.Transform(leg.Hip, v.Rotation);
            text.Append(c, $" | {leg.Thigh:0.0} {leg.Shin:0.0} {leg.Ankle:0.0} {leg.SoleAhead:0.0} {leg.Sole.Y:0.0} {(int)leg.Knee} {hip.X:0.00} {hip.Y:0.00} {hip.Z:0.00} {view.Foot.X:0.00} {view.Foot.Y:0.00} {view.Foot.Z:0.00} {view.Yaw:0.0000} {view.Normal.X:0.000} {view.Normal.Y:0.000} {view.Normal.Z:0.000} {(view.Planted ? 1 : 0)} {(walk.Legs[i].Swings ? 1 : 0)}");
        }

        Write(text.ToString());
    }

    /// <summary>
    /// Each vehicle's last throttle sign, the ticks it changed sign at lately, and the tick its shuffling was last logged at.
    /// </summary>
    static readonly Dictionary<int, (int Sign, List<long> Flips, long Logged)> s_shuffles = [];

    /// <summary>
    /// Logs a vehicle that shuffles: its driver's throttle changed sign <see cref="ShuffleFlips"/> times within <see cref="ShuffleWindowTicks"/> ticks (it goes ahead and back by a
    /// hand's width). What the driver sees: the path's points round the one it heads for, in the vehicle's own frame.
    /// </summary>
    public static void Shuffle(Vehicle v, long tick)
    {
        int sign = MathF.Sign(v.Input.Throttle);
        if (sign == 0 || v.Route.Goal is null) return;

        if (!s_shuffles.TryGetValue(v.Id.Value, out var state)) state = (sign, [], -1000);
        if (sign != state.Sign) state.Flips.Add(tick);

        state.Flips.RemoveAll(t => tick - t > ShuffleWindowTicks);
        s_shuffles[v.Id.Value] = (sign, state.Flips, state.Logged);
        if (state.Flips.Count < ShuffleFlips || tick - state.Logged < ShuffleLogGapTicks) return;

        s_shuffles[v.Id.Value] = (sign, state.Flips, tick);
        var route = v.Route;
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture,
            $"shuffle {Name(v)} at={At(v.Position)} speed={v.Speed:0.0} input={v.Input} path={route.Path.Count} next={route.Next} backing={route.Backing} reversing={route.Reversing:0.0} swing={route.Swing:0.0} stall={route.Stall:0.0} stuck={route.Stuck:0.0} retries={route.Retries} rejoin={route.Rejoin} request={route.Request} touching={v.Touching} held={v.Held}\n");
        var forward = Vector2.Normalize(Flat(v.Forward) + new Vector2(0, 1e-6f));
        var right = new Vector2(forward.Y, -forward.X);
        for (int k = Math.Max(0, route.Next - 2); k < route.Path.Count && k <= route.Next + 3; k++)
        {
            var to = Flat(route.Path[k]) - Flat(v.Position);
            text.Append(CultureInfo.InvariantCulture, $"    {(k == route.Next ? ">" : " ")}{k}: ahead={Vector2.Dot(to, forward):0} right={Vector2.Dot(to, right):0} at={At(route.Path[k])}\n");
        }

        Write(text.ToString());
    }

    public static void Plan(Vehicle v, Vector3 goal, RoutePlanner.Plan plan)
    {
        if (!On) return;

        string end = plan.Points.Count > 0 ? At(plan.Points[^1]) : "-";
        Write(string.Create(CultureInfo.InvariantCulture,
            $"plan {Name(v)} at={At(v.Position)} goal={At(goal)} reached={plan.Reached} why=\"{plan.Why}\" end={end} points={plan.Points.Count} length={FarCheck.Length(plan.Points):0} stages={plan.Stages} seconds={plan.Seconds:0} risk={plan.Risk:0.00} ms={plan.Millis:0}"));
        var text = new StringBuilder();
        foreach (string line in plan.Log) text.Append("  ").Append(line).Append('\n');

        if (plan.FailedAt is { } failed)
        {
            if (CoarsePaths.Latest is { } far) text.Append(CoarsePaths.Describe(far, CoarsePaths.LatestFine, Flat(failed), plan.Points, 30));
            if (GroundMap.Latest is { } fine) text.Append(Ground(fine, failed, plan.Points, Math.Max(0, plan.Points.Count - PlanFineMapPoints), plan.Points.Count));
        }

        if (text.Length > 0) Write("plan-detail\n" + text);
    }

    /// <summary>
    /// A leg on a carrier's deck starts (<see cref="VehicleDeckRoutes"/>): its stage, the way it is driven and its points in the world.
    /// </summary>
    public static void DeckLeg(Vehicle v, string stage, int way, IEnumerable<Vector3> points)
    {
        if (On) Write($"deck-leg {Name(v)} at={At(v.Position)} {stage} way={way} points={string.Join(" ", points.Select(At))}");
    }

    /// <summary>
    /// An order refused with the reason the player is told.
    /// </summary>
    public static void Refused(Vehicle v, string why)
    {
        if (On) Write($"refused {Name(v)} at={At(v.Position)} why={why}");
    }

    public static void NearFail(Vehicle v, Vector3 target, int fails)
    {
        if (On) Write($"near-fail {Name(v)} at={At(v.Position)} target={At(target)} fails={fails}");
    }

    public static void Stuck(Vehicle v, int retries)
    {
        if (!On) return;

        var limits = v.Wheels.Length > 0 ? ClimbLimits.Of(v.Definition, v.Mass) : [];
        string ground = string.Join(",", v.Wheels.Select(w => w.Ground));
        string climbs = string.Join(",", limits.Select(l => MathF.Round(MathF.Atan(l) * 180 / MathF.PI)));
        Write(string.Create(CultureInfo.InvariantCulture,
            $"stuck {Name(v)} at={At(v.Position)} retries={retries} touching={v.Touching} pitch={MathF.Asin(Math.Clamp(v.Forward.Y, -1, 1)) * 180 / MathF.PI:0} ground={ground} climbs-by-type={climbs}"));
    }

    /// <summary>
    /// <paramref name="v"/> has a goal and stood for a while without getting stuck or giving up: what its searches and its driver are at.
    /// </summary>
    public static void Idle(Vehicle v)
    {
        if (!On) return;

        var route = v.Route;
        Write(string.Create(CultureInfo.InvariantCulture,
            $"idle {Name(v)} at={At(v.Position)} path={route.Path.Count} next={route.Next} stale={route.Stale} near-request={route.Request} since-ask={route.SinceAsk:0.0} fails={route.Fails} plan-request={route.PlanRequest} rejoin={route.Rejoin} near-target={At(route.NearTarget)} reversing={route.Reversing:0.0} input={v.Input} held={v.Held}"));
    }

    /// <summary>
    /// <paramref name="v"/> gives its order up for <paramref name="why"/> (called before the route is cleared): its plans and the far map round
    /// it.
    /// </summary>
    public static void GiveUp(Vehicle v, string why)
    {
        if (!On) return;

        var route = v.Route;
        var text = new StringBuilder();
        var limits = v.Wheels.Length > 0 ? ClimbLimits.Of(v.Definition, v.Mass) : [];
        float pitch = MathF.Asin(Math.Clamp(v.Forward.Y, -1, 1)) * 180 / MathF.PI;
        text.Append(CultureInfo.InvariantCulture,
            $"give-up {Name(v)} why={why} at={At(v.Position)} goal={(route.Goal is { } g ? At(g) : "-")} speed={v.Speed:0} pitch={pitch:0} touching={v.Touching} retries={route.Retries} rejoin-fails={route.RejoinFails} no-headway={route.SinceBest:0.0}s\n");
        text.Append("  wheels on: ").Append(string.Join(",", v.Wheels.Select(w => w.Ground)));
        text.Append("; climbs by ground type (degrees): ").Append(string.Join(",", limits.Select(l => MathF.Round(MathF.Atan(l) * 180 / MathF.PI)))).Append('\n');

        // The path round where it is: each point, how far off the vehicle is, and the grade the plan had into it.
        int next = Math.Min(route.Next, route.Path.Count - 1);
        text.Append(CultureInfo.InvariantCulture, $"  path: {route.Path.Count} points, at point {route.Next}\n");
        for (int k = Math.Max(1, next - 3); k < route.Path.Count && k <= next + 6; k++)
        {
            Vector3 a = route.Path[k - 1], b = route.Path[k];
            float run = Vector2.Distance(Flat(a), Flat(b));
            float grade = run > 0 ? MathF.Atan((b.Y - a.Y) / run) * 180 / MathF.PI : 0;
            float cost = k < route.Costs.Count ? route.Costs[k] : 0;
            text.Append(CultureInfo.InvariantCulture,
                $"    {(k == next ? ">" : " ")}{k}: {At(b)} y={b.Y:0} run={run:0} grade={grade:0} cost={cost:0.0} from-vehicle={Vector2.Distance(Flat(v.Position), Flat(b)):0}\n");
        }

        if (GroundMap.Latest is { } fine) text.Append(Ground(fine, v.Position, route.Path, Math.Max(1, route.Next - 20), route.Next + 60));

        Write(text.ToString());
    }

    /// <summary>
    /// The fine map round <paramref name="at"/>, north up, 10 units a cell: <c>.</c> open, <c>1</c>..<c>9</c> costlier, <c>#</c> closed,
    /// <c>*</c> its path, <c>V</c> itself.
    /// </summary>
    static string Ground(GroundMap map, Vector3 at, IReadOnlyList<Vector3> path, int from, int to)
    {
        const int Cells = 60, Side = 2 * Cells + 1;
        int x0 = GroundMap.CellOf(at.X) - Cells, z0 = GroundMap.CellOf(at.Z) - Cells;
        var costs = new byte[Side * Side];
        map.Read(x0, z0, Side, costs);
        var rows = new char[Side][];
        for (int z = 0; z < Side; z++)
        {
            rows[z] = new char[Side];
            for (int x = 0; x < Side; x++)
            {
                byte cost = costs[z * Side + x];
                rows[z][x] = cost == GroundMap.Closed ? '#' : cost <= GroundMap.Unit ? '.' : (char)('0' + Math.Min(9, (int)(cost / GroundMap.Unit)));
            }
        }

        for (int k = Math.Max(1, from); k < path.Count && k < to; k++)
        {
            Vector2 a = Flat(path[k - 1]), b = Flat(path[k]);
            int steps = Math.Max(1, (int)(Vector2.Distance(a, b) / (GroundMap.Cell / 2)));
            for (int i = 0; i <= steps; i++)
            {
                var p = Vector2.Lerp(a, b, i / (float)steps);
                int x = GroundMap.CellOf(p.X) - x0, z = GroundMap.CellOf(p.Y) - z0;
                if (x >= 0 && z >= 0 && x < Side && z < Side) rows[z][x] = '*';
            }
        }

        rows[Cells][Cells] = 'V';
        var text = new StringBuilder("  fine map round it (10 units a cell, north up):\n");
        for (int z = Side - 1; z >= 0; z--) text.Append("  ").Append(rows[z]).Append('\n');

        return text.ToString();
    }

    static string Name(Vehicle v) => $"{v.Definition.Id}#{v.Id.Value}";

    static string At(Vector3 p) => string.Create(CultureInfo.InvariantCulture, $"({p.X:0},{p.Z:0})");

    static Vector2 Flat(Vector3 p) => new(p.X, p.Z);
}
