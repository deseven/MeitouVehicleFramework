using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A hull's state: the sea it lies in, its screws, rudders and anchors, and what it keeps clear of.
/// </summary>
internal sealed partial class Vehicle
{
    /// <summary>
    /// Whether its hull touched the ground at the last tick (a beaching hull's, <see cref="WaterHull.Beaches"/>).
    /// </summary>
    public bool Aground { get; set; }
    /// <summary>
    /// The vehicle a wheel stood on in the last step (its id's value; 0: none): it parks there only while that one is parked.
    /// </summary>
    public int Under { get; set; }
    /// <summary>
    /// The vehicle whose closed deck carries it and where it stands there (<see cref="VehicleLoads"/>; null: none). Not saved.
    /// </summary>
    internal DeckMount? Carrier;
    /// <summary>
    /// A hull's room round it as last looked at (<see cref="HullRoom"/>; its share of the waves follows it; not saved, looked at again soon after a load).
    /// </summary>
    internal float Room = float.PositiveInfinity;
    /// <summary>
    /// A hull's share of the waves (<see cref="HullSea"/>; neither saved nor hashed: the waves are the drawn water's, after a load it eases
    /// onto them again) and how much of its screw is in the water after the last physics step (<see cref="HullDynamics.Immersed"/>).
    /// </summary>
    internal float SeaShare, Immersion = 1;
    /// <summary>
    /// The water a hull moved with it at the last physics step (<see cref="HullInertia.Added"/>: kilograms along its axes, kg units² about
    /// them; none out of the water): what a blow from outside is taken with (<see cref="HullInertia.Strike"/>). Worked out again every step,
    /// so not saved.
    /// </summary>
    internal (Vector3 Linear, Vector3 Angular) Added;
    /// <summary>
    /// How the water under a hull moved at the last physics step (<see cref="HullDynamics"/>: its pitch rate about the hull's x, its rise and its
    /// roll rate about the hull's z; null before its first step): the water it moves with it is carried by the change. Not saved: a hull's
    /// first step after a load takes the water as it finds it.
    /// </summary>
    internal Vector3? WaterWas;
    /// <summary>
    /// Whether waves were there to read for the hull at the last tick, and the ticks left of its settling onto waves that just came under it
    /// (<see cref="HullSea"/>; not saved).
    /// </summary>
    internal bool WavesCovered;
    internal int SeaSettle;
    /// <summary>
    /// A hull's sea roughness of late (<see cref="HullSea.Roughness"/>: the mean square of the water's height over its level, units²) and the
    /// ticks it has been measured (not saved: measured again after a load).
    /// </summary>
    internal float SeaRough;
    internal int RoughTicks;
    /// <summary>
    /// The speed a hull's driver eased off to after being thrown about by the waves (<see cref="SeaFeel.Watch"/>; units per second, max: free),
    /// the seconds since it was last thrown and those it has been clear of the water now. Not saved, as the sea it was measured in is not:
    /// after a load it starts free.
    /// </summary>
    internal float SeaEased = float.MaxValue, SeaSteady, SeaAir;
    /// <summary>
    /// The ticks a hull has lain tilted past the recovery tilt (<see cref="HullSea.Capsized"/>; saved and hashed).
    /// </summary>
    internal int TiltedTicks;
    /// <summary>
    /// A hull's screw as it turns now, a signed share of full ahead (-1 full astern to 1), following the throttle at its response
    /// (<see cref="HullDynamics.ResponseOf"/>) and through idle to reverse; saved and hashed.
    /// </summary>
    internal float ScrewShare;
    /// <summary>
    /// Its further screws as they turn (<see cref="WaterHull.MoreScrews"/>, in their order; as <see cref="ScrewShare"/>, each following its own
    /// asked share: two screws apart turn the hull one ahead and one astern); saved and hashed.
    /// </summary>
    internal float[] MoreScrewShares = [];
    /// <summary>
    /// A hull's rudders' angle as its helmsman put them over in the last physics step (radians; positive turns its nose toward +x going ahead;
    /// <see cref="HullPlane"/>): drawn only, not saved.
    /// </summary>
    internal float Rudder;
    /// <summary>
    /// A hull's bow and stern thrusters as they pushed in the last physics step, each a signed share of its push at rest (-1 .. 1; positive
    /// pushes the hull toward +x; 0 without thrusters, with the engine off or out of the water; <see cref="HullPlane"/>): drawn only, not saved.
    /// </summary>
    internal float BowThrust, SternThrust;
    /// <summary>
    /// Its anchors (<see cref="VehicleAnchors"/>; none without <see cref="WaterHull.Anchors"/>); saved and hashed.
    /// </summary>
    internal AnchorState[] Anchors = VehicleAnchors.Make(definition);
    /// <summary>
    /// A hull keeping clear of another (<see cref="HullEvasion"/>): how far off its way it heads this tick (radians, positive to its
    /// right), the side it chose (0: none) and the seconds it still keeps to it. Not saved.
    /// </summary>
    internal float EvadeTurn, EvadeSide, EvadeHold;
    /// <summary>
    /// A hull sliding or backing to a point by its helm's zones (<see cref="HullEvasion"/>, <see cref="VehicleRoute.Helm"/>): how far it may
    /// go that way before another vehicle (units; none in the way: the most). Found again every tick, not saved.
    /// </summary>
    internal float HelmRoom = float.MaxValue;
}
