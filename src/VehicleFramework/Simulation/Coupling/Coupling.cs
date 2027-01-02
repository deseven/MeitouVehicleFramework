using System.Numerics;
using BepuPhysics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What links a towed vehicle to the one <paramref name="ahead"/> of it (<see cref="VehicleCouplings"/>); the towed one has it
/// (<see cref="Vehicle.Coupling"/>). Saved as the other's id alone: what else is here lasts a moment or is made again.
/// </summary>
internal sealed class Coupling(Vehicle ahead)
{
    public Vehicle Ahead { get; } = ahead;
    /// <summary>
    /// Its way over to the hitch while that lasts (null: it is there).
    /// </summary>
    public CouplingMove? Move { get; set; }
    /// <summary>
    /// Whether the one ahead was put elsewhere: the towed one is put at its hitch in the next step, however near it is or still on its way.
    /// </summary>
    public bool Astray { get; set; }
    /// <summary>
    /// What holds the two bodies together in the physics scene (<see cref="CouplingJoints"/>; none while they are held).
    /// </summary>
    public List<ConstraintHandle> Joints { get; } = [];
}

/// <summary>
/// How a vehicle stands: where its origin is, its turn, and where its drawbar points (<see cref="Vehicle.DrawbarTurn"/>,
/// <see cref="Vehicle.DrawbarTilt"/>).
/// </summary>
internal readonly record struct Stand(Vector3 Position, Quaternion Rotation, float Turn = 0, float Tilt = 0)
{
    public static Stand Of(Vehicle v) => new(v.Position, v.Rotation, v.DrawbarTurn, v.DrawbarTilt);

    /// <summary>
    /// The point <paramref name="local"/> of its space in the world.
    /// </summary>
    public Vector3 World(Vector3 local) => Position + Vector3.Transform(local, Rotation);

    public Vector3 Forward => Vector3.Transform(Vector3.UnitZ, Rotation);

    /// <summary>
    /// How it stands <paramref name="share"/> of the way from <paramref name="from"/> to <paramref name="to"/>.
    /// </summary>
    public static Stand Between(in Stand from, in Stand to, float share) => new(Vector3.Lerp(from.Position, to.Position, share),
        Quaternion.Slerp(from.Rotation, to.Rotation, share), float.Lerp(from.Turn, to.Turn, share), float.Lerp(from.Tilt, to.Tilt, share));
}

/// <summary>
/// A vehicle's way over to a hitch (<see cref="VehicleCouplings"/>): from how it stood to how it will stand there, in <paramref name="ticks"/>, starting
/// and ending gently. The physics have no say in it. Not saved: a loaded one is at its hitch.
/// </summary>
internal sealed class CouplingMove(Stand from, Stand to, int ticks)
{
    int _done;

    public bool Done => _done >= ticks;

    /// <summary>
    /// How it stands a tick on.
    /// </summary>
    public Stand Next()
    {
        _done++;
        if (Done) return to;

        float share = (float)_done / ticks;
        return Stand.Between(from, to, share * share * (3 - 2 * share));
    }
}
