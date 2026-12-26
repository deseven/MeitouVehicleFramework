using System.Numerics;
using Meitou.Data.World;

namespace VehicleFramework.Vehicles;

internal static partial class WalkerDynamics
{
    /// <summary>
    /// A leg as its body has it (vehicle space): its ankle from its hip, the way its knee bends (unit, square to that) and its sole's turn.
    /// </summary>
    readonly record struct Limb(Vector3 Ankle, Vector3 Knee, Quaternion Sole)
    {
        /// <summary>
        /// <paramref name="leg"/> as <paramref name="state"/> has it on a body with its origin at <paramref name="origin"/>, turned by <paramref name="turn"/>.
        /// </summary>
        public static Limb Of(LegDefinition leg, in LegState state, Vector3 origin, Quaternion turn)
        {
            var back = Quaternion.Conjugate(turn);
            var (up, toes) = WalkerLimbs.Sole(state);
            var ankle = Vector3.Transform(state.Foot + up * leg.Ankle - toes * leg.SoleAhead - origin, back) - leg.Hip;
            float far = ankle.Length();
            var down = far > 1e-3f ? ankle / far : -Vector3.UnitY;
            var knee = WalkerLimbs.Square(state.Bend.LengthSquared() > 1e-6f ? Vector3.Transform(state.Bend, back) : KneeWay(leg, Quaternion.Identity), down);
            if (knee == Vector3.Zero) knee = WalkerLimbs.Square(MathF.Abs(down.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitY, down);
            return new Limb(down * Math.Clamp(far, MathF.Abs(leg.Thigh - leg.Shin) + 0.1f, leg.Thigh + leg.Shin - 0.1f), knee, Quaternion.Normalize(back * WalkerLimbs.Turn(Vector3.Cross(up, toes), up, toes)));
        }

        /// <summary>
        /// This leg brought <paramref name="share"/> of the way to <paramref name="to"/>: swung about its hip in its own plane, its knee folding.
        /// </summary>
        public Limb Toward(in Limb to, float share)
        {
            float far = Ankle.Length(), goal = to.Ankle.Length();
            Vector3 down = Ankle / far, end = to.Ankle / goal;
            var swing = Swung(down, end, share, Vector3.Cross(Knee, down));
            var line = Vector3.Normalize(Vector3.Transform(down, swing));
            Vector3 knee = WalkerLimbs.Square(Vector3.Transform(Knee, swing), line), way = WalkerLimbs.Square(to.Knee, line);
            if (way == Vector3.Zero) way = knee;
            knee = WalkerLimbs.Square(Vector3.Transform(knee, Swung(knee, way, share, line)), line);
            return new Limb(line * float.Lerp(far, goal, share), knee, Quaternion.Normalize(Quaternion.Slerp(Sole, to.Sole, share)));
        }

        /// <summary>
        /// Puts it into <paramref name="state"/>, in the air, on a body with its origin at <paramref name="origin"/>, turned by <paramref name="turn"/>.
        /// </summary>
        public void Put(LegDefinition leg, ref LegState state, Vector3 origin, Quaternion turn)
        {
            var sole = turn * Sole;
            Vector3 up = Vector3.Transform(Vector3.UnitY, sole), toes = Vector3.Transform(Vector3.UnitZ, sole);
            state.Foot = origin + Vector3.Transform(leg.Hip + Ankle, turn) - up * leg.Ankle + toes * leg.SoleAhead;
            (state.Normal, state.Toes, state.Yaw, state.Bend) = (up, toes, WalkerLimbs.Heading(up, toes) ?? state.Yaw, Vector3.Transform(Knee, turn));
        }

        /// <summary>
        /// Where its knee is from its hip.
        /// </summary>
        public Vector3 Bent(LegDefinition leg)
        {
            float far = Ankle.Length(), cos = Math.Clamp((leg.Thigh * leg.Thigh + far * far - leg.Shin * leg.Shin) / (2 * leg.Thigh * far), -1, 1);
            return Ankle * (leg.Thigh * cos / far) + Knee * (leg.Thigh * MathF.Sqrt(1 - cos * cos));
        }
    }

    /// <summary>
    /// A fallen walker as the one lump it rolls as, its legs with its body: the points of it that may touch the ground (from its centre of mass, vehicle
    /// space), and those that are near it as it lies (world, from its centre of mass, and how far over the ground).
    /// </summary>
    sealed class Lump
    {
        /// <summary>
        /// What of it may touch the ground is looked for up to so far over its lowest point; a point further than that under the top of a building or a vehicle
        /// is beside it, not on it; and how near its lowest point another touches the ground too (units).
        /// </summary>
        const float NearGround = 12, InWall = 8, Touches = 0.05f;
        /// <summary>
        /// The up part of the ground's normal under which it is a wall (45 degrees), and how far into another a wall must push it not to do so (units).
        /// </summary>
        const float WallUp = 0.7f, Wedged = 1;
        /// <summary>
        /// The turns its way is planned in (radians).
        /// </summary>
        const float RollTurn = 3 * MathF.PI / 180;

        readonly List<Vector3> _points = [];
        readonly List<(Vector3 At, float Over)> _near = [];
        readonly List<(Vector3 At, float Over, Vector3 Off)> _walls = [];
        float _lowest;

        /// <summary>
        /// Takes the form of <paramref name="d"/>: its boxes, its main one with its bottom ends cut as its body has them, and its legs' knees and feet.
        /// </summary>
        public void Shape(VehicleDefinition d, ReadOnlySpan<Limb> limbs)
        {
            _points.Clear();
            var half = d.Size / 2;
            float cut = VehiclePhysics.Cut(d);
            for (int k = 0; k < 27; k++)
            {
                int x = k % 3 - 1, y = k / 3 % 3 - 1, z = k / 9 - 1;
                if (k != 13) _points.Add(new Vector3(x * half.X, y * half.Y, z * (half.Z - cut * (1 - y) / 2)) - d.CentreOfMass);
            }

            foreach (var box in d.Boxes) Corners(box.Centre - d.CentreOfMass, Quaternion.Identity, box.Size / 2);
            for (int i = 0; i < limbs.Length; i++)
            {
                var leg = d.Walker!.Legs[i];
                Vector3 hip = leg.Hip - d.CentreOfMass, knee = hip + limbs[i].Bent(leg), ankle = hip + limbs[i].Ankle;
                float tall = WalkerLimbs.Tall(leg) / 2;
                Bone(hip, knee, limbs[i].Knee, WalkerLimbs.Thickness(leg) / 2);
                Bone(knee, ankle, limbs[i].Knee, WalkerLimbs.Thickness(leg) / 2);
                Corners(ankle + Vector3.Transform(new Vector3(0, tall - leg.Ankle, leg.SoleAhead), limbs[i].Sole), limbs[i].Sole, new Vector3(leg.Sole.X / 2, tall, leg.Sole.Y / 2));
            }
        }

        void Bone(Vector3 from, Vector3 to, Vector3 front, float thick)
        {
            var down = Vector3.Normalize(to - from);
            front = WalkerLimbs.Square(front, down);
            var side = Vector3.Cross(front, down);
            for (int k = 0; k < 8; k++) _points.Add((k < 4 ? from : to) + (front * ((k & 1) * 2 - 1) + side * ((k >> 1 & 1) * 2 - 1)) * thick);
        }

        void Corners(Vector3 centre, Quaternion turn, Vector3 half)
        {
            for (int k = 0; k < 8; k++)
                _points.Add(centre + Vector3.Transform(new Vector3((k & 1) * 2 - 1, (k >> 1 & 1) * 2 - 1, (k >> 2) * 2 - 1) * half, turn));
        }

        /// <summary>
        /// Finds what of it is near the ground with its centre of mass at <paramref name="centre"/>, turned by <paramref name="turn"/>, on ground whose up is
        /// about <paramref name="up"/>; returns how far over the ground its lowest point is (under 0: in it; 0 where nothing is known of the ground), how
        /// far a wall it is in pushes it aside (level), and whether it is wedged between walls, which hold it up as the ground does. Lifted off a single one
        /// too, a walker that drew its legs in at the foot of a cliff rose metres into the air beside it.
        /// </summary>
        public (float Over, Vector3 Aside, bool Wedged) Lay(VehiclePhysics physics, int id, Vector3 centre, Quaternion turn, Vector3 up)
        {
            float low = float.MaxValue, from = float.MinValue, to;
            foreach (var point in _points) low = MathF.Min(low, Vector3.Dot(Vector3.Transform(point, turn), up));
            _near.Clear();
            _walls.Clear();
            _lowest = float.MaxValue;
            // Where its lowest point hangs over a drop, what lies on the ground is that much higher.
            for (int pass = 0; pass < 2; pass++, from = to)
            {
                to = low + NearGround + (pass == 0 || _near.Count == 0 ? 0 : MathF.Max(0, _lowest * up.Y));
                foreach (var point in _points)
                {
                    var arm = Vector3.Transform(point, turn);
                    if (Vector3.Dot(arm, up) is var high && (high <= from || high > to)) continue;

                    var at = centre + arm;
                    if (physics.Floor(at.X, at.Z, at.Y + InWall, id) is not { } ground || at.Y - ground.Y < -InWall && (ground.Building || ground.Vehicle > 0)) continue;

                    float over = at.Y - ground.Y;
                    if (ground.Up.Y < WallUp)
                    {
                        // Out of it on the level, as deep as it is in it.
                        var off = ground.Up with { Y = 0 };
                        _walls.Add((arm, over, off * (MathF.Max(0, -over) * ground.Up.Y / off.LengthSquared())));
                        continue;
                    }

                    _near.Add((arm, over));
                    _lowest = MathF.Min(_lowest, over);
                }
            }

            var aside = Vector3.Zero;
            foreach (var wall in _walls)
                if (wall.Off.LengthSquared() > aside.LengthSquared()) aside = wall.Off;

            bool wedged = false;
            foreach (var wall in _walls)
                wedged |= wall.Off != Vector3.Zero && wall.Off.Length() - Vector3.Dot(aside, Vector3.Normalize(wall.Off)) > Wedged;

            if (_near.Count > 0 && !wedged) return (_lowest, aside, false);

            foreach (var (at, over, _) in _walls)
            {
                _near.Add((at, over));
                _lowest = MathF.Min(_lowest, over);
            }

            return (_near.Count > 0 ? _lowest : 0, Vector3.Zero, wedged);
        }

        /// <summary>
        /// What of it touches the ground furthest along <paramref name="way"/>, as found last (from its centre of mass; null: nothing).
        /// </summary>
        public Vector3? Furthest(Vector3 way)
        {
            Vector3? found = null;
            float most = float.MinValue;
            foreach (var (at, over) in _near)
                if (over <= _lowest + Touches && Vector3.Dot(at, way) is var far && far > most) (found, most) = (at, far);

            return found;
        }

        /// <summary>
        /// Rolled over a plane whose up is <paramref name="up"/>, turned by <paramref name="turn"/> as it starts, <paramref name="angle"/> radians
        /// toward <paramref name="along"/>: how high its weight is lifted on the way in all, how far along the ground it comes, and how far it
        /// reaches out ahead of that in the end (units).
        /// </summary>
        public (float Lift, float Goes, float Ahead) Rolled(Quaternion turn, Vector3 along, Vector3 up, float angle)
        {
            Span<Vector2> flat = _points.Count <= 256 ? stackalloc Vector2[_points.Count] : new Vector2[_points.Count];
            for (int i = 0; i < flat.Length; i++) flat[i] = Vector3.Transform(_points[i], turn) is var p ? new Vector2(Vector3.Dot(p, along), Vector3.Dot(p, up)) : default;

            float lift = 0, height = 0, stood = 0, ahead = 0;
            int pivot = -1, steps = Math.Max(1, (int)MathF.Ceiling(angle / RollTurn));
            for (int step = 0; step <= steps; step++)
            {
                var (sin, cos) = MathF.SinCos(angle * step / steps);
                float X(Vector2 p) => p.X * cos + p.Y * sin;
                float low = float.MaxValue;
                int lowest = 0;
                ahead = 0;
                for (int i = 0; i < flat.Length; i++)
                {
                    float y = flat[i].Y * cos - flat[i].X * sin;
                    if (y < low) (low, lowest) = (y, i);
                    ahead = MathF.Max(ahead, X(flat[i]));
                }

                // Where the point it rolls over stands: the next one is that far from the last.
                stood += pivot < 0 ? X(flat[lowest]) : X(flat[lowest]) - X(flat[pivot]);
                pivot = lowest;
                float now = -low * up.Y + (stood - X(flat[lowest])) * along.Y;
                if (step > 0) lift += MathF.Max(0, now - height);
                height = now;
            }

            return (lift, stood - (flat[pivot].X * MathF.Cos(angle) + flat[pivot].Y * MathF.Sin(angle)), ahead);
        }
    }

    [ThreadStatic] static Lump? t_lump;

    static Lump Lying => t_lump ??= new Lump();
}
