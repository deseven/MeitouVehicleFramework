using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// The combat AI's driving: straight at the point it gives, at the speed it gives.
/// </summary>
internal static class TacticalDriver
{
    /// <summary>
    /// How far off its nose (radians) a point a walker is asked only to turn to must be before it turns (<see cref="Drive"/>).
    /// </summary>
    const float StandBand = 0.1f;

    /// <summary>
    /// The combat AI's steer (<see cref="VehicleRoute.Tactic"/>): as <see cref="DirectControl.Drive"/>, straight at
    /// <paramref name="goal"/>, but at the speed the AI asks for whatever the distance, ahead or backing as it says (a skid-steered one
    /// turns on the spot for a point far off its nose, a car turns round at <see cref="VehicleDriver.TurningSpeed"/>). No path, no arrival:
    /// the AI owns the point and its own stuck handling.
    /// </summary>
    internal static DriveInput Drive(Vehicle v, VehicleRoute route, Vector3 goal, TacticalSteer tactic, GroundMap? map, float dt)
    {
        var d = v.Definition;
        (route.Reversing, route.Swing, route.Stuck, route.Backing) = (0, 0, 0, tactic.Reverse);
        var at = Flat(v.Position);
        var to = Flat(goal) - at;
        float way = tactic.Reverse ? -1 : 1, speed = v.Speed * way;
        if (tactic.Speed <= 0 || to.LengthSquared() < 1)
        {
            route.Stall = 0;
            return DriveInput.Hold;
        }

        float reach = MathF.Max(d.Size.Z, MathF.Abs(v.Speed) * VehicleDriver.LookAheadSeconds), length = to.Length();
        // Kept clear of another vehicle (GroundAvoidance): the aim shifted across the way, put at least twice as far ahead, as on a path.
        bool shifted = v.Avoid.Shift != 0 && !tactic.Reverse;
        if (shifted) reach = MathF.Max(reach, 2 * MathF.Abs(v.Avoid.Shift));
        var aim = length > reach ? at + to * (reach / length) : at + to;
        if (shifted) aim += new Vector2(to.Y, -to.X) / length * v.Avoid.Shift;
        route.Aim = aim;
        var (angle, turn) = PathPursuit.Pursuit(v, at, aim);
        float rear = angle - MathF.PI * MathF.Sign(angle);
        float full, steer;
        if (d.Turning is { } skid)
        {
            full = tactic.Reverse ? MathF.Min(VehicleDriver.Backing(d), Cornering.SkidSpeed(d, skid, rear)) : Cornering.SkidSpeed(d, skid, angle);
            steer = Cornering.SkidSteer(skid, tactic.Reverse ? rear : angle);
        }
        else if (tactic.Reverse)
        {
            float back = MathF.Atan(2 * Cornering.Wheelbase(d) * MathF.Sin(rear) / MathF.Max(Vector2.Distance(aim, at), 1));
            full = VehicleDriver.BackingSpeed;
            steer = -Math.Clamp(back / d.MaxSteer, -1, 1);
        }
        else
        {
            (steer, full) = TipGuard.Turned(v, angle, turn, speed);
        }

        if (!tactic.Reverse && map is not null && SpeedAhead.MindsGround(v)) full = MathF.Min(full, SpeedAhead.GroundAhead(v, map, at, to / length));
        // The AI asks for shares of the figure; asked for the figure itself, it wants all the vehicle gives.
        float top = Pedals.Full(v), asked = tactic.Speed >= d.TopSpeed ? top : tactic.Speed;
        float wanted = MathF.Min(MathF.Min(asked, full), VehicleDriver.Cap(v));
        // A walker asked for less than that only turns, and only to a point over StandBand off its nose: asked for a crawl to turn while it
        // stood, it crept on by small steps, and its feet kept stepping to follow the slightest turn.
        if (v.Walk is not null && tactic.Speed < StuckWatch.StuckSpeed)
        {
            if (MathF.Abs(angle) < StandBand)
            {
                route.Stall = 0;
                return DriveInput.Hold;
            }

            wanted = 0;
        }

        if (speed < -StuckWatch.StuckSpeed && d.Medium != VehicleMedium.Water) return new DriveInput(0, 1, steer);

        float hold = wanted > StuckWatch.StuckSpeed ? Pedals.Holding(v, speed, wanted, way) : 0;
        float throttle = wanted >= top ? 1 : Math.Clamp(hold + (wanted - speed) * Pedals.Gain(false), 0, 1);
        float brake = Pedals.Brake(v, speed, wanted, way);
        throttle = Pedals.Starting(v, route, throttle, wanted, brake, dt);
        return new DriveInput(brake > 0 ? 0 : way * throttle, brake, steer);
    }
}
