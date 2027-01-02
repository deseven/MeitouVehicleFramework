using System.Numerics;
using static VehicleFramework.Vehicles.TopView;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Flown by the player's direct 3D steering (<see cref="FlightSteerOrder"/>).
/// </summary>
internal static partial class FlightPilot
{
    /// <summary>
    /// Direct 3D steering (<see cref="FlightSteerOrder"/>): no terrain-clearance floor while orders arrive (the player may fly into the
    /// ground; wheels standing for <see cref="DownTicks"/> park it as <see cref="Touch"/> does), keeping <see cref="Wander"/> gusts and
    /// traffic separation, and handing back via <see cref="LetGo"/> once the hold expires.
    /// </summary>
    static void Direct(World world, Vehicle v, FlightState f, float dt)
    {
        var d = v.Definition;
        var flight = d.Flight!;
        f.Phase = FlightPhase.Hover;
        f.Landing = false;
        f.LandAsked = false;
        f.Spot = null;

        var horiz = new Vector2(f.DirectSteer.X, f.DirectSteer.Z);
        float top = MathF.Min(v.Makes, v.SpeedCap);
        var (_, rate) = Wander(world, v, f, dt);
        f.Velocity = horiz * top + (flight.Gas is null ? Flat(rate) : Vector2.Zero);

        // An airship makes no way sideways: while moving horizontally its nose follows its path (Yaw only turns it in place).
        if (flight.Gas is not null)
        {
            if (f.Velocity.Length() > NoseSpeed) f.Yaw = MathF.Atan2(f.Velocity.X, f.Velocity.Y);
            else if (f.DirectYaw is { } yaw) f.Yaw = yaw;
        }
        else if (f.DirectYaw is { } yaw) f.Yaw = yaw;
        else if (horiz.LengthSquared() > 1e-4f) f.Yaw = MathF.Atan2(horiz.X, horiz.Y);

        float climb = ClimbRate(v);
        float descent = MathF.Max(flight.SinkRate, flight.DescentRate);
        float wantRise = f.DirectSteer.Y >= 0 ? f.DirectSteer.Y * climb : f.DirectSteer.Y * descent;
        f.Rise = wantRise + rate.Y;

        if (f.DirectSteer.Y > 0) f.Down = 0;
        else
        {
            Touch(v, f, DownTicks);
            if (f.Phase == FlightPhase.Parked)
            {
                f.LetGoOfDirect();
                return;
            }
        }

        f.DirectLeft = MathF.Max(0, f.DirectLeft - dt);
        if (f.DirectLeft == 0) ReleaseDirect(v, f);
    }

    /// <summary>
    /// Releases direct steering (<see cref="FlightSteerOrder"/>) and hands the aircraft back to the stock pilot (<see cref="LetGo"/>:
    /// hover at cruise height in <see cref="FlightMode.Hover"/>, look for a landing spot in <see cref="FlightMode.Land"/>).
    /// </summary>
    internal static void ReleaseDirect(Vehicle v, FlightState f)
    {
        f.LetGoOfDirect();
        if (f.Phase is FlightPhase.Hover or FlightPhase.Cruise or FlightPhase.Descend) LetGo(v, f);
    }
}
