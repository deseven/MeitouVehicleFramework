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
    /// <summary>
    /// The deck level the part belongs to (<see cref="DeckLevel.Number"/>; 0 the main deck; null: none, always drawn). While the character the
    /// player looks at stands on a lower level of the vehicle's deck, the parts of the levels above it are not drawn (a cutaway, as the game's
    /// buildings hide their upper floors): tag a level's floor, walls and ceiling with the level they stand on.
    /// </summary>
    public int? Level { get; init; }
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
    /// <summary>
    /// The side a character gets in and out on (-1 left, 1 right).
    /// </summary>
    public int Side { get; init; } = -1;
    /// <summary>
    /// Where its rider gets out, in the vehicle's space (its feet; a deck beside a cabin), or null for beside the body on <see cref="Side"/>.
    /// </summary>
    public Vector3? Exit { get; init; }
    /// <summary>
    /// The turret its rider mans (null: an ordinary seat).
    /// </summary>
    public TurretSeat? Turret { get; init; }
    /// <summary>
    /// Whether its rider walks along on the ground at the seat's point instead of sitting: one who pushes a hand
    /// cart by its bar. It plays the game's gait for the vehicle's speed (no <see cref="Clip"/>), stands upright and is not the vehicle's load.
    /// </summary>
    public bool Walks { get; init; }
}

/// <summary>
/// A turret a seat's rider mans: the BUILDING record whose <c>gun turret</c> it is (a turret that needs no power:
/// the vehicle has none), drawn and aimed from <paramref name="Position"/> of the vehicle's space facing <paramref name="Yaw"/> (radians from its
/// forward toward +x). Not a building: no job takes it, only its seat's rider.
/// </summary>
/// <param name="Building">The turret's BUILDING record id (its gun and its parts' meshes).</param>
/// <param name="Position">Where the turret stands, in the vehicle's space.</param>
/// <param name="Yaw">The way it faces at rest.</param>
public sealed record TurretSeat(string Building, Vector3 Position, float Yaw)
{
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
}

/// <summary>
/// A vehicle's own item storage: a grid of <paramref name="Width"/> by <paramref name="Height"/> cells; without
/// <see cref="Stacks"/> every item takes a cell of its own.
/// </summary>
/// <param name="Width">The grid's width (cells).</param>
/// <param name="Height">The grid's height (cells).</param>
public sealed record InventoryDefinition(int Width, int Height)
{
    /// <summary>
    /// Whether items stack in it as in a storage box (false: one item a cell).
    /// </summary>
    public bool Stacks { get; init; } = true;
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
/// An attachment a vehicle may take at an attachment point: its name, its meshes, its mass, the seats it adds after
/// the vehicle's own, and the inventory it gives the vehicle instead of the vehicle's own (null: the vehicle's).
/// </summary>
/// <param name="Id">Its id among the vehicle's attachments.</param>
public sealed record AttachmentDefinition(string Id)
{
    /// <summary>
    /// The name the interface shows (the mod's own text, not translated).
    /// </summary>
    public string Name { get; init; } = "";
    /// <summary>
    /// Its mass in kilograms, added to the vehicle's while it is fitted.
    /// </summary>
    public float Mass { get; init; }
    /// <summary>
    /// Its meshes, drawn with the body.
    /// </summary>
    public IReadOnlyList<VehiclePart> Parts { get; init; } = [];
    /// <summary>
    /// The seats it adds, after the vehicle's own.
    /// </summary>
    public IReadOnlyList<SeatDefinition> Seats { get; init; } = [];
    /// <summary>
    /// The inventory it gives the vehicle (null: the vehicle's own).
    /// </summary>
    public InventoryDefinition? Inventory { get; init; }
    /// <summary>
    /// What else it changes of the vehicle while it is fitted (null: nothing): given the definition with its seats, meshes, mass and
    /// inventory added, before the options' choices. A sidecar adds its wheel and its box, moves the centre of mass and takes the
    /// <see cref="VehicleDefinition.Balance"/> away. It leaves the seats, the attachments and the options as they are.
    /// </summary>
    public Func<VehicleDefinition, VehicleDefinition>? Apply { get; init; }
}

/// <summary>
/// One of a vehicle's attachment points: a place that takes one of its attachments at a time, or none.
/// </summary>
/// <param name="Id">Its id among the vehicle's points (a save names it).</param>
public sealed record AttachmentPoint(string Id)
{
    /// <summary>
    /// The name the interface shows (the mod's own text, not translated; empty: "Attachment").
    /// </summary>
    public string Name { get; init; } = "";
    /// <summary>
    /// The attachments it may take.
    /// </summary>
    public IReadOnlyList<AttachmentDefinition> Attachments { get; init; } = [];
    /// <summary>
    /// Whether it is never empty: it has its first attachment wherever none is named (a new vehicle, an old save, a fit of none), and the
    /// interface offers no None for it.
    /// </summary>
    public bool Required { get; init; }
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
/// A part of a vehicle the player picks one of in its Vehicle info window: the mod decides what the slots are (an engine, its
/// suspension, its tyres) and what each choice does. A new vehicle gets each slot's first choice.
/// </summary>
/// <param name="Id">The slot's id (saved with the vehicle).</param>
public sealed record OptionSlot(string Id)
{
    /// <summary>
    /// The name the info window shows (the mod's own text, not translated).
    /// </summary>
    public string Name { get; init; } = "";
    /// <summary>
    /// The choices, the first a new vehicle's.
    /// </summary>
    public IReadOnlyList<VehicleOption> Choices { get; init; } = [];
}

/// <summary>
/// One choice of an <see cref="OptionSlot"/>: what it does to the vehicle's definition, applied after its attachment, the slots in their order (the
/// mass, power, top speed, engine sound, wheels, ground response and so on, as the mod sees fit: the wheels' size and place too, and what a seat
/// is like, a held one for an open one; it must keep the seats' and the wheels' count and the size).
/// </summary>
/// <param name="Id">The choice's id (saved with the vehicle).</param>
public sealed record VehicleOption(string Id)
{
    /// <summary>
    /// The name the info window shows (the mod's own text, not translated).
    /// </summary>
    public string Name { get; init; } = "";
    /// <summary>
    /// The definition with this choice made (null: as it is).
    /// </summary>
    public Func<VehicleDefinition, VehicleDefinition>? Apply { get; init; }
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

        return HoldsFlat(0, new Vector2(local.X, local.Z));
    }

    /// <summary>
    /// Whether <paramref name="pocket"/> touches the rectangle's side: -1 its left, 1 its right, 0 neither.
    /// </summary>
    public int SideOf(DeckArea pocket) =>
        MathF.Abs(pocket.Max.X - Min.X) < 0.5f ? -1 : MathF.Abs(pocket.Min.X - Max.X) < 0.5f ? 1 : 0;

    /// <summary>
    /// The clear height kept over every level of a deck of several levels (units): the navmesh's agent height (18), and one more for the rounding of
    /// its height cells.
    /// </summary>
    public const float Headroom = 19;
    /// <summary>
    /// The width of one of the navmesh's cells across its diagonal (units: its 2-unit cell turned any way with the vehicle). The navmesh takes a
    /// cell's surface at its highest point, so over a slope a cell stands as high as the slope rises across it: stairs keep that much more
    /// headroom than <see cref="Headroom"/> (<see cref="StairsShape.SlopeHeadroom"/>), or the slope under a stairwell's edge comes out too low to
    /// walk and the stairs lose their foot.
    /// </summary>
    public const float NavCellDiagonal = 2.83f;
    /// <summary>
    /// The thickness of a level's floor and of stairs (units): their slabs in the navmesh.
    /// </summary>
    public const float FloorThickness = 2;
    /// <summary>
    /// The least height between two levels (units): the headroom over the lower one under the upper one's floor.
    /// </summary>
    public const float LevelGap = Headroom + FloorThickness;
    /// <summary>
    /// The greatest level number either way from the main deck's 0.
    /// </summary>
    public const int MaxLevel = 31;
    /// <summary>
    /// The steepest stairs may rise, per unit of their run: 1, 45 degrees, as the stairs of the game's buildings (the navmesh walks building
    /// slopes up to 60).
    /// </summary>
    public const float MaxStairsRise = 1;
    /// <summary>
    /// The narrowest stairs (units: the navmesh's least passage).
    /// </summary>
    public const float MinStairsWidth = 9;
    /// <summary>
    /// How deep the clear landing before each end of stairs is on its level (units: twice a person's footprint radius).
    /// </summary>
    public const float StairsLanding = 8;
    /// <summary>
    /// The thickness of the rails along stairs and of the fences round a level and round a stairwell (units).
    /// </summary>
    public const float RailThickness = 1.5f;

    /// <summary>
    /// More levels besides this one, the main deck (level 0): holds below it, decks above it (empty: the main deck alone). Each is closed or
    /// open with the main deck, carries those on it as the main deck does, and is reached only by <see cref="Stairs"/>; everyone comes aboard
    /// on the main deck (by its ramp), and the vehicle's mounts and cargo stand on the main deck only. While the deck is open every level is in
    /// the navmesh, a floor slab each, fenced round, with a stairwell over each stairs.
    /// </summary>
    public IReadOnlyList<DeckLevel> Levels { get; init; } = [];
    /// <summary>
    /// The stairs joining the levels: a character sent to another level walks to the nearest way there over them.
    /// </summary>
    public IReadOnlyList<DeckStairs> Stairs { get; init; } = [];

    /// <summary>
    /// The height of level <paramref name="level"/> (0: this deck's), or null when there is no such level.
    /// </summary>
    public float? HeightOf(int level) => level == 0 ? Height : Find(level)?.Height;

    /// <summary>
    /// Whether the point (x, z) lies over level <paramref name="level"/>: this deck's rectangle or a pocket for 0, else one of its areas.
    /// </summary>
    public bool HoldsFlat(int level, Vector2 flat) =>
        level == 0 ? DeckArea.Holds(Min, Max, flat) || DeckArea.AnyHolds(Pockets, flat) : Find(level)?.Holds(flat) == true;

    /// <summary>
    /// Whether the point (x, z) lies over any level.
    /// </summary>
    public bool HoldsAnyFlat(Vector2 flat) => HoldsFlat(0, flat) || Levels.Any(l => l.Holds(flat));

    /// <summary>
    /// The level the point <paramref name="local"/> of the vehicle's space stands on, over its areas and within <paramref name="reach"/> of its
    /// height (the main deck first), or null.
    /// </summary>
    public int? LevelAt(Vector3 local, float reach = 6)
    {
        if (Holds(local, reach)) return 0;

        var flat = new Vector2(local.X, local.Z);
        for (int i = 0; i < Levels.Count; i++)
        {
            var l = Levels[i];
            if (MathF.Abs(local.Y - l.Height) <= reach && l.Holds(flat)) return l.Number;
        }

        return null;
    }

    /// <summary>
    /// The level nearest in height to <paramref name="local"/> among those it lies over within <paramref name="reach"/> of their heights, or null.
    /// </summary>
    public int? NearestLevel(Vector3 local, float reach)
    {
        var flat = new Vector2(local.X, local.Z);
        int? best = Holds(local, reach) ? 0 : null;
        float nearest = best is null ? float.MaxValue : MathF.Abs(local.Y - Height);
        foreach (var l in Levels)
        {
            float off = MathF.Abs(local.Y - l.Height);
            if (off <= reach && off < nearest && l.Holds(flat)) (best, nearest) = (l.Number, off);
        }

        return best;
    }

    /// <summary>
    /// The areas of level <paramref name="level"/>: this deck's rectangle and its pockets for 0, else the level's own (empty: no such level).
    /// </summary>
    internal IReadOnlyList<DeckArea> AreasOf(int level) => level == 0 ? [new DeckArea(Min, Max), .. Pockets] : Find(level)?.Areas ?? [];

    /// <summary>
    /// The ends of stairs <paramref name="stairs"/> in the vehicle's space: where it starts on its lower level and on its upper one.
    /// </summary>
    public (Vector3 Bottom, Vector3 Top) Ends(DeckStairs stairs) =>
        (new Vector3(stairs.Bottom.X, HeightOf(stairs.Lower) ?? Height, stairs.Bottom.Y), new Vector3(stairs.Top.X, HeightOf(stairs.Upper) ?? Height, stairs.Top.Y));

    /// <summary>
    /// The stairs (their index) the point <paramref name="local"/> stands on: within their width and run, and within <paramref name="reach"/> of
    /// their slope's height there; with the share of their run from the bottom. Null for none.
    /// </summary>
    public (int Stairs, float Along)? StairsAt(Vector3 local, float reach)
    {
        for (int s = 0; s < Stairs.Count; s++)
        {
            if (StairsShape.Of(this, Stairs[s]) is not { } shape) continue;

            var (along, side) = shape.Measure(new Vector2(local.X, local.Z));
            if (along < 0 || along > shape.Run || MathF.Abs(side) > shape.Half) continue;
            if (MathF.Abs(local.Y - shape.SurfaceAt(along)) <= reach) return (s, along / shape.Run);
        }

        return null;
    }

    /// <summary>
    /// The first stairs (their index) on the fewest-stairs way from level <paramref name="from"/> to level <paramref name="to"/>, the stairs taken
    /// in their order; null when they are the same level or no way joins them. Allocates nothing (a passenger asks every tick).
    /// </summary>
    public int? NextStairs(int from, int to)
    {
        const int Span = 2 * MaxLevel + 1, Unreached = int.MinValue;
        if (from == to || Math.Abs(from) > MaxLevel || Math.Abs(to) > MaxLevel) return null;

        // Breadth first over the levels: each level reached keeps the stairs its way began with (-1 for the level it starts from).
        Span<int> first = stackalloc int[Span];
        Span<int> queue = stackalloc int[Span];
        first.Fill(Unreached);
        first[from + MaxLevel] = -1;
        int head = 0, tail = 0;
        queue[tail++] = from;
        while (head < tail)
        {
            int level = queue[head++];
            for (int s = 0; s < Stairs.Count; s++)
            {
                var stairs = Stairs[s];
                int other = stairs.Lower == level ? stairs.Upper : stairs.Upper == level ? stairs.Lower : Unreached;
                if (other == Unreached || Math.Abs(other) > MaxLevel || first[other + MaxLevel] != Unreached) continue;

                int began = first[level + MaxLevel] < 0 ? s : first[level + MaxLevel];
                first[other + MaxLevel] = began;
                if (other == to) return began;

                queue[tail++] = other;
            }
        }

        return null;
    }

    DeckLevel? Find(int level)
    {
        for (int i = 0; i < Levels.Count; i++)
            if (Levels[i].Number == level) return Levels[i];

        return null;
    }

    /// <summary>
    /// What is wrong with the levels and the stairs, or null.
    /// </summary>
    internal string? LevelProblem()
    {
        if (Levels.Count == 0 && Stairs.Count == 0) return null;
        if (Levels.Any(l => l.Number == 0 || Math.Abs(l.Number) > MaxLevel) || Levels.DistinctBy(l => l.Number).Count() != Levels.Count)
            return $"Every deck level needs a number of its own from -{MaxLevel} to {MaxLevel} other than 0 (the main deck).";
        if (Levels.Any(l => !float.IsFinite(l.Height) || l.Areas.Count == 0 || l.Areas.Any(a => !(a.Max.X > a.Min.X && a.Max.Y > a.Min.Y))))
            return "Every deck level needs a height and one or more areas of positive size.";
        if (Levels.Any(l => !DeckArea.Joined(l.Areas))) return "A deck level's areas must touch or overlap to make one floor.";

        var ordered = Levels.Select(l => (l.Number, l.Height)).Append((Number: 0, Height)).OrderBy(l => l.Number).ToList();
        for (int i = 1; i < ordered.Count; i++)
            if (!(ordered[i].Height - ordered[i - 1].Height >= LevelGap))
                return $"Deck levels must rise with their numbers, each at least {LevelGap} units above the one numbered below it (headroom and floor).";

        foreach (var s in Stairs)
            if (StairsProblem(s) is { } problem) return problem;
        if (StairwellProblem() is { } stairwell) return stairwell;
        if (Levels.Any(l => NextStairs(0, l.Number) is null)) return "Every deck level needs stairs leading to it from the main deck.";

        return null;
    }

    /// <summary>
    /// What is wrong with stairs <paramref name="s"/> alone, or null.
    /// </summary>
    string? StairsProblem(DeckStairs s)
    {
        if (HeightOf(s.Lower) is null || HeightOf(s.Upper) is null || s.Lower >= s.Upper) return "Stairs must join two of the deck's levels, the lower one first.";
        if (Levels.Any(l => l.Number > s.Lower && l.Number < s.Upper)) return "Stairs must join two levels with no level between them.";
        if (!HoldsFlat(s.Lower, s.Bottom) || !HoldsFlat(s.Upper, s.Top)) return "Each end of a stairs must stand on its level.";
        if (StairsShape.Of(this, s) is not { } shape) return "Stairs must run straight along the vehicle or across it, their ends apart (no ladders).";
        if (!(s.Width >= MinStairsWidth && float.IsFinite(s.Width))) return $"Stairs must be at least {MinStairsWidth} units wide.";
        if (!(shape.Rise <= shape.Run * MaxStairsRise)) return $"Stairs may rise at most {MaxStairsRise} unit for each unit they run (45 degrees).";
        if (!shape.Footprint.CoveredBy(AreasOf(s.Lower))) return "Stairs and their rails must stand on their lower level.";
        if (!shape.LowerLanding.CoveredBy(AreasOf(s.Lower)) || !shape.UpperLanding.CoveredBy(AreasOf(s.Upper)))
            return $"Each end of a stairs needs a landing {StairsLanding} units deep on its level.";

        return null;
    }

    /// <summary>
    /// What is wrong with the stairwells and the room under the stairs together, or null: on each level, none may overlap another or a landing, and
    /// the level must stay one floor round them.
    /// </summary>
    string? StairwellProblem()
    {
        foreach (int level in Levels.Select(l => l.Number).Append(0))
        {
            var cuts = DeckCut.On(this, level);
            for (int i = 0; i < cuts.Count; i++)
                for (int j = i + 1; j < cuts.Count; j++)
                    if (cuts[i].Box.Overlaps(cuts[j].Box)) return "Stairs must not overlap other stairs or their stairwells.";

            foreach (var landing in DeckCut.Landings(this, level))
                if (cuts.Any(c => c.Box.Overlaps(landing))) return "Stairs must not overlap the landing of other stairs.";

            // For a walker of the ordinary width, as the walk aboard has it: a strip narrower than that past a stairwell parts the level.
            if (!DeckWalkMap.Of(this, level, [], Combat.CombatSteering.Radius(null)).Joined()) return "A level must stay one floor around its stairwells.";
        }

        return null;
    }
}

/// <summary>
/// A level of a vehicle's deck besides its main one (<see cref="DeckDefinition.Levels"/>): a hold under the main deck, a deck over a cabin.
/// Characters walk on its areas (fenced round, kept clear of the body boxes standing on it, as on the main deck).
/// </summary>
/// <param name="Number">Its number: negative below the main deck (0), positive above it; higher numbers stand higher. Parts name it
/// (<see cref="VehiclePart.Level"/>).</param>
/// <param name="Height">Its height in the vehicle's space (where feet go).</param>
public sealed record DeckLevel(int Number, float Height)
{
    /// <summary>
    /// Its floor: rectangles of x and z that touch or overlap one another.
    /// </summary>
    public IReadOnlyList<DeckArea> Areas { get; init; } = [];

    /// <summary>
    /// Whether the point (x, z) lies over one of its areas.
    /// </summary>
    public bool Holds(Vector2 flat) => DeckArea.AnyHolds(Areas, flat);
}

/// <summary>
/// Stairs between two levels of a vehicle's deck next to each other (<see cref="DeckDefinition.Stairs"/>), as the game's buildings have (there
/// are no ladders): a straight slope along the vehicle or across it, from the middle of its foot at <paramref name="Bottom"/> on level
/// <paramref name="Lower"/> to the middle of its head at <paramref name="Top"/> on level <paramref name="Upper"/>, rising at most
/// <see cref="DeckDefinition.MaxStairsRise"/> per unit of its run. Characters walk it at their own speed, as on the game's stairs. It has a rail
/// either side, the upper level a fenced stairwell over it, and each end a clear landing (<see cref="DeckDefinition.StairsLanding"/>).
/// </summary>
/// <param name="Lower">The lower level's number (0: the main deck).</param>
/// <param name="Bottom">The middle of its foot on the lower level (x, z of the vehicle's space).</param>
/// <param name="Upper">The upper level's number.</param>
/// <param name="Top">The middle of its head on the upper level (x, z): the same x as <paramref name="Bottom"/> or the same z.</param>
public sealed record DeckStairs(int Lower, Vector2 Bottom, int Upper, Vector2 Top)
{
    /// <summary>
    /// Its width (units), rails not counted: at least <see cref="DeckDefinition.MinStairsWidth"/>.
    /// </summary>
    public float Width { get; init; } = 10;
}

/// <summary>
/// A rectangle of a vehicle's space in x and z (<see cref="DeckDefinition.Pockets"/>, <see cref="DeckLevel.Areas"/>).
/// </summary>
/// <param name="Min">Its least x and z (units).</param>
/// <param name="Max">Its greatest x and z (units).</param>
public sealed record DeckArea(Vector2 Min, Vector2 Max)
{
    /// <summary>
    /// How far apart two areas may be and still touch (units).
    /// </summary>
    internal const float Touch = 0.5f;

    /// <summary>
    /// Whether the point (x, z) lies in it.
    /// </summary>
    public bool Holds(Vector2 at) => Holds(Min, Max, at);

    /// <summary>
    /// Whether the point (x, z) lies in the rectangle from <paramref name="min"/> to <paramref name="max"/>.
    /// </summary>
    internal static bool Holds(Vector2 min, Vector2 max, Vector2 at) => at.X >= min.X && at.X <= max.X && at.Y >= min.Y && at.Y <= max.Y;

    /// <summary>
    /// Whether the point (x, z) lies in one of <paramref name="areas"/>. Allocates nothing (asked per lying item per tick).
    /// </summary>
    internal static bool AnyHolds(IReadOnlyList<DeckArea> areas, Vector2 at)
    {
        for (int i = 0; i < areas.Count; i++)
            if (areas[i].Holds(at)) return true;

        return false;
    }

    /// <summary>
    /// Whether it and <paramref name="other"/> touch or overlap.
    /// </summary>
    public bool Meets(DeckArea other) =>
        Min.X <= other.Max.X + Touch && other.Min.X <= Max.X + Touch && Min.Y <= other.Max.Y + Touch && other.Min.Y <= Max.Y + Touch;

    /// <summary>
    /// Whether <paramref name="areas"/> make one piece, each joined to the first through areas that meet.
    /// </summary>
    internal static bool Joined(IReadOnlyList<DeckArea> areas)
    {
        if (areas.Count == 0) return true;

        var reached = new HashSet<int> { 0 };
        var queue = new Queue<int>([0]);
        while (queue.TryDequeue(out int a))
            for (int b = 0; b < areas.Count; b++)
                if (!reached.Contains(b) && areas[a].Meets(areas[b]) && reached.Add(b)) queue.Enqueue(b);

        return reached.Count == areas.Count;
    }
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
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() =>
        !(Direction.LengthSquared() > 0) ? "A light needs a direction."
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
    /// The empty vehicle's mass in kilograms (its parts and attachment included); its riders, deck passengers and inventory are its load on top.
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
    /// The drive power.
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
    /// The fastest the driver goes (units per second; 10 units a metre).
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
    /// The mod's translations of this vehicle's texts (null: shown as written): its name and its seats', attachments', points',
    /// slots' and options' names are written in English and looked up here, as the mod's <c>ModContext.Tr</c> does from its catalogs.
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
    /// The attachments its one attachment point may take (none: it has no such point). A vehicle with several
    /// points names them in <see cref="Points"/> instead.
    /// </summary>
    public IReadOnlyList<AttachmentDefinition> Attachments { get; init; } = [];
    /// <summary>
    /// The most attachment points a definition may have (the info window's lines).
    /// </summary>
    public const int MaxPoints = 3;
    /// <summary>
    /// Its attachment points when it has more than one, each taking one of its own attachments (instead of
    /// <see cref="Attachments"/>, at most <see cref="MaxPoints"/>).
    /// </summary>
    public IReadOnlyList<AttachmentPoint> Points { get; init; } = [];
    /// <summary>
    /// Every attachment point: <see cref="Points"/>, or the one of <see cref="Attachments"/> (its id empty), or none.
    /// </summary>
    public IReadOnlyList<AttachmentPoint> AttachmentPoints =>
        Points.Count > 0 ? Points : Attachments.Count > 0 ? [new AttachmentPoint("") { Attachments = Attachments }] : [];
    /// <summary>
    /// The attachment at each point this definition was made with, by point id (<see cref="WithFitted"/>; empty: none, the definition as the
    /// mod gave it).
    /// </summary>
    public IReadOnlyDictionary<string, AttachmentDefinition> Fitted { get; init; } = new Dictionary<string, AttachmentDefinition>();
    /// <summary>
    /// The attachment at its first point (null: none).
    /// </summary>
    public AttachmentDefinition? Attached => Bare.AttachmentPoints is [var first, ..] ? Fitted.GetValueOrDefault(first.Id) : null;

    /// <summary>
    /// The most option slots a definition may have (the info window's lines).
    /// </summary>
    public const int MaxOptionSlots = 6;
    /// <summary>
    /// The parts the player picks in the info window (none: no choices).
    /// </summary>
    public IReadOnlyList<OptionSlot> Options { get; init; } = [];
    /// <summary>
    /// The choice made in each slot, by slot id (<see cref="With(AttachmentDefinition?, IReadOnlyDictionary{string, string})"/>; empty: the
    /// definition as the mod gave it).
    /// </summary>
    public IReadOnlyDictionary<string, string> Chosen { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// This definition with <paramref name="attachment"/> at its first point (null: none), its other points and its choices kept.
    /// </summary>
    public VehicleDefinition With(AttachmentDefinition? attachment) =>
        WithAttachment(Bare.AttachmentPoints is [var first, ..] ? first.Id : "", attachment);

    /// <summary>
    /// This definition with <paramref name="attachment"/> (one of the point's; null: none) at the point <paramref name="point"/>, its other
    /// points and its choices kept.
    /// </summary>
    public VehicleDefinition WithAttachment(string point, AttachmentDefinition? attachment)
    {
        var fitted = new Dictionary<string, AttachmentDefinition>(Fitted);
        if (attachment is null) fitted.Remove(point);
        else fitted[point] = attachment;
        return WithFitted(fitted, Chosen);
    }

    /// <summary>
    /// This definition with <paramref name="choice"/> made in slot <paramref name="slot"/> (an unknown one: the slot's first), its attachments and
    /// other choices kept.
    /// </summary>
    public VehicleDefinition With(string slot, string choice) => WithFitted(Fitted, new Dictionary<string, string>(Chosen) { [slot] = choice });

    /// <summary>
    /// The definition as a vehicle has it, with <paramref name="attachment"/> at its first point (null: none): <see cref="WithFitted"/>.
    /// </summary>
    public VehicleDefinition With(AttachmentDefinition? attachment, IReadOnlyDictionary<string, string> chosen) =>
        WithFitted(attachment is not null && Bare.AttachmentPoints is [var first, ..]
            ? new Dictionary<string, AttachmentDefinition> { [first.Id] = attachment }
            : [], chosen);

    /// <summary>
    /// The definition as a vehicle has it: made from the mod's (<see cref="Bare"/>) with each point's attachment in <paramref name="fitted"/>
    /// (by point id; a point not named: none; in the points' order their seats after the vehicle's own, their meshes with the body's, their
    /// masses added, and the first one's inventory that has one instead of the vehicle's), then each slot's choice in
    /// <paramref name="chosen"/> (a slot not named or an unknown choice: its first) applied in the slots' order.
    /// </summary>
    public VehicleDefinition WithFitted(IReadOnlyDictionary<string, AttachmentDefinition> fitted, IReadOnlyDictionary<string, string> chosen)
    {
        var bare = Bare;
        var d = bare;
        var kept = new Dictionary<string, AttachmentDefinition>();
        bool grid = false;
        foreach (var point in bare.AttachmentPoints)
        {
            if (!fitted.TryGetValue(point.Id, out var attachment))
            {
                if (!point.Required) continue;

                attachment = point.Attachments[0];
            }

            kept[point.Id] = attachment;
            d = d with
            {
                Seats = [.. d.Seats, .. attachment.Seats],
                Parts = [.. d.Parts, .. attachment.Parts],
                Inventory = grid ? d.Inventory : attachment.Inventory ?? bare.Inventory,
                Mass = d.Mass + attachment.Mass,
            };
            if (attachment.Apply is { } change) d = change(d);
            grid |= attachment.Inventory is not null;
        }

        var made = new Dictionary<string, string>();
        foreach (var slot in bare.Options)
        {
            var choice = Pick(slot, chosen);
            made[slot.Id] = choice.Id;
            if (choice.Apply is { } apply) d = apply(d);
        }

        return d with { Fitted = kept, Chosen = made, Plain = bare };
    }

    /// <summary>
    /// The first seat of the attachment at <paramref name="point"/> among this definition's seats (the vehicle's own, then each point's in the
    /// points' order), and how many it has.
    /// </summary>
    public (int First, int Count) SeatsOf(string point)
    {
        var bare = Bare;
        int first = bare.Seats.Count;
        foreach (var p in bare.AttachmentPoints)
        {
            int count = Fitted.TryGetValue(p.Id, out var attachment) ? attachment.Seats.Count : 0;
            if (p.Id == point) return (first, count);

            first += count;
        }

        return (first, 0);
    }

    /// <summary>
    /// The choice of <paramref name="slot"/> named in <paramref name="chosen"/>, else its first.
    /// </summary>
    static VehicleOption Pick(OptionSlot slot, IReadOnlyDictionary<string, string> chosen) =>
        chosen.TryGetValue(slot.Id, out var id) && slot.Choices.FirstOrDefault(c => c.Id == id) is { } named ? named : slot.Choices[0];

    /// <summary>
    /// The definition as the mod gave it, without attachment or choices (itself when it was not made with any).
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
    /// What is wrong with the definition, or null when it can be built.
    /// </summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Id)) return "A vehicle needs an id.";
        if (Seats.Count(s => s.Driver) != 1) return "Exactly one seat must be the driver's.";
        if (!(Mass > 0) || !(Size.X > 0 && Size.Y > 0 && Size.Z > 0)) return "The mass and the size must be positive.";
        if (MassSize is { } spread && !(spread.X > 0 && spread.Y > 0 && spread.Z > 0)) return "The box the mass is spread over must have a positive size.";
        if (Power.Source == PowerSource.Engine ? !(Power.Watts > 0) : !(Power.Efficiency > 0)) return "The power must be positive.";
        if (Ramp is { } ramp && !(ramp.Width > 0 && ramp.Length > 0 && ramp.Seconds > 0)) return "A ramp needs a positive width, length and time.";
        if (Ramp is { } r && (!(r.Kneel >= 0) || r.Slides && !(r.Lowered > 0) || r.Gate is { } g && !(g.Height > 0 && g.Thickness > 0 && g.Sink > 0)))
            return "A ramp's kneel cannot be negative, a sliding one needs a positive steepest angle, and a gate a positive height, thickness and sink.";
        if (DeckProblem() is { } deckProblem) return deckProblem;
        if (AttachmentProblem() is { } attachmentProblem) return attachmentProblem;
        if (OptionProblem() is { } optionProblem) return optionProblem;
        if (Boxes.Any(b => !(b.Size.X > 0 && b.Size.Y > 0 && b.Size.Z > 0))) return "Every body box needs a positive size.";
        if (Wheels.Select(w => w.Track?.Problem()).FirstOrDefault(p => p is not null) is { } trackProblem) return trackProblem;
        if (Wheels.Any(w => w.Track is { } t && t.Wheels.Any(r => r.Rides is { } k && (k < 0 || k >= Wheels.Count)))) return "A track's wheel rides a wheel the vehicle has not.";
        if (Skid is { } skid && !(skid.TurnRate > 0 && skid.Scrub is >= 0 and <= 1)) return "Skid steering needs a positive turn rate and a scrub from 0 to 1.";
        if (!(Health > 0)) return "The health must be positive.";
        if (Lights.Any(l => l.Problem() is not null)) return Lights.Select(l => l.Problem()).First(p => p is not null);
        if (!(Crashes.MinG > 0 && Crashes.RiderFullG > Crashes.RiderMinG && Crashes.BreakSpeed > 0 && Crashes.RiderBlunt >= 0
              && Crashes.VerticalShare >= 0))
            return "A crash definition needs a positive least jolt and break speed, a full rider jolt above the rider's least, "
                + "and no negative damage.";

        return Medium switch
        {
            VehicleMedium.Water => WaterProblem(),
            VehicleMedium.Air => AirProblem(),
            _ => GroundProblem(),
        };
    }

    /// <summary>
    /// Why its ramp cannot reach level ground from where it stands on its wheels, or null when it can (or it has no ramp, no wheels, or floats):
    /// the plate's free edge at its longest stretch (a sliding plate at its steepest angle) is over the wheels' bottom, the body sunk by its kneel.
    /// A ramp that hangs short leaves its deck closed (<see cref="VehicleRamps.DeckOpen(Vehicle)"/>). A warning, not a <see cref="Problem"/>.
    /// </summary>
    public string? RampWarning()
    {
        if (Ramp is not { } ramp || Medium == VehicleMedium.Water || Wheels.Count == 0) return null;

        float ground = Wheels.Min(w => w.Mount.Y - w.Radius) + ramp.Kneel;
        float edge = ramp.Edge(1, ramp.Slides ? ramp.Lowered : VehicleRamps.MaxStretch).Y;
        if (edge <= ground) return null;

        return $"its ramp at its longest ends {edge - ground:0.#} units over level ground: nobody can walk aboard. Lengthen the ramp or lower it "
            + $"more (a plate that only tilts stretches to {VehicleRamps.MaxStretch} times its length).";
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
        var parts = Parts.Concat(AttachmentPoints.SelectMany(p => p.Attachments).SelectMany(a => a.Parts));
        if (parts.Any(p => p.Level is { } level && Deck?.HeightOf(level) is null)) return "A part's level must be one of its deck's levels.";
        if (Deck is not { } deck) return Mounts.Count > 0 ? "Mount nodes need a deck." : null;
        if (!(deck.TiltLimit > 0 && deck.KnockOutSeconds >= 0)) return "A deck needs a positive tilt limit.";
        if (deck.Pockets.Any(p => deck.SideOf(p) == 0 || !(p.Max.X > p.Min.X && p.Max.Y > p.Min.Y)))
            return "A deck pocket needs a positive size and must touch the deck's left or right side.";
        if (Mounts.Any(m => !deck.Holds(m.Position))) return "Every mount node must stand on the deck or one of its pockets.";

        return deck.LevelProblem();
    }

    /// <summary>
    /// What is wrong with the option slots, or null.
    /// </summary>
    string? OptionProblem()
    {
        if (Options.Count > MaxOptionSlots) return $"At most {MaxOptionSlots} option slots (the info window's).";
        if (Options.Any(o => string.IsNullOrWhiteSpace(o.Id)) || Options.DistinctBy(o => o.Id).Count() != Options.Count)
            return "Every option slot needs an id of its own.";
        if (Options.Any(o => o.Choices.Count == 0)) return "Every option slot needs a choice.";

        bool distinct = Options.All(o => o.Choices.All(c => !string.IsNullOrWhiteSpace(c.Id)) && o.Choices.DistinctBy(c => c.Id).Count() == o.Choices.Count);
        return distinct ? null : "Every choice of a slot needs an id of its own.";
    }

    /// <summary>
    /// What is wrong with the inventory and the attachments, or null.
    /// </summary>
    string? AttachmentProblem()
    {
        static bool Bad(InventoryDefinition? grid) => grid is { } g && !(g.Width > 0 && g.Height > 0);

        if (Points.Count > 0 && Attachments.Count > 0) return "A vehicle with attachment points lists its attachments in them.";
        if (Points.Count > MaxPoints) return $"A vehicle has at most {MaxPoints} attachment points.";
        if (Points.Any(p => string.IsNullOrWhiteSpace(p.Id) || p.Attachments.Count == 0) || Points.DistinctBy(p => p.Id).Count() != Points.Count)
            return "Every attachment point needs an id of its own and an attachment to take.";

        var attachments = AttachmentPoints.SelectMany(p => p.Attachments).ToList();
        if (Bad(Inventory) || attachments.Any(a => Bad(a.Inventory))) return "An inventory needs a positive width and height.";
        if (attachments.Any(a => string.IsNullOrWhiteSpace(a.Id))
            || AttachmentPoints.Any(p => p.Attachments.DistinctBy(a => a.Id).Count() != p.Attachments.Count))
            return "Every attachment needs an id of its own at its point.";
        if (attachments.Any(a => a.Seats.Any(s => s.Driver))) return "An attachment's seat cannot be the driver's.";
        if (attachments.Any(a => !(a.Mass >= 0)) || !(DesignLoad >= 0)) return "An attachment's mass and the design load cannot be negative.";
        if (ApplyProblem() is { } applyProblem) return applyProblem;
        if (EngineSound is { } engine && !(engine.IdleRpm > 0 && engine.MaxRpm > engine.IdleRpm && engine.Reach > 0 && Enum.IsDefined(engine.Kind)))
            return "An engine sound needs a positive idle rpm under its top rpm, a positive reach and a known kind.";
        if (Horn is { } horn && !(horn.Pitch is > 20 and < 4000 && horn.Interval is >= 1 and <= 4 && horn.Harmonics is >= 1 and <= 32 && horn.Reach > 0))
            return "A horn needs a pitch from 20 to 4000 Hz, an interval from 1 to 4, 1 to 32 harmonics and a positive reach.";
        if (Exhausts.Any(p => !(p.Direction.LengthSquared() > 0) || !float.IsFinite(p.Position.LengthSquared())))
            return "An exhaust pipe needs a finite end and a direction.";
        if (Smoke is { } s && !(s.IdleSize > 0 && s.FullSize > 0 && s.Idle is >= 0 and <= 1 && s.Puff >= 0
                && s.Tint.X is >= 0 and <= 4 && s.Tint.Y is >= 0 and <= 4 && s.Tint.Z is >= 0 and <= 4))
            return "An exhaust smoke needs positive sizes, an idle density from 0 to 1, a puff of 0 or more and a tint from 0 to 4.";

        var seats = Seats.Concat(attachments.SelectMany(a => a.Seats));
        if (seats.Any(s => s.Turret is { } turret && string.IsNullOrWhiteSpace(turret.Building))) return "A turret seat needs its turret's building.";
        if (seats.Any(s => s.Walks && s.Turret is not null)) return "A walking seat has no turret.";

        return null;
    }

    /// <summary>
    /// What is wrong with the vehicle as an attachment's <see cref="AttachmentDefinition.Apply"/> leaves it, or null: the seats as they
    /// were, the same medium, and wheels, boxes or a hull that can be built.
    /// </summary>
    string? ApplyProblem()
    {
        var bare = Bare;
        foreach (var point in bare.AttachmentPoints)
        {
            foreach (var attachment in point.Attachments)
            {
                if (attachment.Apply is null) continue;

                var made = bare.WithFitted(new Dictionary<string, AttachmentDefinition> { [point.Id] = attachment }, new Dictionary<string, string>());
                if (made.Medium != bare.Medium || made.Seats.Count != bare.Seats.Count + attachment.Seats.Count || made.Seats.Count(s => s.Driver) != 1)
                    return $"The attachment '{attachment.Id}' may not change the medium or the seats.";
                if (!(made.Mass > 0) || made.Boxes.Any(b => !(b.Size.X > 0 && b.Size.Y > 0 && b.Size.Z > 0))
                    || made.MassSize is { } spread && !(spread.X > 0 && spread.Y > 0 && spread.Z > 0))
                    return $"The attachment '{attachment.Id}' leaves a mass or a box that is not positive.";

                string? problem = made.Medium switch
                {
                    VehicleMedium.Water => made.WaterProblem(),
                    VehicleMedium.Air => made.AirProblem(),
                    _ => made.GroundProblem(),
                };
                if (problem is not null) return $"With the attachment '{attachment.Id}': {problem}";
            }
        }

        return null;
    }

    /// <summary>
    /// What is wrong with a ground vehicle's wheels, or null.
    /// </summary>
    string? GroundProblem()
    {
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
