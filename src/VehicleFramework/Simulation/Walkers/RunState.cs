using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// One leg of a walker that runs or is about to (<see cref="RunState"/>).
/// </summary>
internal struct RunLeg
{
    /// <summary>
    /// How its joints are turned (<see cref="LegJoints"/>; zero: not known yet) and how fast they turn (radians per second).
    /// </summary>
    public Vector4 Turn, Turning;
    /// <summary>
    /// How far its ankle is beside its hip (units) and how fast that changes (units per second).
    /// </summary>
    public Vector2 Side;
    /// <summary>
    /// Whether its foot stood at the last step.
    /// </summary>
    public bool Stood;
    /// <summary>
    /// How much of its foot's way through the air is gone (0 to 1), how much higher than its gait lifts it it goes for what lies in its way (units), and in how many
    /// seconds it meets the ground (<see cref="RunGait.Never"/>: none is in reach).
    /// </summary>
    public float Gone, Over, Meets;
    /// <summary>
    /// Where its ankle comes down from where its hip is then (its heading's frame; zero: not known yet), and the up of the ground there.
    /// </summary>
    public Vector3 Aim, Bed;
    /// <summary>
    /// Whether it is one of the feet that carry the body now and has yet to come down.
    /// </summary>
    public bool Due;
}

/// <summary>
/// A walker's run between steps (<see cref="WalkerDynamics.Run"/>), and before it its legs' joints as its walk comes near to one.
/// </summary>
internal sealed class RunState(int legs)
{
    public RunLeg[] Legs { get; } = new RunLeg[legs];
    /// <summary>
    /// Whether it runs (else it walks, nearly fast enough to), and whether a group's feet have just come down in its walk, all of them: a run begins with that.
    /// </summary>
    public bool On, Came;
    /// <summary>
    /// Whether a foot of its walk found no ground in its reach at the last step, and its run's legs are to take it on from there, however slow it is: driven by hand it goes on over an edge.
    /// </summary>
    public bool Drops;
    /// <summary>
    /// The group of legs that carries it, or did last.
    /// </summary>
    public int Beat;
    /// <summary>
    /// The seconds since that group came down, and since its stand was over.
    /// </summary>
    public float Stood, Aloft;
    /// <summary>
    /// How much of the step under way is gone (0 to 1 from touch-down to touch-down, over 1 as long as none comes), and how fast it goes (per second).
    /// </summary>
    public float Phase, Pace;
    /// <summary>
    /// The slope it runs on, and the one from its last foothold to the one it stands on (rise per unit ahead).
    /// </summary>
    public float Grade, Rise;
    /// <summary>
    /// The foothold it stands on, taken to the middle under it (null: none yet).
    /// </summary>
    public Vector3? Foothold;
    /// <summary>
    /// Its nod and its roll over the legs that carry it (degrees) and how fast they change; and what of them is left from before a foot came down out of its time, with
    /// how fast that goes.
    /// </summary>
    public Vector2 Rocks, Rocking, Late, Fades;
    /// <summary>
    /// The up its nod and its roll give it, and how fast they turned it at the last step (radians per second).
    /// </summary>
    public Vector3 Up, Turning;
    /// <summary>
    /// Whether it falls (the ground is further off than its step leaves it for), and whether it came down hard from that, on all its legs: those that don't carry it are
    /// taken forward for the next step at once.
    /// </summary>
    public bool Falls, Caught;

    /// <summary>
    /// All of it, in the order it is saved and hashed in.
    /// </summary>
    public void Pass(ref StateNumbers numbers)
    {
        numbers.Pass(ref On);
        numbers.Pass(ref Came);
        numbers.Pass(ref Beat);
        if (numbers.Reads) Beat = Math.Clamp(Beat, 0, 1);
        numbers.Pass(ref Stood);
        numbers.Pass(ref Aloft);
        numbers.Pass(ref Phase);
        numbers.Pass(ref Pace);
        numbers.Pass(ref Grade);
        numbers.Pass(ref Rise);
        var (stands, at) = (Foothold is not null, Foothold ?? Vector3.Zero);
        numbers.Pass(ref stands);
        numbers.Pass(ref at);
        if (numbers.Reads) Foothold = stands ? at : null;
        numbers.Pass(ref Rocks);
        numbers.Pass(ref Rocking);
        numbers.Pass(ref Late);
        numbers.Pass(ref Fades);
        numbers.Pass(ref Up);
        numbers.Pass(ref Turning);
        numbers.Pass(ref Falls);
        numbers.Pass(ref Caught);
        numbers.Pass(ref Drops);
        foreach (ref var leg in Legs.AsSpan())
        {
            numbers.Pass(ref leg.Turn);
            numbers.Pass(ref leg.Turning);
            numbers.Pass(ref leg.Side);
            numbers.Pass(ref leg.Stood);
            numbers.Pass(ref leg.Gone);
            numbers.Pass(ref leg.Over);
            numbers.Pass(ref leg.Meets);
            numbers.Pass(ref leg.Aim);
            numbers.Pass(ref leg.Bed);
            numbers.Pass(ref leg.Due);
        }
    }
}
