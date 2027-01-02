using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// How a walking walker's foot comes to stand: put down and laid on the ground (<see cref="Gait.Land"/>, <see cref="Gait.Lay"/>), what a bad footing costs,
/// and one that hangs with no ground in its reach.
/// </summary>
internal static partial class WalkerDynamics
{
    /// <summary>
    /// How far under the sole's plane the ground may lie for a point of it to rest (units: 10 cm).
    /// </summary>
    const float RestSlack = 1;
    /// <summary>
    /// How far under a hip the ground may lie for a leg that hangs to feel for it (a share of the leg's length).
    /// </summary>
    const float HangDepth = 2;

    readonly partial struct Gait
    {
        /// <summary>
        /// Puts a foot down at <paramref name="at"/> heading <paramref name="yaw"/> (<see cref="Lay"/>). It stands only where its leg reaches;
        /// else it hangs.
        /// </summary>
        void Land(int i, Vector3 at, float yaw)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            Lay(i, at, yaw);
            state.Push = 0;
            state.Planted = Vector3.Distance(Hip(i), Ankle(leg, state)) <= walker.Reach(leg) * Overstretch;
            walk.Aims[i] = null;
            // Coming down out of its leg's reach (the ground fell away further than its knees let the body down): it steps into
            // nothing and goes over the way it went.
            if (!state.Planted && state.Swings && state.Foot.Y < Hip(i).Y && !Drops()) Trouble(MissCost, Drain.Miss);
            if (state.Planted) Footing(i);
            if (state.Planted && state.Swings) Kick(leg.Group, -1);
        }

        /// <summary>
        /// Lays the sole of leg <paramref name="i"/> on the ground at <paramref name="at"/> heading <paramref name="yaw"/>: on what lies under its
        /// corners and its middle as flat as its ankle tilts (on the highest of them), and finds the points that rest on it, its slope and its type.
        /// </summary>
        void Lay(int i, Vector3 at, float yaw)
        {
            ref var state = ref walk.Legs[i];
            var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
            var half = walker.Legs[i].Sole / 2;
            Span<float> heights = stackalloc float[5];
            Span<Vector2> places = stackalloc Vector2[5];
            bool building = false;
            for (int k = 0; k < 5; k++)
            {
                places[k] = k < 4 ? Corners[k] * half : Vector2.Zero;
                var point = at + Vector3.Transform(new Vector3(places[k].X, 0, places[k].Y), heading);
                var top = GroundAt(point, Over(i, at.Y));
                heights[k] = top?.Y ?? at.Y;
                if (k == 4) building = top is { Building: true };
            }

            // The plane through the five, least squares (the corners lie symmetric round the middle).
            float mean = 0, sx = 0, sz = 0;
            for (int k = 0; k < 5; k++) (mean, sx, sz) = (mean + heights[k] / 5, sx + places[k].X * heights[k], sz + places[k].Y * heights[k]);
            float bx = sx / (4 * half.X * half.X), bz = sz / (4 * half.Y * half.Y);
            float steepness = 1 - Vector3.Normalize(new Vector3(-bx, 1, -bz)).Y;
            float slope = MathF.Sqrt(bx * bx + bz * bz), most = MathF.Tan(walker.AnkleTilt);
            var uphill = Vector3.Transform(new Vector3(bx, 0, bz), heading);
            if (slope > most) (bx, bz) = (bx * most / slope, bz * most / slope);

            float rise = float.MinValue;
            for (int k = 0; k < 5; k++) rise = MathF.Max(rise, heights[k] - (mean + bx * places[k].X + bz * places[k].Y));
            mean += rise;
            byte rests = 0;
            for (int k = 0; k < 5; k++)
                if (heights[k] >= mean + bx * places[k].X + bz * places[k].Y - RestSlack) rests |= (byte)(1 << k);

            var normal = Vector3.Transform(Vector3.Normalize(new Vector3(-bx, 1, -bz)), heading);
            (state.Foot, state.Yaw, state.Normal, state.Rests, state.Slope) = (at with { Y = mean }, yaw, Tilted(state.Normal, normal, AnkleSettles / Slow(walker) * dt), rests, new Vector2(uphill.X, uphill.Z));
            state.Ground = ground.At(state.Foot, building, steepness);
        }

        /// <summary>
        /// What a foot just put down off the ground's plane through the other standing feet (a step up or down, a rock) costs the balance, the
        /// more so the faster it goes.
        /// </summary>
        void Footing(int i)
        {
            if (_stands) return;

            var foot = walk.Legs[i].Foot;
            float off = 0;
            for (int k = 0; k < walk.Legs.Length; k++)
            {
                if (k == i || !walk.Legs[k].Planted) continue;

                var other = walk.Legs[k].Foot;
                off = MathF.Max(off, MathF.Abs(foot.Y - other.Y - Vector2.Dot(grade, new Vector2(foot.X - other.X, foot.Z - other.Z))));
            }

            float rough = off / walker.Reach(walker.Legs[i]) - RoughFree;
            if (rough > 0) Trouble(RoughCost * rough * float.Lerp(0.5f, 1, Going), Drain.Rough);
        }

        /// <summary>
        /// A foot that hangs (it lost the ground: stretched past its length, or put down out of its reach) is carried to its place under
        /// the hip as fast as a step carries it, lifted clear of the ground and no lower than the leg reaches, and stands there once the
        /// ground is within its reach.
        /// </summary>
        void Hang(int i)
        {
            ref var state = ref walk.Legs[i];
            var leg = walker.Legs[i];
            var hip = Hip(i);
            var place = Place(i, _frame.Yaw);
            if (_stands)
            {
                // Where it finds a foothold round its place; without one its body comes down toward the ground there (Aims, Lie).
                var forward = new Vector3(MathF.Sin(_frame.Yaw), 0, MathF.Cos(_frame.Yaw));
                state.From = state.Foot;
                if (Foothold(i, place, Vector3.Zero, forward, Vector3.Cross(Vector3.UnitY, forward)) is { } found) place = found;
                if (GroundAt(place, hip.Y) is { } below && hip.Y - below.Y < HangDepth * walker.Reach(leg)) walk.Aims[i] = place with { Y = below.Y };
            }

            var way = Flat(place - state.Foot);
            float fastest = 2 * walker.Stride(leg) / _rhythm.Swing * dt, far = way.Length();
            var at = far > fastest ? state.Foot + way * (fastest / far) : state.Foot + way;
            float lowest = hip.Y - walker.Reach(leg) - leg.Ankle;
            var top = GroundAt(at, hip.Y);
            bool there = far <= fastest;
            at.Y = there || top is not { } under ? lowest : MathF.Max(lowest, under.Y + walker.StepHeight);
            (state.Foot, state.Yaw, state.Normal) = (at, _frame.Yaw + leg.Toes, _frame.Up);
            if (there && top is { } ground && ground.Y >= lowest) Land(i, at with { Y = ground.Y }, _frame.Yaw + leg.Toes);
            // At its place with no ground in its reach: it stands on what it has left.
            else if (there && !Drops()) Trouble(HangCost * dt, Drain.Miss);
        }
    }
}
