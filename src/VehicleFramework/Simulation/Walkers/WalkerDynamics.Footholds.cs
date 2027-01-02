using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a foot finds a hold: the best place round a step's aim for one that stands by itself (<see cref="Gait.Foothold"/>), all of a sole on one ground for
/// one that balances (<see cref="Whole"/>), and what a runner's sole comes to lie on (<see cref="Bearing"/>).
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// The footholds looked at round a step's own aim: how many rings of how many, and how far out the last ring is (a share of the leg's
    /// stride, at least so many units).
    /// </summary>
    const int Rings = 3, Round = 8;
    const float SeekShare = 0.4f, SeekLeast = 8;
    /// <summary>
    /// What is against a foothold: how far off the step's aim it lies (all of it at the last ring), how steep it is against what the foot
    /// holds on and by how much it is steeper, how uneven under the sole (at <see cref="UnevenSole"/> units r.m.s.), how far off the plane its
    /// feet stand on (at <see cref="OffPlane"/> of the leg's length), and a leg nearly straight or folded there (per share of its length past
    /// <see cref="GoodReach"/>, or short of <see cref="WalkerDefinition.Fold"/>). An aim with less than <see cref="GoodFoothold"/> against it is
    /// taken as it is.
    /// </summary>
    const float FarCost = 0.6f, SlopeCost = 0.8f, SteeperCost = 6, SteeperLeast = 2, UnevenCost = 0.5f, PlaneCost = 1,
        ReachCost = 10, GoodFoothold = 0.4f;
    const float UnevenSole = 3, OffPlane = 0.3f, GoodReach = 0.9f, MostReach = 0.98f, LeastFold = 0.75f;
    /// <summary>
    /// How far a step's own aim may move off the foothold it has before it looks for another (in the last ring's distances), and the
    /// share of the step after which it keeps the one it has.
    /// </summary>
    const float KeepWithin = 1.6f, KeepFrom = 0.7f;
    /// <summary>
    /// A step over the ground on its way: how high over it the foot goes (units), how far apart it is looked at (units) and at how many
    /// places at most.
    /// </summary>
    const float OverClear = 3, OverStep = 5;
    const int MostOver = 10;

    /// <summary>
    /// What a foothold is looked for by: the step's own aim, where the leg's hip will be over it, how low and how high the legs that stand let that
    /// hip, the plane they stand on (its height at the aim), and the ways ahead and to the right.
    /// </summary>
    readonly record struct Search(Vector3 Aim, Vector3 Hip, float Low, float High, Vector2 Grade, float Level, Vector3 Forward, Vector3 Right);

    /// <summary>
    /// How uneven the ground under a sole may be for it to stand there whole (a share of its length), at how many places either way a better one is looked for, up to how far (the same), and
    /// what each length away is against one; and how deep an edge under it is a drop and no step any more (a share of its leg's length).
    /// </summary>
    const float WholeUneven = 0.1f, WholeReach = 0.55f, WholeKeep = 0.1f, AwayCost = 0.15f, EdgeDrop = 0.25f;
    const int WholeLooks = 5;

    /// <summary>
    /// How far along its way from <paramref name="at"/> a sole's middle comes down for all of the sole to stand on one ground: nothing where it does there, else to the nearest place where it does, or
    /// does the most. It keeps to <paramref name="kept"/>, the place it found before (zero: none), while that is no further off. Over a drop it comes down on what it finds of the edge (user): set
    /// down past it instead, it was out of its leg's reach and the machine fell.
    /// </summary>
    static float Whole(VehiclePhysics physics, int self, LegDefinition leg, Vector3 at, Vector3 along, float high, float tilt, ref Vector3 kept)
    {
        float length = leg.Sole.Y, most = WholeReach * length, uneven = WholeUneven * length;
        float Broken(float off, out float drop)
        {
            float half = 0.45f * length;
            float Top(float z)
            {
                var p = at + along * (off + z);
                return physics.Floor(p.X + 0.03f, p.Z + 0.02f, high, self)?.Y ?? -1e4f;
            }

            float heel = Top(-half), mid = Top(0), toe = Top(half);
            drop = MathF.Max(heel, MathF.Max(mid, toe)) - MathF.Min(heel, MathF.Min(mid, toe));
            return MathF.Max(MathF.Abs(mid - (heel + toe) / 2), (MathF.Abs(toe - heel) / (2 * half) - MathF.Tan(tilt)) * half);
        }

        if (kept != Vector3.Zero)
        {
            float off = Vector3.Dot(kept - at, along);
            if (MathF.Abs(off) <= most + WholeKeep * length && Broken(off, out _) < uneven) return off;
        }

        kept = Vector3.Zero;
        float best = Broken(0, out float drop), found = 0;
        if (best < uneven || drop > EdgeDrop * (leg.Thigh + leg.Shin)) return 0;

        for (int k = 1; k <= WholeLooks; k++)
            foreach (int side in (ReadOnlySpan<int>)[-1, 1])
            {
                float off = side * k * most / WholeLooks, cost = Broken(off, out _) + AwayCost * MathF.Abs(off);
                if (cost < best) (best, found) = (cost, off);
            }

        kept = at + along * found;
        return found;
    }

    /// <summary>
    /// What a sole whose middle is over <paramref name="place"/> stands on: the height under its middle and its up, of the ground under its heel, its middle and its toes that is between
    /// <paramref name="low"/> and <paramref name="high"/> (<paramref name="size"/>: <see cref="RunGait.Size"/>), and the slope of that ground itself (rise along x and z): a step's edge is
    /// none. One of them is enough: a foot half over an edge stands.
    /// </summary>
    static (float Y, Vector3 Up, Vector2 Slope)? Bearing(VehiclePhysics physics, int self, LegDefinition leg, Vector3 place, Vector3 along, Vector3 across, float high, float low, float tilt, float size)
    {
        const float None = float.NaN;
        float half = 0.4f * leg.Sole.Y, wide = 0.4f * leg.Sole.X, steep = MathF.Tan(tilt);
        var lies = Vector2.Zero;
        int on = 0;
        float Top(float z, float x)
        {
            var p = place + along * z + across * x;
            if (physics.Floor(p.X + 0.03f, p.Z + 0.02f, high, self) is not { } top || !(top.Y >= low - steep * MathF.Abs(z) && top.Y <= high + steep * MathF.Abs(z))) return None;

            float up = MathF.Max(top.Up.Y, 0.2f);
            (lies, on) = (lies - new Vector2(top.Up.X, top.Up.Z) / up, on + 1);
            return top.Y;
        }

        float heel = Top(-half, 0), mid = Top(0, 0), toe = Top(half, 0);
        if (float.IsNaN(heel) && float.IsNaN(mid) && float.IsNaN(toe)) return null;

        // The flattest it lies on two of them with nothing of the third over its sole, else level on the highest.
        float best = float.MaxValue, height = float.MinValue, fore = 0;
        foreach (float top in (ReadOnlySpan<float>)[heel, mid, toe])
            if (top > height) height = top;
        Lies(heel, toe, mid, -half, half, 0);
        Lies(heel, mid, toe, -half, 0, half);
        Lies(mid, toe, heel, 0, half, -half);
        if (!(height >= low - 0.5f * size)) return null;

        float left = Top(0, wide), right = Top(0, -wide), side = float.IsNaN(left) || float.IsNaN(right) ? 0 : (left - right) / (2 * wide);
        if (MathF.Abs(side) > steep) side = 0;
        lies /= on;
        float slope = lies.Length();
        if (slope > steep)
        {
            // On ground steeper than its ankle tilts it lies along that as far as the ankle goes, on what stands highest under it.
            fore = Vector2.Dot(lies, new Vector2(along.X, along.Z)) * steep / slope;
            side = Vector2.Dot(lies, new Vector2(across.X, across.Z)) * steep / slope;
            height = float.MinValue;
            foreach (var (top, over) in (ReadOnlySpan<(float, float)>)[(heel, -half * fore), (mid, 0), (toe, half * fore), (left, wide * side), (right, -wide * side)])
                if (top - over > height) height = top - over;
        }

        return (height, Vector3.Normalize(Vector3.UnitY - along * fore - across * side), lies);

        void Lies(float a, float b, float other, float at, float to, float third)
        {
            if (float.IsNaN(a) || float.IsNaN(b)) return;

            float slope = (b - a) / (to - at);
            if (MathF.Abs(slope) > steep || !float.IsNaN(other) && other > a + slope * (third - at) + 0.3f * size || MathF.Abs(slope) >= best) return;

            (best, fore, height) = (MathF.Abs(slope), slope, a - slope * at);
        }
    }

    readonly partial struct Gait
    {
        /// <summary>
        /// Where leg <paramref name="i"/> of one that stands by itself puts its foot instead of <paramref name="aim"/>, its step's own aim, when that is no good foothold: the
        /// best one round it, found as its step starts and kept while the aim stays near it and the leg reaches it. Null: the aim is good, or
        /// there is none. <paramref name="on"/> is how far the body goes until the foot lands (level). One that balances over its feet needs them where
        /// its balance has them: sent to better ground beside, it fell more.
        /// </summary>
        Vector3? Foothold(int i, Vector3 aim, Vector3 on, Vector3 forward, Vector3 right)
        {
            ref var state = ref walk.Legs[i];
            float round = MathF.Max(SeekLeast, SeekShare * walker.Stride(walker.Legs[i]));
            var hip = Hip(i) + on with { Y = Vector2.Dot(walk.Lies, new Vector2(on.X, on.Z)) };
            var (low, high) = Reached(i);
            var (grade, level) = Feet(i, new Vector2(aim.X, aim.Z));
            var search = new Search(aim, hip, low, high, grade, level, forward, right);
            if (state.Marked)
            {
                var kept = state.Mark;
                if (Flat(kept - aim).Length() <= KeepWithin * round && Against(i, search, ref kept) < float.MaxValue || state.Swung > KeepFrom * state.Lasts) return state.Mark;

                state.Marked = false;
            }

            var spot = aim;
            float best = Against(i, search, ref spot);
            if (best < GoodFoothold) return null;

            if (best < float.MaxValue) (state.Mark, state.Marked) = (spot, true);
            for (int ring = 1; ring <= Rings; ring++)
            {
                float far = ring / (float)Rings, cost = FarCost * far * far;
                for (int k = 0; k < Round && cost < best; k++)
                {
                    var (sin, cos) = MathF.SinCos(MathF.Tau * (k + 0.5f * (ring & 1)) / Round);
                    spot = aim + (forward * cos + right * sin) * (far * round);
                    float against = Against(i, search, ref spot);
                    if (against == float.MaxValue || against + cost >= best) continue;

                    best = against + cost;
                    (state.Mark, state.Marked) = (spot, true);
                }
            }

            return state.Marked ? state.Mark : null;
        }

        /// <summary>
        /// What is against the foot of leg <paramref name="i"/> standing at <paramref name="spot"/> (its height set to the ground's): 0 nothing,
        /// the largest float that it can't.
        /// </summary>
        float Against(int i, in Search search, ref Vector3 spot)
        {
            var state = walk.Legs[i];
            var leg = walker.Legs[i];
            if (GroundAt(spot, search.Hip.Y) is not { } top) return float.MaxValue;

            spot.Y = top.Y;
            if (spot.Y - state.From.Y > Climbable(v.Definition, Flat(spot - state.From).Length())) return float.MaxValue;

            // Its hip as high as it goes, lowered or lifted as far as the legs that stand let it where the leg would be too long or too short.
            float reach = walker.Reach(leg), ankle = spot.Y + leg.Ankle, away = Flat(spot - search.Hip).LengthSquared(), hip = search.Hip.Y;
            float good = GoodReach * reach, folded = walker.Fold * reach, length = MathF.Sqrt(away + (hip - ankle) * (hip - ankle));
            if (length > good) hip = MathF.Min(hip, MathF.Max(search.Low, ankle + MathF.Sqrt(MathF.Max(0, good * good - away))));
            else if (length < folded) hip = MathF.Max(hip, MathF.Min(search.High, ankle + MathF.Sqrt(MathF.Max(0, folded * folded - away))));
            length = MathF.Sqrt(away + (hip - ankle) * (hip - ankle)) / reach;
            if (length > MostReach || length < LeastFold * walker.Fold) return float.MaxValue;

            // Off the other feet, those on the ground and those on their way.
            for (int k = 0; k < walk.Legs.Length; k++)
            {
                if (k == i || !walk.Legs[k].Planted && walk.Aims[k] is null || !Meets(i, k)) continue;

                var other = walker.Legs[k];
                var between = Flat(spot - (walk.Legs[k].Planted ? walk.Legs[k].Foot : walk.Aims[k]!.Value));
                float wide = FootClear * (leg.Sole.X + other.Sole.X) / 2, deep = FootClear * (leg.Sole.Y + other.Sole.Y) / 2;
                if (MathF.Abs(Vector3.Dot(between, search.Right)) < wide && MathF.Abs(Vector3.Dot(between, search.Forward)) < deep) return float.MaxValue;
            }

            // The ground under its sole.
            float half = MathF.Min(leg.Sole.X, leg.Sole.Y) / 2;
            float ahead = GroundAt(spot + search.Forward * half, search.Hip.Y)?.Y ?? spot.Y, behind = GroundAt(spot - search.Forward * half, search.Hip.Y)?.Y ?? spot.Y;
            float right = GroundAt(spot + search.Right * half, search.Hip.Y)?.Y ?? spot.Y, left = GroundAt(spot - search.Right * half, search.Hip.Y)?.Y ?? spot.Y;
            float rise = (ahead - behind) / (2 * half), tilt = (right - left) / (2 * half);
            float steep = MathF.Sqrt(rise * rise + tilt * tilt) / Hold(v.Definition, state.Ground);
            float uneven = (MathF.Abs(ahead + behind - 2 * spot.Y) + MathF.Abs(right + left - 2 * spot.Y)) / (4 * UnevenSole);

            float off = (spot.Y - search.Level - Vector2.Dot(search.Grade, new Vector2(spot.X - search.Aim.X, spot.Z - search.Aim.Z))) / (OffPlane * reach);
            float against = SlopeCost * steep * steep + UnevenCost * uneven * uneven + PlaneCost * off * off;
            if (steep > 1) against += SteeperLeast + SteeperCost * (steep - 1);
            if (length > GoodReach) against += ReachCost * (length - GoodReach);
            if (length < walker.Fold) against += ReachCost * (walker.Fold - length);
            return against;
        }

        /// <summary>
        /// The plane the feet but <paramref name="i"/>'s stand on, its height at <paramref name="at"/> (x, z): the slope it lies along, and where
        /// none stands the ground it lies on.
        /// </summary>
        (Vector2 Grade, float Height) Feet(int i, Vector2 at)
        {
            var plane = new GroundPlane();
            float from = _frame.Pose.Position.Y;
            for (int k = 0; k < walk.Legs.Length; k++)
                if (k != i && walk.Legs[k].Planted) plane.Add(new Vector2(walk.Legs[k].Foot.X, walk.Legs[k].Foot.Z) - at, walk.Legs[k].Foot.Y - from);
            var (rise, height, _) = plane.Fit(walk.Lies, PlaneHold);
            return (rise, height + from);
        }

        /// <summary>
        /// How low and how high the hip of leg <paramref name="i"/> gets on the legs that stand (world height), its body turned as it is.
        /// </summary>
        (float Low, float High) Reached(int i)
        {
            float low = float.MinValue, high = float.MaxValue, own = Hip(i).Y;
            for (int k = 0; k < walk.Legs.Length; k++)
            {
                if (k == i || !walk.Legs[k].Planted) continue;

                Vector3 hip = Hip(k), ankle = Ankle(walker.Legs[k], walk.Legs[k]);
                float reach = walker.Reach(walker.Legs[k]), level = Flat(hip - ankle).LengthSquared(), folded = walker.Fold * reach, height = MathF.Sqrt(MathF.Max(0, reach * reach - level));
                low = MathF.Max(low, (hip.Y > ankle.Y ? ankle.Y + MathF.Sqrt(MathF.Max(0, folded * folded - level)) : ankle.Y - height) + own - hip.Y);
                high = MathF.Min(high, ankle.Y + height + own - hip.Y);
            }

            return (MathF.Min(low, own), MathF.Max(high, own));
        }

        /// <summary>
        /// How high the foot at <paramref name="at"/> (x, z) is at least to pass over the ground between <paramref name="from"/>, where its step
        /// left, and <paramref name="to"/>, where it comes down (world height): straight up at either end and round over what stands between.
        /// </summary>
        float Over(Vector3 from, Vector3 to, Vector3 at)
        {
            var way = Flat(to - from);
            float far = way.Length();
            int looks = Math.Min((int)(far / OverStep), MostOver);
            if (looks < 1) return float.MinValue;

            way /= far;
            float gone = Math.Clamp(Vector3.Dot(at - from, way), 0, far), need = float.MinValue;
            for (int k = 1; k <= looks; k++)
            {
                float there = far * k / (looks + 1);
                if (GroundAt(from + way * there, MathF.Max(from.Y, to.Y) + walker.Reach(walker.Legs[0])) is not { } ground) continue;

                float top = ground.Y + OverClear;
                // What lies under the straight way from one to the other it clears by its lift alone.
                if (top <= float.Lerp(from.Y, to.Y, there / far)) continue;

                float height = gone <= there ? from.Y + (top - from.Y) * MathF.Sqrt(gone / there) : to.Y + (top - to.Y) * MathF.Sqrt((far - gone) / (far - there));
                need = MathF.Max(need, height);
            }

            return need;
        }
    }
}
