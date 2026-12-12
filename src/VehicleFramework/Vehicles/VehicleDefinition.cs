using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// Where a vehicle moves: on the ground, on water or through the air.
/// </summary>
public enum VehicleMedium : byte
{
    /// <summary>
    /// On wheels over the ground and the buildings' floors.
    /// </summary>
    Ground,

    /// <summary>
    /// Afloat on its <see cref="VehicleDefinition.Hull"/>, never on land.
    /// </summary>
    Water,

    /// <summary>
    /// Through the air on its <see cref="VehicleDefinition.Flight"/>'s rotor, standing on its wheels when it is down.
    /// </summary>
    Air,
}

/// <summary>
/// Where a vehicle's drive power comes from.
/// </summary>
public enum PowerSource : byte
{
    /// <summary>
    /// An engine of <see cref="VehiclePower.Watts"/>, whoever drives.
    /// </summary>
    Engine,

    /// <summary>
    /// The driver's own work (a cart, a bicycle): <see cref="VehiclePower.ManualWatts"/> by the driver's strength, times
    /// <see cref="VehiclePower.Efficiency"/>.
    /// </summary>
    Manual,
}

/// <summary>
/// A ground vehicle's gearing (a gearbox's): no simulated gears, only what they make of the drive. <see cref="TopSpeed"/> caps the
/// vehicle's top speed (the engine at its fastest in top gear); under <see cref="PullSpeed"/> the drive no longer grows as power over
/// speed (first gear's: the lower, the harder it pulls from rest and up a slope); <see cref="Gears"/> are heard only.
/// </summary>
public sealed record Gearing
{
    /// <summary>
    /// The fastest it goes in top gear (units per second), whatever the power.
    /// </summary>
    public float TopSpeed { get; init; } = float.PositiveInfinity;
    /// <summary>
    /// The speed under which the drive's pull no longer grows (units per second): its pull from rest is the power over it.
    /// </summary>
    public float PullSpeed { get; init; } = 5;
    /// <summary>
    /// How many gears its engine is heard shifting through.
    /// </summary>
    public int Gears { get; init; } = 4;

    internal string? Problem() => !(TopSpeed > 0) || !(PullSpeed > 0) || !float.IsFinite(PullSpeed) || Gears < 1
        ? "A gearing's top speed and pull speed must be positive, and it must have a gear." : null;
}

/// <summary>
/// A vehicle's drive power: an engine's watts, or the driver's by strength.
/// </summary>
public sealed record VehiclePower
{
    /// <summary>
    /// Where the power comes from.
    /// </summary>
    public PowerSource Source { get; init; } = PowerSource.Engine;
    /// <summary>
    /// An engine's power at the wheels, in watts.
    /// </summary>
    public float Watts { get; init; } = 20000;
    /// <summary>
    /// The power a driver of strength 0 and of strength 100 works at (watts, lerped by strength): about a sustained cyclist's 75 to 400 W.
    /// </summary>
    public Vector2 ManualWatts { get; init; } = new(75, 400);
    /// <summary>
    /// The share of a driver's work that reaches the wheels (a bicycle about 0.95, a hand cart less).
    /// </summary>
    public float Efficiency { get; init; } = 0.9f;
    /// <summary>
    /// The most electricity an engine's generator makes while the engine runs, in the game's power units (a generator building's
    /// <c>power output</c>; 0: none). The engines of a vehicle add up. It makes only what is drawn (<see cref="VehicleElectrics"/>).
    /// </summary>
    public float Generates { get; init; }
    /// <summary>
    /// The drive power each unit of electricity made takes from the engine (watts).
    /// </summary>
    public float UnitWatts { get; init; } = 1000;

    /// <summary>
    /// An engine of <paramref name="watts"/>.
    /// </summary>
    public static VehiclePower Engine(float watts) => new() { Source = PowerSource.Engine, Watts = watts };

    /// <summary>
    /// Driven by the driver's strength, at <paramref name="efficiency"/>.
    /// </summary>
    public static VehiclePower Manual(float efficiency = 0.9f) => new() { Source = PowerSource.Manual, Efficiency = efficiency };

    /// <summary>
    /// The watts at the wheels for a driver of <paramref name="strength"/> (0..100; read only for <see cref="PowerSource.Manual"/>).
    /// </summary>
    public float WattsFor(float strength) => Source == PowerSource.Engine
        ? Watts
        : float.Lerp(ManualWatts.X, ManualWatts.Y, Math.Clamp(strength / 100, 0, 1)) * Efficiency;
}

/// <summary>
/// A mesh drawn with the vehicle's body (the chassis, a seat): its file, placed in the vehicle's space at <see cref="Offset"/> (its own origin there)
/// turned by <see cref="Rotation"/>.
/// </summary>
public sealed record VehiclePart(string Mesh)
{
    /// <summary>
    /// Where the mesh's origin sits in the vehicle's space (units; x right, y up, z forward).
    /// </summary>
    public Vector3 Offset { get; init; }
    /// <summary>
    /// The mesh's turn in the vehicle's space.
    /// </summary>
    public Quaternion Rotation { get; init; } = Quaternion.Identity;
    /// <summary>
    /// The mesh's size factor.
    /// </summary>
    public float Scale { get; init; } = 1;
    /// <summary>
    /// How the part moves with the vehicle (null: fixed to the body): a steering wheel, a tiller, a propeller, a pedal.
    /// </summary>
    public PartMotion? Motion { get; init; }
}

/// <summary>
/// What moves a <see cref="VehiclePart"/>.
/// </summary>
public enum PartInput : byte
{
    /// <summary>
    /// The steering, -1 (full lock left) to 1 (full lock right).
    /// </summary>
    Steer,
    /// <summary>
    /// The throttle, 0 to 1.
    /// </summary>
    Throttle,
    /// <summary>
    /// The brake, 0 to 1.
    /// </summary>
    Brake,
    /// <summary>
    /// The ramp, 0 (stowed) to 1 (down).
    /// </summary>
    Ramp,
    /// <summary>
    /// The way travelled along the vehicle's length (units, growing ahead and falling astern, without end): what a propeller or a
    /// track's wheel turns by.
    /// </summary>
    Travel,
    /// <summary>
    /// The engine's turning (crank turns, growing without end while it runs, at the speed the engine is heard at): a fan, a flywheel.
    /// </summary>
    Engine,
}

/// <summary>
/// A part's motion, drawn only: the part turns about <see cref="Axis"/> through <see cref="Pivot"/> by <see cref="Turn"/> for each
/// unit of its <see cref="Input"/> and is moved by <see cref="Slide"/> for each. A wreck's parts lie as at 0.
/// </summary>
public sealed record PartMotion(PartInput Input)
{
    /// <summary>
    /// The point the part turns about, in the vehicle's space (units).
    /// </summary>
    public Vector3 Pivot { get; init; }
    /// <summary>
    /// The axis it turns about, in the vehicle's space.
    /// </summary>
    public Vector3 Axis { get; init; } = Vector3.UnitY;
    /// <summary>
    /// The turn for one unit of the input (radians).
    /// </summary>
    public float Turn { get; init; }
    /// <summary>
    /// The move for one unit of the input, in the vehicle's space (units).
    /// </summary>
    public Vector3 Slide { get; init; }
}

/// <summary>
/// One wheel: a ray from its mount straight down the body holds the body up through a spring and a damper, and its tyre
/// grips the ground it stands on.
/// </summary>
public sealed record WheelDefinition(Vector3 Mount, float Radius)
{
    /// <summary>
    /// How far the wheel's centre may drop below its mount (units).
    /// </summary>
    public float Travel { get; init; } = 3;
    /// <summary>
    /// How far into its travel the spring is pressed at rest, as a share of it: the wheel droops the rest's share below that to follow a dip and
    /// is pressed the remainder above it (the spring's free length is set to give that, whatever its stiffness).
    /// </summary>
    public float Rest { get; init; } = 0.4f;
    /// <summary>
    /// The spring's natural frequency in hertz with the body's mass shared over the wheels (stiffer is higher; a car's is about 1.5).
    /// </summary>
    public float Frequency { get; init; } = 1.5f;
    /// <summary>
    /// The damper's share of critical damping (0.3..0.5 for a car).
    /// </summary>
    public float Damping { get; init; } = 0.4f;
    /// <summary>
    /// The tyre's width on its axle (units): the wheel's shape and how wide a track it leaves. Null: 0.7 of its radius.
    /// </summary>
    public float? Width { get; init; }
    /// <summary>
    /// The tyre's width with the default for none given.
    /// </summary>
    public float TreadWidth => Width ?? Radius * 0.7f;
    /// <summary>
    /// How much of the vehicle's weight the wheel carries beside the others (each wheel's share is its own over their sum; all 1: the
    /// same each): what its spring, its brake and its tyre's hold are made for, and a driven one's part of the drive. A wheel that
    /// stands far from the centre of mass (a sidecar's) carries less, and with an even share its spring would lift its corner.
    /// </summary>
    public float Share { get; init; } = 1;
    /// <summary>
    /// Whether the wheel turns with the steering.
    /// </summary>
    public bool Steers { get; init; }
    /// <summary>
    /// Whether the drive power reaches this wheel.
    /// </summary>
    public bool Driven { get; init; }
    /// <summary>
    /// The tyre's grip factor on top of the ground's (1: an ordinary tyre).
    /// </summary>
    public float Grip { get; init; } = 1;
    /// <summary>
    /// The wheel's mesh (its axle along the mesh's x, centred on its bounds), or null for none drawn.
    /// </summary>
    public string? Mesh { get; init; }
    /// <summary>
    /// The radius (X) and the width along its axle (Y) the <see cref="Mesh"/> was modelled at (units): it is then drawn scaled to the
    /// wheel's <see cref="Radius"/> and <see cref="TreadWidth"/>, so one mesh serves wheels of any size. Null: drawn as modelled. A
    /// <see cref="Track"/> unit (not a long belt) is scaled with it as a whole: its wheels, belt and links as modelled for that size.
    /// </summary>
    public Vector2? MeshSize { get; init; }
    /// <summary>
    /// The scale the <see cref="Mesh"/> is drawn at along its own axes (<see cref="MeshSize"/>).
    /// </summary>
    internal Vector3 MeshScale => MeshSize is { } size ? new Vector3(TreadWidth / size.Y, Radius / size.X, Radius / size.X) : Vector3.One;
    /// <summary>
    /// Whether the mesh is mirrored across its x (a wheel on the left side of a mesh made for the right).
    /// </summary>
    public bool Mirrored { get; init; }
    /// <summary>
    /// A track unit drawn in the wheel's place (null: a wheel): <see cref="Mesh"/> is then its frame, which steers and follows the suspension but
    /// does not roll. Drawn only: on the ground it is still a wheel of <see cref="Radius"/>, the height of its hub over its belt's sole.
    /// </summary>
    public TrackDefinition? Track { get; init; }
}

/// <summary>
/// A track unit: a belt of <see cref="Links"/> links running round its <see cref="Wheels"/> as far as the wheel it stands for rolls. Drawn
/// in that wheel's space (its hub the origin, its axle along x); a mirrored wheel's unit is turned half round with its frame. A long belt
/// (<see cref="Long"/>: some of its wheels ride other wheels of the vehicle) is the body's instead: drawn from its wheel's mount, neither
/// steered, dropped nor turned round, with no frame (the body's parts have it), bending where the wheels it rides rise and drop.
/// </summary>
/// <param name="Link">One link's mesh: its origin on the belt's line, its outer face toward its y, its length along its z.</param>
public sealed record TrackDefinition(string Link)
{
    /// <summary>
    /// The wheels the belt runs round, in order round the unit (either way), each on the outside of the loop: a sprocket, the idlers.
    /// </summary>
    public IReadOnlyList<TrackWheel> Wheels { get; init; } = [];
    /// <summary>
    /// How many links the belt has, spread evenly over its length.
    /// </summary>
    public int Links { get; init; } = 24;
    /// <summary>
    /// How far outside the wheels' rims the links' origins run (units).
    /// </summary>
    public float Lift { get; init; }
    /// <summary>
    /// Whether the belt runs over several of the vehicle's wheels (<see cref="TrackWheel.Rides"/>).
    /// </summary>
    public bool Long => Wheels.Any(w => w.Rides is not null);

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Link) || Links < 1) return "A track needs its link's mesh and at least one link.";
        if (Wheels.Count < 2 || Wheels.Any(w => !(w.Radius > 0)) || !(Lift >= 0)) return "A track runs round at least two wheels of a positive radius.";

        return null;
    }
}

/// <summary>
/// One of the wheels a track's belt runs round: its centre in the unit's side view (X forward, Y up from the hub) and its radius.
/// </summary>
public sealed record TrackWheel(Vector2 Centre, float Radius)
{
    /// <summary>
    /// Its mesh (its axle along the mesh's x, its origin on it), turned with the belt; null: none drawn (a part of the frame).
    /// </summary>
    public string? Mesh { get; init; }
    /// <summary>
    /// The vehicle's wheel (its index) whose hub this one sits on, following its suspension, <see cref="TrackWheel.Centre"/> then set off from
    /// that hub; null: fixed in the unit. A belt with such a wheel is a long one (<see cref="TrackDefinition.Long"/>).
    /// </summary>
    public int? Rides { get; init; }
}

/// <summary>
/// Steering by the two sides' drive instead of turning wheels (a tracked vehicle's, a skid loader's): the driver's steering asks for a turn
/// rate, and the driven wheels of one side push ahead and those of the other hold back (brake, or push backwards) until the body turns at
/// it, within the engine's power, the brakes and the grip. It turns on the spot. The wheels are dragged sideways through every turn, which
/// the ground resists.
/// </summary>
public sealed record SkidSteering
{
    /// <summary>
    /// The fastest it turns (radians per second), where its drive and the ground allow it.
    /// </summary>
    public float TurnRate { get; init; } = 0.9f;
    /// <summary>
    /// The share of a wheel's grip that resists its being dragged sideways by the body's turn (a long sole scrubs; the body's own slide
    /// sideways is held with all of the grip). Higher turns harder and needs more of the drive; at 1 a long vehicle hardly turns.
    /// </summary>
    public float Scrub { get; init; } = 0.3f;
}

/// <summary>
/// A ground vehicle on wheels in one line (a motorcycle, a bicycle), which nothing but its rider keeps upright: the rider leans it into
/// its turns and brings it back from what pushes it over, as far as <see cref="Hold"/> goes; past that it tips, and past
/// <see cref="FallTilt"/> it is down: its riders are thrown and it lies on its side until somebody takes a seat, which stands it up
/// again. Left standing by a rider who got out, it stays upright (its stand).
/// </summary>
public sealed record BalanceDefinition
{
    /// <summary>
    /// The furthest its rider leans it into a turn (radians from upright; the steering turns no further at speed than this lean holds).
    /// </summary>
    public float MaxLean { get; init; } = 0.6f;
    /// <summary>
    /// How far off its balance its rider still brings it back (radians): the rider's push is what holds its weight leaning that far.
    /// </summary>
    public float Hold { get; init; } = 0.35f;
    /// <summary>
    /// The speed under which its rider's feet help hold it (units per second), and how many times the hold they make it standing
    /// (evenly less up to that speed): at a crawl it is not tipped by what tips it at speed, where only its steering saves it.
    /// </summary>
    public float FeetSpeed { get; init; } = 30;
    public float FeetHold { get; init; } = 3;
    /// <summary>
    /// The tilt past which it is down (radians off upright, 50 degrees).
    /// </summary>
    public float FallTilt { get; init; } = 50 * MathF.PI / 180;
    /// <summary>
    /// How quickly its rider leans it (Hz): the lean follows the one wanted at this many turns of what it lacks a second.
    /// </summary>
    public float Frequency { get; init; } = 2;
    /// <summary>
    /// The speeds (units per second) under which a fall does not hurt its riders, and at which it does the crashes' full blunt damage
    /// (<see cref="CrashDefinition.RiderBlunt"/>; more past it).
    /// </summary>
    public float SafeSpeed { get; init; } = 30;
    public float HurtSpeed { get; init; } = 150;

    internal string? Problem() =>
        MaxLean > 0 && FallTilt > MaxLean && FallTilt < MathF.PI / 2 && Hold > 0 && Frequency > 0 && SafeSpeed >= 0 && HurtSpeed > SafeSpeed
            && FeetSpeed >= 0 && FeetHold >= 1
            ? null
            : "A balance needs a positive lean under its fall tilt (under a quarter turn), a positive hold and frequency, a hurt speed over its safe speed, and feet that hold no less than at speed.";
}

/// <summary>
/// A ground vehicle's drive axles, drawn only: from the centreline (x 0, <see cref="Height"/>, the wheel's z) to each
/// wheel's centre, following the wheel's drop (none to a wheel without a mesh or a track unit of its own); each is <see cref="Mesh"/> stretched between its ends. The shaft and the differentials they
/// start from are the mod's own body meshes.
/// </summary>
/// <param name="Mesh">A rod of radius 1 along z from 0 to 1.</param>
public sealed record DrivetrainDefinition(string Mesh)
{
    /// <summary>
    /// The axles' inner ends' height in the vehicle's space (null: the body box's bottom).
    /// </summary>
    public float? Height { get; init; }
    /// <summary>
    /// The rods' radius (units).
    /// </summary>
    public float Radius { get; init; } = 0.25f;
}

/// <summary>
/// How a vehicle's body meets characters: below <see cref="MinSpeed"/> of closing speed one no heavier than
/// <see cref="HeavyMass"/> stops against them; faster, or heavier, they take the blunt and cut damage the hit's momentum gives, are knocked out and thrown by the body, the vehicle loses the momentum
/// it gives them, and the driver is taken for their attacker.
/// </summary>
public sealed record CharacterImpacts
{
    /// <summary>
    /// The momentum of the reference hit <see cref="Blunt"/> and <see cref="Cut"/> are given for: 1000 kg closing at 10 m/s (kg x units/s).
    /// </summary>
    public const float ReferenceMomentum = 1000 * 100;
    /// <summary>
    /// The closing speed below which a vehicle no heavier than <see cref="HeavyMass"/> stops against a character instead of hitting it (units per
    /// second; 3 m/s).
    /// </summary>
    public float MinSpeed { get; init; } = 30;
    /// <summary>
    /// The mass (kg) past which no character stops the vehicle: one it closes on at any speed is hit (run over), as at <see cref="MinSpeed"/> at
    /// least. A hit hurts as one of a vehicle this heavy at most (a heavier one does not throw a character harder).
    /// </summary>
    public float HeavyMass { get; init; } = 2000;
    /// <summary>
    /// The blunt damage of the reference hit (<see cref="ReferenceMomentum"/>); a hit's is this times its vehicle's mass times its closing speed over
    /// the reference's, shared over <see cref="Parts"/> body parts. Blunt damage is mostly stun, a share of it permanent (the race's
    /// <c>blunt permanent organ damage</c>).
    /// </summary>
    public float Blunt { get; init; } = 100;
    /// <summary>
    /// The cut damage of the reference hit, scaled and shared as <see cref="Blunt"/>: permanent, and it bleeds.
    /// </summary>
    public float Cut { get; init; }
    /// <summary>
    /// How many body parts a hit spreads its damage over, each chosen as a blow chooses it.
    /// </summary>
    public int Parts { get; init; } = 2;
    /// <summary>
    /// How long a hit character stays knocked out at least (seconds), when the damage did not already down it.
    /// </summary>
    public float KnockOutSeconds { get; init; } = 15;
    /// <summary>
    /// How springy a hit is: a struck body part leaves the body at its speed there plus this share of the closing speed (0: it moves on with the
    /// body, 1: a perfectly elastic hit). The vehicle loses the momentum that throw takes.
    /// </summary>
    public float Bounce { get; init; } = 0.6f;
    /// <summary>
    /// The upward speed a struck body part gets, as a share of the closing speed: the throw's lift.
    /// </summary>
    public float Lift { get; init; } = 0.3f;
}

/// <summary>
/// A water vehicle's hull: how deep it floats, how the water holds it and how fast it turns. Its shape is the body box.
/// </summary>
public sealed record WaterHull
{
    /// <summary>
    /// How deep the bottom of the body box floats below the water level at rest (units).
    /// </summary>
    public float Draft { get; init; } = 1.5f;
    /// <summary>
    /// The water's drag along the hull: the force at a speed is this times its square (kg per unit).
    /// </summary>
    public float Drag { get; init; } = 2;
    /// <summary>
    /// How many times harder the water holds the hull across than along (its keel).
    /// </summary>
    public float SideDrag { get; init; } = 40;
    /// <summary>
    /// The fastest the hull turns (radians per second), with its way on or under the screw's wash; never lying still with the engine idle.
    /// </summary>
    public float TurnRate { get; init; } = 0.8f;
    /// <summary>
    /// The radius of the tightest arc its own way through the water turns it on, in body lengths (the screw's wash turns it tighter).
    /// </summary>
    public float TurnLengths { get; init; } = 1;
    /// <summary>
    /// The share of <see cref="TurnRate"/> the screw's wash on the rudder gives while the engine pushes, whatever the hull's speed (0: it
    /// turns only by its way).
    /// </summary>
    public float Wash { get; init; } = 0.5f;
    /// <summary>
    /// Its class, which gives it its place in a convoy.
    /// </summary>
    public HullClass Class { get; init; } = HullClass.Small;
    /// <summary>
    /// Whether it runs onto the shore: a goal on land is driven on to past the last open water, and a move
    /// ends as soon as the hull touches the ground.
    /// </summary>
    public bool Beaches { get; init; }
}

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
    /// Which way its rider faces, turned from straight ahead about the vehicle's up (radians; a bench along a side: a quarter turn).
    /// A turret seat's rider too: give it the turret's yaw for a gunner who faces along the gun.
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
    /// Whether an animal may have this seat: it gets in or is put in as anyone, but drives nothing and mans no turret from it. An open seat
    /// takes one and a held one does not (not <see cref="Secured"/>), unless set.
    /// </summary>
    public bool Animals { get => _animals ?? !Secured; init => _animals = value; }
    /// <summary>
    /// The side a character gets in and out on (-1 left, 1 right).
    /// </summary>
    public int Side { get; init; } = -1;
    /// <summary>
    /// Where its rider gets out, in the vehicle's space (its feet; a deck beside a cabin), or null for beside the body on <see cref="Side"/>.
    /// </summary>
    public Vector3? Exit { get; init; }
    /// <summary>
    /// The turret its rider mans (null: an ordinary seat). One with a <see cref="TurretSeat.Slot"/> is a mount: the vehicle's seat
    /// has the turret installed there, and is an ordinary seat while the slot is empty.
    /// </summary>
    public TurretSeat? Turret { get; init; }
    /// <summary>
    /// Whether its rider walks along on the ground at the seat's point instead of sitting: one who pushes a hand
    /// cart by its bar. It plays the game's gait for the vehicle's speed (no <see cref="Clip"/>), stands upright and is not the vehicle's load.
    /// </summary>
    public bool Walks { get; init; }
}

/// <summary>
/// A turret a seat's rider mans: the BUILDING record whose <c>gun turret</c> it is, drawn and aimed from <paramref name="Position"/>
/// of the vehicle's space facing <paramref name="Yaw"/> (radians from its forward toward +x). Not a building: no job takes it, only
/// its seat's rider. One that draws electricity (<see cref="Draw"/>) is manned only while the vehicle supplies it
/// (<see cref="VehicleElectrics"/>); without, its seat is an ordinary one.
/// </summary>
/// <param name="Building">The turret's BUILDING record id (its gun and its parts' meshes); empty for a mount (<see cref="Slot"/>),
/// which takes it from what is installed.</param>
/// <param name="Position">Where the turret stands, in the vehicle's space.</param>
/// <param name="Yaw">The way it faces at rest.</param>
public sealed record TurretSeat(string Building, Vector3 Position, float Yaw)
{
    /// <summary>
    /// A mount (null: a fixed turret): the id of the slot of this seat's own component (<see cref="ComponentDefinition.Slots"/>)
    /// whose installed turret (<see cref="ComponentDefinition.Turret"/>) stands here.
    /// </summary>
    public string? Slot { get; init; }
    /// <summary>
    /// The electricity it draws while it is manned, in the game's power units (a turret building's <c>power output</c>, positive; 0: none).
    /// </summary>
    public float Draw { get; init; }

    /// <summary>
    /// A mount at <paramref name="position"/> facing <paramref name="yaw"/> for the turret installed in <paramref name="slot"/> of
    /// the seat's component.
    /// </summary>
    public static TurretSeat Mount(string slot, Vector3 position, float yaw) => new("", position, yaw) { Slot = slot };

    /// <summary>
    /// The prefix of a vehicle turret's key; no building id has it.
    /// </summary>
    const string Prefix = "vehicle-turret:";

    /// <summary>
    /// The turret key of seat <paramref name="seat"/> of vehicle <paramref name="vehicle"/> (the turrets' state and the drawn gun's joints).
    /// </summary>
    public static string Key(VehicleId vehicle, int seat) =>
        Prefix + vehicle.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":"
        + seat.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether <paramref name="key"/> is a vehicle turret's.
    /// </summary>
    public static bool IsKey(string key) => key.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() =>
        string.IsNullOrWhiteSpace(Building) && string.IsNullOrWhiteSpace(Slot) || !(Draw >= 0) ? "A turret seat needs its turret's building or its slot, and no negative draw." : null;
}

/// <summary>
/// A vehicle's own item storage: a grid of <paramref name="Width"/> by <paramref name="Height"/> cells, or <see cref="Count"/> such grids,
/// each opened on its own; without <see cref="Stacks"/> every item takes a cell of its own.
/// </summary>
/// <param name="Width">The grid's width (cells).</param>
/// <param name="Height">The grid's height (cells).</param>
public sealed record InventoryDefinition(int Width, int Height)
{
    /// <summary>
    /// The most grids one storage has.
    /// </summary>
    public const int MostGrids = 8;

    /// <summary>
    /// Whether items stack in it as in a storage box (false: one item a cell).
    /// </summary>
    public bool Stacks { get; init; } = true;
    /// <summary>
    /// How many separate grids of <see cref="Width"/> by <see cref="Height"/> it has (1 to <see cref="MostGrids"/>): a big storage split into
    /// grids that each fit on a screen. Each is its own container (<see cref="VehicleInventories.Key(VehicleId, int)"/>).
    /// </summary>
    public int Count { get; init; } = 1;

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() =>
        Width > 0 && Height > 0 && Count is >= 1 and <= MostGrids ? null : $"An inventory needs a positive width and height and 1 to {MostGrids} grids.";
}

/// <summary>
/// How a vehicle's engine sounds: the engine's speed at idle and flat out (rpm), which the host's engine
/// synthesizer runs between by the throttle and the speed, which engine it sounds like, whether a turbocharger is heard over it, how much
/// louder or softer than the synthesizer's level it is heard (dB) and how far.
/// </summary>
public sealed record EngineSoundDefinition(float IdleRpm, float MaxRpm)
{
    /// <summary>
    /// The engine it sounds like.
    /// </summary>
    public EngineKind Kind { get; init; } = EngineKind.Inline4;
    /// <summary>
    /// The synthesizer's settings instead of <see cref="Kind"/>'s (null: the kind's): a mod's own engine, made from scratch or from a
    /// kind's (<see cref="Audio.EngineTone.For"/> <c>with { ... }</c>).
    /// </summary>
    public Audio.EngineTone? Tone { get; init; }
    /// <summary>
    /// The mod's own sound instead of the synthesizer's (null: the synthesizer), made for the sample rate it is given: generated, or
    /// recorded (<see cref="Audio.SampledEngine"/>).
    /// </summary>
    public Func<int, Audio.IEngineVoice>? Voice { get; init; }
    /// <summary>
    /// Whether a turbocharger is heard over it: a whistle that spins up with the engine, loudest at the top of its speed under load.
    /// </summary>
    public bool Turbo { get; init; }
    /// <summary>
    /// Its loudness against the synthesizer's level (dB; 0 as made).
    /// </summary>
    public float VolumeDb { get; init; }
    /// <summary>
    /// How far it is heard (units; full at the vehicle, falling linearly to silence there): a big engine carries farther.
    /// </summary>
    public float Reach { get; init; } = 1000;

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() => IdleRpm > 0 && MaxRpm > IdleRpm && Reach > 0 && Enum.IsDefined(Kind)
        ? null
        : "An engine sound needs a positive idle rpm under its top rpm, a positive reach and a known kind.";
}

/// <summary>
/// How a vehicle's horn sounds: a beep of two buzzing notes, <see cref="Pitch"/> and
/// <see cref="Pitch"/> times <see cref="Interval"/>, each with <see cref="Harmonics"/> harmonics; its loudness and how far it is heard.
/// The default is a car's twin horn.
/// </summary>
public sealed record HornDefinition
{
    /// <summary>
    /// The lower note (Hz): a ship's horn low, a small car's high.
    /// </summary>
    public float Pitch { get; init; } = 420;
    /// <summary>
    /// The upper note over the lower (1: one note; 1.25 a major third, as a car's twin horn; 1.5 a fifth).
    /// </summary>
    public float Interval { get; init; } = 1.25f;
    /// <summary>
    /// How many harmonics each note has (the k-th at 1 / k): more is brassier, fewer purer (1: a sine).
    /// </summary>
    public int Harmonics { get; init; } = 8;
    /// <summary>
    /// The mod's own beep instead of the synthesizer's (null: the synthesizer), made for the sample rate it is given; silence once it
    /// is over (<see cref="Audio.Samples.Once"/> for a recorded one).
    /// </summary>
    public Func<int, Audio.IOneShot>? Voice { get; init; }
    /// <summary>
    /// Its loudness against the synthesizer's level (dB; 0 as made).
    /// </summary>
    public float VolumeDb { get; init; }
    /// <summary>
    /// How far it is heard (units; full at the vehicle, falling linearly to silence there).
    /// </summary>
    public float Reach { get; init; } = 1500;
}

/// <summary>
/// An exhaust outlet: where its pipe ends in the vehicle's space and the way it points there (any length).
/// </summary>
/// <param name="Position">The pipe's end (its space).</param>
/// <param name="Direction">The way the smoke leaves it (its space).</param>
public sealed record ExhaustPipe(Vector3 Position, Vector3 Direction)
{
    /// <summary>
    /// A factor on its smoke's size and speed, on top of the engine's <see cref="ExhaustSmoke"/>: 1 suits a car's tailpipe (under a unit
    /// across), a ship's funnel takes several.
    /// </summary>
    public float Scale { get; init; } = 1;
}

/// <summary>
/// How an engine's exhaust smokes: its colour, the smoke's size from idle to flat out, how dense it is at idle, how much
/// opening the throttle puffs, and from what density the thick smoke joins the thin.
/// </summary>
public sealed record ExhaustSmoke
{
    /// <summary>
    /// The smoke's colour, a factor on the systems' grey (1 the full channel, up to 4).
    /// </summary>
    public Vector3 Tint { get; init; } = Vector3.One;
    /// <summary>
    /// The smoke's size at no density and at full (a factor on the systems' own).
    /// </summary>
    public float IdleSize { get; init; } = 0.7f;
    public float FullSize { get; init; } = 1.2f;
    /// <summary>
    /// The density at idle (0 to 1).
    /// </summary>
    public float Idle { get; init; } = 0.15f;
    /// <summary>
    /// How much a sudden opening of the throttle adds to the density, and how strongly it puffs (0: none).
    /// </summary>
    public float Puff { get; init; } = 0.3f;
    /// <summary>
    /// The density from which the thick smoke joins the thin (above 1: never).
    /// </summary>
    public float ThickFrom { get; init; } = 0.5f;

    /// <summary>
    /// The smoke of an engine of <paramref name="kind"/>: a two-stroke's bluish and visible even at idle, a petrol engine's light and nearly clean
    /// cruising, a diesel's dark, thick under load and puffing black when the throttle opens.
    /// </summary>
    public static ExhaustSmoke For(EngineKind kind) => kind switch
    {
        EngineKind.TwoStrokeTwin => new()
        {
            Tint = new Vector3(0.85f, 0.9f, 1.05f), IdleSize = 0.7f, FullSize = 1.2f, Idle = 0.3f, Puff = 0.4f, ThickFrom = 0.55f,
        },
        EngineKind.Diesel or EngineKind.DieselV6 or EngineKind.DieselV8 or EngineKind.DieselV10 or EngineKind.DieselV12 => new()
        {
            Tint = new Vector3(0.3f, 0.28f, 0.26f), IdleSize = 0.9f, FullSize = 1.7f, Idle = 0.2f, Puff = 1, ThickFrom = 0.4f,
        },
        _ => new() { Tint = new Vector3(1.05f), IdleSize = 0.55f, FullSize = 1.0f, Idle = 0.08f, Puff = 0.25f, ThickFrom = 0.7f },
    };
}

/// <summary>
/// A component: a real item of the game (an ITEM record of the id <paramref name="Id"/>, made from this definition by
/// <see cref="VehicleComponents.AddRecords"/> in its mod's data phase) that is installed into a vehicle's <see cref="SlotDefinition"/>
/// of its <see cref="Kind"/> and footprint: an engine, a set of tyres, a body for a bay. It fits every vehicle that has
/// such a slot. What it does to the vehicle is data where that is common (its weight is added to the mass, an engine's
/// <see cref="Watts"/> to the power, its seats after the vehicle's own) and <see cref="Apply"/> where it is not; what only one
/// chassis knows of it (which wheel meshes these tyres give it) is its slot's (<see cref="SlotDefinition.Fit"/>).
/// </summary>
/// <param name="Id">The item record's string id, with the mod's own prefix: the component is known by it everywhere (a save, a slot's
/// contents).</param>
public sealed record ComponentDefinition(string Id)
{
    /// <summary>
    /// The largest footprint (cells): the game's biggest backpack.
    /// </summary>
    public const int MaxWidth = 12, MaxHeight = 20;

    /// <summary>
    /// The item's name (English, translated through <see cref="Translate"/>), and its description.
    /// </summary>
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>
    /// What it is: a word of the mod's (<c>engine</c>, <c>tyres</c>). A slot takes the components of its own kind.
    /// </summary>
    public string Kind { get; init; } = "";
    /// <summary>
    /// Its footprint in inventory cells, which is also the size of the slot it fits (exactly).
    /// </summary>
    public int Width { get; init; } = 1;
    public int Height { get; init; } = 1;
    /// <summary>
    /// Its weight in kilograms: the item's, and what it adds to the vehicle's mass while it is installed.
    /// </summary>
    public float Weight { get; init; }
    /// <summary>
    /// The item's value (the game's money).
    /// </summary>
    public int Value { get; init; }
    /// <summary>
    /// Its own mesh: the item's on the ground and in its icon, what a blast throws, and what is drawn at its slot's mount (its origin
    /// there) unless <see cref="Parts"/> or the slot say otherwise. Null: nothing shows.
    /// </summary>
    public string? Mesh { get; init; }
    /// <summary>
    /// What is drawn on the vehicle in place of <see cref="Mesh"/> (null: that mesh at the mount), in the mount's space.
    /// </summary>
    public IReadOnlyList<VehiclePart>? Parts { get; init; }
    /// <summary>
    /// How the icon's camera looks at the mesh when the game draws the icon (null: <see cref="ComponentIcon"/>'s defaults, the
    /// mesh's origin in the middle of the picture). A component whose mod ships a picture of it
    /// (<see cref="VehicleComponents.AddRecords"/>) shows that instead.
    /// </summary>
    public ComponentIcon? Icon { get; init; }
    /// <summary>
    /// Where the debug menu's item picker lists the item: a category and a sub-category of the mod's own naming, shown as
    /// given (the mod translates them; no category: where the game puts such an item), handed to the game by
    /// <see cref="VehicleComponents.AddPickerCategories"/>.
    /// </summary>
    public string PickerCategory { get; init; } = "";
    public string PickerSubCategory { get; init; } = "";
    /// <summary>
    /// An engine's power at the wheels, in watts (0: no engine). The engines of a vehicle add up.
    /// </summary>
    public float Watts { get; init; }
    /// <summary>
    /// How the vehicle's engine sounds with it (null: as the vehicle's own). Of several components with a sound, the one with the
    /// most <see cref="Watts"/> is heard (the first of equals).
    /// </summary>
    public EngineSoundDefinition? Sound { get; init; }
    /// <summary>
    /// The gearing it gives a ground vehicle (a gearbox's; null: none). Of several, the last slot's.
    /// </summary>
    public Gearing? Gearing { get; init; }
    /// <summary>
    /// The most electricity an engine's generator makes (<see cref="VehiclePower.Generates"/>; 0: none). The engines of a vehicle add up.
    /// </summary>
    public float Generates { get; init; }
    /// <summary>
    /// The turret it is (null: none): installed in a slot a seat's mount names (<see cref="TurretSeat.Slot"/>), that seat's rider mans it.
    /// </summary>
    public TurretGun? Turret { get; init; }
    /// <summary>
    /// The seats it adds after the vehicle's own, in the mount's space; none is a driver's.
    /// </summary>
    public IReadOnlyList<SeatDefinition> Seats { get; init; } = [];
    /// <summary>
    /// The inventory it gives the vehicle instead of the vehicle's own (null: the vehicle's); of several, the first slot's.
    /// </summary>
    public InventoryDefinition? Inventory { get; init; }
    /// <summary>
    /// What else it changes of any vehicle it is installed in (null: nothing): given the definition with every component's data
    /// applied, the slots in their order. It keeps the medium and the seats' count. The top speed is set last
    /// (<see cref="TopSpeeds"/>): where it is worked out of the power, a component changes it through what it is worked out of
    /// (the mass, the power, the <see cref="VehicleDefinition.Resistance"/>, a hull's drag).
    /// </summary>
    public Func<VehicleDefinition, VehicleDefinition>? Apply { get; init; }
    /// <summary>
    /// Its own slots (none: it takes nothing): what is fitted to it (an engine's upgrades). Installed in a vehicle's slot, each is
    /// a slot of the vehicle too (<see cref="SlotDefinition.Fitted"/>), shown beside its own and kept in the vehicle's components
    /// inventory; what lies there goes out beside the vehicle when this component is taken out, and stays when another that takes
    /// it replaces this one. Such a slot is never required and has no stock component; what is fitted there has no slots of its
    /// own. A fitting gives the vehicle only what <see cref="Tune"/> makes of this component with it and its own
    /// <see cref="Apply"/> (after this one's).
    /// </summary>
    public IReadOnlyList<SlotDefinition> Slots { get; init; } = [];
    /// <summary>
    /// What its fittings make of it (null: their weights are added to its own): given itself and the components in its
    /// <see cref="Slots"/>, in their order, the component as the vehicle has it (its weight, power, sound).
    /// </summary>
    public Func<ComponentDefinition, IReadOnlyList<ComponentDefinition>, ComponentDefinition>? Tune { get; init; }
    /// <summary>
    /// The mod's rule for its <see cref="Slots"/> on top of each slot's own (null: none): why it does not take the first component
    /// beside the others fitted to it (English, translated through <see cref="Translate"/>), or null when it does. Only one of a
    /// kind, for one.
    /// </summary>
    public Func<ComponentDefinition, IReadOnlyList<ComponentDefinition>, string?>? Refuses { get; init; }
    /// <summary>
    /// What the item's tooltip tells of it beyond what the framework knows (its power, seats, turrets and storage are shown
    /// anyway): rows of a label (English, translated through <see cref="Translate"/>) and a value shown as given ("+20%", "4.2 m").
    /// </summary>
    public IReadOnlyList<ComponentDetail> Details { get; init; } = [];
    /// <summary>
    /// The mod's translations of its texts (null: shown as written), as <see cref="VehicleDefinition.Translate"/>.
    /// </summary>
    public Func<string, string>? Translate { get; init; }
    /// <summary>
    /// <paramref name="english"/> in the player's language (<see cref="Translate"/>), else as written.
    /// </summary>
    public string Text(string english) => english.Length > 0 && Translate?.Invoke(english) is { Length: > 0 } text ? text : english;

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Kind)) return "A component needs an id and a kind.";
        if (Width is < 1 or > MaxWidth || Height is < 1 or > MaxHeight) return $"A component's footprint is 1 to {MaxWidth} wide and 1 to {MaxHeight} high.";
        if (!(Weight >= 0) || !float.IsFinite(Weight) || Value < 0 || !(Watts >= 0) || !(Generates >= 0))
            return "A component's weight, value, power and electricity cannot be negative.";
        if (Seats.Any(s => s.Driver)) return "A component's seat cannot be the driver's.";
        if (Seats.Any(s => s.Turret is { } turret && turret.Problem() is not null || s.Walks && s.Turret is not null))
            return "A turret seat needs its turret's building or its slot, no negative draw, and does not walk.";
        if (Seats.Any(s => s.Turret is { Slot: { } mount } && Slots.All(own => own.Id != mount))) return "A turret mount's slot is one of its component's own.";
        if (Turret is { } gun && (string.IsNullOrWhiteSpace(gun.Building) || !(gun.Draw >= 0))) return "A turret needs its building and no negative draw.";
        if (Inventory?.Problem() is { } inventoryProblem) return inventoryProblem;
        if (Sound is { } sound && sound.Problem() is { } soundProblem) return soundProblem;

        return SlotsProblem();
    }

    /// <summary>
    /// What is wrong with its own slots, or null.
    /// </summary>
    string? SlotsProblem()
    {
        if (Slots.Any(s => string.IsNullOrWhiteSpace(s.Id) || s.Id.Contains('/')) || Slots.DistinctBy(s => s.Id).Count() != Slots.Count)
            return "Every slot of a component needs an id of its own, without a '/'.";
        if (Slots.Any(s => s.Required || s.Stock is not null)) return "A component's slot is never required and has no stock component.";

        return Slots.Select(s => s.Problem()).FirstOrDefault(p => p is not null);
    }
}

/// <summary>
/// What makes a component a turret (<see cref="ComponentDefinition.Turret"/>): the BUILDING record whose <c>gun turret</c> it is
/// and the electricity it draws while it is manned (<see cref="TurretSeat.Draw"/>).
/// </summary>
/// <param name="Building">The turret's BUILDING record id.</param>
public sealed record TurretGun(string Building)
{
    public float Draw { get; init; }
}

/// <summary>
/// A row of a component's tooltip (<see cref="ComponentDefinition.Details"/>): <paramref name="Label"/> in English, translated through the
/// component's own translations; <paramref name="Value"/> shown as given (empty: none), or <paramref name="Watts"/> when given: a power,
/// shown in kW and hp like an engine's.
/// </summary>
public sealed record ComponentDetail(string Label, string Value = "", float Watts = 0);

/// <summary>
/// How a component's icon is rendered from its mesh, as the game's item records say it (<c>icon zoom</c>, <c>icon offset H</c> and so on):
/// the camera stands 5 units off for each unit of <see cref="Zoom"/> and sees about 4 units of height for each, and the mesh's
/// origin is moved <see cref="OffsetH"/> across and <see cref="OffsetV"/> up from the picture's middle.
/// </summary>
public sealed record ComponentIcon
{
    public float Zoom { get; init; } = 2.7f;
    public float OffsetH { get; init; }
    public float OffsetV { get; init; }
    public float Pitch { get; init; }
    public float Yaw { get; init; } = 90;
    public float Roll { get; init; }
}

/// <summary>
/// A place on a vehicle that takes one component: its <see cref="Kind"/> and its size in inventory cells are the whole rule of what
/// fits (the component's must be the same; <see cref="Refuses"/> adds a rule of the mod's own). A vehicle works only with every
/// <see cref="Required"/> slot filled. A new vehicle has each slot's <see cref="Stock"/> component.
/// </summary>
/// <param name="Id">Its id among the vehicle's slots: a save names it, and it is the name of its section in the vehicle's components
/// inventory.</param>
public sealed record SlotDefinition(string Id)
{
    /// <summary>
    /// The name the interface shows (English, translated through <see cref="VehicleDefinition.Translate"/>; empty: the id).
    /// </summary>
    public string Name { get; init; } = "";
    /// <summary>
    /// The kind of component it takes (<see cref="ComponentDefinition.Kind"/>).
    /// </summary>
    public string Kind { get; init; } = "";
    /// <summary>
    /// Its size in inventory cells: the footprint of the components it takes.
    /// </summary>
    public int Width { get; init; } = 1;
    public int Height { get; init; } = 1;
    /// <summary>
    /// The smaller footprints it also takes (none: only its own), each within its size: a bigger slot that takes the smaller kits
    /// of its kind too.
    /// </summary>
    public IReadOnlyList<(int Width, int Height)> Smaller { get; init; } = [];
    /// <summary>
    /// Whether the vehicle is inoperable without a component here (<see cref="VehicleDefinition.Operable"/>).
    /// </summary>
    public bool Required { get; init; }
    /// <summary>
    /// The component a new vehicle has here (null: the slot starts empty).
    /// </summary>
    public ComponentDefinition? Stock { get; init; }
    /// <summary>
    /// Where its component sits in the vehicle's space and how it is turned there: its mesh's origin, the origin of its seats and
    /// parts, and where a blast throws it from.
    /// </summary>
    public Vector3 Mount { get; init; }
    public Quaternion Rotation { get; init; } = Quaternion.Identity;
    /// <summary>
    /// Whether the component's mesh is drawn at the mount (false: <see cref="Fit"/> shows it its own way: as the wheels, as a
    /// turning rotor).
    /// </summary>
    public bool Draws { get; init; } = true;
    /// <summary>
    /// The slot's install point: where its part is on the vehicle's picture (<see cref="VehicleDefinition.Picture"/>), 0 to 1
    /// across from the picture's left and down from its top (<see cref="VehicleDefinition.OnPicture"/> gives it for a point of
    /// the vehicle). The vehicle window centres the slot's box on it unless <see cref="Box"/> says where the box stands. Null
    /// with no <see cref="Box"/>: the box is set out in a row under the picture.
    /// </summary>
    public Vector2? Point { get; init; }
    /// <summary>
    /// Where the middle of the slot's box stands in the vehicle window, measured as <see cref="Point"/> is, so it may lie beside
    /// the picture (under 0 or over 1); null: on the install point. A box that does not cover its install point gets a leader
    /// line from it. The window moves a box only to keep the boxes apart and inside it.
    /// </summary>
    public Vector2? Box { get; init; }
    /// <summary>
    /// The mod's own rule on top of kind and size (null: none): why this slot does not take the component (English, shown through
    /// the vehicle's translations), or null when it does.
    /// </summary>
    public Func<ComponentDefinition, string?>? Refuses { get; init; }
    /// <summary>
    /// The component as this vehicle has it (null: as it is): a shared component knows nothing of the vehicles it fits, so the slot
    /// gives it what it looks like here (<see cref="ComponentDefinition.Parts"/>) and where its seats are, each with its name and
    /// its turret's place (<see cref="ComponentDefinition.Seats"/>, as many as it has). The vehicle is made with what this returns;
    /// the component itself stays what is installed.
    /// </summary>
    public Func<ComponentDefinition, ComponentDefinition>? Adapt { get; init; }
    /// <summary>
    /// What a component here changes of this vehicle only (null: nothing), after the component's own <see cref="ComponentDefinition.Apply"/>:
    /// the wheel meshes a set of tyres gives this chassis, the box its rotor sweeps.
    /// </summary>
    public Func<VehicleDefinition, ComponentDefinition, VehicleDefinition>? Fit { get; init; }
    /// <summary>
    /// What the vehicle is like while the slot is empty (null: as the mod defined it): <see cref="NoWheels"/> for the tyres' and the
    /// suspension's.
    /// </summary>
    public Func<VehicleDefinition, VehicleDefinition>? Empty { get; init; }
    /// <summary>
    /// The vehicle's slot whose component brings this one (<see cref="ComponentDefinition.Slots"/>, <see cref="Fitted"/>); null: one
    /// of the vehicle's own.
    /// </summary>
    public string? Host { get; init; }

    /// <summary>
    /// The id in the vehicle of <paramref name="slot"/> of the component in its slot <paramref name="host"/>.
    /// </summary>
    public static string FittedId(string host, string slot) => host + "/" + slot;

    /// <summary>
    /// <paramref name="slot"/>, one of the own slots of the component installed here, as a slot of the vehicle: its id
    /// <see cref="FittedId"/>, at this slot's mount, its box laid out beside this one's (no place of its own on the picture), not
    /// drawn.
    /// </summary>
    public SlotDefinition Fitted(SlotDefinition slot) => slot with
    {
        Id = FittedId(Id, slot.Id), Host = Id, Mount = Mount, Rotation = Rotation, Point = null, Box = null, Draws = false,
    };

    /// <summary>
    /// For <see cref="Empty"/>: the vehicle without its wheels (nor what needs them: a drivetrain, a balance, skid steering). It
    /// rests on its body.
    /// </summary>
    public static VehicleDefinition NoWheels(VehicleDefinition d) => d with { Wheels = [], Drivetrain = null, Balance = null, Skid = null };

    /// <summary>
    /// Whether <paramref name="component"/> is of this slot's kind and of its size or one of its <see cref="Smaller"/> ones.
    /// </summary>
    public bool Fits(ComponentDefinition component) =>
        component.Kind == Kind && (component.Width == Width && component.Height == Height || Smaller.Contains((component.Width, component.Height)));

    /// <summary>
    /// Whether the slot takes <paramref name="component"/>: it fits, and the mod's own rule (<see cref="Refuses"/>) lets it.
    /// </summary>
    public bool Takes(ComponentDefinition component) => Fits(component) && Refuses?.Invoke(component) is null;

    /// <summary>
    /// The turn of the mount about the vehicle's up (radians from its forward toward +x): what a seat's facing is turned by.
    /// </summary>
    float Yaw
    {
        get
        {
            var forward = Vector3.Transform(Vector3.UnitZ, Rotation);
            return MathF.Atan2(forward.X, forward.Z);
        }
    }

    internal Vector3 Place(Vector3 local) => Mount + Vector3.Transform(local, Rotation);

    /// <summary>
    /// A component's part, from the mount's space into the vehicle's.
    /// </summary>
    internal VehiclePart Place(VehiclePart part) => Mount == Vector3.Zero && Rotation.IsIdentity ? part : part with
    {
        Offset = Place(part.Offset),
        Rotation = Rotation * part.Rotation,
        Motion = part.Motion is { } motion
            ? motion with { Pivot = Place(motion.Pivot), Axis = Vector3.Transform(motion.Axis, Rotation), Slide = Vector3.Transform(motion.Slide, Rotation) }
            : null,
    };

    /// <summary>
    /// A component's seat, from the mount's space into the vehicle's.
    /// </summary>
    internal SeatDefinition Place(SeatDefinition seat) => Mount == Vector3.Zero && Rotation.IsIdentity ? seat : seat with
    {
        Position = Place(seat.Position),
        Yaw = seat.Yaw + Yaw,
        Exit = seat.Exit is { } exit ? Place(exit) : null,
        Turret = seat.Turret is { } turret ? turret with { Position = Place(turret.Position), Yaw = turret.Yaw + Yaw } : null,
    };

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Kind)) return "A slot needs an id and a kind.";
        if (Id is "main" or "backpack_content") return $"A slot can't have the id '{Id}': it is one of the game's own inventory sections.";
        if (Width is < 1 or > ComponentDefinition.MaxWidth || Height is < 1 or > ComponentDefinition.MaxHeight)
            return $"A slot is 1 to {ComponentDefinition.MaxWidth} cells wide and 1 to {ComponentDefinition.MaxHeight} high.";
        if (Smaller.Any(s => s.Width < 1 || s.Height < 1 || s.Width > Width || s.Height > Height))
            return "A slot's smaller footprints are at least a cell and within its own size.";
        if (!(Rotation.LengthSquared() > 0) || !float.IsFinite(Mount.LengthSquared())) return "A slot's mount needs a finite place and a turn.";
        if (Point is { } point && !float.IsFinite(point.LengthSquared()) || Box is { } box && !float.IsFinite(box.LengthSquared()))
            return "A slot's install point and its box need finite places on the picture.";
        if (Stock is not { } stock) return null;
        if (stock.Problem() is { } problem) return $"The slot '{Id}' stock component '{stock.Id}': {problem}";

        return Fits(stock) && Refuses?.Invoke(stock) is null ? null : $"The slot '{Id}' does not take its stock component '{stock.Id}'.";
    }
}

/// <summary>
/// A destroyed vehicle's explosion (<see cref="VehicleBlasts"/>).
/// </summary>
public sealed record BlastDefinition
{
    internal static readonly BlastDefinition Default = new();

    /// <summary>
    /// The push on the body of a vehicle of one tonne (N·s, times 0.7 to 1.3), and the most speed it gives a body (m/s). A bigger
    /// vehicle has more to blow up, but not by its whole mass: the push grows with the square root of the mass (<see cref="Push"/>),
    /// so the speed it gives falls with it. A car of 1.2 t leaves the ground at 8 m/s, a truck of 4 t at 4.5, a barge of 130 t
    /// is bumped at 0.8.
    /// </summary>
    public float Impulse { get; init; } = 9000;
    public float MaxSpeed { get; init; } = 9;
    /// <summary>
    /// The push (N·s) of a vehicle of <paramref name="mass"/> kg.
    /// </summary>
    public float Push(float mass) => Impulse * MathF.Sqrt(mass / 1000);
    /// <summary>
    /// How far from the blast's point it is felt (units): all of it at the point, nothing from here on.
    /// </summary>
    public float Reach { get; init; } = 80;
    /// <summary>
    /// The damage to a rider, or to a body at the blast's point (each times 0.5 to 1.5), and the body parts it is shared over.
    /// </summary>
    public float Blunt { get; init; } = 150;
    public float Cut { get; init; } = 50;
    public int Parts { get; init; } = 3;
    /// <summary>
    /// The speed a rider is thrown at (units per second, times 0.7 to 1.3).
    /// </summary>
    public float Fling { get; init; } = 90;
    /// <summary>
    /// The damage to another vehicle at the blast's point.
    /// </summary>
    public float Damage { get; init; } = 300;
    /// <summary>
    /// The footprint (width x length, square units) a blast stands for, and the most blasts of one vehicle: a big one blows up
    /// several times in quick succession, over its body (<see cref="Count"/>).
    /// </summary>
    public float Area { get; init; } = 2500;
    public int Most { get; init; } = 8;
    /// <summary>
    /// How many times a body of <paramref name="size"/> blows up: its footprint over <see cref="Area"/>, rounded, 1 to <see cref="Most"/>.
    /// </summary>
    public int Count(Vector3 size) => Math.Clamp((int)MathF.Round(size.X * size.Z / Area), 1, Math.Max(1, Most));
    /// <summary>
    /// The sound's level (dB) and how far it is heard (units).
    /// </summary>
    public float VolumeDb { get; init; } = 6;
    public float HeardTo { get; init; } = 6000;
    /// <summary>
    /// The mod's own explosion instead of the synthesizer's (null: the synthesizer), made for the sample rate it is given; silence
    /// once it is over.
    /// </summary>
    public Func<int, Audio.IOneShot>? Voice { get; init; }
}

/// <summary>
/// How a vehicle takes its own crashes: the body's average acceleration over 0.1 s that gravity does
/// not explain, in g (the vertical part weighed down), past <see cref="MinG"/> costs it a share of its health, the square of the excess
/// velocity change over <see cref="BreakSpeed"/> (whatever its mass: a heavy vehicle is built to match), once per impact at its peak,
/// and past <see cref="RiderMinG"/> may hurt and knock down those it carries, more often and harder toward <see cref="RiderFullG"/>. A wall at
/// 25 km/h is about 7 g, at 80 km/h about 23 g.
/// </summary>
public sealed record CrashDefinition
{
    /// <summary>
    /// The jolt (g, averaged over 0.1 s) the body takes without harm: braking, cornering, bumps and a 2 m drop stay under it.
    /// </summary>
    public float MinG { get; init; } = 3;
    /// <summary>
    /// How much of the jolt along the body's up counts (the frame, the tyres and the suspension are built for vertical loads: drops and bumps
    /// hurt less than a wall at the same speed).
    /// </summary>
    public float VerticalShare { get; init; } = 0.5f;
    /// <summary>
    /// The excess velocity change (m/s, past <see cref="MinG"/>'s over the window) that breaks it outright: an impact costs
    /// (excess / this)² of the damage that breaks it (<see cref="VehicleDefinition.BrokenAt"/> of its health).
    /// </summary>
    public float BreakSpeed { get; init; } = 10;
    /// <summary>
    /// The jolt (g) from which its riders and deck passengers may be hurt and those standing knocked down.
    /// </summary>
    public float RiderMinG { get; init; } = 5;
    /// <summary>
    /// The jolt (g) at which every rider is hurt and every one standing knocked down.
    /// </summary>
    public float RiderFullG { get; init; } = 20;
    /// <summary>
    /// The blunt damage a rider takes at <see cref="RiderFullG"/>, spread over two body parts (scaled down toward <see cref="RiderMinG"/>, times
    /// a roll of 0.5 to 1.5).
    /// </summary>
    public float RiderBlunt { get; init; } = 80;
    /// <summary>
    /// How long a rider thrown out of an open seat (<see cref="SeatDefinition.Secured"/>) is down (s): its ragdoll tumbles on, then it gets up.
    /// </summary>
    public float ThrownSeconds { get; init; } = 5;
}

/// <summary>
/// A solid box of the body besides its main one (<see cref="VehicleDefinition.Size"/>): a cabin, a bulkhead. Its
/// centre and full size in the vehicle's space (units).
/// </summary>
public sealed record BodyBox(Vector3 Centre, Vector3 Size)
{
    /// <summary>
    /// Whether fallen characters' bodies meet it: false for a box that is no solid thing
    /// to lie on, as the square round a rotor's blades (a thrown rider landed on it and froze there, in the air beside the wreck).
    /// </summary>
    public bool Carries { get; init; } = true;
}

/// <summary>
/// A ramp at the back: a plate hinged along the vehicle's x at <see cref="Hinge"/>, standing up behind the deck when
/// raised and sloping down backwards at <see cref="Lowered"/> when lowered, made longer then until both of its free corners reach the ground (the
/// one over the deeper ground on it, the other a little into the ground; it stays a rectangle). With <see cref="Slides"/> it is stowed flat inside
/// the body instead and slides out before it tilts down; a <see cref="Gate"/> closes the deck's gap while it is stowed, and with
/// <see cref="Kneel"/> the body sinks on its springs as it lowers. Its driver raises and lowers it; the vehicle drives only with it fully raised,
/// and it lowers only while the vehicle stands.
/// </summary>
/// <param name="Hinge">The middle of the hinge line in the vehicle's space (the deck's back edge, its front edge for a ramp at the front).</param>
/// <param name="Width">The plate's width along x (units).</param>
/// <param name="Length">The plate's length from the hinge to its free edge (units): before it is made longer to reach the ground, or a sliding
/// plate's whole length.</param>
public sealed record RampDefinition(Vector3 Hinge, float Width, float Length)
{
    /// <summary>
    /// The share of the ramp's time its gate takes to sink, and a sliding plate to slide out, before it tilts.
    /// </summary>
    const float GateShare = 0.15f, SlideShare = 0.45f;

    /// <summary>
    /// The plate's angle below the deck when lowered (radians; it slopes down backwards); a sliding plate's steepest (it tilts only as far as
    /// the ground needs).
    /// </summary>
    public float Lowered { get; init; } = 0.5f;
    /// <summary>
    /// The plate's angle above the deck when raised (radians; a half turn up stands it upright; a sliding plate lies flat instead).
    /// </summary>
    public float Raised { get; init; } = MathF.PI / 2;
    /// <summary>
    /// The seconds the plate takes from raised to lowered or back (its gate's and its slide's included).
    /// </summary>
    public float Seconds { get; init; } = 4;
    /// <summary>
    /// The mesh drawn as the plate, its origin on the hinge line's middle, lying along -z when flat, <see cref="Length"/> long (null: none drawn;
    /// turned round for a ramp <see cref="AtFront"/>).
    /// </summary>
    public string? Mesh { get; init; }
    /// <summary>
    /// Whether the ramp is at the front (a landing craft's bow ramp): hinged at the deck's front edge, lowered forwards.
    /// </summary>
    public bool AtFront { get; init; }
    /// <summary>
    /// Whether the plate is stowed flat inside the body, its free edge at the hinge (raised: <see cref="Raised"/> unused), slides out its whole
    /// <see cref="Length"/> and then tilts down about the hinge until its free edge reaches the ground (at most <see cref="Lowered"/>): a long,
    /// gentle ramp that does not stand up over the vehicle. Its mesh is drawn at its own length.
    /// </summary>
    public bool Slides { get; init; }
    /// <summary>
    /// The gate closing the deck's gap at the hinge while the ramp is up (null: none); it sinks into the body before the plate moves.
    /// </summary>
    public RampGate? Gate { get; init; }
    /// <summary>
    /// How far the body sinks on its springs while the ramp lowers (units; 0: not at all), before the plate tilts: the deck nearer the ground, a
    /// gentler ramp. It rises again as the ramp is raised.
    /// </summary>
    public float Kneel { get; init; }

    /// <summary>
    /// The way along the vehicle's z the plate lies from its hinge when flat: -1 at the back, +1 at the front.
    /// </summary>
    public float Out => AtFront ? 1 : -1;

    /// <summary>
    /// The share of the ramp's travel (0 raised, 1 lowered) by which its gate has sunk.
    /// </summary>
    public float GateEnd => Gate is null ? 0 : GateShare;

    /// <summary>
    /// The share of the ramp's travel at which the plate starts tilting: after its gate and its slide.
    /// </summary>
    public float TiltStart => Slides ? GateEnd + SlideShare : GateEnd;

    /// <summary>
    /// How far the body has sunk at <paramref name="lowered"/> (units): <see cref="Kneel"/> by the time the plate starts tilting (over the
    /// first half for a ramp that only tilts).
    /// </summary>
    public float Kneeled(float lowered)
    {
        if (Kneel <= 0) return 0;

        float until = TiltStart > 0 ? TiltStart : 0.5f;
        return Kneel * Math.Clamp(lowered / until, 0, 1);
    }

    /// <summary>
    /// The plate at <paramref name="lowered"/> (0 raised, 1 lowered) for its fit (<paramref name="fit"/>: a plate that only tilts, its length as a
    /// share of <see cref="Length"/> when lowered; a sliding one, its lowered angle): its origin (the hinge's end of it, vehicle space), its turn
    /// (positive about x tips its free edge up; a ramp <see cref="AtFront"/> turned round after) and its length now.
    /// </summary>
    public (Vector3 Origin, Quaternion Turn, float Length) Plate(float lowered, float fit)
    {
        float t = Math.Clamp(lowered, 0, 1);
        Vector3 origin = Hinge;
        float angle, length;
        if (Slides)
        {
            float slid = Math.Clamp((t - GateEnd) / SlideShare, 0, 1);
            float tilted = Math.Clamp((t - TiltStart) / (1 - TiltStart), 0, 1);
            origin += new Vector3(0, 0, -Out * Length * (1 - slid));
            angle = -fit * tilted;
            length = Length;
        }
        else
        {
            float u = Math.Clamp((t - GateEnd) / (1 - GateEnd), 0, 1);
            angle = Raised + (-Lowered - Raised) * u;
            length = Length * (1 + (fit - 1) * u);
        }

        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle);
        if (AtFront) turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) * turn;
        return (origin, turn, length);
    }

    /// <summary>
    /// The plate's free edge (its middle) in the vehicle's space for <paramref name="lowered"/> and <paramref name="fit"/>.
    /// </summary>
    public Vector3 Edge(float lowered, float fit)
    {
        var (origin, turn, length) = Plate(lowered, fit);
        return origin + Vector3.Transform(new Vector3(0, 0, -length), turn);
    }

    /// <summary>
    /// The gate's origin (its bottom's middle, vehicle space) at <paramref name="lowered"/>: standing on the hinge line just outside it, sunk by
    /// <see cref="RampGate.Sink"/> once the ramp has gone <see cref="GateEnd"/> of its way; null without a gate.
    /// </summary>
    public Vector3? GateAt(float lowered)
    {
        if (Gate is not { } gate) return null;

        float sunk = Math.Clamp(lowered / GateShare, 0, 1);
        return Hinge + new Vector3(0, -gate.Sink * sunk, Out * gate.Thickness / 2);
    }
}

/// <summary>
/// A ramp's gate: a wall across the ramp's whole width standing on its hinge line while the ramp is up, closing the deck's
/// gap (a solid box the other vehicles meet); it sinks into the body before the plate moves and rises after it is stowed.
/// </summary>
/// <param name="Height">Its height above the hinge (units).</param>
public sealed record RampGate(float Height)
{
    /// <summary>
    /// Its thickness along z (units).
    /// </summary>
    public float Thickness { get; init; } = 2;
    /// <summary>
    /// How far it sinks (units): enough for its top to clear the plate sliding out over it.
    /// </summary>
    public float Sink { get; init; }
    /// <summary>
    /// Its mesh, its origin at its bottom's middle, standing up along y, the ramp's width across x (null: none drawn).
    /// </summary>
    public string? Mesh { get; init; }
}

/// <summary>
/// The deck characters stand and walk on: a rectangle of the vehicle's space at <see cref="Height"/>, fenced round but
/// for the ramp's gap. Body boxes standing on it (a cabin) are kept clear.
/// </summary>
/// <param name="Min">The rectangle's least x and z (units).</param>
/// <param name="Max">The rectangle's greatest x and z (units).</param>
/// <param name="Height">The deck's height in the vehicle's space (where feet go).</param>
public sealed record DeckDefinition(Vector2 Min, Vector2 Max, float Height)
{
    /// <summary>
    /// The tilt (radians from upright) past which everyone on the closed deck is knocked out and thrown.
    /// </summary>
    public float TiltLimit { get; init; } = 0.4f;
    /// <summary>
    /// How long those the tilt throws stay knocked out at least (seconds).
    /// </summary>
    public float KnockOutSeconds { get; init; } = 20;

    /// <summary>
    /// Pockets out of the deck's sides at its height: rectangles of x and z (Min, Max) each touching the rectangle's
    /// left (its Max.X its Min.X) or right side (its Min.X its Max.X); the side's fence opens onto each, and each is fenced round.
    /// </summary>
    public IReadOnlyList<DeckArea> Pockets { get; init; } = [];

    /// <summary>
    /// Whether the point <paramref name="local"/> of the vehicle's space stands on the deck: within its rectangle or one of its pockets and within
    /// <paramref name="reach"/> of its height.
    /// </summary>
    public bool Holds(Vector3 local, float reach = 6)
    {
        if (MathF.Abs(local.Y - Height) > reach) return false;

        var flat = new Vector2(local.X, local.Z);
        return new DeckArea(Min, Max).Holds(flat) || Pockets.Any(p => p.Holds(flat));
    }

    /// <summary>
    /// Whether <paramref name="pocket"/> touches the rectangle's side: -1 its left, 1 its right, 0 neither.
    /// </summary>
    public int SideOf(DeckArea pocket) =>
        MathF.Abs(pocket.Max.X - Min.X) < 0.5f ? -1 : MathF.Abs(pocket.Min.X - Max.X) < 0.5f ? 1 : 0;
}

/// <summary>
/// A rectangle of a vehicle's space in x and z (<see cref="DeckDefinition.Pockets"/>).
/// </summary>
/// <param name="Min">Its least x and z (units).</param>
/// <param name="Max">Its greatest x and z (units).</param>
public sealed record DeckArea(Vector2 Min, Vector2 Max)
{
    /// <summary>
    /// Whether the point (x, z) lies in it.
    /// </summary>
    public bool Holds(Vector2 at) => at.X >= Min.X && at.X <= Max.X && at.Y >= Min.Y && at.Y <= Max.Y;
}

/// <summary>
/// A fixed lamp of a vehicle: a spot at <paramref name="Position"/> of the vehicle's space shining along
/// <paramref name="Direction"/>, drawn as the game's outdoor lamps are (only at night), while the vehicle's lights are on auto and its driver sits in
/// it. The defaults are a car's headlamp.
/// </summary>
/// <param name="Position">Where the light comes from, in the vehicle's space: a little ahead of the lamp's glass, so the lamp's own mesh casts
/// no shadow over it.</param>
/// <param name="Direction">The way it shines, in the vehicle's space (not normalised).</param>
public sealed record VehicleLight(Vector3 Position, Vector3 Direction)
{
    /// <summary>
    /// Its colour (each channel 0 to 1), as a LIGHT record's <c>diffuse</c>: a warm white.
    /// </summary>
    public Vector3 Colour { get; init; } = new(1, 0.92f, 0.75f);
    /// <summary>
    /// Its power, as a LIGHT record's <c>brightness</c> (the game's lamps: 0.2 to 1).
    /// </summary>
    public float Brightness { get; init; } = 0.8f;
    /// <summary>
    /// How far it reaches (units).
    /// </summary>
    public float Radius { get; init; } = 400;
    /// <summary>
    /// The full angles of its cone's bright core and of its edge (radians).
    /// </summary>
    public float Inner { get; init; } = 30 * MathF.PI / 180;
    public float Outer { get; init; } = 70 * MathF.PI / 180;
    /// <summary>
    /// How the light falls off from the core to the edge (1 linear, above 1 soft, below 1 hard).
    /// </summary>
    public float Falloff { get; init; } = 1;
    /// <summary>
    /// The electricity it draws while it shines, in the game's power units (a lamp building's <c>power output</c>, positive; 0: none,
    /// an oil lantern). A vehicle's lamps that draw any shine only while its engine supplies them (<see cref="VehicleElectrics"/>).
    /// </summary>
    public float Draw { get; init; }

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() =>
        !(Direction.LengthSquared() > 0) ? "A light needs a direction."
        : !(Draw >= 0) ? "A light's draw cannot be negative."
        : !(Radius > 0 && Brightness >= 0 && Falloff > 0) ? "A light needs a positive radius and falloff and no negative brightness."
        : !(Inner >= 0 && Outer > 0 && Inner <= Outer && Outer < MathF.PI) ? "A light's cones must be between 0 and 180 degrees, its core inside its edge."
        : null;
}

/// <summary>
/// A snap node on a vehicle's deck: a building whose snap node type it is snaps there in build mode, at its place
/// facing its yaw, and is carried with the deck (a turret: <c>Node Turret</c>, and only there on a vehicle with turret nodes).
/// </summary>
/// <param name="Position">Its place in the vehicle's space, on the deck (units).</param>
/// <param name="Yaw">The way a building on it faces, about the vehicle's up from its forward (radians; positive toward +x).</param>
public sealed record VehicleMount(Vector3 Position, float Yaw)
{
    /// <summary>
    /// The game's snap <c>node type</c> it is (3: <c>Node Turret</c>, what a building with a <c>gun turret</c> snaps to; 5: <c>Node Light Mount</c>).
    /// </summary>
    public int NodeType { get; init; } = 3;
}

/// <summary>
/// A kind of vehicle a mod defines: its body, wheels, seats and power. The vehicle's space has x to the right, y up and z forward,
/// its origin at the body box's middle.
/// </summary>
public sealed record VehicleDefinition(string Id)
{
    /// <summary>
    /// The name the interface shows.
    /// </summary>
    public string Name { get; init; } = "";
    /// <summary>
    /// Ground or water.
    /// </summary>
    public VehicleMedium Medium { get; init; } = VehicleMedium.Ground;
    /// <summary>
    /// The body's collision box: its full width, height and length (units).
    /// </summary>
    public Vector3 Size { get; init; } = new(18, 6, 36);
    /// <summary>
    /// The box its mass is spread over, for how hard it is to turn, pitch and roll (its full width, height and length; null:
    /// <see cref="Size"/>). A vehicle much wider than its main box (a motorcycle with a sidecar) gives its whole width here: taken
    /// for as narrow as that box, its tyres' hold threw it from side to side.
    /// </summary>
    public Vector3? MassSize { get; init; }
    /// <summary>
    /// The empty vehicle's mass in kilograms: as the mod gives it, the chassis alone; as a vehicle has it (<see cref="WithInstalled"/>),
    /// with the weight of every installed component. Its riders, deck passengers and inventory are its load on top.
    /// </summary>
    public float Mass { get; init; } = 800;
    /// <summary>
    /// The load in kilograms the springs, brakes and buoyancy are set for on top of <see cref="Mass"/>: at it the vehicle
    /// rides at its wheels' <see cref="WheelDefinition.Rest"/>, or floats at its hull's draft; more sags it, less lifts it.
    /// </summary>
    public float DesignLoad { get; init; }
    /// <summary>
    /// The mass the springs, brakes and buoyancy are set for: <see cref="Mass"/> and <see cref="DesignLoad"/>.
    /// </summary>
    public float DesignMass => Mass + DesignLoad;
    /// <summary>
    /// The centre of mass in the vehicle's space (lower is steadier).
    /// </summary>
    public Vector3 CentreOfMass { get; init; } = new(0, -2, 0);
    /// <summary>
    /// The meshes drawn with the body.
    /// </summary>
    public IReadOnlyList<VehiclePart> Parts { get; init; } = [];
    /// <summary>
    /// The wheels (a ground vehicle needs at least three, one with a <see cref="Balance"/> two).
    /// </summary>
    public IReadOnlyList<WheelDefinition> Wheels { get; init; } = [];
    /// <summary>
    /// The drive axles drawn from the centreline to the wheels (null: none).
    /// </summary>
    public DrivetrainDefinition? Drivetrain { get; init; }
    /// <summary>
    /// The seats, in the order they are taken; exactly one is the driver's.
    /// </summary>
    public IReadOnlyList<SeatDefinition> Seats { get; init; } = [];
    /// <summary>
    /// The drive power. An engine's watts here are the chassis' own (0 for one whose engines are components: theirs are added).
    /// </summary>
    public VehiclePower Power { get; init; } = new();
    /// <summary>
    /// The steering wheels' largest turn (radians).
    /// </summary>
    public float MaxSteer { get; init; } = 0.6f;
    /// <summary>
    /// Steering by the sides' drive (null: by the wheels that steer). Its driver turns on the spot instead of backing and looping.
    /// </summary>
    public SkidSteering? Skid { get; init; }
    /// <summary>
    /// Kept upright by its rider on wheels in one line (null: it stands on its wheels by itself). Such a vehicle needs only two wheels.
    /// </summary>
    public BalanceDefinition? Balance { get; init; }
    /// <summary>
    /// Walks on legs instead of rolling on wheels (null: a vehicle on wheels or none). A walker has no wheels; its feet's grip and what
    /// walking costs are its <see cref="Ground"/> (null: <see cref="WalkerDynamics.Feet"/>), and it turns on the spot as a skid-steered
    /// vehicle does.
    /// </summary>
    public WalkerDefinition? Walker { get; init; }
    /// <summary>
    /// How it turns on the spot when it does (a skid-steered vehicle's sides, a walker's feet; null: by steering wheels).
    /// </summary>
    internal SkidSteering? Turning => Skid ?? (Walker is { } walker ? new SkidSteering { TurnRate = walker.TurnRate, Scrub = 0 } : null);
    /// <summary>
    /// The fastest the driver goes (units per second; 10 units a metre). As a vehicle has it, it is worked out of its power where
    /// <see cref="TopSpeeds"/> says so (an engine against its <see cref="Resistance"/>, a hull's or an airship's drag), and what
    /// is given here counts for the others.
    /// </summary>
    public float TopSpeed { get; init; } = 160;
    /// <summary>
    /// The brakes' deceleration on firm ground (units per second squared, 0.8 g; the tyres' grip may hold less, as a car's brakes lock its wheels).
    /// A water vehicle's: its screw astern, a boat's a tenth to a third of that.
    /// </summary>
    public float Braking { get; init; } = 80;
    /// <summary>
    /// The air's drag: the force at a speed is this times its square (kg per unit).
    /// </summary>
    public float Drag { get; init; } = 0.004f;
    /// <summary>
    /// How the ground types slow and hold this vehicle (null: <see cref="GroundResponse.Default"/>).
    /// </summary>
    public GroundResponse? Ground { get; init; }
    /// <summary>
    /// A water vehicle's hull (null: the defaults; a ground vehicle has none).
    /// </summary>
    public WaterHull? Hull { get; init; }
    /// <summary>
    /// An air vehicle's rotor and how it flies (the others have none).
    /// </summary>
    public FlightDefinition? Flight { get; init; }
    /// <summary>
    /// How the body meets characters (null: it passes through them, as a cart or a bicycle may).
    /// </summary>
    public CharacterImpacts? Impacts { get; init; }
    /// <summary>
    /// The damage the vehicle takes before it breaks (a blow at a gate does 20 to 60).
    /// </summary>
    public float Health { get; init; } = 1000;
    /// <summary>
    /// The body's other solid boxes (a cabin), besides the main one.
    /// </summary>
    public IReadOnlyList<BodyBox> Boxes { get; init; } = [];
    /// <summary>
    /// The snap nodes on its deck (none without a deck).
    /// </summary>
    public IReadOnlyList<VehicleMount> Mounts { get; init; } = [];
    /// <summary>
    /// Its fixed lamps (none: it has no lights and no lights row).
    /// </summary>
    public IReadOnlyList<VehicleLight> Lights { get; init; } = [];
    /// <summary>
    /// How it takes its own crashes.
    /// </summary>
    public CrashDefinition Crashes { get; init; } = new();
    /// <summary>
    /// How it blows up when it is destroyed; null: as <see cref="Explosion"/> has it.
    /// </summary>
    public BlastDefinition? Blast { get; init; }
    /// <summary>
    /// The mod's own sound of the vehicle breaking down instead of the synthesizer's (null: the synthesizer), made for the sample rate
    /// it is given; silence once it is over.
    /// </summary>
    public Func<int, Audio.IOneShot>? BreakVoice { get; init; }
    /// <summary>
    /// The mod's translations of this vehicle's texts (null: shown as written): its name and its seats' and slots' names are written
    /// in English and looked up here, as the mod's <c>ModContext.Tr</c> does from its catalogs.
    /// </summary>
    public Func<string, string>? Translate { get; init; }
    /// <summary>
    /// <paramref name="english"/> in the player's language (<see cref="Translate"/>), else as written.
    /// </summary>
    public string Text(string english) => english.Length > 0 && Translate?.Invoke(english) is { Length: > 0 } text ? text : english;
    /// <summary>
    /// The share of its health left under which it is broken (null: 0.3, an air vehicle's 0.5, so that one
    /// broken in the air has health left for its landing).
    /// </summary>
    public float? BreaksUnder { get; init; }
    /// <summary>
    /// The share of health left under which a vehicle is broken when <see cref="BreaksUnder"/> is null: an air one's, and any other's.
    /// </summary>
    const float BreaksUnderAir = 0.5f, BreaksUnderGround = 0.3f;
    /// <summary>
    /// The share of its health in damage from which it is broken.
    /// </summary>
    public float BrokenAt => 1 - (BreaksUnder ?? (Medium == VehicleMedium.Air ? BreaksUnderAir : BreaksUnderGround));

    /// <summary>
    /// Its blast: its own, else the default one for a vehicle with an engine; null for one without (nothing to blow up: it neither
    /// burns down while broken nor explodes).
    /// </summary>
    public BlastDefinition? Explosion => Blast ?? (Power.Source == PowerSource.Engine ? BlastDefinition.Default : null);
    /// <summary>
    /// Its own item storage (null: none).
    /// </summary>
    public InventoryDefinition? Inventory { get; init; }
    /// <summary>
    /// How its engine sounds (null: it makes no engine sound, a pedalled or paddled one).
    /// </summary>
    public EngineSoundDefinition? EngineSound { get; init; }
    /// <summary>
    /// How its driver's horn sounds (null: silent, those in its way still step aside).
    /// </summary>
    public HornDefinition? Horn { get; init; } = new();
    /// <summary>
    /// Its exhaust outlets (none: no smoke), smoking while its engine runs.
    /// </summary>
    public IReadOnlyList<ExhaustPipe> Exhausts { get; init; } = [];
    /// <summary>
    /// How its exhaust smokes (null: as its engine sound's kind, <see cref="ExhaustSmoke.For"/>).
    /// </summary>
    public ExhaustSmoke? Smoke { get; init; }
    /// <summary>
    /// The top of its engine, where a small fire burns and mild smoke rises while it is broken (its space; null: no engine,
    /// nothing burns).
    /// </summary>
    public Vector3? WreckFire { get; init; }
    /// <summary>
    /// How wide what burns there is (units): the engine, or the hood over it. The fire is made a tenth wider than it and the smoke
    /// grows with it.
    /// </summary>
    public float WreckFireSize { get; init; } = 6;
    /// <summary>
    /// Its slots, each for one component (none: the vehicle is whole as it is, a hand cart). The cabin and the body are the
    /// vehicle's own, never components.
    /// </summary>
    public IReadOnlyList<SlotDefinition> Slots { get; init; } = [];
    /// <summary>
    /// The picture its slots are laid out on in the vehicle window (<see cref="SlotDefinition.Point"/>): a PNG file's full
    /// path (one in the mod's folder), the vehicle seen from above with its nose up and its right side on the right, on a
    /// transparent background, drawn light on the window's panel (null: none, the slots are shown in rows).
    /// </summary>
    public string? Picture { get; init; }
    /// <summary>
    /// The picture's long side in the vehicle window, in layout pixels, within the doll's room of 460 x 440 (0: as large as leaves room
    /// for a column of boxes either side). The slots' boxes keep their size, so a larger picture gives them more room on it.
    /// </summary>
    public float PictureSize { get; init; }

    /// <summary>
    /// Where the vehicle's point <paramref name="x"/> across and <paramref name="z"/> forward lies on a picture that covers
    /// <paramref name="size"/> of its space (its width and its length in units), centred on its origin: 0 to 1 from the
    /// picture's left and from its top, as <see cref="SlotDefinition.Point"/> and <see cref="SlotDefinition.Box"/> take it.
    /// </summary>
    public static Vector2 OnPicture(Vector2 size, float x, float z) => new(0.5f + x / size.X, 0.5f - z / size.Y);
    /// <summary>
    /// What takes an engine's power at speed besides rolling or hovering, as <see cref="Drag"/> is given (kg per unit: the force at
    /// a speed is this times its square), for the top speed alone: a wheeled vehicle's and a rotor craft's top speed is worked
    /// out of the installed power with it (<see cref="TopSpeeds"/>). 0: <see cref="TopSpeed"/> as given. It is a figure to tune
    /// a chassis' speed with, apart from the drag its body really meets.
    /// </summary>
    public float Resistance { get; init; }
    /// <summary>
    /// A ground vehicle's gearing (null: none, the drive as <see cref="Gearing"/>'s defaults without a cap): set by an installed
    /// component's <see cref="ComponentDefinition.Gearing"/>.
    /// </summary>
    public Gearing? Gearing { get; init; }
    /// <summary>
    /// The slope (degrees) a ground vehicle's pull from rest must take on dirt with its <see cref="Mass"/> and <see cref="DesignLoad"/>
    /// for it to move at all (0: none): its power over its gearing's <see cref="Gearing.PullSpeed"/> against the slope's share of
    /// its weight and its rolling. With less it does not move as fitted (<see cref="Powerless"/>), however slowly it would crawl
    /// on the flat. The ground's grip is not counted: that is the ground's, the same for any engine.
    /// </summary>
    public float LeastClimb { get; init; }
    /// <summary>
    /// The component in each slot this definition was made with, by slot id (<see cref="WithInstalled"/>; empty: none, or the
    /// definition as the mod gave it).
    /// </summary>
    public IReadOnlyDictionary<string, ComponentDefinition> Installed { get; init; } = new Dictionary<string, ComponentDefinition>();
    /// <summary>
    /// The required slots that are empty (<see cref="WithInstalled"/>).
    /// </summary>
    public IReadOnlyList<SlotDefinition> Missing { get; init; } = [];
    /// <summary>
    /// Whether it works: no required slot is empty. One that does not is still a vehicle (its seats and its storage are used, it
    /// is struck and repaired), but it takes no drive: its engine does not start and it goes nowhere.
    /// </summary>
    public bool Operable => Missing.Count == 0;
    /// <summary>
    /// Whether its engine makes no way with what is fitted: it works (<see cref="Operable"/>) but its top speed is none
    /// (<see cref="TopSpeeds.Of"/>: what the components take leaves no power, or a rotor that does not lift what is fitted with the
    /// <see cref="DesignLoad"/>). Its engine runs, and it takes no move order.
    /// </summary>
    public bool Powerless => Operable && Power.Source == PowerSource.Engine && !(TopSpeed > 0);
    /// <summary>
    /// The installed components' parts among <see cref="Parts"/>: gone from a wreck.
    /// </summary>
    public IReadOnlyList<VehiclePart> ComponentParts { get; init; } = [];
    /// <summary>
    /// What a blast throws of the installed components: <see cref="ComponentParts"/>, and the own mesh of each one that is not
    /// drawn at its mount, from there.
    /// </summary>
    public IReadOnlyList<VehiclePart> Debris { get; init; } = [];

    /// <summary>
    /// Why <paramref name="slot"/> does not take <paramref name="component"/> (English), or null when it does: its kind and size,
    /// then the slot's own rule. The whole rule of what fits where, whatever the vehicle's state (<see cref="VehicleSystem.Refusal"/>
    /// adds that).
    /// </summary>
    public static string? Refusal(SlotDefinition slot, ComponentDefinition component) =>
        !slot.Fits(component) ? "That component doesn't fit this slot." : slot.Refuses?.Invoke(component);

    /// <summary>
    /// The slots of the installed components (<see cref="ComponentDefinition.Slots"/>, as <see cref="SlotDefinition.Fitted"/>), after
    /// the vehicle's own in their order (<see cref="WithInstalled"/>).
    /// </summary>
    public IReadOnlyList<SlotDefinition> Fittings { get; init; } = [];

    /// <summary>
    /// Every slot the vehicle has now: its own, then those of its installed components (<see cref="Fittings"/>).
    /// </summary>
    public IReadOnlyList<SlotDefinition> AllSlots => Fittings.Count == 0 ? Bare.Slots : [.. Bare.Slots, .. Fittings];

    /// <summary>
    /// Why the slot <paramref name="slot"/> of this vehicle as it is fitted now does not take <paramref name="component"/> (English),
    /// or null when it does: <see cref="Refusal(SlotDefinition, ComponentDefinition)"/>, and for a component's slot its rule beside
    /// what else is fitted to it (<see cref="ComponentDefinition.Refuses"/>).
    /// </summary>
    public string? Refusal(string slot, ComponentDefinition component)
    {
        if (AllSlots.FirstOrDefault(s => s.Id == slot) is not { } place) return "The vehicle has no such slot.";
        if (Refusal(place, component) is { } why) return why;
        if (place.Host is not { } host || !Installed.TryGetValue(host, out var hosting)) return null;

        return hosting.Refuses?.Invoke(component, [.. Fittings.Where(s => s.Host == host && s.Id != slot).Select(s => Installed.GetValueOrDefault(s.Id)).OfType<ComponentDefinition>()]);
    }

    /// <summary>
    /// Of <paramref name="installed"/> (by slot id), what the vehicle keeps and the slots it then has of its components: each of its
    /// own slots' that the slot takes, then each kept component's own slots' that they take beside those kept before (in its slots'
    /// order). The one rule of what stays installed: what is not kept goes out.
    /// </summary>
    internal (Dictionary<string, ComponentDefinition> Kept, List<SlotDefinition> Fittings) Kept(IReadOnlyDictionary<string, ComponentDefinition> installed)
    {
        var kept = new Dictionary<string, ComponentDefinition>();
        var fittings = new List<SlotDefinition>();
        foreach (var slot in Bare.Slots)
            if (installed.TryGetValue(slot.Id, out var given) && Refusal(slot, given) is null) kept[slot.Id] = given;

        foreach (var slot in Bare.Slots)
        {
            if (!kept.TryGetValue(slot.Id, out var host)) continue;

            var fitted = new List<ComponentDefinition>();
            foreach (var own in host.Slots)
            {
                var place = slot.Fitted(own);
                fittings.Add(place);
                if (!installed.TryGetValue(place.Id, out var given) || given.Slots.Count > 0 || Refusal(place, given) is not null
                    || host.Refuses?.Invoke(given, fitted) is not null)
                    continue;

                kept[place.Id] = given;
                fitted.Add(given);
            }
        }

        return (kept, fittings);
    }

    /// <summary>
    /// The components fitted to the one in <paramref name="host"/> of <paramref name="kept"/>, in its slots' order.
    /// </summary>
    static List<ComponentDefinition> FittedTo(SlotDefinition host, ComponentDefinition hosting, IReadOnlyDictionary<string, ComponentDefinition> kept) =>
        [.. hosting.Slots.Select(s => kept.GetValueOrDefault(SlotDefinition.FittedId(host.Id, s.Id))).OfType<ComponentDefinition>()];

    /// <summary>
    /// The definition with each slot's stock component: a new vehicle's.
    /// </summary>
    public VehicleDefinition Stocked =>
        WithInstalled(Bare.Slots.Where(s => s.Stock is not null).ToDictionary(s => s.Id, s => s.Stock!));

    /// <summary>
    /// This definition with <paramref name="component"/> in <paramref name="slot"/> (null: empty), the other slots kept.
    /// </summary>
    public VehicleDefinition With(string slot, ComponentDefinition? component)
    {
        var installed = new Dictionary<string, ComponentDefinition>(Installed);
        if (component is null) installed.Remove(slot);
        else installed[slot] = component;
        return WithInstalled(installed);
    }

    /// <summary>
    /// The definition as a vehicle has it: made from the mod's (<see cref="Bare"/>) with the component of each slot in
    /// <paramref name="installed"/> (by slot id; a slot not named, or named with what it does not take: empty; what is kept is
    /// <see cref="Kept"/>'s). First what the components are (each tuned by its fittings, <see cref="ComponentDefinition.Tune"/>, and
    /// as its slot has it, <see cref="SlotDefinition.Adapt"/>), the slots in their order: their weights
    /// added to the mass, their <see cref="ComponentDefinition.Watts"/> to the power, the most powerful one's engine sound, their
    /// seats after the vehicle's own, their meshes at the mounts, and the first inventory instead of the vehicle's. Then what
    /// they do, again in the slots' order: each component's <see cref="ComponentDefinition.Apply"/> and its slot's
    /// <see cref="SlotDefinition.Fit"/> and its fittings' <see cref="ComponentDefinition.Apply"/>, or an empty slot's
    /// <see cref="SlotDefinition.Empty"/>. Last the top speed
    /// (<see cref="TopSpeeds.Of"/>).
    /// </summary>
    public VehicleDefinition WithInstalled(IReadOnlyDictionary<string, ComponentDefinition> installed)
    {
        var bare = Bare;
        var d = bare;
        var (kept, fittings) = bare.Kept(installed);
        var made = new Dictionary<string, ComponentDefinition>();
        var missing = new List<SlotDefinition>();
        var drawn = new List<VehiclePart>();
        var debris = new List<VehiclePart>();
        bool grid = false;
        float loudest = -1;
        foreach (var slot in bare.Slots)
        {
            if (!kept.TryGetValue(slot.Id, out var given))
            {
                if (slot.Required) missing.Add(slot);
                continue;
            }

            var tuned = Tuned(slot, given, kept);
            var component = made[slot.Id] = slot.Adapt?.Invoke(tuned) ?? tuned;
            bool heard = component.Sound is not null && component.Watts > loudest;
            if (heard) loudest = component.Watts;
            VehiclePart[] own = component.Mesh is { } mesh ? [slot.Place(new VehiclePart(mesh))] : [];
            VehiclePart[] parts = !slot.Draws ? [] : component.Parts is { } shown ? [.. shown.Select(slot.Place)] : own;
            drawn.AddRange(parts);
            debris.AddRange(slot.Draws ? parts : own);
            d = d with
            {
                Seats = [.. d.Seats, .. component.Seats.Select(seat => slot.Place(Mounted(slot, seat, kept)))],
                Parts = [.. d.Parts, .. parts],
                Inventory = grid ? d.Inventory : component.Inventory ?? bare.Inventory,
                Mass = d.Mass + component.Weight,
                Power = component.Watts > 0 && d.Power.Source == PowerSource.Engine
                    ? d.Power with { Watts = d.Power.Watts + component.Watts, Generates = d.Power.Generates + component.Generates }
                    : d.Power,
                EngineSound = heard ? component.Sound : d.EngineSound,
                Gearing = component.Gearing ?? d.Gearing,
            };
            grid |= component.Inventory is not null;
        }

        foreach (var slot in bare.Slots)
        {
            if (!made.TryGetValue(slot.Id, out var component))
            {
                if (slot.Empty is { } empty) d = empty(d);
                continue;
            }

            if (component.Apply is { } apply) d = apply(d);
            if (slot.Fit is { } fit) d = fit(d, component);
            foreach (var fitting in FittedTo(slot, kept[slot.Id], kept))
                if (fitting.Apply is { } applyFitting) d = applyFitting(d);
        }

        return d with
        {
            TopSpeed = TopSpeeds.Of(d), Installed = kept, Fittings = fittings, Missing = missing, ComponentParts = drawn, Debris = debris, Plain = bare,
        };
    }

    /// <summary>
    /// <paramref name="seat"/> of the component in <paramref name="slot"/> with the turret its mount has (<see cref="TurretSeat.Slot"/>):
    /// the one installed in that slot of the component among <paramref name="kept"/>, or none (an ordinary seat) while it is empty
    /// or holds no turret. A seat without a mount stays as it is.
    /// </summary>
    static SeatDefinition Mounted(SlotDefinition slot, SeatDefinition seat, IReadOnlyDictionary<string, ComponentDefinition> kept)
    {
        if (seat.Turret is not { Slot: { } mount } turret) return seat;

        return seat with
        {
            Turret = kept.GetValueOrDefault(SlotDefinition.FittedId(slot.Id, mount))?.Turret is { } gun
                ? turret with { Building = gun.Building, Draw = gun.Draw }
                : null,
        };
    }

    /// <summary>
    /// <paramref name="given"/> in <paramref name="slot"/> as its fittings among <paramref name="kept"/> make it
    /// (<see cref="ComponentDefinition.Tune"/>; without one, their weights added to its own).
    /// </summary>
    static ComponentDefinition Tuned(SlotDefinition slot, ComponentDefinition given, IReadOnlyDictionary<string, ComponentDefinition> kept)
    {
        if (given.Slots.Count == 0) return given;

        var fitted = FittedTo(slot, given, kept);
        return given.Tune is { } tune ? tune(given, fitted) : given with { Weight = given.Weight + fitted.Sum(f => f.Weight) };
    }

    /// <summary>
    /// The first seat of the component in <paramref name="slot"/> among this definition's seats (the vehicle's own, then each
    /// slot's in the slots' order), and how many it has.
    /// </summary>
    public (int First, int Count) SeatsOf(string slot)
    {
        var bare = Bare;
        int first = bare.Seats.Count;
        foreach (var s in bare.Slots)
        {
            int count = Installed.TryGetValue(s.Id, out var component) ? component.Seats.Count : 0;
            if (s.Id == slot) return (first, count);

            first += count;
        }

        return (first, 0);
    }

    /// <summary>
    /// The definition as the mod gave it, without components (itself when it was not made with any).
    /// </summary>
    public VehicleDefinition Bare => Plain ?? this;

    /// <summary>
    /// The definition this one was made from (null: this one is the mod's).
    /// </summary>
    VehicleDefinition? Plain { get; init; }
    /// <summary>
    /// The ramp at the back (null: none).
    /// </summary>
    public RampDefinition? Ramp { get; init; }
    /// <summary>
    /// The deck characters stand and walk on (null: none; they only ride in seats).
    /// </summary>
    public DeckDefinition? Deck { get; init; }

    /// <summary>
    /// The name of seat <paramref name="seat"/> in the player's language: its own, else "Seat" and its number from 1.
    /// </summary>
    public string SeatName(int seat) =>
        Seats[seat].Name is { Length: > 0 } name ? Text(name) : Texts.Tr("Seat {1}", seat + 1);

    /// <summary>
    /// Whether whoever has <paramref name="seat"/> drives: the driver's seat, and with a driver who walks every other walking seat too
    /// (any of a team leads it where it is told).
    /// </summary>
    public bool Drives(int seat) => seat == DriverSeat || seat >= 0 && seat < Seats.Count && Seats[seat].Walks && Seats[DriverSeat].Walks;

    /// <summary>
    /// The index of the driver's seat (-1: none).
    /// </summary>
    public int DriverSeat
    {
        get
        {
            for (int i = 0; i < Seats.Count; i++)
                if (Seats[i].Driver) return i;

            return -1;
        }
    }

    /// <summary>
    /// The radius of a circle round the body's footprint (what a path must leave free).
    /// </summary>
    public float Radius => MathF.Sqrt(Size.X * Size.X + Size.Z * Size.Z) / 2;

    /// <summary>
    /// How far the body reaches to either side of its middle line (units), what a way must leave free beside it: half its box, or
    /// where another of its boxes ends further out (a sidecar's).
    /// </summary>
    public float HalfWidth
    {
        get
        {
            float most = Size.X / 2;
            foreach (var box in Boxes) most = MathF.Max(most, MathF.Abs(box.Centre.X) + box.Size.X / 2);

            return most;
        }
    }

    /// <summary>
    /// What is wrong with the definition, or null when it can be built. The mod's own (<see cref="Bare"/>) is checked as a new
    /// vehicle has it (<see cref="Stocked"/>) and with every slot empty; one made with components, as it is.
    /// </summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Id)) return "A vehicle needs an id.";
        if (Plain is not null) return FitProblem();
        if (SlotProblem() is { } slotProblem) return slotProblem;
        if (!(Resistance >= 0) || !float.IsFinite(Resistance)) return "The resistance cannot be negative.";
        if (!(LeastClimb is >= 0 and < 90)) return "The least climb must be 0 to 90 degrees.";
        if (Gearing?.Problem() is { } gearing) return gearing;
        if (!(PictureSize >= 0) || !float.IsFinite(PictureSize)) return "The picture's size cannot be negative.";
        if (Slots.Count == 0) return WithInstalled(Installed).FitProblem();
        if (Stocked.FitProblem() is { } stocked) return $"With its stock components: {stocked}";

        return WithInstalled(new Dictionary<string, ComponentDefinition>()).FitProblem() is { } empty ? $"With every slot empty: {empty}" : null;
    }

    /// <summary>
    /// What is wrong with the slots, or null.
    /// </summary>
    string? SlotProblem()
    {
        if (Slots.Any(s => string.IsNullOrWhiteSpace(s.Id)) || Slots.DistinctBy(s => s.Id).Count() != Slots.Count)
            return "Every slot needs an id of its own.";

        return Slots.Select(s => s.Problem()).FirstOrDefault(p => p is not null);
    }

    /// <summary>
    /// What is wrong with the definition as a vehicle would have it (<see cref="WithInstalled"/>), or null: every one can be
    /// built, and one that is operable can be driven.
    /// </summary>
    internal string? FitProblem()
    {
        var bare = Bare;
        if (Medium != bare.Medium) return "A component may not change the medium.";
        if (Seats.Count(s => s.Driver) != 1) return "Exactly one seat must be the driver's.";
        if (Seats.Count != bare.Seats.Count + bare.Slots.Sum(s => Installed.TryGetValue(s.Id, out var c) ? c.Seats.Count : 0))
            return "A component may add only its own seats.";
        if (!(Mass > 0) || !(Size.X > 0 && Size.Y > 0 && Size.Z > 0)) return "The mass and the size must be positive.";
        if (Size != bare.Size) return "A component may not change the body's size.";
        if (MassSize is { } spread && !(spread.X > 0 && spread.Y > 0 && spread.Z > 0)) return "The box the mass is spread over must have a positive size.";
        if (Ramp is { } ramp && !(ramp.Width > 0 && ramp.Length > 0 && ramp.Seconds > 0)) return "A ramp needs a positive width, length and time.";
        if (Ramp is { } r && (!(r.Kneel >= 0) || r.Slides && !(r.Lowered > 0) || r.Gate is { } g && !(g.Height > 0 && g.Thickness > 0 && g.Sink > 0)))
            return "A ramp's kneel cannot be negative, a sliding one needs a positive steepest angle, and a gate a positive height, thickness and sink.";
        if (DeckProblem() is { } deckProblem) return deckProblem;
        if (EquipmentProblem() is { } equipmentProblem) return equipmentProblem;
        if (Boxes.Any(b => !(b.Size.X > 0 && b.Size.Y > 0 && b.Size.Z > 0))) return "Every body box needs a positive size.";
        if (Wheels.Any(w => w.MeshSize is { } m && !(m.X > 0 && m.Y > 0 && float.IsFinite(m.X) && float.IsFinite(m.Y))))
            return "A wheel's mesh size must be positive.";
        if (Wheels.Select(w => w.Track?.Problem()).FirstOrDefault(p => p is not null) is { } trackProblem) return trackProblem;
        if (Wheels.Any(w => w.Track is { } t && t.Wheels.Any(r => r.Rides is { } k && (k < 0 || k >= Wheels.Count)))) return "A track's wheel rides a wheel the vehicle has not.";
        if (Skid is { } skid && !(skid.TurnRate > 0 && skid.Scrub is >= 0 and <= 1)) return "Skid steering needs a positive turn rate and a scrub from 0 to 1.";
        if (!(Health > 0)) return "The health must be positive.";
        if (Lights.Any(l => l.Problem() is not null)) return Lights.Select(l => l.Problem()).First(p => p is not null);
        if (!(Crashes.MinG > 0 && Crashes.RiderFullG > Crashes.RiderMinG && Crashes.BreakSpeed > 0 && Crashes.RiderBlunt >= 0
              && Crashes.VerticalShare >= 0))
            return "A crash definition needs a positive least jolt and break speed, a full rider jolt above the rider's least, "
                + "and no negative damage.";
        if (Operable && (Power.Source == PowerSource.Engine ? !(Power.Watts > 0) : !(Power.Efficiency > 0))) return "The power must be positive.";
        if (!(Power.Generates >= 0) || !(Power.UnitWatts >= 0)) return "A generator's output and its cost cannot be negative.";

        return Medium switch
        {
            VehicleMedium.Water => WaterProblem(),
            VehicleMedium.Air => AirProblem(),
            // Without a required component it may stand on no wheels at all.
            _ => !Operable && Wheels.Count == 0 ? null : GroundProblem(),
        };
    }

    /// <summary>
    /// What is wrong with an air vehicle's flight and landing gear, or null.
    /// </summary>
    string? AirProblem()
    {
        if (Flight is not { } flight) return "An air vehicle needs its flight definition.";
        if (Wheels.Count < 3) return "An air vehicle needs at least three wheels to stand on.";
        if (Wheels.Any(w => !(w.Radius > 0) || !(w.Travel > 0) || !(w.Frequency > 0))) return "A wheel's radius, travel and frequency must be positive.";
        if (Drivetrain is not null) return "An air vehicle has no drivetrain.";
        if (Power.Source != PowerSource.Engine) return "An air vehicle needs an engine.";
        if (!(flight.RotorRadius > 0 && flight.Efficiency is > 0 and <= 1 && flight.CruiseHeight > 0 && flight.Clearance > 0
              && flight.MaxTilt is > 0 and < 1.2f && flight.TurnRate > 0 && flight.MaxClimb > 0 && flight.SinkRate > 0 && flight.TouchRate > 0
              && flight.SpoolSeconds > 0 && flight.SpotSlope > 0))
            return "A flight definition needs a positive rotor radius, efficiency (at most 1), heights, tilt (under 1.2 rad), turn rate, climb, sink and touch rates, spool time and spot slope.";
        if (flight.Gas is { } gas && !(gas.Lift > 0 && gas.Spare > 0 && gas.Radius > 0 && gas.PropellerRadius > 0 && gas.LeakSink > 0 && gas.Keel > 0))
            return "A gas lift needs a positive lift, spare lift, radius, propeller radius, leak sink and keel.";
        if (flight.Rotors.Any(r => string.IsNullOrWhiteSpace(r.Mesh) || !(r.Axis.LengthSquared() > 0) || !(r.Rpm > 0)))
            return "A drawn rotor needs a mesh, an axis and a positive speed.";
        if (flight.Sound is { } sound && !(sound.Blades >= 1 && sound.Rpm > 0 && sound.Reach > 0)) return "A rotor sound needs blades, a speed and a reach.";

        return null;
    }

    /// <summary>
    /// What is wrong with the deck, its pockets and the mount nodes, or null.
    /// </summary>
    string? DeckProblem()
    {
        if (Deck is not { } deck) return Mounts.Count > 0 ? "Mount nodes need a deck." : null;
        if (!(deck.TiltLimit > 0 && deck.KnockOutSeconds >= 0)) return "A deck needs a positive tilt limit.";
        if (deck.Pockets.Any(p => deck.SideOf(p) == 0 || !(p.Max.X > p.Min.X && p.Max.Y > p.Min.Y)))
            return "A deck pocket needs a positive size and must touch the deck's left or right side.";
        if (Mounts.Any(m => !deck.Holds(m.Position))) return "Every mount node must stand on the deck or one of its pockets.";

        return null;
    }

    /// <summary>
    /// What is wrong with the inventory, the sounds, the exhaust and the seats' turrets, or null.
    /// </summary>
    string? EquipmentProblem()
    {
        if (Inventory?.Problem() is { } inventoryProblem) return inventoryProblem;
        if (!(DesignLoad >= 0)) return "The design load cannot be negative.";
        if (EngineSound?.Problem() is { } soundProblem) return soundProblem;
        if (Horn is { } horn && !(horn.Pitch is > 20 and < 4000 && horn.Interval is >= 1 and <= 4 && horn.Harmonics is >= 1 and <= 32 && horn.Reach > 0))
            return "A horn needs a pitch from 20 to 4000 Hz, an interval from 1 to 4, 1 to 32 harmonics and a positive reach.";
        if (Exhausts.Any(p => !(p.Direction.LengthSquared() > 0) || !float.IsFinite(p.Position.LengthSquared())))
            return "An exhaust pipe needs a finite end and a direction.";
        if (Smoke is { } s && !(s.IdleSize > 0 && s.FullSize > 0 && s.Idle is >= 0 and <= 1 && s.Puff >= 0
                && s.Tint.X is >= 0 and <= 4 && s.Tint.Y is >= 0 and <= 4 && s.Tint.Z is >= 0 and <= 4))
            return "An exhaust smoke needs positive sizes, an idle density from 0 to 1, a puff of 0 or more and a tint from 0 to 4.";
        // A component's mount has its turret by now (Mounted), or none: one left without a building is the chassis' own.
        if (Seats.Any(seat => seat.Turret is { } turret && (string.IsNullOrWhiteSpace(turret.Building) || !(turret.Draw >= 0))))
            return "A turret seat needs its turret's building and no negative draw; only a component's seat is a mount.";
        if (Seats.Any(seat => seat.Walks && seat.Turret is not null)) return "A walking seat has no turret.";

        return null;
    }

    /// <summary>
    /// What is wrong with a ground vehicle's wheels, or null.
    /// </summary>
    string? GroundProblem()
    {
        if (Walker is { } walker)
        {
            if (Wheels.Count > 0 || Balance is not null || Skid is not null || Drivetrain is not null) return "A walker has no wheels, balance, skid steering or drivetrain.";
            return walker.Problem();
        }

        if (Balance is null && Wheels.Count < 3) return "A ground vehicle needs at least three wheels.";
        if (Balance is not null && (Wheels.Count < 2 || Skid is not null)) return "A balanced vehicle needs at least two wheels and steers by them.";
        if (Balance?.Problem() is { } balanceProblem) return balanceProblem;
        if (!Wheels.Any(w => w.Driven)) return "No wheel is driven.";
        if (Wheels.Any(w => !(w.Radius > 0) || !(w.Travel > 0) || !(w.Frequency > 0) || !(w.Share > 0))) return "A wheel's radius, travel, frequency and share must be positive.";
        if (Drivetrain is { } drivetrain && (string.IsNullOrWhiteSpace(drivetrain.Mesh) || !(drivetrain.Radius > 0)))
            return "A drivetrain needs a mesh and a positive radius.";

        return null;
    }

    /// <summary>
    /// What is wrong with a water vehicle's hull, or null.
    /// </summary>
    string? WaterProblem()
    {
        if (Wheels.Count > 0) return "A water vehicle has no wheels.";
        if (Drivetrain is not null) return "A water vehicle has no drivetrain.";
        var hull = Hull ?? new WaterHull();
        if (!(hull.Draft > 0 && hull.Draft < Size.Y) || !(hull.Drag > 0) || !(hull.SideDrag >= 1) || !(hull.TurnRate > 0))
            return "The hull's draft must lie within the body's height, and its drag, side drag and turn rate must be positive.";

        return null;
    }
}

/// <summary>
/// How an air vehicle flies. What lifts it is a rotor, unless it has <see cref="Gas"/>. A rotor's lift and climb come from its
/// engine's power (<see cref="VehicleDefinition.Power"/>), the rotor's size and its mass with its load, by the momentum theory of a
/// hovering rotor, and it leans to move; a gas bag's come from its gas, it stays level and its engine only pushes it
/// (<see cref="GasLift"/>). The rest is how its pilot flies it, the same for both.
/// </summary>
public sealed record FlightDefinition
{
    /// <summary>
    /// The air's density (kg/m³), gravity (m/s²) and world units a metre.
    /// </summary>
    const float Air = 1.2f, G = 9.81f, Metre = 10;

    /// <summary>
    /// Gas that lifts it in place of a rotor (null: a rotor): an airship.
    /// </summary>
    public GasLift? Gas { get; init; }
    /// <summary>
    /// The lifting rotor's radius (units): a larger disc lifts more with the same power.
    /// </summary>
    public float RotorRadius { get; init; } = 42;
    /// <summary>
    /// The radius round its <see cref="Hub"/> it keeps clear of everything as it flies, turns and lands (units): its rotor's, or its
    /// gas bag's.
    /// </summary>
    public float Sweep => Gas?.Radius ?? RotorRadius;
    /// <summary>
    /// The share of the engine's power that becomes lift (the rotor's figure of merit, the tail rotor's and the gears' losses taken out).
    /// </summary>
    public float Efficiency { get; init; } = 0.62f;
    /// <summary>
    /// The height it flies at over the ground (units), and the least it keeps over anything standing on the ground (buildings, trees,
    /// rocks, other vehicles).
    /// </summary>
    public float CruiseHeight { get; init; } = 220;
    public float Clearance { get; init; } = 70;
    /// <summary>
    /// The most it leans to speed up, slow down and turn (radians), and the fastest its nose turns (radians per second).
    /// </summary>
    public float MaxTilt { get; init; } = 0.35f;
    public float TurnRate { get; init; } = 1.2f;
    /// <summary>
    /// The fastest it climbs whatever power it has to spare, the fastest it comes down, and how fast it comes down over the last stretch
    /// before its wheels touch (units per second).
    /// </summary>
    public float MaxClimb { get; init; } = 80;
    public float SinkRate { get; init; } = 35;
    /// <summary>
    /// The fastest it comes down onto its landing spot from high up (units per second): it starts down gently, comes to this while
    /// it has far to go, and slows again for the touch.
    /// </summary>
    public float DescentRate { get; init; } = 90;
    /// <summary>
    /// How deep the water may be where it lands (units; 0: dry ground only): one on tall skids stands in a marsh's shallows, where
    /// dry ground is rare. Water does an air vehicle no harm.
    /// </summary>
    public float Wade { get; init; }
    /// <summary>
    /// How far the ground it lands on may differ in height under it, as a share of its footprint's diagonal (its wheels and its
    /// body's corners): less for a long deck that should stand level.
    /// </summary>
    public float SpotSlope { get; init; } = 0.15f;
    public float TouchRate { get; init; } = 6;
    /// <summary>
    /// The seconds its rotor takes to come up to speed before it lifts off, and to run down.
    /// </summary>
    public float SpoolSeconds { get; init; } = 3;
    /// <summary>
    /// How far it wanders round its line and its height so it does not hang still (units; 0: none): slow waves of its own.
    /// </summary>
    public float Wander { get; init; } = 5;
    /// <summary>
    /// How hard the air knocks it about (units per second squared at its design mass; 0: still air): gusts that push it off its line
    /// and tip it, which its pilot only corrects after they are felt. A machine laden near what it can lift has less to answer with.
    /// </summary>
    public float Gusts { get; init; } = 14;
    /// <summary>
    /// How steadily it flies, 0 to 1: 0 is a machine cobbled together, thrown about by the air and
    /// swaying as its pilot corrects; toward 1 the gusts and its wandering go (by this share) and its attitude follows what the
    /// pilot asks more tightly (up to four times as fast), so it holds its place and its line. A mod sets it for the machine.
    /// </summary>
    public float Steadiness { get; init; }
    /// <summary>
    /// The rotors drawn turning (none: nothing turns).
    /// </summary>
    public IReadOnlyList<RotorDefinition> Rotors { get; init; } = [];
    /// <summary>
    /// The lifting rotor's hub in the vehicle's space: where the lift acts and the height its blades sweep at. A gas bag's: the
    /// middle of its underside (what stands lower may stand under it where it lands).
    /// </summary>
    public Vector3 Hub { get; init; } = new(0, 10, 0);
    /// <summary>
    /// How its blades sound (null: silent).
    /// </summary>
    public RotorSoundDefinition? Sound { get; init; }

    /// <summary>
    /// The most the rotor lifts on <paramref name="watts"/> of engine power, as a force in world units (kg units/s²): a hovering
    /// rotor's, the cube root of twice the air's density times its disc's area times the square of the power it turns into lift.
    /// </summary>
    public float Thrust(float watts)
    {
        float radius = RotorRadius / Metre, area = MathF.PI * radius * radius, power = Efficiency * watts;
        return MathF.Cbrt(2 * Air * area * power * power) * Metre;
    }

    /// <summary>
    /// The engine power (watts) it takes to hover with <paramref name="mass"/> kilograms.
    /// </summary>
    public float HoverPower(float mass)
    {
        float radius = RotorRadius / Metre, area = MathF.PI * radius * radius, weight = mass * G;
        return weight * MathF.Sqrt(weight / (2 * Air * area)) / Efficiency;
    }

    /// <summary>
    /// The least lift over its weight and the least climb (units per second) it takes off with, and the share of its fastest climb
    /// that is climb enough for one whose fastest is slow.
    /// </summary>
    const float LiftMargin = 1.04f, LeastClimb = 4, LeastClimbShare = 0.25f;

    /// <summary>
    /// The least climb it takes off with and counts on (units per second).
    /// </summary>
    public float LeastClimbRate => MathF.Min(LeastClimb, LeastClimbShare * MaxClimb);

    /// <summary>
    /// Whether it leaves the ground with <paramref name="mass"/> kilograms on <paramref name="watts"/>: lift to spare over the
    /// weight and the least climb. The one rule for the pilot (with the mass it has) and for the top speed (with the mass it is
    /// fitted for), so one that takes off always makes way.
    /// </summary>
    public bool TakesOff(float watts, float mass) => Lifts(watts) >= mass * G * Metre * LiftMargin && Climb(watts, mass) >= LeastClimbRate;

    /// <summary>
    /// How fast it climbs with <paramref name="mass"/> kilograms on <paramref name="watts"/> (units per second): the power left over
    /// from hovering lifts its weight, no faster than <see cref="MaxClimb"/>; 0 or less when it cannot hover. With gas: by the lift
    /// it has to spare (<see cref="GasLift.Spare"/>).
    /// </summary>
    public float Climb(float watts, float mass) => Gas is { } gas
        ? MaxClimb * MathF.Min(1, (gas.Lift - mass) / gas.Spare)
        : MathF.Min(MaxClimb, Efficiency * (watts - HoverPower(mass)) / (mass * G) * Metre);

    /// <summary>
    /// The most that lifts it on <paramref name="watts"/> of engine power, as a force in world units (kg units/s²): its rotor's
    /// <see cref="Thrust"/>, or what its gas carries whatever the power.
    /// </summary>
    public float Lifts(float watts) => Gas is { } gas ? gas.Lift * G * Metre : Thrust(watts);

    /// <summary>
    /// The most an airship's propeller pushes it at <paramref name="speed"/> (units per second) on <paramref name="watts"/>, as a
    /// force in world units: a standing propeller's (as <see cref="Thrust"/>, of its own disc), and no more than its power gives at
    /// that speed. 0 without gas.
    /// </summary>
    public float Push(float watts, float speed)
    {
        if (Gas is not { } gas) return 0;

        float radius = gas.PropellerRadius / Metre, power = Efficiency * watts;
        float standing = MathF.Cbrt(2 * Air * MathF.PI * radius * radius * power * power) * Metre;
        return speed > 0 ? MathF.Min(standing, power * Metre * Metre / speed) : standing;
    }
}

/// <summary>
/// Gas that lifts an air vehicle in place of a rotor: an airship. It carries <see cref="Lift"/> whatever its engine does, stays
/// level, is pushed along its nose by a propeller (forward and back) and turned by another, and makes no way sideways: its nose
/// leads wherever it goes. With nobody at its controls it hangs where it is; broken, its gas leaks and it sinks; only a destroyed
/// one falls.
/// </summary>
/// <param name="Lift">What the gas carries at most (kg): the vehicle with everything aboard.</param>
public sealed record GasLift(float Lift)
{
    /// <summary>
    /// The lift left over its mass (kg) with which it climbs at <see cref="FlightDefinition.MaxClimb"/>; with less, slower in proportion.
    /// </summary>
    public float Spare { get; init; } = 1000;
    /// <summary>
    /// Half the gas bag's length (units): the circle it sweeps as it turns (<see cref="FlightDefinition.Sweep"/>).
    /// </summary>
    public float Radius { get; init; } = 150;
    /// <summary>
    /// The radius of the propeller that pushes it (units): a larger one pushes harder from rest with the same power.
    /// </summary>
    public float PropellerRadius { get; init; } = 12;
    /// <summary>
    /// How fast a broken one comes down as its gas leaks (units per second), all the way to the ground.
    /// </summary>
    public float LeakSink { get; init; } = 40;
    /// <summary>
    /// How fast the air takes its drift across its length (per second): its long side holds it as a keel does a hull, so it goes
    /// where its nose points and slips out only a little in a turn.
    /// </summary>
    public float Keel { get; init; } = 1;
}

/// <summary>
/// What turns a drawn rotor (<see cref="RotorDefinition.Drive"/>).
/// </summary>
public enum RotorDrive : byte
{
    /// <summary>
    /// The lifting rotor's speed: turning whenever the machine runs.
    /// </summary>
    Lift,

    /// <summary>
    /// An airship's push along its nose: turning only while it pushes, the other way round to push back.
    /// </summary>
    Thrust,

    /// <summary>
    /// An airship's turn about its height: turning only while it turns its nose, one way or the other.
    /// </summary>
    Turn,
}

/// <summary>
/// A rotor drawn turning with an air vehicle: its mesh, its hub's place in the vehicle's space and the
/// axis it turns about, at <see cref="Rpm"/> when up to speed.
/// </summary>
/// <param name="Mesh">The rotor's mesh, its origin at the hub's middle.</param>
/// <param name="Position">Where its hub sits in the vehicle's space.</param>
/// <param name="Axis">The axis it turns about, in the vehicle's space (not normalised).</param>
public sealed record RotorDefinition(string Mesh, Vector3 Position, Vector3 Axis)
{
    /// <summary>
    /// Its turns a minute when up to speed.
    /// </summary>
    public float Rpm { get; init; } = 260;
    /// <summary>
    /// How many blades it has, evenly round its hub (the drawing keeps a fast one's steps between frames under what would show it
    /// standing or turning backwards).
    /// </summary>
    public int Blades { get; init; } = 3;
    /// <summary>
    /// What turns it.
    /// </summary>
    public RotorDrive Drive { get; init; }
}

/// <summary>
/// How an air vehicle's rotor sounds: its blades' beat on top of the engine sound.
/// </summary>
public sealed record RotorSoundDefinition
{
    /// <summary>
    /// The blades of the rotor heard and its turns a minute when up to speed (the beat is their product).
    /// </summary>
    public int Blades { get; init; } = 3;
    public float Rpm { get; init; } = 260;
    /// <summary>
    /// Its loudness (dB on top of the mix) and how far it is heard (units, as an engine sound's).
    /// </summary>
    public float VolumeDb { get; init; }
    public float Reach { get; init; } = 2500;
    /// <summary>
    /// What its beat is made of (null: the default, a light machine's).
    /// </summary>
    public Audio.RotorTone? Tone { get; init; }
    /// <summary>
    /// The mod's own sound instead of the synthesizer's (null: the synthesizer), made for the sample rate it is given.
    /// </summary>
    public Func<int, Audio.IRotorVoice>? Voice { get; init; }
}

/// <summary>
/// A water vehicle's class: what it is in a convoy, whatever its size. A carrier is one the convoy is
/// there to bring across (a ferry, a landing craft).
/// </summary>
public enum HullClass
{
    Small,
    Medium,
    Large,
    Carrier,
}
