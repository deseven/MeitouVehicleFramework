using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The height of what a vehicle stands on at (<paramref name="x"/>, <paramref name="z"/>).
/// </summary>
internal delegate float GroundAt(float x, float z);

/// <summary>
/// The geometry of a coupling: how far a drawbar turns at a hitch and how high it is held there, where its eye is, and how the towed vehicle stands
/// behind the one that tows it.
/// </summary>
internal static class CouplingShape
{
    /// <summary>
    /// What stays between the two bodies with the drawbar turned aside as far as it goes (units).
    /// </summary>
    const float Gap = 0.5f;
    /// <summary>
    /// The least and the most a drawbar turns to either side at a hitch, whatever room the bodies leave it (radians: 30 and 80 degrees).
    /// </summary>
    const float LeastSwing = MathF.PI / 6, MostSwing = 80 * MathF.PI / 180;
    /// <summary>
    /// The steepest a drawbar is coupled at (radians).
    /// </summary>
    const float MostRaise = 0.6f;
    /// <summary>
    /// The share of its limits a drawbar is turned by at most as a vehicle is put at a hitch, so that its stops don't push at once.
    /// </summary>
    const float Within = 0.98f;

    /// <summary>
    /// How far the drawbar of <paramref name="towed"/> turns to either side at the hitch of <paramref name="ahead"/> (radians): until the nearer front
    /// corner of its body would touch the other's tail. Without this stop a trailer backed hard folded up until the two bodies stood a metre in each
    /// other: the joint pulls harder than their contact pushes.
    /// </summary>
    public static float Swing(VehicleDefinition ahead, VehicleDefinition towed)
    {
        var bar = towed.Drawbar!;
        float behind = -ahead.Size.Z / 2 - ahead.Hitch!.Position.Z, wide = towed.HalfWidth, nose = towed.Size.Z / 2, swing;
        if (bar.Steers)
        {
            // The body turns on by itself about the pivot: as if its corner always pointed at the tail.
            float corner = new Vector2(wide, MathF.Max(0, nose - bar.Pivot.Z)).Length();
            swing = MathF.Acos(Math.Clamp((corner + Gap - behind) / Flat(bar.Eye - bar.Pivot).Length(), -1, 1));
        }
        else
        {
            var corner = new Vector2(wide, bar.Eye.Z - nose);
            swing = MathF.Acos(Math.Clamp((Gap - behind) / corner.Length(), -1, 1)) - MathF.Atan2(corner.X, corner.Y);
        }

        return Math.Clamp(swing, LeastSwing, MostSwing);
    }

    /// <summary>
    /// How far a drawbar that doesn't steer is raised from where it is modelled at the hitch of <paramref name="ahead"/> (radians): so that both stand
    /// level on level ground.
    /// </summary>
    public static float Raise(VehicleDefinition ahead, VehicleDefinition towed)
    {
        var bar = towed.Drawbar!;
        float up = VehicleFitting.Stance(ahead) + ahead.Hitch!.Position.Y - Stance(towed) - bar.Pivot.Y, most = MathF.Sin(MostRaise);
        return MathF.Asin(Math.Clamp(up / bar.Length, -most, most)) - Slant(bar);
    }

    /// <summary>
    /// <see cref="VehicleFitting.Stance"/> on the wheels that stay down while it is towed.
    /// </summary>
    static float Stance(VehicleDefinition d) => d.Wheels.Where(w => w.Folds == 0).Select(w => w.Radius + w.Travel * (1 - w.Rest) - w.Mount.Y).DefaultIfEmpty(d.Size.Y / 2).Max();

    /// <summary>
    /// How steeply a drawbar is modelled from its pivot up to its eye (radians).
    /// </summary>
    static float Slant(DrawbarDefinition bar) => MathF.Asin((bar.Eye.Y - bar.Pivot.Y) / bar.Length);

    /// <summary>
    /// Where the eye of <paramref name="d"/>'s drawbar is in its space, the drawbar raised by <paramref name="tilt"/> and then turned by
    /// <paramref name="turn"/>.
    /// </summary>
    public static Vector3 Eye(VehicleDefinition d, float turn, float tilt)
    {
        var bar = d.Drawbar!;
        var (up, along) = MathF.SinCos(Slant(bar) + tilt);
        var (aside, ahead) = MathF.SinCos(turn);
        return bar.Pivot + bar.Length * new Vector3(along * aside, up, along * ahead);
    }

    /// <summary>
    /// How the drawbar of <paramref name="d"/> points at <paramref name="ball"/> of its space.
    /// </summary>
    public static (float Turn, float Tilt) Aim(VehicleDefinition d, Vector3 ball)
    {
        var bar = d.Drawbar!;
        var to = ball - bar.Pivot;
        return (MathF.Atan2(to.X, to.Z), MathF.Atan2(to.Y, Flat(to).Length()) - Slant(bar));
    }

    /// <summary>
    /// The heading that <paramref name="v"/>, standing as <paramref name="was"/>, gets by swinging its drawbar over to <paramref name="ball"/> where it
    /// stands: of the drawbar, which one that doesn't steer shares with the body.
    /// </summary>
    public static float Toward(Vehicle v, in Stand was, Vector3 ball)
    {
        var bar = v.Definition.Drawbar!;
        var to = ball - was.World(bar.Steers ? bar.Pivot : Footing.Of(v).Middle);
        return MathF.Atan2(to.X, to.Z);
    }

    /// <summary>
    /// The heading of the drawbar of <paramref name="v"/>, standing as <paramref name="was"/>.
    /// </summary>
    public static float Heading(in Stand was) => VehicleRecovery.Heading(was.Rotation) + was.Turn;

    /// <summary>
    /// How <paramref name="v"/>, which stands as <paramref name="was"/>, stands on the <paramref name="ground"/> at the hitch of
    /// <paramref name="ahead"/>, itself standing as <paramref name="at"/>, with its drawbar's heading as near <paramref name="heading"/> as the hitch lets
    /// it and its body turned no further than that takes; null where the ground is too steep or the hitch too high or low for it.
    /// </summary>
    public static Stand? AtHitch(Vehicle ahead, in Stand at, Vehicle v, in Stand was, float heading, GroundAt ground)
    {
        var d = v.Definition;
        var bar = d.Drawbar!;
        var ball = at.World(ahead.Definition.Hitch!.Position);
        float front = VehicleRecovery.Heading(at.Rotation), swing = Within * Swing(ahead.Definition, d);
        heading = front + Math.Clamp(Turned(heading - front), -swing, swing);
        var stand = bar.Steers ? Pulled(v, ball, heading, VehicleRecovery.Heading(was.Rotation), ground) : Hung(v, ball, heading, Raise(ahead.Definition, d), ground);
        return stand is { } found && !VehicleRecovery.Tilted(found.Rotation, VehicleRecovery.GroundTilt) ? found : null;
    }

    /// <summary>
    /// One that stands on its own wheels behind a drawbar of <paramref name="heading"/> whose eye is at <paramref name="ball"/>, its body turned as near
    /// <paramref name="yaw"/> as its steering lets it.
    /// </summary>
    static Stand? Pulled(Vehicle v, Vector3 ball, float heading, float yaw, GroundAt ground)
    {
        var d = v.Definition;
        var bar = d.Drawbar!;
        float most = Within * d.MaxSteer, up = 0;
        yaw = heading - Math.Clamp(Turned(heading - yaw), -most, most);
        var footing = Footing.Of(v);
        Stand stand = default;
        // How far the pivot is from the ball across follows from its height over the ground there.
        for (int i = 0; i < Rounds; i++)
        {
            float across = MathF.Sqrt(bar.Length * bar.Length - up * up);
            stand = footing.Standing(yaw, bar.Pivot, Flat(ball) - across * Way(heading), ground);
            up = ball.Y - stand.World(bar.Pivot).Y;
            if (MathF.Abs(up) > bar.Length * MathF.Sin(MostRaise)) return null;
        }

        var (turn, tilt) = Aim(d, Vector3.Transform(ball - stand.Position, Quaternion.Conjugate(stand.Rotation)));
        return stand with { Turn = turn, Tilt = tilt };
    }

    /// <summary>
    /// One that hangs its nose on the hitch: its drawbar, raised by <paramref name="tilt"/>, and its body are one, on its wheels' middle and on
    /// <paramref name="ball"/>.
    /// </summary>
    static Stand? Hung(Vehicle v, Vector3 ball, float heading, float tilt, GroundAt ground)
    {
        var eye = Eye(v.Definition, 0, tilt);
        var footing = Footing.Of(v);
        var arm = eye - footing.Middle;
        float reach = new Vector2(arm.Z, arm.Y).Length(), slant = MathF.Atan2(arm.Y, arm.Z), pitch = 0, roll = 0;
        for (int i = 0; i < Rounds; i++)
        {
            var (height, _, across) = footing.Under(heading, Flat(ball) - reach * MathF.Cos(slant + pitch) * Way(heading), ground);
            float up = (ball.Y - height) / reach;
            if (!(MathF.Abs(up) < 1)) return null;

            (pitch, roll) = (MathF.Asin(up) - slant, across);
        }

        var rotation = BodySpace.Turned(heading, pitch, roll);
        return new Stand(ball - Vector3.Transform(eye, rotation), rotation, 0, tilt);
    }

    /// <summary>
    /// How often a vehicle's place and the ground under it are found from each other.
    /// </summary>
    const int Rounds = 3;

    static Vector2 Way(float heading) => new(MathF.Sin(heading), MathF.Cos(heading));

    static float Turned(float angle) => MathF.IEEERemainder(angle, MathF.Tau);

    /// <summary>
    /// What a towed vehicle stands on: how far to the side its wheels are, where the front and the rear ones are along it, and how high its origin is over
    /// them as they are pressed now.
    /// </summary>
    readonly record struct Footing(float Side, float Front, float Rear, float Height)
    {
        /// <summary>
        /// The middle of what its wheels stand on, in its space.
        /// </summary>
        public Vector3 Middle => new(0, -Height, (Front + Rear) / 2);

        /// <summary>
        /// That of <paramref name="v"/>, without the wheels it folds up while it is towed.
        /// </summary>
        public static Footing Of(Vehicle v)
        {
            float side = 0, front = float.MinValue, rear = float.MaxValue, height = 0;
            int down = 0;
            for (int i = 0; i < v.Wheels.Length; i++)
            {
                var wheel = v.Definition.Wheels[i];
                if (wheel.Folds > 0) continue;

                float pressed = v.Wheels[i].Compression > 0 ? v.Wheels[i].Compression : wheel.Rest * wheel.Travel;
                (side, front, rear) = (MathF.Max(side, MathF.Abs(wheel.Mount.X)), MathF.Max(front, wheel.Mount.Z), MathF.Min(rear, wheel.Mount.Z));
                (height, down) = (height + wheel.Radius + wheel.Travel - pressed - wheel.Mount.Y, down + 1);
            }

            // Without wheels (an empty slot) it lies on its body.
            var size = v.Definition.Size;
            return down > 0 ? new Footing(side, front, rear, height / down) : new Footing(size.X / 2, size.Z / 2, -size.Z / 2, size.Y / 2);
        }

        /// <summary>
        /// The <paramref name="ground"/> under the wheels with their middle at <paramref name="at"/>, seen from above, and the vehicle headed
        /// <paramref name="yaw"/>: its height, and how it rises ahead and to the left (radians).
        /// </summary>
        public (float Height, float Pitch, float Roll) Under(float yaw, Vector2 at, GroundAt ground)
        {
            var ahead = Way(yaw) * ((Front - Rear) / 2);
            var left = new Vector2(MathF.Cos(yaw), -MathF.Sin(yaw)) * Side;
            float At(Vector2 p) => ground(p.X, p.Y);
            float fl = At(at + ahead + left), fr = At(at + ahead - left), rl = At(at - ahead + left), rr = At(at - ahead - left);
            return ((fl + fr + rl + rr) / 4, Front > Rear ? MathF.Atan2((fl + fr - rl - rr) / 2, Front - Rear) : 0, Side > 0 ? MathF.Atan2((fl + rl - fr - rr) / 2, 2 * Side) : 0);
        }

        /// <summary>
        /// How it stands on the <paramref name="ground"/>, headed <paramref name="yaw"/>, with the point <paramref name="local"/> of its space over
        /// <paramref name="at"/>.
        /// </summary>
        public Stand Standing(float yaw, Vector3 local, Vector2 at, GroundAt ground)
        {
            var (rotation, stand) = (BodySpace.Turned(yaw, 0, 0), default(Stand));
            for (int i = 0; i < 2; i++)
            {
                // Level first, then as it leans there.
                var middle = at + Flat(Vector3.Transform(Middle - local, rotation));
                var (height, pitch, roll) = Under(yaw, middle, ground);
                rotation = BodySpace.Turned(yaw, pitch, roll);
                stand = new Stand(new Vector3(middle.X, height, middle.Y) - Vector3.Transform(Middle, rotation), rotation);
            }

            var off = at - Flat(stand.World(local));
            return stand with { Position = stand.Position + new Vector3(off.X, 0, off.Y) };
        }
    }
}
