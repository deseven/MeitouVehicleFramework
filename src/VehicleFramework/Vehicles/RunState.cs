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
    /// The numbers of a run and of each of its legs in a save.
    /// </summary>
    const int Head = 30, PerLeg = 21;

    public static int Count(int legs) => Head + PerLeg * legs;

    /// <summary>
    /// All of it as numbers, for the save and the state hash.
    /// </summary>
    public float[] Write()
    {
        var at = Foothold ?? Vector3.Zero;
        var numbers = new List<float>(Count(Legs.Length))
        {
            On ? 1 : 0, Came ? 1 : 0, Beat, Stood, Aloft, Phase, Pace, Grade, Rise, Foothold is null ? 0 : 1, at.X, at.Y, at.Z, Rocks.X, Rocks.Y, Rocking.X, Rocking.Y,
            Late.X, Late.Y, Fades.X, Fades.Y, Up.X, Up.Y, Up.Z, Turning.X, Turning.Y, Turning.Z, Falls ? 1 : 0, Caught ? 1 : 0, Drops ? 1 : 0,
        };
        foreach (var l in Legs)
        {
            numbers.AddRange([l.Turn.X, l.Turn.Y, l.Turn.Z, l.Turn.W, l.Turning.X, l.Turning.Y, l.Turning.Z, l.Turning.W, l.Side.X, l.Side.Y, l.Stood ? 1 : 0, l.Gone, l.Over, l.Meets,
                l.Aim.X, l.Aim.Y, l.Aim.Z, l.Bed.X, l.Bed.Y, l.Bed.Z, l.Due ? 1 : 0]);
        }

        return [.. numbers];
    }

    /// <summary>
    /// The run that <see cref="Write"/> gave these numbers of.
    /// </summary>
    public static RunState Read(ReadOnlySpan<float> n, int legs)
    {
        var run = new RunState(legs)
        {
            On = n[0] != 0, Came = n[1] != 0, Beat = Math.Clamp((int)n[2], 0, 1), Stood = n[3], Aloft = n[4], Phase = n[5], Pace = n[6], Grade = n[7], Rise = n[8],
            Foothold = n[9] != 0 ? new Vector3(n[10], n[11], n[12]) : null, Rocks = new Vector2(n[13], n[14]), Rocking = new Vector2(n[15], n[16]),
            Late = new Vector2(n[17], n[18]), Fades = new Vector2(n[19], n[20]), Up = new Vector3(n[21], n[22], n[23]), Turning = new Vector3(n[24], n[25], n[26]),
            Falls = n[27] != 0, Caught = n[28] != 0, Drops = n[29] != 0,
        };
        for (int i = 0; i < legs; i++)
        {
            var l = n.Slice(Head + PerLeg * i, PerLeg);
            run.Legs[i] = new RunLeg
            {
                Turn = new Vector4(l[0], l[1], l[2], l[3]), Turning = new Vector4(l[4], l[5], l[6], l[7]), Side = new Vector2(l[8], l[9]), Stood = l[10] != 0,
                Gone = l[11], Over = l[12], Meets = l[13], Aim = new Vector3(l[14], l[15], l[16]), Bed = new Vector3(l[17], l[18], l[19]), Due = l[20] != 0,
            };
        }

        return run;
    }
}
