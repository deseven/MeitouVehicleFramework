using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A place for a character: where its feet go in the vehicle's space, its name and the clip it holds there. One seat of a
/// vehicle is the driver's; a vehicle's seats are taken in their order.
/// </summary>
public sealed record SeatDefinition(Vector3 Position)
{
    /// <summary>
    /// The seat's name the interface shows (English, translated through <see cref="VehicleDefinition.Translate"/>; empty: "Seat" and its number).
    /// </summary>
    public string Name { get; init; } = "";
    /// <summary>
    /// Whether the character here drives.
    /// </summary>
    public bool Driver { get; init; }
    /// <summary>
    /// The ANIMATION record the character holds while seated: one of the game's, or one the mod's data adds.
    /// </summary>
    public string Clip { get; init; } = "sitting chair";
    /// <summary>
    /// The clip held instead while the vehicle moves (null: <see cref="Clip"/> always): a driver's hands on the wheel, a paddler's stroke.
    /// </summary>
    public string? MovingClip { get; init; }
    /// <summary>
    /// The ANIMAL_ANIMATION record an animal holds while seated, when its own <c>animations</c> list has one of this name: a clip a mod's data adds
    /// (docs/seats-and-cargo.md "Animals"), its origin on the cushion against the backrest. An animal without one stands in its idles, its feet at
    /// <see cref="Position"/>.
    /// </summary>
    public const string AnimalClip = "vehicle ride";
    /// <summary>
    /// How high over <see cref="Position"/> the cushion's top is (units; the game's chair pose sits 4.5 over its feet): where an animal with an
    /// <see cref="AnimalClip"/> sits.
    /// </summary>
    public float Cushion { get; init; } = 4.5f;
    /// <summary>
    /// Which way its rider faces, turned from straight ahead about the vehicle's up (radians; a bench along a side: a quarter turn).
    /// A gunner's too: give it its station's yaw for one who faces along the gun.
    /// </summary>
    public float Yaw { get; init; }
    /// <summary>
    /// How far its rider leans forward, the way it faces (radians; a motorcycle's rider over the tank): the whole pose is tilted
    /// about the seat's point.
    /// </summary>
    public float Pitch { get; init; }
    /// <summary>
    /// Whether its rider is held in, by a cabin or belts (an open seat: false, a buggy's): an open seat's rider is thrown out as a ragdoll once the
    /// vehicle rolls past its side, or by a hard jolt; a held one stays in until the vehicle stops. What holds it in shuts it in: attackers
    /// strike the vehicle and not a held seat's rider, who fights from its seat with a crossbow only (a driver not at all while it drives); an open seat's rider is struck
    /// over the side and strikes back.
    /// </summary>
    public bool Secured { get; init; } = true;
    readonly bool? _sheltered, _animals;
    /// <summary>
    /// Whether its rider is out of the weather (a closed cabin): no dust, acid rain, gas or fire reaches it while it sits here. As
    /// <see cref="Secured"/> unless set.
    /// </summary>
    public bool Sheltered { get => _sheltered ?? Secured; init => _sheltered = value; }
    /// <summary>
    /// Whether an animal may have this seat: it gets in or is put in as anyone, but drives nothing and works no weapon from it. An open seat
    /// takes one and a held one does not (not <see cref="Secured"/>), unless set.
    /// </summary>
    public bool Animals { get => _animals ?? !Secured; init => _animals = value; }
    /// <summary>
    /// Whether its rider loads the weapons it works from here by hand (a gunner's seat at the gun): whatever they are, they take their
    /// ammunition from its own inventory first and only then from the vehicle's ammo store. Off (the default), as for a pilot who fires them
    /// from afar, they have the ammo store alone. It is the seat's to say, never the weapon's or its station's (decided by the user).
    /// </summary>
    public bool LoadsWeapons { get; init; }
    /// <summary>
    /// The side a character gets in and out on: -1 the body's -x side (starboard, its right), 1 its +x side (port, its left).
    /// </summary>
    public int Side { get; init; } = -1;
    /// <summary>
    /// Where its rider gets out, in the vehicle's space (its feet; a deck beside a cabin), or null for beside the body on <see cref="Side"/>.
    /// </summary>
    public Vector3? Exit { get; init; }
    /// <summary>
    /// Whether its rider walks along on the ground at the seat's point instead of sitting: one who pushes a hand
    /// cart by its bar. It plays the game's gait for the vehicle's speed (no <see cref="Clip"/>: a mod's clip replaces
    /// the whole body's, so its arms can't be posed over the gait), stands upright and is not the vehicle's load.
    /// </summary>
    public bool Walks { get; init; }
}
