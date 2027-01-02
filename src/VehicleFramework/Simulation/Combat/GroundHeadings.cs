using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The heading choice the ground modes share: a fan of headings round the vehicle, each scored by how well it goes the way the mode wants, how
/// far the ground is open along it and how rough it is, the hostiles and the mates in its way, keeping to the heading it had, and the soft
/// leash to its anchor (<see cref="Choose"/>); and the window of its map a wheeled vehicle's straight lines are checked on (<see cref="Lines"/>).
/// </summary>
internal static class GroundHeadings
{
    /// <summary>
    /// The headings looked at, how far along each the ground is probed (units), and the gap kept past the body's half width for hostiles in the
    /// way (units).
    /// </summary>
    const int Headings = 16;
    public const float ProbeLength = 400;
    public const float WayMargin = 30;

    /// <summary>
    /// The nearest hostile's gap within which a wheeled vehicle counts as pressed (units): its leg takes rough ground faster
    /// (<see cref="GroundFeel.Fight"/>) and, running from them, keeps its way out ahead (<see cref="Choose"/>'s escape).
    /// </summary>
    public const float PressedGap = 300;

    /// <summary>
    /// How near a new heading's cosine to the held one's it counts as the same heading (about 25 degrees off): the hold goes on.
    /// </summary>
    public const float SameHeading = 0.9f;
    /// <summary>
    /// How far ahead the hostiles in a heading's way are counted (units).
    /// </summary>
    const float WayLength = 250;
    /// <summary>
    /// A way closed this near ahead (units: an edge or a wall at its nose) and what that costs a heading's score: as an open share alone,
    /// a heading the mode wanted won over open ones and drove it off a ledge; at 3 the way wanted, the leash and the nose outvoted it and a
    /// vehicle pushed at a face its map had closed. More than every other weight but a stuck heading's together.
    /// </summary>
    const float ShortWay = 80, ShortWeight = 16;
    /// <summary>
    /// The same for a walker, whose closed ground is a slope its feet don't hold, not a wall it pushes against: it walked onto it at the
    /// least speed and fell (most falls of MA1 and MA2r). Far enough to turn before it, and no other weight outweighs it.
    /// </summary>
    internal const float WalkerShortWay = 160;
    const float WalkerShortWeight = 10;
    /// <summary>
    /// The most roughness over open flat ground that counts against a heading.
    /// </summary>
    internal const float RoughMost = 3;
    /// <summary>
    /// The weights of a heading's score: going the way wanted, open ground (share of the probe), roughness (per unit over open flat ground,
    /// at most <see cref="RoughMost"/>), each hostile in the way, the heading it got stuck on, keeping its nose's way, keeping the heading
    /// held. A heading it got stuck on loses to any other: at 3 the way wanted and the leash outweighed it, and the vehicle pushed up the
    /// same slope again.
    /// </summary>
    internal const float WantWeight = 2;
    const float OpenWeight = 1.5f, RoughWeight = 0.4f, CrowdWeight = 0.5f, BlockedWeight = 12, NoseWeight = 0.4f,
        KeepWeight = 0.6f, MateWeight = 1.5f;
    /// <summary>
    /// The room kept past both bodies' half widths from a mate's body or its line (units), and how far along a mate's line it counts (units).
    /// </summary>
    public const float MateRoom = 30, MateLine = 400;

    /// <summary>
    /// Running from hostiles within <see cref="PressedGap"/> faster than <see cref="EscapeSpeed"/> (units per second), a wheeled vehicle's
    /// heading more than about 60 degrees off the way it goes (<see cref="EscapeCone"/>, a cosine) loses <see cref="EscapeWeight"/>: a
    /// sharp turn is taken at the crawl of its full lock. Kiting Rats turned back at 5 m/s whenever the way away swung, the guards caught
    /// them and broke them standing. Less than a closed way: boxed in ahead, it still turns.
    /// </summary>
    const float EscapeSpeed = 30, EscapeCone = 0.5f, EscapeWeight = 6;

    /// <summary>
    /// The best heading for <paramref name="want"/> (a unit vector; zero: any), with <paramref name="crowd"/> how much the hostiles in the way
    /// count against it (an assault's charge does not mind them), and the soft leash unless <paramref name="leash"/> is off (a break-out); an
    /// <paramref name="escape"/> from pressing hostiles keeps ahead (<see cref="EscapeCone"/>). Returns the heading, how far it is open and its
    /// score.
    /// </summary>
    public static (Vector2 Dir, float Free, float Score, float Roughest) Choose(in TacticContext c, Vector2 want, float crowd, Vector2 keep,
        bool leash = true, bool escape = false)
    {
        var v = c.Vehicle;
        var at = c.At;
        var forward = c.Forward;
        var front = at + forward * (v.Definition.Size.Z / 2);
        int budget = GroundFeel.BlockBudget;
        var climb = Climb(v);
        var lines = Lines(c);
        float half = v.Definition.Size.Z / 2;
        float pull = leash ? CombatLeash.Pull(c, at) : 0;
        var home = c.Toward(c.Anchor);
        (Vector2 Dir, float Free, float Score, float Roughest) best = (forward, 0, float.MinValue, 1);
        bool ahead = escape && v.Walk is null && v.Speed > EscapeSpeed && c.Picture.Nearest < PressedGap;
        for (int k = 0; k < Headings; k++)
        {
            float heading = k * 2 * MathF.PI / Headings;
            var dir = new Vector2(MathF.Sin(heading), MathF.Cos(heading));
            // Probed from the middle's side of the body the heading leaves by: from the nose ahead, the tail behind.
            var from = Vector2.Dot(dir, forward) >= 0 ? front : at - forward * (v.Definition.Size.Z / 2);
            // A walker's heading whose way crosses closed ground at even the least speed is none (WalkerGround).
            if (v.Walk is not null && WalkerGround.Fastest(c, dir, GroundFeel.Least, ref budget) < 0) continue;

            // A wheeled vehicle's way is read from its middle as its searches read it (the ground under its body counts): from its nose, a
            // nose already over an edge saw open ground below and drove the body off it.
            var (free, cost, roughest) = lines is { } w ? w.Free(at, dir, ProbeLength + half, GroundFeel.RoughReach + half)
                : GroundFeel.Probe(c.Map, from, dir, ProbeLength, v.Walk is null ? v.Definition.HalfWidth : WalkerGround.Feet(v.Definition), ref budget, Bank(v), climb);
            if (lines is not null) free = MathF.Max(0, free - half);
            float score = WantWeight * Vector2.Dot(dir, want) + OpenWeight * free / ProbeLength - RoughWeight * MathF.Min(MathF.Max(0, cost - 1), RoughMost)
                - RoughWeight * MathF.Min(MathF.Max(0, roughest - 1), RoughMost)
                - crowd * CrowdWeight * InWay(c, dir) + NoseWeight * Vector2.Dot(dir, forward) + KeepWeight * Vector2.Dot(dir, keep);
            if (GroundFeel.Blocked(c.World, c.State, heading)) score -= BlockedWeight;
            score += pull * Vector2.Dot(dir, home);
            if (c.Kin is not null) score -= MateWeight * Mates(c, dir, ProbeLength);
            if (free < (v.Walk is null ? ShortWay : WalkerShortWay)) score -= v.Walk is null ? ShortWeight : WalkerShortWeight;
            if (ahead && Vector2.Dot(dir, forward) < EscapeCone) score -= EscapeWeight;
            if (score > best.Score) best = (dir, free, score, roughest);
        }

        return best;
    }

    /// <summary>
    /// The hostiles in the way along <paramref name="dir"/>: within the body's half width and <see cref="WayMargin"/> of the line, up to
    /// <see cref="WayLength"/> ahead.
    /// </summary>
    public static int InWay(in TacticContext c, Vector2 dir)
    {
        var at = c.At;
        float half = c.Vehicle.Definition.HalfWidth + WayMargin, ahead = c.Vehicle.Definition.Size.Z / 2 + WayLength;
        int n = 0;
        var p = c.Picture;
        for (int i = 0; i < p.Count; i++)
        {
            var to = p.Hostiles[i].At - at;
            float along = Vector2.Dot(to, dir);
            if (along > 0 && along < ahead && MathF.Abs(to.X * dir.Y - to.Y * dir.X) < half) n++;
        }

        return n;
    }

    /// <summary>
    /// What its group's other vehicles cost the way along <paramref name="dir"/> for <paramref name="length"/> (units) from the vehicle: one for
    /// each mate's body in it, one for each mate's line it crosses (the way the mate announced, <see cref="CombatState.Ahead"/>; else where its
    /// plan takes it, <see cref="MateLine"/> of it), two for a mate's pass. Two never charge the same line, and none drives through a mate or
    /// parks in its line.
    /// </summary>
    public static float Mates(in TacticContext c, Vector2 dir, float length)
    {
        var v = c.Vehicle;
        var at = c.At;
        var end = at + dir * length;
        float cost = 0;
        foreach (var m in c.Kin!.Bodies)
        {
            if (m == v) continue;

            var mat = new Vector2(m.Position.X, m.Position.Z);
            float room = v.Definition.HalfWidth + m.Definition.Radius + MateRoom;
            if (Near(at, end, mat) < room && Vector2.Dot(mat - at, dir) > 0) cost++;
        }

        foreach (var m in c.Kin.Members)
        {
            if (m == v || m.Combat is not { Engaged: true, Plan: { } plan } mate) continue;

            float room = v.Definition.HalfWidth + m.Definition.HalfWidth, weight = mate.Phase == CombatIntent.Charge || plan.Intent == CombatIntent.Charge ? 2 : 1;
            if (mate.AheadCount > 1)
            {
                for (int k = 1; k < mate.AheadCount; k++)
                    if (Crosses(at, end, mate.Ahead[k - 1], mate.Ahead[k], room))
                    {
                        cost += weight;
                        break;
                    }

                continue;
            }

            var mat = new Vector2(m.Position.X, m.Position.Z);
            var to = plan.Point - mat;
            if (to.LengthSquared() < 1) continue;

            var lineEnd = mat + Vector2.Normalize(to) * MathF.Min(to.Length(), MateLine);
            if (Crosses(at, end, mat, lineEnd, room)) cost += weight;
        }

        return cost;
    }

    /// <summary>
    /// How far <paramref name="p"/> lies from the segment <paramref name="a"/>-<paramref name="b"/> (units).
    /// </summary>
    public static float Near(Vector2 a, Vector2 b, Vector2 p)
    {
        var ab = b - a;
        float t = ab.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>
    /// Whether two segments cross or pass within <paramref name="room"/> of each other (units; its first point beside the other's line does not
    /// count: a vehicle leaving from beside a mate's line).
    /// </summary>
    public static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float room)
    {
        static float Cross(Vector2 o, Vector2 p, Vector2 q) => (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);
        float d1 = Cross(c, d, a), d2 = Cross(c, d, b), d3 = Cross(a, b, c), d4 = Cross(a, b, d);
        if ((d1 > 0) != (d2 > 0) && (d3 > 0) != (d4 > 0)) return true;

        return Near(c, d, b) < room || Near(a, b, d) < room;
    }

    /// <summary>
    /// The window of the vehicle's own map its lines are checked on (<see cref="GroundPaths.Lines"/>): its climb and tilt rules, its group's
    /// other bodies closed. Null for a walker (its feet have rules of their own) or without a map.
    /// </summary>
    internal static GroundPaths.Window? Lines(in TacticContext c)
    {
        var v = c.Vehicle;
        if (v.Walk is not null || c.Map is null) return null;

        var blocks = new List<GroundPaths.Block>();
        if (c.Kin is { } kin)
            foreach (var m in kin.Bodies)
                if (m != v) AddBody(blocks, m);

        return GroundPaths.Lines(c.Map, c.At, v.Definition.HalfWidth, Climb(v), Stability.Across(Stability.Tip(v.Definition)), blocks);
    }

    /// <summary>
    /// Straight on along its nose, as far as the line is open on its window (<see cref="Lines"/>) and at the speed that stops short of its end:
    /// null when that is under <see cref="ShortWay"/> or there is no window.
    /// </summary>
    internal static (Vector2 Point, float Speed)? Onward(in TacticContext c)
    {
        if (Lines(c) is not { } w) return null;

        float half = c.Vehicle.Definition.Size.Z / 2;
        var (free, _, rough) = w.Free(c.At, c.Forward, ProbeLength + half, GroundFeel.RoughReach + half);
        free = MathF.Max(0, free - half);
        return free < ShortWay ? null : (c.At + c.Forward * free, GroundFeel.Safe(c.Vehicle, free, rough, pressed: true));
    }

    /// <summary>
    /// A vehicle's body as closed patches (a row of discs along its length), as the searches close another's.
    /// </summary>
    internal static void AddBody(List<GroundPaths.Block> blocks, Vehicle m)
    {
        var size = m.Definition.Size;
        int count = Math.Max(1, (int)MathF.Ceiling(size.Z / size.X));
        var along = new Vector2(m.Forward.X, m.Forward.Z);
        along = along.LengthSquared() > 1e-6f ? Vector2.Normalize(along) : Vector2.UnitY;
        for (int k = 0; k < count; k++)
        {
            float offset = count == 1 ? 0 : (k / (float)(count - 1) - 0.5f) * (size.Z - size.X);
            blocks.Add(new GroundPaths.Block(new Vector2(m.Position.X, m.Position.Z) + along * offset, size.X / 2 + GroundMap.Cell / 2));
        }
    }

    /// <summary>
    /// The tip a probe closes banks by (<see cref="GroundFeel.Probe"/>): a wheeled vehicle's; a walker's feet have rules of their own.
    /// </summary>
    internal static float Bank(Vehicle v) => v.Walk is null ? v.Tip : float.PositiveInfinity;

    /// <summary>
    /// The climb limits a probe closes ground by (<see cref="GroundFeel.Probe"/>): a wheeled vehicle's own as loaded now, as its plans have them
    /// (<see cref="ClimbLimits"/>); a walker's feet have rules of their own (null). Without them the AI's headings went straight at slopes its
    /// plans refuse and pushed up them, backed off and tried again.
    /// </summary>
    internal static float[]? Climb(Vehicle v) => v.Walk is null && v.Definition.Medium == VehicleMedium.Ground ? ClimbLimits.Of(v.Definition, v.Mass) : null;
    public static Vector2 Rotate(Vector2 d, float radians)
    {
        float cos = MathF.Cos(radians), sin = MathF.Sin(radians);
        return new Vector2(d.X * cos + d.Y * sin, -d.X * sin + d.Y * cos);
    }
}
