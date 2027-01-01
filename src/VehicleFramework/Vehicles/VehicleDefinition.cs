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
/// A slot whose installed component is a store of what engines work on (<see cref="VehicleDefinition.FuelSlots"/>): the component's id, what it
/// holds, one kind only: litres of regular fuel (<see cref="Fuel"/>, which an engine may burn), of transport fuel (<see cref="Cargo"/>) or of
/// <see cref="Water"/>, kilograms of <see cref="Carbon"/>, or a <see cref="Battery"/>'s kilowatt hours; and the switches it starts
/// with (<see cref="ComponentDefinition.FuelUsed"/>, <see cref="ComponentDefinition.FuelGives"/>, <see cref="ComponentDefinition.FuelTakes"/>).
/// What it holds lies in the component's item (<see cref="FuelTanks"/>).
/// </summary>
public sealed record FuelSlot(string Slot, string Component, float Fuel, float Cargo, FuelTap Default)
{
    public float Water { get; init; }
    public float Carbon { get; init; }
    public float Battery { get; init; }
    /// <summary>
    /// The most electricity a battery charges with (units; <see cref="ComponentDefinition.ChargeRate"/>).
    /// </summary>
    public float ChargeRate { get; init; }
    /// <summary>
    /// What it holds when full, of whichever kind.
    /// </summary>
    public float Capacity => Fuel + Cargo + Water + Carbon + Battery;
}

/// <summary>
/// A tank's three switches, set by the player per vehicle (<see cref="Vehicle.Taps"/>): <see cref="Use"/>, the engine burns its fuel (not a
/// transport tank's); <see cref="Gives"/>, workers may take its fuel for other tanks; <see cref="Takes"/>, workers refuel it. With both of the last
/// two it is refuelled only with spare fuel and never from another tank with both (<see cref="FuelTanks"/>). Stores of water and carbon have the
/// same three; a battery has none to set: the drive uses it and no worker can.
/// </summary>
public readonly record struct FuelTap(bool Use, bool Gives, bool Takes);

/// <summary>
/// One of the tanks a chassis' own regular fuel is split into (<see cref="VehicleDefinition.BuiltInTanks"/>): its name (the mod's text, shown
/// through <see cref="VehicleDefinition.Text"/>), the litres it holds and where it lies in the vehicle's space.
/// </summary>
public sealed record BuiltInTank(string Name, float Capacity, Vector3 Position);

/// <summary>
/// A ground vehicle's gearing (a gearbox's): no simulated gears, only what they make of the drive. <see cref="TopSpeed"/> caps the
/// vehicle's top speed (the engine at its fastest in top gear); under <see cref="PullSpeed"/> the drive no longer grows as power over
/// speed (first gear's: the lower, the harder it pulls from rest and up a slope); <see cref="Gears"/> are heard only.
/// </summary>
public sealed record Gearing
{
    /// <summary>
    /// Its redline in top gear (units per second): a rev limiter that cuts the drive past it, whatever the power (gravity may still carry
    /// the vehicle past it), and the cap on the vehicle's figure.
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
    /// The boiler its engine has its steam from (null: none), <see cref="Source"/> staying <see cref="PowerSource.Engine"/>: it works on water and
    /// carbon instead of fuel, once the boiler is hot (<see cref="VehicleBoiler"/>). The chassis' to say; a component adds its watts as ever.
    /// </summary>
    public SteamPlant? Steam { get; init; }
    /// <summary>
    /// Electric motors in place of an engine (null: none), <see cref="Source"/> staying <see cref="PowerSource.Engine"/>: they work on the
    /// vehicle's batteries, start at once and use nothing at rest; what is used aboard comes out of the batteries too, motors on or off
    /// (<see cref="VehicleElectrics"/>). The chassis' to say; a component adds its watts as ever. With neither this nor <see cref="Steam"/> its
    /// engine burns fuel (<see cref="VehicleDefinition.Burn"/>).
    /// </summary>
    public ElectricDrive? Electric { get; init; }

    /// <summary>
    /// What is wrong with its steam or its electric drive, or null.
    /// </summary>
    internal string? Problem()
    {
        if (Steam is null && Electric is null) return null;
        if (Steam is not null && Electric is not null) return "A drive is steam or electric, not both.";
        if (Source != PowerSource.Engine) return "Only an engine is a steam engine or an electric drive.";
        if (Electric is not null && Generates > 0) return "An electric drive has no generator: what is used aboard comes out of its batteries.";

        return Steam?.Problem() ?? Electric?.Problem();
    }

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
/// A steam engine's boiler and what it uses (<see cref="VehiclePower.Steam"/>; how it heats and cools: <see cref="VehicleBoiler"/>). Its water
/// and its carbon lie in stores that are components (<see cref="ComponentDefinition.Water"/>, <see cref="ComponentDefinition.Carbon"/>). Between
/// its idle share and its full use it uses both by the power it gives, as an engine burns its fuel (<see cref="VehicleFuel"/>). The defaults
/// are a good portable engine's; a real wagon's took twice the water.
/// </summary>
public sealed record SteamPlant
{
    /// <summary>
    /// The temperatures (degrees C) it cools to, its engine works from, and its fire keeps it at.
    /// </summary>
    public const float Ambient = 20, Ready = 180, Working = 200;

    /// <summary>
    /// The litres of water and the kilograms of carbon it uses for a kilowatt hour at the wheels.
    /// </summary>
    public float Water { get; init; } = 6;
    public float Carbon { get; init; } = 1.4f;
    /// <summary>
    /// The shares of their full use it uses standing under steam (0 to 1). A boiler that is not at its working temperature burns all the carbon
    /// its fire takes, whatever the engine gives.
    /// </summary>
    public float WaterIdle { get; init; } = 0.02f;
    public float CarbonIdle { get; init; } = 0.15f;
    /// <summary>
    /// The seconds of game time its fire takes from cold (<see cref="Ambient"/>) until the engine works (<see cref="Ready"/>).
    /// </summary>
    public float HeatSeconds { get; init; } = 220;
    /// <summary>
    /// The time constant it cools by with its fire out (seconds of game time; the default is 8 of the game's hours): after that long it has lost
    /// 63% of what it was over <see cref="Ambient"/>.
    /// </summary>
    public float CoolSeconds { get; init; } = 873;
    /// <summary>
    /// The litres a second it draws from open water.
    /// </summary>
    public float DrawRate { get; init; } = 3;
    /// <summary>
    /// The exhaust beats a turn of its crank (heard and seen).
    /// </summary>
    public int Beats { get; init; } = 4;

    internal string? Problem() => Positive(Water) && Positive(Carbon) && WaterIdle is >= 0 and <= 1 && CarbonIdle is >= 0 and <= 1
            && Positive(HeatSeconds) && Positive(CoolSeconds) && Positive(DrawRate) && Beats >= 1
        ? null
        : "A steam plant needs a positive use of water and carbon, idle shares from 0 to 1, positive heating and cooling times, a positive draw rate and a beat.";

    static bool Positive(float figure) => figure > 0 && float.IsFinite(figure);
}

/// <summary>
/// An electric drive (<see cref="VehiclePower.Electric"/>). Its batteries are components (<see cref="ComponentDefinition.Battery"/>).
/// </summary>
public sealed record ElectricDrive
{
    /// <summary>
    /// The share of the battery's energy that reaches the wheels, the screw or the rotors (over 0 and at most 1).
    /// </summary>
    public float Efficiency { get; init; } = 0.87f;

    internal string? Problem() => Efficiency is > 0 and <= 1 ? null : "An electric drive's efficiency must be over 0 and at most 1.";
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
    /// The engine's turning (crank turns, growing without end while it runs, at the speed the engine is heard at): a fan, a flywheel. One that turns only
    /// with its wheels (<see cref="EngineSoundDefinition.Direct"/>) turns on and back with them, whether it runs or not, and all it drives by one crank.
    /// </summary>
    Engine,
    /// <summary>
    /// A hull's screw's shaft (turns, growing ahead and falling astern, without end): screw <see cref="PartMotion.Screw"/> turning as it works
    /// (<see cref="VehicleSnapshot.Screws"/>), at <see cref="PartMotion.Rpm"/> full ahead and no slower than its idle while in gear; standing
    /// with the engine stopped or out of gear, and running up and down rather than at once.
    /// </summary>
    Screw,
    /// <summary>
    /// A hull's rudder (radians, a turn about the vehicle's up: positive takes its trailing edge toward -x): the angle it is
    /// at (<see cref="VehicleSnapshot.Rudder"/>), an outboard motor's or a long-tail's swing too.
    /// </summary>
    Rudder,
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
    /// <summary>
    /// For <see cref="PartInput.Ramp"/>: which of the vehicle's ramps drives it (an index into <see cref="VehicleDefinition.Ramps"/>).
    /// </summary>
    public int Ramp { get; init; }
    /// <summary>
    /// For <see cref="PartInput.Screw"/>: which of the hull's screws turns it (0 its main one, <see cref="WaterHull.Screw"/>, then the
    /// others in their order), and how fast its shaft turns at full ahead (turns a minute: a big screw turns slowly, a small one fast).
    /// </summary>
    public int Screw { get; init; }
    public float Rpm { get; init; }
    /// <summary>
    /// How many times the part repeats itself round its turn (a screw's blades; 0: not counted): it is drawn turning no more than a share
    /// of that a frame, past which it would seem to stand or turn backwards.
    /// </summary>
    public int Blades { get; init; }
    /// <summary>
    /// The fastest the part follows its input (units of the input a second; 0: at once): a rudder's steering gear.
    /// </summary>
    public float Rate { get; init; }
    /// <summary>
    /// A motion that carries the part after this one (null: none): a screw turning on its shaft and swung with its outboard motor.
    /// </summary>
    public PartMotion? Then { get; init; }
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
    /// The power of a motor of its own (watts; 0: none, a <see cref="Driven"/> wheel takes its <see cref="Share"/> of the vehicle's drive). It is
    /// part of the vehicle's <see cref="VehiclePower.Watts"/>, not on top of it, and of what the vehicle has of that now the motor gives the same
    /// share; the driven wheels without one share the rest.
    /// </summary>
    public float Watts { get; init; }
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
    /// At the default it turns well while its wheels reach no further fore and aft than about three times the distance between its sides, at 0.6
    /// not twice.
    /// </summary>
    public float Scrub { get; init; } = 0.3f;
}

/// <summary>
/// A ground vehicle on wheels in one line (a motorcycle, a bicycle), which nothing but its rider keeps upright: the rider leans it into
/// its turns and brings it back from what pushes it over, as far as <see cref="Hold"/> goes; past that it tips, and past
/// <see cref="FallTilt"/> it is down: its riders are thrown and it lies on its side until somebody takes a seat, which stands it up
/// again. Left standing by a rider who got out, it stays upright (its stand). It is meant to fall more than a car does, that is its price
/// (decided by the user), but nine in ten should drive 10 km of rough ground.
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
    /// The tilt past which it is down (radians off upright, 65 degrees; decided by the user: a rider holds on tight). At 50 its rider was
    /// thrown from leans it comes back from, and the body, not on its side yet, rocked back upright without them.
    /// </summary>
    public float FallTilt { get; init; } = 65 * MathF.PI / 180;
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
/// A water vehicle's hull: how deep it floats, how the water holds it and how fast it turns. Its shape is its <see cref="Form"/> made over the
/// body box, or a mesh of the mod's own (<see cref="HullShape"/>).
/// </summary>
public sealed record WaterHull
{
    /// <summary>
    /// How deep the bottom of the body box floats below the water level at rest (units).
    /// </summary>
    public float Draft { get; init; } = 1.5f;
    /// <summary>
    /// How much harder the water resists it along than the resistance its mass, length and form give (<see cref="HullDynamics.Resistance"/>;
    /// 1: a working hull of its form's): what a hull, or a component on it, adds or takes off (a rough bottom, a fouled screw, a smooth
    /// racing skin). Its speed is the model's outcome, not a figure this is fitted to.
    /// </summary>
    public float Drag { get; init; } = 1;
    /// <summary>
    /// How hard its keel holds it across: the water's drag on its side (its length by its draft) times this over 40 (40: a flat side's
    /// full drag; less, a round hull that slides out in a turn).
    /// </summary>
    public float SideDrag { get; init; } = 40;
    /// <summary>
    /// The fastest its helmsman turns the hull (radians per second), with its way on or under the screw's wash; never lying still with the engine
    /// idle. Only a ceiling: what it makes is its rudder against the water and its inertia (<see cref="HullDynamics"/>).
    /// </summary>
    public float TurnRate { get; init; } = 0.8f;
    /// <summary>
    /// The radius of the tightest arc its helmsman asks for by its way through the water, in body lengths (the screw's wash turns it tighter).
    /// </summary>
    public float TurnLengths { get; init; } = 1;
    /// <summary>
    /// The share of <see cref="TurnRate"/> the screw's wash on the rudder gives while the engine pushes, whatever the hull's speed (0: it
    /// turns only by its way).
    /// </summary>
    public float Wash { get; init; } = 0.5f;
    /// <summary>
    /// The share of its drive's push the screw (or the paddles) gives astern: backing, and braking from way ahead, for which the screw
    /// is turned astern at once (way astern is braked with the whole push). Its speed astern follows from it.
    /// </summary>
    public float Astern { get; init; } = 0.6f;
    /// <summary>
    /// Its class, which gives it its place in a convoy.
    /// </summary>
    public HullClass Class { get; init; } = HullClass.Small;
    /// <summary>
    /// Whether it runs onto the shore: a goal on land is driven on to past the last open water, and a move
    /// ends as soon as the hull touches the ground.
    /// </summary>
    public bool Beaches { get; init; }
    /// <summary>
    /// The roughest sea it lowers its ramp in (<see cref="HullSea.Roughness"/>: the root mean square of the waves' height under it, units): with
    /// its ramp down a hull lies calm, held still among the waves, so it is refused on a rougher sea (the waves are lower near a coast).
    /// </summary>
    public float RampRoughness { get; init; } = DefaultRampRoughness;
    /// <summary>
    /// How fast its driver takes it through a rough sea (<see cref="SeaFeel"/>): the Froude number it keeps under, at a sea's roughness as high
    /// as its waterline is long; with a roughness σ (<see cref="HullSea.Roughness"/>) its speed is held under this times its length times
    /// √(g/σ), where the waves would throw it clear of the water, and it eases off further while they throw it about. Higher for a hull that
    /// takes the waves better, lower for a tender one; 0: its driver never eases off for the sea. The player steering by hand is never held.
    /// </summary>
    public float SeaKeeping { get; init; } = DefaultSeaKeeping;
    /// <summary>
    /// Where its screw is, in the vehicle's space (null: the middle of the body box's bottom at its stern): where it pushes, and how deep it
    /// lies in the water decides how much it pushes (<see cref="Vehicle.Immersion"/>).
    /// </summary>
    public Vector3? Screw { get; init; }
    /// <summary>
    /// Its screw's diameter (units; null: <see cref="HullScrew.DraftShare"/> of its draft, no less than <see cref="HullScrew.LeastDiameter"/>):
    /// what it pushes with from rest (its bollard pull, <see cref="HullScrew"/>) grows with its disc. A small screw on a big engine wastes
    /// power churning the water: it pulls weakly from rest and its hull reaches its speed slowly.
    /// </summary>
    public float? ScrewDiameter { get; init; }
    /// <summary>
    /// The speed its screw is pitched for (units per second; null: one matched to any speed): its push fades toward this speed, where it has
    /// none (<see cref="HullScrew"/>). A low pitch (a tug's) runs out early, a high one keeps pushing at speed.
    /// </summary>
    public float? ScrewPitch { get; init; }
    /// <summary>
    /// How long its screw takes from idle to full (seconds; null: by its size, <see cref="HullDynamics.ResponseOf"/>: about a second for a
    /// skiff, ten and more for a ship). A throttle opens and closes at that rate, and the screw goes astern only once it is back at idle (its
    /// gear shifted there): a big hull is slow to start and slow to stop, as its engine is.
    /// </summary>
    public float? Response { get; init; }
    /// <summary>
    /// Its screws beside the main one (<see cref="Screw"/>, <see cref="ScrewDiameter"/>, <see cref="ScrewPitch"/>), each pushing at its own
    /// place; the engine's power is shared equally among all of them. Two screws off the middle line turn the hull on the spot, one ahead
    /// and one astern.
    /// </summary>
    public IReadOnlyList<ScrewDefinition> MoreScrews { get; init; } = [];
    /// <summary>
    /// Its side thrusters (null: none): what lets it go sideways, turn on the spot with no way on and hold its side against a shore.
    /// A component gives them.
    /// </summary>
    public HullThrusters? Thrusters { get; init; }
    /// <summary>
    /// The shape of the hull the water acts on (<see cref="HullShape"/>), made over the body box: what floats it, rights it, slows its
    /// motion through the water and lifts its bow.
    /// </summary>
    public HullForm Form { get; init; } = new();
    /// <summary>
    /// Its anchors (null: none): what holds it at a spot of its player's choosing, and what a hull with a ramp needs down before it lowers it
    /// (<see cref="VehicleAnchors"/>).
    /// </summary>
    public AnchorGear? Anchors { get; init; }

    /// <summary>
    /// The default <see cref="RampRoughness"/> (units): at the default wave scale it lets a ramp down within a kilometre or so of a coast and on
    /// a lake, not out in the open sea.
    /// </summary>
    public const float DefaultRampRoughness = 1.2f;
    /// <summary>
    /// The default <see cref="SeaKeeping"/>: a 5 m skiff is held to about 45 km/h where the sea's roughness is 1 m (a storm) and is never held
    /// at the default wave scale; a hull of 9 m or more never is at any.
    /// </summary>
    public const float DefaultSeaKeeping = 0.8f;
}

/// <summary>
/// A hull's screw beside its main one (<see cref="WaterHull.MoreScrews"/>): where it is in the vehicle's space and its diameter (units), and
/// the speed it is pitched for (units per second; null: one matched to any speed, <see cref="WaterHull.ScrewPitch"/>).
/// </summary>
public sealed record ScrewDefinition(Vector3 Position, float Diameter)
{
    public float? Pitch { get; init; }
}

/// <summary>
/// A hull's anchors (<see cref="WaterHull.Anchors"/>, <see cref="VehicleAnchors"/>), all alike: let go, each runs out of its place to its hawse,
/// falls from there to the bed under it and digs in by half its <see cref="Size"/>, then holds the hull on its chain as a leash of
/// <see cref="Leash"/> round it, measured across the water from its hawse (<see cref="Tether"/>); weighed, it is hauled back up to its hawse and
/// into its place. Its looks are drawn from <see cref="Mesh"/> and <see cref="Link"/> at its <see cref="Scale"/>.
/// </summary>
public sealed record AnchorGear
{
    /// <summary>
    /// Where each anchor is: one or more, anywhere on the hull (a stern anchor too).
    /// </summary>
    public IReadOnlyList<AnchorPlace> Places { get; init; } = [];
    /// <summary>
    /// The anchor's mesh: its origin at its shackle (where the chain bears), its shank along its -y. Empty: none drawn.
    /// </summary>
    public string Mesh { get; init; } = "";
    /// <summary>
    /// The scale the anchor and its chain are drawn at.
    /// </summary>
    public float Scale { get; init; } = 1;
    /// <summary>
    /// How far the anchor reaches from its shackle to its crown, at its <see cref="Scale"/> (units): it digs into the bed by half of it.
    /// </summary>
    public float Size { get; init; } = 10;
    /// <summary>
    /// One link of the chain's mesh (null: none drawn): its origin in its middle, its length along its z (every other link is drawn turned a
    /// quarter about it); and how far apart the links' origins lie along the chain (units at scale 1: drawn at <see cref="Scale"/> times it).
    /// </summary>
    public string? Link { get; init; }
    public float LinkPitch { get; init; } = 3;
    /// <summary>
    /// How deep its chain reaches from the hawse down to the bed (units): the anchor is not let go over a deeper bed.
    /// </summary>
    public float ChainLength { get; init; } = 300;
    /// <summary>
    /// How far its hawse goes freely across the water from over the anchor before the chain holds it (units; null: the hull's beam, its body
    /// box's width). It does not depend on the depth (decided by the user): a ship keeps its chain at the length that holds it so near.
    /// </summary>
    public float? Leash { get; init; }
    /// <summary>
    /// How fast a let-go anchor falls at most, in the air and through the water alike (units per second): its chain runs out over the
    /// windlass' brake, it does not fall freely.
    /// </summary>
    public float SinkSpeed { get; init; } = 12;
    /// <summary>
    /// How fast it is hauled up when weighed, and runs out of its place to its hawse and back in (units per second).
    /// </summary>
    public float HaulSpeed { get; init; } = 20;
    /// <summary>
    /// The most seconds apart its anchors are let go after the order (each its own random share of it, so several go at random intervals;
    /// the first goes at once).
    /// </summary>
    public float LetGoSpread { get; init; } = 3;

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem()
    {
        if (Places.Count == 0 || Places.Any(p => p is null || !float.IsFinite(p.Hawse.LengthSquared()) || p.Stowed is { } s && !float.IsFinite(s.LengthSquared())))
            return "Anchors need at least one place, each with a finite hawse.";
        if (Mesh is null || !(Size > 0 && float.IsFinite(Size)) || !(Scale > 0 && float.IsFinite(Scale)))
            return "An anchor needs a mesh (empty: none), a positive size and a positive scale.";
        if (Link is not null && (string.IsNullOrWhiteSpace(Link) || !(LinkPitch > 0))) return "A chain's link needs a mesh and a positive pitch.";
        if (!(ChainLength > 0 && float.IsFinite(ChainLength)) || Leash is { } leash && !(leash > 0 && float.IsFinite(leash)))
            return "An anchor's chain length and leash must be positive.";
        if (!(SinkSpeed > 0 && HaulSpeed > 0 && LetGoSpread >= 0 && float.IsFinite(LetGoSpread)))
            return "An anchor's sink and haul speeds must be positive, its let-go spread not negative.";

        return null;
    }
}

/// <summary>
/// Where one of a hull's anchors is (<see cref="AnchorGear.Places"/>): <paramref name="Hawse"/> is where its chain leaves the hull, in the
/// vehicle's space (units): the line's point on the body (<see cref="Tether.Local"/>), and where the anchor hangs from as it is let go.
/// </summary>
public sealed record AnchorPlace(Vector3 Hawse)
{
    /// <summary>
    /// Where the stowed anchor's shackle is, in the vehicle's space (null: at the hawse). One stowed in a hawse pipe lies back from the hawse
    /// along its +y: let go, it first runs out along its -y until its shackle is at the hawse; hauled, it ends going back in.
    /// </summary>
    public Vector3? Stowed { get; init; }
    /// <summary>
    /// The stowed anchor's turn: the mesh's axes to the vehicle's.
    /// </summary>
    public Quaternion StowedRotation { get; init; } = Quaternion.Identity;

    /// <summary>
    /// Where the stowed anchor's shackle is, in the vehicle's space.
    /// </summary>
    internal Vector3 Shackle => Stowed ?? Hawse;
}

/// <summary>
/// A hull's side (tunnel) thrusters (<see cref="WaterHull.Thrusters"/>): one at the bow and one at the stern, pushing across, driven by
/// <paramref name="Watts"/> together (a motor of their own: not taken off the drive; they work while the engine runs). Their push is the
/// screw's actuator-disc rule on the tunnel's disc with the tunnel's losses, strong at rest and fading as the hull gathers way (half at
/// about 2 knots, little past 4), as a tunnel thruster's does.
/// </summary>
public sealed record HullThrusters(float Watts)
{
    /// <summary>
    /// Where the bow thruster is (null: on the middle line 0.4 of the length ahead of the middle, half the draft under the water).
    /// </summary>
    public Vector3? Bow { get; init; }
    /// <summary>
    /// Where the stern thruster is (null: as the bow's, astern).
    /// </summary>
    public Vector3? Stern { get; init; }
    /// <summary>
    /// The tunnels' diameter (units; null: as wide as their power needs, no more than <see cref="HullThrust.DraftShare"/> of the draft).
    /// </summary>
    public float? Diameter { get; init; }
}

/// <summary>
/// The shape of a hull as the water sees it (<see cref="HullShape"/>): by default made over the body box, its keel along the box's bottom
/// and its sheer along its top, narrowed toward the bow and the stern and with its bottom rising to the chines; or a closed mesh of the
/// mod's own. Its displacement need not be the vehicle's: the water is taken as dense as floats the design mass at the hull's
/// <see cref="WaterHull.Draft"/>, so the shape gives the hull its stability, its waterline and how it meets the water, and the draft and the
/// mass how deep it floats.
/// </summary>
public sealed record HullForm
{
    /// <summary>
    /// How steeply the bottom rises from the keel to the chines (radians; 0: flat, a barge or a skiff; 0.2 to 0.4 a deep V that enters the
    /// waves softly).
    /// </summary>
    public float Deadrise { get; init; } = 10 * MathF.PI / 180;
    /// <summary>
    /// The share of the length from the bow over which the hull narrows to its stem (0: a box's blunt bow, a pontoon's; 0.3 a boat's; 0.5 a
    /// fine ship's).
    /// </summary>
    public float Entrance { get; init; } = 0.3f;
    /// <summary>
    /// How far its bottom rises at the stem over the entrance, as a share of the body box's height (a raked bow, a skiff's or a landing
    /// craft's: 0.5 and more; a ship's forefoot 0.1): a raked bow is lifted by the water it runs into.
    /// </summary>
    public float BowRise { get; init; } = 0.4f;
    /// <summary>
    /// The width of its transom as a share of its beam (1: square, a skiff's or a barge's; 0.5 a ship's finer stern).
    /// </summary>
    public float Transom { get; init; } = 0.9f;
    /// <summary>
    /// The height of its deck's edge along its length (null: the body box's top all along): points of the vehicle's space, each its z and its
    /// y, in order from the stern, joined by straight lines and held level past the first and the last. What stands over the box's top (a
    /// raised forecastle, a bow's flare) is the hull's reserve of buoyancy: give it where the drawn hull has it, or a bow driven into a wave
    /// finds nothing to lift it there and goes under.
    /// </summary>
    public IReadOnlyList<Vector2>? Sheer { get; init; }
    /// <summary>
    /// A closed mesh of the mod's own in the vehicle's space in place of the made one (null: made): its corners and its triangles, three indices
    /// each, wound counter-clockwise seen from outside. Keep its triangles no smaller than they need to be (a few hundred for a ship) and no
    /// larger than the shortest waves it should feel.
    /// </summary>
    public IReadOnlyList<Vector3>? Vertices { get; init; }
    public IReadOnlyList<int>? Triangles { get; init; }

    /// <summary>
    /// The height of <paramref name="sheer"/> at <paramref name="z"/>.
    /// </summary>
    internal static float Along(IReadOnlyList<Vector2> sheer, float z)
    {
        if (z <= sheer[0].X) return sheer[0].Y;
        for (int i = 1; i < sheer.Count; i++)
            if (z <= sheer[i].X) return sheer[i - 1].Y + (sheer[i].Y - sheer[i - 1].Y) * (z - sheer[i - 1].X) / (sheer[i].X - sheer[i - 1].X);

        return sheer[^1].Y;
    }

    internal string? Problem()
    {
        if (!(Deadrise >= 0 && Deadrise < MathF.PI / 3) || !(Entrance is >= 0 and <= 1) || !(BowRise is >= 0 and < 1) || !(Transom is > 0 and <= 1))
            return "A hull form's deadrise must lie from 0 to 60 degrees, its entrance from 0 to 1, its bow rise from 0 to under 1, and its transom over 0 and at most 1.";
        if (Sheer is { } sheer && (sheer.Count == 0 || sheer.Any(p => !(float.IsFinite(p.X) && float.IsFinite(p.Y)))
            || sheer.Zip(sheer.Skip(1)).Any(p => !(p.Second.X > p.First.X))))
            return "A hull form's sheer needs finite points in order from the stern.";
        if ((Vertices is null) != (Triangles is null)) return "A hull form's mesh needs both its vertices and its triangles.";
        if (Vertices is not null && HullShape.MeshProblem(Vertices, Triangles!) is { } problem) return problem;

        return null;
    }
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
    /// The only items it takes, by record id (null or empty: any item): a tank of fuel cans, a rack for one kind of goods. The framework puts
    /// nothing else into it (a refit, a save loaded), and anything else the player drags in is put out beside the vehicle at once
    /// (<see cref="VehicleFitting.Sync"/>): the engine asks a mod nothing about its container's main grid, so the drop can't be refused.
    /// </summary>
    public IReadOnlyList<string>? Only { get; init; }
    /// <summary>
    /// How much more a cell holds (1 or more): an item's own stack times it where <see cref="Stacks"/>, else exactly this many of any item
    /// (rounded down). The engine's storage bonus (<see cref="Items.Inventory.StackBonusMult"/>).
    /// </summary>
    public float StackMult { get; init; } = 1;

    /// <summary>
    /// Whether it takes <paramref name="record"/>'s items (<see cref="Only"/>).
    /// </summary>
    public bool Takes(string record) => Only is not { Count: > 0 } || Only.Contains(record);

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() =>
        !(Width > 0 && Height > 0 && Count is >= 1 and <= MostGrids) ? $"An inventory needs a positive width and height and 1 to {MostGrids} grids."
        : !(StackMult >= 1) || !float.IsFinite(StackMult) ? "An inventory's stack multiplier must be 1 or more."
        : Only is not null && Only.Any(string.IsNullOrWhiteSpace) ? "An inventory's accepted items need record ids."
        : null;
}

/// <summary>
/// The room for ammunition a weapon attachment brings to its vehicle (<see cref="ComponentDefinition.AmmoStore"/>; a chassis' own stations',
/// <see cref="VehicleDefinition.AmmoStore"/>): <paramref name="Width"/> by <paramref name="Height"/> cells. A vehicle's ammo store is one grid
/// however many bring room to it (<see cref="VehicleDefinition.AmmoGrid"/>): as wide as the widest of them, their heights added.
/// </summary>
/// <param name="Width">Its width (cells).</param>
/// <param name="Height">Its height (cells).</param>
public sealed record AmmoStoreDefinition(int Width, int Height)
{
    /// <summary>
    /// The widest and the highest one attachment's room is (cells): a grid that fits on a screen.
    /// </summary>
    public const int MostSide = 20;

    /// <summary>
    /// The room of what has weapon stations and says none of its own: 4 by 4 cells.
    /// </summary>
    public static AmmoStoreDefinition Default { get; } = new(4, 4);

    /// <summary>
    /// The room a definer with <paramref name="stations"/> brings: <paramref name="given"/>, else <see cref="Default"/> when it has stations,
    /// else none.
    /// </summary>
    internal static AmmoStoreDefinition? Of(AmmoStoreDefinition? given, IReadOnlyList<WeaponStationDefinition> stations) =>
        given ?? (stations.Count > 0 ? Default : null);

    /// <summary>
    /// <paramref name="a"/> and <paramref name="b"/> as one grid: as wide as the wider, their heights added (null: neither).
    /// </summary>
    internal static AmmoStoreDefinition? Join(AmmoStoreDefinition? a, AmmoStoreDefinition? b) =>
        a is null ? b : b is null ? a : new AmmoStoreDefinition(Math.Max(a.Width, b.Width), a.Height + b.Height);

    internal string? Problem() =>
        Width is >= 1 and <= MostSide && Height is >= 1 and <= MostSide ? null : $"An ammo store is 1 to {MostSide} cells wide and high.";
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
    /// The turns of its crank or its shaft for one turn of its driven wheels or its rotor (0: an engine with gears, a clutch and an idle), for
    /// one that turns only with them: a steam engine, a motor. It stands when they do, so its idle rpm may be 0.
    /// </summary>
    public float Direct { get; init; }

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() => (IdleRpm > 0 || IdleRpm == 0 && Direct > 0) && MaxRpm > IdleRpm && Reach > 0 && Enum.IsDefined(Kind)
            && Direct >= 0 && float.IsFinite(Direct)
        ? null
        : "An engine sound needs a positive idle rpm (0 only for a direct one) under its top rpm, a positive reach and a known kind.";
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
    /// <summary>
    /// Whether a steam engine's used steam leaves here, a puff a beat (<see cref="SteamPlant.Beats"/>) and wisps at rest; else the smoke of the
    /// engine or of the boiler's fire.
    /// </summary>
    public bool Steam { get; init; }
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
    /// The litres of regular fuel it holds (a tank's; 0: none): added to the vehicle's <see cref="VehicleDefinition.FuelCapacity"/>. The fuel
    /// lies in its item, as a kit's charges (<see cref="FuelTanks"/>): a tank keeps it out of the vehicle and in another one.
    /// </summary>
    public float Fuel { get; init; }
    /// <summary>
    /// The litres of fuel it carries as cargo (a transport tank's; 0: none; not with <see cref="Fuel"/>): added to the vehicle's
    /// <see cref="VehicleDefinition.FuelCargoCapacity"/>, which its engine never burns. Kept in its item as <see cref="Fuel"/> is.
    /// </summary>
    public float FuelCargo { get; init; }
    /// <summary>
    /// The litres of water it holds, and the kilograms of carbon: a steam engine's stores (<see cref="SteamPlant"/>), added to the vehicle's
    /// <see cref="VehicleDefinition.WaterCapacity"/> and <see cref="VehicleDefinition.CarbonCapacity"/>. Kept in its item as <see cref="Fuel"/>
    /// is. A component is a store of one kind only, of these, fuel, fuel cargo and a <see cref="Battery"/>; a vehicle whose engine doesn't use
    /// that kind carries it for others.
    /// </summary>
    public float Water { get; init; }
    public float Carbon { get; init; }
    /// <summary>
    /// The kilowatt hours a battery holds: an electric drive's store (<see cref="ElectricDrive"/>), added to the vehicle's
    /// <see cref="VehicleDefinition.BatteryCapacity"/>. Its charge is its item's, as a tank's fuel is, and weighs nothing. It has no switches.
    /// </summary>
    public float Battery { get; init; }
    /// <summary>
    /// The most electricity a battery charges with (units: 1 for an hour of 3600 s is 1 kWh; 0: it can't be charged on the vehicle). Only with
    /// <see cref="Battery"/>.
    /// </summary>
    public float ChargeRate { get; init; }
    /// <summary>
    /// What it holds when full, of whichever kind: its item's charges (0: it is no store).
    /// </summary>
    internal float Holds => Fuel + FuelCargo + Water + Carbon + Battery;
    /// <summary>
    /// Whether any number of workers may pour into and take from the fuel it adds (its <see cref="Fuel"/> or its <see cref="FuelCargo"/>)
    /// at once, and each twice as fast, else one at a time: makes that pool of the vehicle shared (<see cref="VehicleDefinition.FuelShared"/>,
    /// <see cref="VehicleDefinition.FuelCargoShared"/>). The same for its <see cref="Water"/> and its <see cref="Carbon"/>
    /// (<see cref="VehicleDefinition.WaterShared"/>, <see cref="VehicleDefinition.CarbonShared"/>).
    /// </summary>
    public bool FuelShared { get; init; }
    /// <summary>
    /// The switches its tank starts with where it is installed (<see cref="FuelTap"/>, <see cref="Vehicle.Taps"/>; the player switches them):
    /// whether the engine burns its fuel (on by default; not a transport tank's, off makes it a store that workers move fuel out of), whether
    /// workers may take its fuel for other tanks (off by default; on for a tank meant to be drawn from, such as a transport tank), and whether
    /// they refuel it (on by default). Only for a tank, or a store of water or carbon.
    /// </summary>
    public bool FuelUsed { get; init; } = true;
    public bool FuelGives { get; init; }
    public bool FuelTakes { get; init; } = true;
    /// <summary>
    /// The litres of fuel an engine burns an hour at its full rated power (0: it needs none): added to the vehicle's
    /// <see cref="VehicleDefinition.Burn"/>, in its hours. An engine's upgrades change it through its <see cref="Tune"/>.
    /// </summary>
    public float Burn { get; init; }
    /// <summary>
    /// The weapon it is (null: none): installed in a slot a station's place names (<see cref="WeaponPlace.Slot"/>), it stands there.
    /// </summary>
    public WeaponDefinition? Weapon { get; init; }
    /// <summary>
    /// The weapon stations it adds, in the mount's space: a mount for a weapon and who works it (one of its own <see cref="Seats"/>, or the
    /// driver), an arm that carries weapons.
    /// </summary>
    public IReadOnlyList<WeaponStationDefinition> Weapons { get; init; } = [];
    /// <summary>
    /// The room for ammunition it adds to the vehicle's ammo store (<see cref="VehicleDefinition.AmmoGrid"/>). Null: <see cref="AmmoStoreDefinition.Default"/>
    /// when it has <see cref="Weapons"/>, none without; given to one without stations, it is a rack for ammunition.
    /// </summary>
    public AmmoStoreDefinition? AmmoStore { get; init; }
    /// <summary>
    /// The room it adds to the ammo store as installed (<see cref="AmmoStore"/> with its default; null: none).
    /// </summary>
    public AmmoStoreDefinition? AmmoRoom => AmmoStoreDefinition.Of(AmmoStore, Weapons);
    /// <summary>
    /// Whether it is armour: a vehicle with it installed is <see cref="VehicleDefinition.Armoured"/>. What it adds to the health is its
    /// <see cref="Apply"/>'s.
    /// </summary>
    public bool Armour { get; init; }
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
        if (!(Fuel >= 0) || !float.IsFinite(Fuel) || !(FuelCargo >= 0) || !float.IsFinite(FuelCargo) || !(Burn >= 0) || !float.IsFinite(Burn))
            return "A component's fuel, fuel cargo and burn cannot be negative.";
        if (Fuel > 0 && FuelCargo > 0) return "A tank holds regular fuel or transport fuel, not both.";
        if (new[] { Water, Carbon, Battery, ChargeRate }.Any(f => !(f >= 0) || !float.IsFinite(f)))
            return "A component's water, carbon, battery and charge rate cannot be negative.";
        if (new[] { Fuel + FuelCargo, Water, Carbon, Battery }.Count(f => f > 0) > 1) return "A component holds one kind of store: fuel, water, carbon or charge.";
        if (ChargeRate > 0 && !(Battery > 0)) return "Only a battery has a charge rate.";
        if (Seats.Any(s => s.Driver)) return "A component's seat cannot be the driver's.";
        if (Weapon?.Problem() is { } weaponProblem) return weaponProblem;
        if (WeaponStationDefinition.Problem(Weapons, Seats, Slots) is { } stationProblem) return stationProblem;
        if (Inventory?.Problem() is { } inventoryProblem) return inventoryProblem;
        if (AmmoStore?.Problem() is { } ammoProblem) return ammoProblem;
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
        if (Slots.Any(s => s.Required || s.OneOf is not null || s.Stock is not null))
            return "A component's slot is never required, nor one of several that are, and has no stock component.";

        return Slots.Select(s => s.Problem()).FirstOrDefault(p => p is not null);
    }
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
    /// A name of the mod's that this slot shares with others of the vehicle's own of which at least one must be filled for it to work (null: none):
    /// a motor at the front or at the rear axle.
    /// </summary>
    public string? OneOf { get; init; }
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
    /// line from it. The window moves a box only to keep the boxes apart and inside it: a box is 48 layout pixels high and at least 140 wide
    /// (wider for a long slot name), and they stay 6 apart.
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
    /// its weapons' stations (<see cref="ComponentDefinition.Seats"/>, <see cref="ComponentDefinition.Weapons"/>). The vehicle is made with what this returns;
    /// the component itself stays what is installed.
    /// </summary>
    public Func<ComponentDefinition, ComponentDefinition>? Adapt { get; init; }
    /// <summary>
    /// The component as this vehicle has it beside the rest of what is installed (null: as <see cref="Adapt"/> leaves it), given those by
    /// slot id as installed: for a part whose shape here depends on another's (an arm held out as far as the legs fitted ask). After
    /// <see cref="Adapt"/>, with the same reach.
    /// </summary>
    public Func<ComponentDefinition, IReadOnlyDictionary<string, ComponentDefinition>, ComponentDefinition>? AdaptBeside { get; init; }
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
        Motion = Place(part.Motion),
    };

    PartMotion? Place(PartMotion? motion) => motion is null ? null : motion with
    {
        Pivot = Place(motion.Pivot), Axis = Vector3.Transform(motion.Axis, Rotation), Slide = Vector3.Transform(motion.Slide, Rotation),
        Then = Place(motion.Then),
    };

    /// <summary>
    /// A component's seat, from the mount's space into the vehicle's.
    /// </summary>
    internal SeatDefinition Place(SeatDefinition seat) => Mount == Vector3.Zero && Rotation.IsIdentity ? seat : seat with
    {
        Position = Place(seat.Position),
        Yaw = seat.Yaw + Yaw,
        Exit = seat.Exit is { } exit ? Place(exit) : null,
    };

    /// <summary>
    /// A component's weapon station, from the mount's space into the vehicle's.
    /// </summary>
    internal WeaponStationDefinition Place(WeaponStationDefinition station) =>
        Mount == Vector3.Zero && Rotation.IsIdentity ? station : station with { Position = Place(station.Position), Yaw = station.Yaw + Yaw };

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
        if (OneOf is not null && (string.IsNullOrWhiteSpace(OneOf) || Required)) return "A slot that is one of several needs their name, and is not required itself.";
        if (!(Rotation.LengthSquared() > 0) || !float.IsFinite(Mount.LengthSquared())) return "A slot's mount needs a finite place and a turn.";
        if (Point is { } point && !float.IsFinite(point.LengthSquared()) || Box is { } box && !float.IsFinite(box.LengthSquared()))
            return "A slot's install point and its box need finite places on the picture.";
        if (Stock is not { } stock) return null;
        if (stock.Problem() is { } problem) return $"The slot '{Id}' stock component '{stock.Id}': {problem}";

        return Fits(stock) && Refuses?.Invoke(stock) is null ? null : $"The slot '{Id}' does not take its stock component '{stock.Id}'.";
    }
}

/// <summary>
/// A destroyed vehicle's explosion, or a shell's burst (<see cref="VehicleBlasts"/>, <see cref="ShellDefinition.Blast"/>). What it does at a distance
/// is its share there (<see cref="Share"/>): the damage, the throw and the push are each scaled by it.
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
    /// The damage to a rider, or to a body at the blast's point (each times 1 ± <see cref="Variation"/>), and the body parts it is shared over
    /// (with <see cref="Engulfs"/>, what each part takes).
    /// </summary>
    public float Blunt { get; init; } = 150;
    public float Cut { get; init; } = 50;
    public int Parts { get; init; } = 3;
    /// <summary>
    /// How far each kind of damage is rolled off its figure either way (a share: 0.5 is 0.5 to 1.5 times it).
    /// </summary>
    public float Variation { get; init; } = 0.5f;
    /// <summary>
    /// Whether it strikes every body part with its whole <see cref="Cut"/> and <see cref="Blunt"/>, each part through the armour that covers it
    /// and the character's toughness as a bolt's hit goes; else it shares them over <see cref="Parts"/> parts chosen as a blow chooses them,
    /// bare of armour and toughness (a vehicle's explosion, as ever).
    /// </summary>
    public bool Engulfs { get; init; }
    /// <summary>
    /// Its profile over its <see cref="Reach"/>: the share of the reach within which it is felt whole, and its share at the reach itself
    /// (<see cref="Share"/>). Both 0: (1 - d / reach)², a vehicle's explosion as ever.
    /// </summary>
    public float Core { get; init; }
    public float Edge { get; init; }
    /// <summary>
    /// The least share that knocks a bystander out (and so throws it, <see cref="Fling"/>); one further out is only hurt, and thrown only if that
    /// downs it. 0: everyone it reaches.
    /// </summary>
    public float KnockOutShare { get; init; }

    /// <summary>
    /// Its share at <paramref name="distance"/> (units) from its point: 1 within <see cref="Core"/> of its reach, falling as a square to
    /// <see cref="Edge"/> at the reach, nothing beyond.
    /// </summary>
    public float Share(float distance)
    {
        float x = distance / Reach;
        if (!(x < 1)) return 0;
        if (x <= Core) return 1;

        float left = (1 - x) / (1 - Core);
        return Edge + (1 - Edge) * left * left;
    }

    internal string? Problem() =>
        Reach > 0 && Core is >= 0 and < 1 && Edge is >= 0 and <= 1 && Variation is >= 0 and < 1 && KnockOutShare is >= 0 and <= 1
            && float.IsFinite(Blunt + Cut + Fling + Damage + Impulse) && Blunt >= 0 && Cut >= 0 && Fling >= 0
            ? null
            : "A blast needs a reach, a core and a variation under 1, an edge and a knock-out share of 0 to 1, and no negative damage or fling.";
    /// <summary>
    /// The speed a rider is thrown at (units per second, times 0.7 to 1.3), and one at the point (by its share further out).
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
/// The side of a vehicle's deck a ramp is hinged at and lowered from (<see cref="RampDefinition.Side"/>).
/// </summary>
public enum RampSide : byte
{
    /// <summary>
    /// The deck's back edge, lowered backwards (the default).
    /// </summary>
    Back,
    /// <summary>
    /// The deck's front edge, lowered forwards (a landing craft's bow ramp).
    /// </summary>
    Front,
    /// <summary>
    /// The deck's left edge (+x), lowered outwards to port.
    /// </summary>
    Port,
    /// <summary>
    /// The deck's right edge (-x), lowered outwards to starboard.
    /// </summary>
    Starboard,
}

/// <summary>
/// A ramp: a plate hinged along the deck's edge at <see cref="Hinge"/> (its <see cref="Side"/>: the back by default), standing up over the
/// deck's edge when raised and sloping down outwards at <see cref="Lowered"/> when lowered, made longer then until both of its free corners reach
/// the ground (the one over the deeper ground on it, the other a little into the ground; it stays a rectangle). With <see cref="Slides"/> it is
/// stowed flat inside the body instead and slides out before it tilts down; a <see cref="Gate"/> closes the deck's gap while it is stowed, and with
/// <see cref="Kneel"/> the body sinks on its springs as it lowers. Its driver raises and lowers it; the vehicle drives only with all of its ramps
/// fully raised, and a ramp lowers only while the vehicle stands. Its geometry is a back ramp's turned about its hinge by <see cref="Yaw"/>.
/// </summary>
/// <param name="Hinge">The middle of the hinge line in the vehicle's space (on the deck's edge at its side).</param>
/// <param name="Width">The plate's width along its hinge (units): give it the widest vehicle that is to take it and about half a metre each side
/// (one without <see cref="DeckWays.SideGap"/> each side doesn't fit).</param>
/// <param name="Length">The plate's length from the hinge to its free edge (units): before it is made longer to reach the ground, or a sliding
/// plate's whole length.</param>
public sealed record RampDefinition(Vector3 Hinge, float Width, float Length)
{
    /// <summary>
    /// The share of the ramp's time its gate takes to sink, and a sliding plate to slide out, before it tilts.
    /// </summary>
    const float GateShare = 0.15f, SlideShare = 0.45f;

    /// <summary>
    /// The plate's angle below the deck when lowered (radians; it slopes down outwards); a sliding plate's steepest (it tilts only as far as the
    /// ground needs).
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
    /// turned to the ramp's side). With an <see cref="Extension"/>, the outer section only.
    /// </summary>
    public string? Mesh { get; init; }
    /// <summary>
    /// The side of the deck it is at.
    /// </summary>
    public RampSide Side { get; init; }
    /// <summary>
    /// Whether the ramp is at the front (<see cref="RampSide.Front"/>): kept for mods written before <see cref="Side"/>; setting it true sets the
    /// side to the front.
    /// </summary>
    public bool AtFront { get => Side == RampSide.Front; init => Side = value ? RampSide.Front : Side; }
    /// <summary>
    /// The ramp's id among the vehicle's, used by orders, the console and saves' readers (null or empty: its side's name in lower case,
    /// <c>back</c>, <c>front</c>, <c>port</c> or <c>starboard</c>).
    /// </summary>
    public string Id { get => _id is { Length: > 0 } id ? id : IdOf(Side); init => _id = value; }
    string? _id;
    /// <summary>
    /// Its name as the player sees it, in English (shown through <see cref="VehicleDefinition.Text"/>): the menu's verbs name it. Empty: the plain
    /// Lower ramp / Raise ramp of a vehicle with one ramp.
    /// </summary>
    public string Name { get; init; } = "";
    /// <summary>
    /// Whether the plate is stowed flat inside the body, its free edge at the hinge (raised: <see cref="Raised"/> unused), slides out its whole
    /// <see cref="Length"/> and then tilts down about the hinge until its free edge reaches the ground (at most <see cref="Lowered"/>): a long,
    /// gentle ramp that does not stand up over the vehicle. Its mesh is drawn at its own length.
    /// </summary>
    public bool Slides { get; init; }
    /// <summary>
    /// A sliding plate drawn in two telescoping sections (null: drawn whole by <see cref="Mesh"/>). Drawn only: the simulated plate stays one
    /// box of its whole length.
    /// </summary>
    public RampExtension? Extension { get; init; }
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
    /// The default <see cref="Id"/> of a ramp at <paramref name="side"/>.
    /// </summary>
    public static string IdOf(RampSide side) => side switch
    {
        RampSide.Front => "front",
        RampSide.Port => "port",
        RampSide.Starboard => "starboard",
        _ => "back",
    };

    /// <summary>
    /// The way along the vehicle's z the plate lies from its hinge when flat: -1 at the back, +1 at the front, 0 at a side (use
    /// <see cref="Outward"/>).
    /// </summary>
    public float Out => Side switch { RampSide.Front => 1, RampSide.Back => -1, _ => 0 };

    /// <summary>
    /// The turn about y (radians) from a back ramp's frame to this one's: back 0, front a half turn, port -π/2, starboard +π/2.
    /// </summary>
    public float Yaw => Side switch
    {
        RampSide.Front => MathF.PI,
        RampSide.Port => -MathF.PI / 2,
        RampSide.Starboard => MathF.PI / 2,
        _ => 0,
    };

    /// <summary>
    /// The unit vector in the vehicle's space the flat plate lies along from its hinge (outwards).
    /// </summary>
    public Vector3 Outward => Turned(-Vector3.UnitZ);

    /// <summary>
    /// The unit vector along its hinge line: a back ramp's +x turned with it (<see cref="Across"/> × <see cref="Outward"/> is up).
    /// </summary>
    public Vector3 Across => Turned(Vector3.UnitX);

    /// <summary>
    /// The turn from a back ramp's frame to this one's (<see cref="Yaw"/> about y).
    /// </summary>
    internal Quaternion Facing => Side == RampSide.Back ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitY, Yaw);

    /// <summary>
    /// A vector of a back ramp's frame turned into this ramp's (exact: the quarter turns only swap and negate).
    /// </summary>
    internal Vector3 Turned(Vector3 v) => Side switch
    {
        RampSide.Front => new Vector3(-v.X, v.Y, -v.Z),
        RampSide.Port => new Vector3(-v.Z, v.Y, v.X),
        RampSide.Starboard => new Vector3(v.Z, v.Y, -v.X),
        _ => v,
    };

    /// <summary>
    /// A vector of this ramp's frame turned back into a back ramp's (<see cref="Turned"/> undone).
    /// </summary>
    internal Vector3 Unturned(Vector3 v) => Side switch
    {
        RampSide.Front => new Vector3(-v.X, v.Y, -v.Z),
        RampSide.Port => new Vector3(v.Z, v.Y, -v.X),
        RampSide.Starboard => new Vector3(-v.Z, v.Y, v.X),
        _ => v,
    };

    /// <summary>
    /// A point of the vehicle's space in the ramp's own frame: across its hinge (x), up (y), and how far out from the hinge (-z inwards
    /// positive, as a back ramp's).
    /// </summary>
    internal Vector3 ToRamp(Vector3 local) => Unturned(local - Hinge);

    /// <summary>
    /// A point of the ramp's own frame (<see cref="ToRamp"/>) in the vehicle's space.
    /// </summary>
    internal Vector3 FromRamp(Vector3 frame) => Hinge + Turned(frame);

    /// <summary>
    /// The share of the ramp's travel (0 raised, 1 lowered) by which its gate has sunk.
    /// </summary>
    public float GateEnd => Gate is null ? 0 : GateShare;

    /// <summary>
    /// The share of the ramp's travel at which the plate starts tilting: after its gate and its slide.
    /// </summary>
    public float TiltStart => Slides ? GateEnd + SlideShare : GateEnd;

    /// <summary>
    /// How far a sliding plate has slid out at <paramref name="lowered"/> (units, 0 stowed to <see cref="Length"/>); a plate that only tilts is
    /// always out.
    /// </summary>
    public float Extended(float lowered) => Slides ? Length * Math.Clamp((Math.Clamp(lowered, 0, 1) - GateEnd) / SlideShare, 0, 1) : Length;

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
    /// (positive about x tips its free edge up; then turned to its side, <see cref="Facing"/>) and its length now.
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
            origin += Turned(new Vector3(0, 0, Length * (1 - slid)));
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
        if (Side != RampSide.Back) turn = Facing * turn;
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
        return Hinge + Turned(new Vector3(0, -gate.Sink * sunk, -gate.Thickness / 2));
    }

    /// <summary>
    /// What is wrong with the ramp on its own, or null.
    /// </summary>
    internal string? Problem()
    {
        if (!(Width > 0 && Length > 0 && Seconds > 0)) return "A ramp needs a positive width, length and time.";
        if (!(Kneel >= 0) || Slides && !(Lowered > 0) || Gate is { } g && !(g.Height > 0 && g.Thickness > 0 && g.Sink > 0))
            return "A ramp's kneel cannot be negative, a sliding one needs a positive steepest angle, and a gate a positive height, thickness and sink.";
        if (Extension is { } e && (!Slides || !(e.Overlap >= 0 && e.Drop >= 0 && e.OuterLength > e.Overlap && e.OuterLength < Length)))
            return "A ramp's sections need a sliding plate, an outer section longer than their overlap and shorter than the ramp, and no negative overlap or drop.";

        return null;
    }
}

/// <summary>
/// A sliding plate's two telescoping sections as drawn (<see cref="RampDefinition.Extension"/>): the outer one at the free edge
/// (<see cref="RampDefinition.Mesh"/>, <see cref="OuterLength"/> long) and the inner one (<see cref="Mesh"/>, the rest of the ramp's length and
/// the <see cref="Overlap"/>) under it. Both slide out together until the inner one is out of the slot, then the outer one goes on alone.
/// Drawn only: the simulated plate is one box.
/// </summary>
/// <param name="Mesh">The inner section's mesh, as the ramp's (its origin on its hinge-side end's middle, top surface, lying along -z).</param>
/// <param name="OuterLength">The outer section's length (units).</param>
public sealed record RampExtension(string Mesh, float OuterLength)
{
    /// <summary>
    /// How far the sections overlap fully out (units).
    /// </summary>
    public float Overlap { get; init; } = 8;
    /// <summary>
    /// How far under the outer section the inner one is drawn (units).
    /// </summary>
    public float Drop { get; init; } = 3;

    /// <summary>
    /// The inner section's length for a ramp <paramref name="length"/> long.
    /// </summary>
    public float InnerLength(float length) => length - OuterLength + Overlap;

    /// <summary>
    /// Each section's hinge-side end and its free end, as distances from the hinge out along the plate (negative: inside the slot), for the plate
    /// slid <paramref name="extended"/> out (0 to <paramref name="length"/>): the outer's free end at <paramref name="extended"/>; the inner's
    /// with it until the inner is fully out, then its hinge-side end at the hinge.
    /// </summary>
    public ((float From, float To) Outer, (float From, float To) Inner) Sections(float extended, float length)
    {
        float e = Math.Clamp(extended, 0, length), inner = InnerLength(length);
        var outer = (e - OuterLength, e);
        return (outer, e <= inner ? (e - inner, e) : (0, inner));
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
    /// Its thickness along the ramp's way out (units).
    /// </summary>
    public float Thickness { get; init; } = 2;
    /// <summary>
    /// How far it sinks (units): enough for its top to clear the plate sliding out over it.
    /// </summary>
    public float Sink { get; init; }
    /// <summary>
    /// Its mesh, its origin at its bottom's middle, standing up along y, the ramp's width across x (turned to the ramp's side; null: none drawn).
    /// </summary>
    public string? Mesh { get; init; }
}

/// <summary>
/// The deck characters stand and walk on: a rectangle of the vehicle's space at <see cref="Height"/>, fenced round but
/// for the ramps' gaps, with raised parts of its own (<see cref="Levels"/>). Body boxes standing on it (a cabin) are kept clear.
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
    public bool Holds(Vector3 local, float reach = 6) => FloorAt(new Vector2(local.X, local.Z)) is { } floor && MathF.Abs(local.Y - floor) <= reach;

    /// <summary>
    /// The deck's raised parts and the slopes up to them (empty: one flat deck at <see cref="Height"/>). Each replaces the floor under it (a later
    /// one the earlier ones); together with the rectangle and the pockets they are the deck. A vehicle ordered onto a raised part drives up the
    /// slope when it fits there (<see cref="VehicleDeckRoutes"/>).
    /// </summary>
    public IReadOnlyList<DeckLevel> Levels { get; init; } = [];
    /// <summary>
    /// The largest step between neighbouring floors walked and driven over without a rail (units).
    /// </summary>
    public float Step { get; init; } = 3;

    /// <summary>
    /// The floor's height at the point (x, z) of the vehicle's space: the last level holding it, else <see cref="Height"/> in the rectangle or a
    /// pocket; null off the deck.
    /// </summary>
    public float? FloorAt(Vector2 xz)
    {
        for (int i = Levels.Count - 1; i >= 0; i--)
            if (Levels[i].Contains(xz)) return Levels[i].HeightAt(xz.Y);

        return new DeckArea(Min, Max).Holds(xz) || Pockets.Any(p => p.Holds(xz)) ? Height : null;
    }

    /// <summary>
    /// The floor's height at the point (x, z), or the main deck's height off it.
    /// </summary>
    internal float FloorOr(Vector2 xz) => FloorAt(xz) ?? Height;

    /// <summary>
    /// The least and greatest x and z of everything that is deck: the rectangle, its pockets and its levels.
    /// </summary>
    internal (Vector2 Min, Vector2 Max) Bounds()
    {
        var (min, max) = (Min, Max);
        foreach (var p in Pockets) (min, max) = (Vector2.Min(min, p.Min), Vector2.Max(max, p.Max));
        foreach (var l in Levels) (min, max) = (Vector2.Min(min, l.Min), Vector2.Max(max, l.Max));
        return (min, max);
    }

    /// <summary>
    /// The highest floor anywhere on the deck.
    /// </summary>
    internal float Top => Levels.Count == 0 ? Height : MathF.Max(Height, Levels.Max(l => MathF.Max(l.Aft, l.Fore)));

    /// <summary>
    /// Whether <paramref name="pocket"/> touches the rectangle's side: -1 its left, 1 its right, 0 neither.
    /// </summary>
    public int SideOf(DeckArea pocket) =>
        MathF.Abs(pocket.Max.X - Min.X) < 0.5f ? -1 : MathF.Abs(pocket.Min.X - Max.X) < 0.5f ? 1 : 0;
}

/// <summary>
/// A raised part of a deck (<see cref="DeckDefinition.Levels"/>): a rectangle of the vehicle's x and z whose floor rises evenly from its back
/// edge (<see cref="Aft"/>, at its least z) to its front edge (<see cref="Fore"/>; equal: flat). A slope up to a raised deck is a level too.
/// The vehicle's body under it is solid up to its floor.
/// </summary>
/// <param name="Min">Its least x and z (units).</param>
/// <param name="Max">Its greatest x and z (units).</param>
/// <param name="Aft">The floor's height at its back edge (the vehicle's space).</param>
/// <param name="Fore">The floor's height at its front edge.</param>
public sealed record DeckLevel(Vector2 Min, Vector2 Max, float Aft, float Fore)
{
    /// <summary>
    /// The floor's height at <paramref name="z"/> (clamped to the rectangle).
    /// </summary>
    public float HeightAt(float z) => Max.Y > Min.Y ? Aft + (Fore - Aft) * Math.Clamp((z - Min.Y) / (Max.Y - Min.Y), 0, 1) : Aft;

    /// <summary>
    /// Whether the point (x, z) lies in its rectangle.
    /// </summary>
    public bool Contains(Vector2 xz) => xz.X >= Min.X && xz.X <= Max.X && xz.Y >= Min.Y && xz.Y <= Max.Y;

    /// <summary>
    /// The floor's slope along z (radians; positive rises forward).
    /// </summary>
    public float Slope => MathF.Atan2(Fore - Aft, Max.Y - Min.Y);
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
/// A navigation light of a vehicle (a ship's red and green sidelights, its white masthead or stern light, an aircraft's wing lights): a
/// coloured glow shining at night while anybody is aboard (a seat or the deck), seen only within its arc (<see cref="Facing"/>,
/// <see cref="Arc"/>; all round without one). It lights nothing round it (decided by the user: a real light coloured the deck). It is display only
/// (decided by the user): it draws no electricity, ignores the lights row, and neither the save nor the state hash knows it. <see cref="PortSide"/>,
/// <see cref="StarboardSide"/>, <see cref="Masthead"/> and <see cref="Stern"/> make the convention's lights of a power-driven vessel.
/// </summary>
/// <param name="Position">Where it shines from, in the vehicle's space: just outside its lens, so the lantern's own mesh hides no glow.</param>
/// <param name="Colour">Its colour (each channel 0 to 1): <see cref="Port"/>, <see cref="Starboard"/>, <see cref="White"/> or any other.</param>
public sealed record NavigationLight(Vector3 Position, Vector3 Colour)
{
    /// <summary>
    /// The convention's colours: red on the port side (the vehicle's left, +x), green on starboard (-x), white for a masthead or a stern light.
    /// The white is dimmed to about the green's brightness to the eye, or it outshone the sidelights.
    /// </summary>
    public static readonly Vector3 Port = new(1, 0.1f, 0.06f), Starboard = new(0.1f, 1, 0.35f), White = new(0.62f, 0.6f, 0.54f);
    /// <summary>
    /// The arcs (full angles, radians), each the convention's and <see cref="Relaxed"/> more, half of it past each edge (decided by the
    /// user: cut off exactly, a light went out too soon for the eye): the convention's are a sidelight's from dead ahead to 22.5 degrees
    /// abaft the beam on its side, a masthead light's 225 degrees round ahead, a stern light's the 135 degrees round astern the sidelights
    /// leave. So both sidelights show from nearly ahead, and a sidelight and the stern light on the quarter.
    /// </summary>
    public const float Relaxed = 30 * MathF.PI / 180;
    public const float SideArc = 112.5f * MathF.PI / 180 + Relaxed, MastheadArc = 225 * MathF.PI / 180 + Relaxed, SternArc = 135 * MathF.PI / 180 + Relaxed;
    /// <summary>
    /// The width of an arc's edge (radians), over which its glow fades out: a real lantern's cut-off.
    /// </summary>
    public const float ArcEdge = 5 * MathF.PI / 180;
    /// <summary>
    /// Its glow's size (units) and strength (a multiple of its colour, up to the engine's <c>ModEffects.MaxTint</c> of 4).
    /// </summary>
    public float GlowSize { get; init; } = 3.5f;
    public float Glow { get; init; } = 1.5f;
    /// <summary>
    /// The middle of its arc, a way in the vehicle's space (its height is ignored); null: seen all round.
    /// </summary>
    public Vector3? Facing { get; init; }
    /// <summary>
    /// Its arc's full angle round <see cref="Facing"/> (radians; a full turn or more: all round).
    /// </summary>
    public float Arc { get; init; } = MathF.Tau;

    /// <summary>
    /// A red sidelight on the port side (+x) at <paramref name="at"/>.
    /// </summary>
    public static NavigationLight PortSide(Vector3 at) => new(at, Port) { Facing = Off((SideArc - Relaxed) / 2), Arc = SideArc };
    /// <summary>
    /// A green sidelight on the starboard side (-x) at <paramref name="at"/>.
    /// </summary>
    public static NavigationLight StarboardSide(Vector3 at) => new(at, Starboard) { Facing = Off(-(SideArc - Relaxed) / 2), Arc = SideArc };
    /// <summary>
    /// A white masthead light at <paramref name="at"/>, shining ahead.
    /// </summary>
    public static NavigationLight Masthead(Vector3 at) => new(at, White) { Facing = Vector3.UnitZ, Arc = MastheadArc };
    /// <summary>
    /// A white stern light at <paramref name="at"/>, shining astern.
    /// </summary>
    public static NavigationLight Stern(Vector3 at) => new(at, White) { Facing = -Vector3.UnitZ, Arc = SternArc };

    /// <summary>
    /// The way <paramref name="angle"/> (radians) off the bow toward +x.
    /// </summary>
    static Vector3 Off(float angle) => new(MathF.Sin(angle), 0, MathF.Cos(angle));

    /// <summary>
    /// How much of its glow is seen from <paramref name="toward"/> (the way from the light to the eye, in the vehicle's space; its height
    /// ignored): 1 inside its arc, 0 outside, eased over <see cref="ArcEdge"/> across its edge. All round, or seen from straight over or under it, 1.
    /// </summary>
    public float Seen(Vector3 toward)
    {
        if (Facing is not { } facing || Arc >= MathF.Tau) return 1;
        var flat = new Vector2(toward.X, toward.Z);
        var middle = new Vector2(facing.X, facing.Z);
        if (flat.LengthSquared() < 1e-12f || middle.LengthSquared() < 1e-12f) return 1;

        float off = MathF.Abs(MathF.Atan2(middle.X * flat.Y - middle.Y * flat.X, Vector2.Dot(middle, flat)));
        float t = Math.Clamp((Arc / 2 + ArcEdge / 2 - off) / ArcEdge, 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>
    /// What is wrong with it, or null.
    /// </summary>
    internal string? Problem() =>
        !(Colour.X >= 0 && Colour.Y >= 0 && Colour.Z >= 0 && Colour.X <= 1 && Colour.Y <= 1 && Colour.Z <= 1) ? "A navigation light's colour must be 0 to 1 in each channel."
        : !(GlowSize > 0 && Glow is >= 0 and <= MaxGlow) ? "A navigation light needs a positive glow size and a glow from 0 to 4."
        : !(Arc > 0) ? "A navigation light's arc must be positive."
        : Facing is { } f && !(f.X * f.X + f.Z * f.Z > 0) ? "A navigation light's facing must point somewhere across the vehicle's level."
        : null;

    /// <summary>
    /// The most a glow is strengthened: the engine's largest effect tint.
    /// </summary>
    internal const float MaxGlow = 4;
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
    /// What it moves on: ground, water or air.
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
    /// rides at its wheels' <see cref="WheelDefinition.Rest"/>, or floats at its hull's draft; more sags it, less lifts it. A rotor craft
    /// whose engine doesn't lift it with this and full tanks is <see cref="Powerless"/>.
    /// </summary>
    public float DesignLoad { get; init; }
    /// <summary>
    /// The mass it is laden with by design, what the springs, brakes, buoyancy and the top speed are set for: <see cref="Mass"/>,
    /// <see cref="DesignLoad"/> and its tanks, water and carbon stores full (<see cref="FuelMass"/>).
    /// </summary>
    public float DesignMass => Mass + DesignLoad + FuelMass;
    /// <summary>
    /// A litre of fuel's mass and a litre of water's (kg).
    /// </summary>
    public const float FuelDensity = 0.8f, WaterDensity = 1;
    /// <summary>
    /// The litres of fuel its tanks hold: as the mod gives it, the chassis' own; as a vehicle has it (<see cref="WithInstalled"/>), with
    /// every installed component's <see cref="ComponentDefinition.Fuel"/>.
    /// </summary>
    public float FuelCapacity { get; init; }
    /// <summary>
    /// The litres of fuel its engine burns an hour at its full rated power (0: it needs no fuel): as the mod gives it, the
    /// chassis' own; as a vehicle has it, with every installed component's <see cref="ComponentDefinition.Burn"/>. The hour is the one the
    /// speeds shown go by, 3600 seconds of game time (never the game clock's, 33 times shorter), so a real engine's litres an hour make
    /// a real consumption on the way. At idle it burns <see cref="VehicleFuel.IdleShare"/> of that, at full load all of it, between them by
    /// the power it uses.
    /// </summary>
    public float Burn { get; init; }
    /// <summary>
    /// The chassis' own multiplier on what its engine burns (1: as the engine's figure), or uses of water, carbon or charge.
    /// </summary>
    public float FuelUse { get; init; } = 1;
    /// <summary>
    /// Whether it needs fuel: an engine's that burns some (steam engines and electric drives burn none). Without fuel its engine does not run
    /// (<see cref="Vehicle.Dry"/>).
    /// </summary>
    public bool Fuelled => Burn > 0 && Power is { Source: PowerSource.Engine, Steam: null, Electric: null };
    /// <summary>
    /// How many kinds of store its engine works on (<see cref="Feed"/>): fuel, or water and carbon, or its batteries; none for one that burns
    /// nothing or is driven by muscle.
    /// </summary>
    internal int Feeds => Power.Source != PowerSource.Engine ? 0 : Power.Steam is not null ? 2 : Power.Electric is not null || Burn > 0 ? 1 : 0;
    /// <summary>
    /// What its engine uses of the <paramref name="index"/>th kind of store it works on (<see cref="Feeds"/>).
    /// </summary>
    internal EngineFeed Feed(int index)
    {
        float kilowatts = Power.Watts / 1000;
        return Power switch
        {
            { Steam: { } steam } when index == 0 => new EngineFeed(FuelPool.Water, steam.Water * kilowatts * FuelUse, steam.WaterIdle),
            { Steam: { } steam } => new EngineFeed(FuelPool.Carbon, steam.Carbon * kilowatts * FuelUse, steam.CarbonIdle),
            { Electric: { } electric } => new EngineFeed(FuelPool.Battery, kilowatts / electric.Efficiency * FuelUse, 0),
            _ => new EngineFeed(FuelPool.Tanks, Burn * FuelUse, VehicleFuel.IdleShare),
        };
    }
    /// <summary>
    /// The mass of what its stores hold for an engine when they are full: fuel, water, carbon (kg). A battery's charge weighs nothing.
    /// </summary>
    public float FuelMass => FuelCapacity * FuelDensity + WaterCapacity * WaterDensity + CarbonCapacity;
    /// <summary>
    /// The litres of water, the kilograms of carbon and the kilowatt hours its stores hold together, and the most electricity its batteries
    /// charge with (units), as a vehicle has it (<see cref="WithInstalled"/>): every installed component's
    /// (<see cref="ComponentDefinition.Water"/>, <see cref="ComponentDefinition.Carbon"/>, <see cref="ComponentDefinition.Battery"/>,
    /// <see cref="ComponentDefinition.ChargeRate"/>). A chassis has no such store of its own: as the mod gives it they are 0.
    /// </summary>
    public float WaterCapacity { get; init; }
    public float CarbonCapacity { get; init; }
    public float BatteryCapacity { get; init; }
    public float ChargeRate { get; init; }
    /// <summary>
    /// The litres of fuel it carries as cargo (transport tanks): as the mod gives it, the chassis' own; as a vehicle has it, with every
    /// installed component's <see cref="ComponentDefinition.FuelCargo"/>. Its engine never burns it, workers refuel it and draw from it as its
    /// tanks' switches say (<see cref="FuelTanks"/>), and its weight is load, not part of the <see cref="DesignMass"/>.
    /// </summary>
    public float FuelCargoCapacity { get; init; }
    /// <summary>
    /// Whether any number of workers may pour into and take from its tanks and its fuel cargo at once, and each twice as fast
    /// (<see cref="VehicleRefuels.Pace"/>), else one at a time (one per built-in tank): as the mod gives it, the chassis' own; as a vehicle has
    /// it, also true where any installed component that adds to that pool is <see cref="ComponentDefinition.FuelShared"/>.
    /// </summary>
    public bool FuelShared { get; init; }
    public bool FuelCargoShared { get; init; }
    /// <summary>
    /// The same for its water and its carbon (as a vehicle has it: where any component that adds to them is <see cref="ComponentDefinition.FuelShared"/>).
    /// </summary>
    public bool WaterShared { get; init; }
    public bool CarbonShared { get; init; }
    /// <summary>
    /// The slots whose installed component is a store (a tank, one of water or carbon, a battery), with what it holds and the switches it starts
    /// with (as a vehicle has it, <see cref="WithInstalled"/>; none as the mod gives it): the stores the player sets the switches of
    /// (<see cref="Vehicle.Taps"/>). The chassis' own tank is no slot's and has no item: refuelled, never drawn from, burnt last
    /// (<see cref="FuelTanks"/>).
    /// </summary>
    public IReadOnlyList<FuelSlot> FuelSlots { get; init; } = [];
    /// <summary>
    /// The tanks the chassis' own regular fuel lies in, named and placed (none: one tank, unnamed): their litres add up to its own
    /// <see cref="FuelCapacity"/>. Each is a tank of its own, with its litres and its switches (<see cref="Vehicle.BuiltIn"/>,
    /// <see cref="Vehicle.BuiltInTaps"/>: used, taking, not giving to start with), shown on the window's Fuel tab as a fuel slot's tank is; the
    /// ones worked together (burnt, filled or drawn from) share the litres by what each holds or has room for, so tanks equally full stay so
    /// (<see cref="FuelTanks"/>). Their pool takes one worker per tank at once unless it is shared (<see cref="FuelShared"/>).
    /// </summary>
    public IReadOnlyList<BuiltInTank> BuiltInTanks { get; init; } = [];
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
    /// Its own weapon stations (its components add theirs, <see cref="ComponentDefinition.Weapons"/>): each a mount for a weapon or an arm
    /// that carries some, worked by one of its seats' riders or its driver. As it has them now: <see cref="Stations"/>.
    /// </summary>
    public IReadOnlyList<WeaponStationDefinition> Weapons { get; init; } = [];
    /// <summary>
    /// The room for ammunition of its own (null: <see cref="AmmoStoreDefinition.Default"/> when it has <see cref="Weapons"/> of its own, none
    /// without). With its components' (<see cref="ComponentDefinition.AmmoStore"/>): <see cref="AmmoGrid"/>.
    /// </summary>
    public AmmoStoreDefinition? AmmoStore { get; init; }
    /// <summary>
    /// Its ammo store as fitted (null: none): one grid of its own room and that of every installed component that brings some, as wide as
    /// the widest and their heights added (<see cref="AmmoStoreDefinition.Join"/>). Its weapons take their ammunition from it alone, and it
    /// takes nothing but ammunition.
    /// </summary>
    public AmmoStoreDefinition? AmmoGrid => Plain is null ? AmmoStoreDefinition.Of(AmmoStore, Weapons) : FittedAmmo;
    /// <summary>
    /// <see cref="AmmoGrid"/> of a definition made with its components (<see cref="WithInstalled"/>).
    /// </summary>
    AmmoStoreDefinition? FittedAmmo { get; init; }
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
    /// What it makes in ideal conditions (units per second; 10 units a metre): flat hard ground, still air or calm water, its design mass,
    /// full power. A figure, no limit: nothing in the physics holds a vehicle to it but a puller's pace (muscle power), where it is that pace.
    /// As a vehicle has it, it is worked out of its power where <see cref="TopSpeeds"/> says so; a wheeled vehicle or a rotor craft given
    /// one and no <see cref="Resistance"/> gets the resistance its power makes it at (<see cref="TopSpeeds.Resolved"/>).
    /// </summary>
    public float TopSpeed { get; init; } = 160;
    /// <summary>
    /// How fast the drive takes a ground vehicle backwards at most, as a share of its <see cref="TopSpeed"/> (over 0, at most 1: as fast as ahead).
    /// Null: a quarter, as a car's reverse gear, and no less than 3 m/s; 3 m/s for one that balances (<see cref="Balance"/>), walked back by its
    /// rider. A walker has its own (<see cref="WalkerDefinition.BackShare"/>), and a hull's follows from its screw
    /// (<see cref="WaterHull.Astern"/>). What it comes to: <see cref="TopSpeeds.Astern"/>.
    /// </summary>
    public float? BackShare { get; init; }
    /// <summary>
    /// The brakes' deceleration on firm ground (units per second squared, 0.8 g; the tyres' grip may hold less, as a car's brakes lock its wheels).
    /// A water vehicle's: the least its brake slows it (its engine stopped, nobody paddling); a screw turning astern brakes it harder by its power (<see cref="WaterHull.Astern"/>).
    /// </summary>
    public float Braking { get; init; } = 80;
    /// <summary>
    /// The air's drag: the force at a speed is this times its square (kg per unit; about 16.7 times it is the drag area in m²). On wheels and
    /// under a rotor what resists the way is the larger of this and <see cref="Resistance"/>, so more than that lowers the top speed.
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
    /// Whether the body is armoured: built so, or as a vehicle has it, with a component that is armour installed (<see cref="ComponentDefinition.Armour"/>).
    /// The combat AI drives an armoured ground vehicle into its enemies (<see cref="CombatChoice"/>).
    /// </summary>
    public bool Armoured { get; init; }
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
    /// Its navigation lights (none: it has none), apart from its lamps: lit at night while anybody is aboard, whatever its lights row says.
    /// </summary>
    public IReadOnlyList<NavigationLight> NavigationLights { get; init; } = [];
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
    /// The mod's named fits of its slots (none: only the built-in ones, <see cref="TemplateNames"/>): what the dev tools spawn a vehicle with
    /// or refit it to. Their names may not be the built-in ones.
    /// </summary>
    public IReadOnlyList<VehicleTemplate> Templates { get; init; } = [];
    /// <summary>
    /// The picture its slots are laid out on in the vehicle window (<see cref="SlotDefinition.Point"/>): a PNG file's full
    /// path (one in the mod's folder), the vehicle seen from above with its nose up and its right side on the right, on a
    /// transparent background, drawn light on the window's panel (null: none, the slots are shown in rows).
    /// </summary>
    public string? Picture { get; init; }
    /// <summary>
    /// The picture's long side in the vehicle window, in layout pixels, within the doll's room of 660 x 500 (0: as large as leaves room
    /// for a column of boxes either side). The slots' boxes keep their size (<see cref="SlotDefinition.Box"/>), so a larger picture gives them
    /// more room on it.
    /// </summary>
    public float PictureSize { get; init; }

    /// <summary>
    /// Where the vehicle's point <paramref name="x"/> across and <paramref name="z"/> forward lies on a picture that covers
    /// <paramref name="size"/> of its space (its width and its length in units), centred on its origin: 0 to 1 from the
    /// picture's left (the vehicle's own left, +x, as seen from above with its nose up) and from its top, as <see cref="SlotDefinition.Point"/> and <see cref="SlotDefinition.Box"/> take it.
    /// </summary>
    public static Vector2 OnPicture(Vector2 size, float x, float z) => new(0.5f - x / size.X, 0.5f - z / size.Y);
    /// <summary>
    /// What holds a wheeled vehicle or a rotor craft back at speed besides rolling or hovering, as <see cref="Drag"/> is given (kg per unit:
    /// the force at a speed is this times its square): all of it (the air, its drivetrain, a rotor's own drag). Its physics meets the larger
    /// of this and <see cref="Drag"/> (<see cref="TopSpeeds.Along"/>) and its top speed is worked out of the installed power against the same.
    /// 0: the one at which its power makes the <see cref="TopSpeed"/> given.
    /// </summary>
    public float Resistance { get; init; }
    /// <summary>
    /// A ground vehicle's gearing (null: none, the drive as <see cref="Gearing"/>'s defaults without a cap): the chassis' own, or an
    /// installed component's <see cref="ComponentDefinition.Gearing"/> instead.
    /// </summary>
    public Gearing? Gearing { get; init; }
    /// <summary>
    /// The slope (degrees) a ground vehicle's pull from rest must take on dirt with its <see cref="DesignMass"/>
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
    /// The required slots that are empty, and every slot of those of which one must be filled where none is (<see cref="SlotDefinition.OneOf"/>;
    /// <see cref="WithInstalled"/>).
    /// </summary>
    public IReadOnlyList<SlotDefinition> Missing { get; init; } = [];
    /// <summary>
    /// Whether it works: nothing is <see cref="Missing"/>. One that does not is still a vehicle (its seats and its storage are used, it
    /// is struck and repaired), but it takes no drive: its engine does not start and it goes nowhere.
    /// </summary>
    public bool Operable => Missing.Count == 0;
    /// <summary>
    /// Whether its engine makes no way with what is fitted: it works (<see cref="Operable"/>) but its top speed is none
    /// (<see cref="TopSpeeds.Of"/>: what the components take leaves no power, or a rotor that does not lift what is fitted with the
    /// <see cref="DesignMass"/>). Its engine runs, and it takes no move order.
    /// </summary>
    public bool Powerless => Operable && Power.Source == PowerSource.Engine && !(TopSpeed > 0);
    /// <summary>
    /// The installed components' parts among <see cref="Parts"/>: gone from a wreck.
    /// </summary>
    public IReadOnlyList<VehiclePart> ComponentParts { get; init; } = [];
    /// <summary>
    /// Its weapon stations as it has them now (<see cref="WithInstalled"/>): its own (<see cref="Weapons"/>) and its components', each
    /// with the weapons that stand on it.
    /// </summary>
    public IReadOnlyList<WeaponStation> Stations { get; init; } = [];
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
    /// The names of the templates it has, in order: <see cref="VehicleTemplate.Bare"/> (with slots only), <see cref="VehicleTemplate.Stock"/>,
    /// then the mod's own (<see cref="Templates"/>).
    /// </summary>
    public IEnumerable<string> TemplateNames =>
        (Bare.Slots.Count > 0 ? [VehicleTemplate.Bare, VehicleTemplate.Stock] : new[] { VehicleTemplate.Stock }).Concat(Bare.Templates.Select(t => t.Name));

    /// <summary>
    /// The components of the template named <paramref name="name"/> (case aside), by slot id, as the vehicle keeps them
    /// (<see cref="Kept"/>); null when it has none of that name.
    /// </summary>
    public IReadOnlyDictionary<string, ComponentDefinition>? Template(string name)
    {
        var bare = Bare;
        if (name.Equals(VehicleTemplate.Stock, StringComparison.OrdinalIgnoreCase)) return bare.Stocked.Installed;
        if (name.Equals(VehicleTemplate.Bare, StringComparison.OrdinalIgnoreCase)) return bare.Slots.Count > 0 ? new Dictionary<string, ComponentDefinition>() : null;

        return bare.Templates.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } template ? bare.Kept(template.Components).Kept : null;
    }

    /// <summary>
    /// What the template <paramref name="name"/> puts into a spawned vehicle's ammo store and storage (<see cref="VehicleTemplate.Cargo"/>);
    /// nothing for a built-in one or no such template.
    /// </summary>
    public IReadOnlyDictionary<string, int> TemplateCargo(string name) =>
        Bare.Templates.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Cargo ?? new Dictionary<string, int>();

    /// <summary>
    /// What is wrong with the mod's templates, or null: each named as a template may be, unique and none of the built-in names, and each a
    /// fit that can be built, the slots taking every component it names.
    /// </summary>
    string? TemplateProblem()
    {
        foreach (var template in Templates)
        {
            if (!VehicleTemplate.Named(template.Name)) return $"The template '{template.Name}' needs a name of letters, digits, dashes and underscores.";
            if (TemplateNames.Count(n => n.Equals(template.Name, StringComparison.OrdinalIgnoreCase)) != 1)
                return $"The template '{template.Name}' has a name another template has.";

            if (template.Cargo.Any(c => string.IsNullOrWhiteSpace(c.Key) || c.Value < 1))
                return $"Template '{template.Name}': its cargo needs an item and a count of 1 or more.";

            var kept = Kept(template.Components).Kept;
            if (template.Components.FirstOrDefault(c => !(kept.TryGetValue(c.Key, out var has) && has.Id == c.Value.Id)) is { Key: not null } refused)
                return $"Template '{template.Name}': the slot '{refused.Key}' doesn't take '{refused.Value.Id}' (no such slot, it doesn't fit, or not beside the rest).";
            if (WithInstalled(kept).FitProblem() is { } problem) return $"Template '{template.Name}': {problem}";
        }

        return null;
    }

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
    /// as its slot has it, <see cref="SlotDefinition.Adapt"/> and <see cref="SlotDefinition.AdaptBeside"/>), the slots in their order: their weights
    /// added to the mass, their <see cref="ComponentDefinition.Watts"/> to the power, their <see cref="ComponentDefinition.Fuel"/> and
    /// <see cref="ComponentDefinition.Burn"/> to the tanks and the burn, what they hold of water, carbon and charge to those stores, the most
    /// powerful one's engine sound, their
    /// seats after the vehicle's own, their meshes at the mounts, the first inventory instead of the vehicle's and their ammo stores joined to its own. Then what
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
        var stations = bare.Weapons.Select(w => Stationed(w, "", 0, kept)).ToList();
        var ammo = AmmoStoreDefinition.Of(bare.AmmoStore, bare.Weapons);
        bool grid = false;
        float loudest = -1;
        foreach (var slot in bare.Slots)
        {
            if (!kept.TryGetValue(slot.Id, out var given))
            {
                if (slot.Required || slot.OneOf is { } several && !bare.Slots.Any(s => s.OneOf == several && kept.ContainsKey(s.Id))) missing.Add(slot);
                continue;
            }

            var tuned = Tuned(slot, given, kept);
            var adapted = slot.Adapt?.Invoke(tuned) ?? tuned;
            var component = made[slot.Id] = slot.AdaptBeside?.Invoke(adapted, kept) ?? adapted;
            stations.AddRange(component.Weapons.Select(w => Stationed(slot.Place(w), slot.Id, d.Seats.Count, kept)));
            bool heard = component.Sound is not null && component.Watts > loudest;
            if (heard) loudest = component.Watts;
            VehiclePart[] own = component.Mesh is { } mesh ? [slot.Place(new VehiclePart(mesh))] : [];
            VehiclePart[] parts = !slot.Draws ? [] : component.Parts is { } shown ? [.. shown.Select(slot.Place)] : own;
            drawn.AddRange(parts);
            debris.AddRange(slot.Draws ? parts : own);
            d = d with
            {
                Seats = [.. d.Seats, .. component.Seats.Select(slot.Place)],
                Parts = [.. d.Parts, .. parts],
                Inventory = grid ? d.Inventory : component.Inventory ?? bare.Inventory,
                Mass = d.Mass + component.Weight,
                FuelCapacity = d.FuelCapacity + component.Fuel,
                FuelCargoCapacity = d.FuelCargoCapacity + component.FuelCargo,
                FuelShared = d.FuelShared || component.Fuel > 0 && component.FuelShared,
                FuelCargoShared = d.FuelCargoShared || component.FuelCargo > 0 && component.FuelShared,
                WaterCapacity = d.WaterCapacity + component.Water,
                CarbonCapacity = d.CarbonCapacity + component.Carbon,
                BatteryCapacity = d.BatteryCapacity + component.Battery,
                ChargeRate = d.ChargeRate + component.ChargeRate,
                WaterShared = d.WaterShared || component.Water > 0 && component.FuelShared,
                CarbonShared = d.CarbonShared || component.Carbon > 0 && component.FuelShared,
                FuelSlots = component.Holds > 0
                    ? [.. d.FuelSlots, new FuelSlot(slot.Id, component.Id, component.Fuel, component.FuelCargo, FuelTanks.DefaultOf(component))
                    {
                        Water = component.Water, Carbon = component.Carbon, Battery = component.Battery, ChargeRate = component.ChargeRate,
                    }]
                    : d.FuelSlots,
                Burn = d.Burn + component.Burn,
                Power = component.Watts > 0 && d.Power.Source == PowerSource.Engine
                    ? d.Power with { Watts = d.Power.Watts + component.Watts, Generates = d.Power.Generates + component.Generates }
                    : d.Power,
                EngineSound = heard ? component.Sound : d.EngineSound,
                Gearing = component.Gearing ?? d.Gearing,
                Armoured = d.Armoured || component.Armour,
            };
            grid |= component.Inventory is not null;
            ammo = AmmoStoreDefinition.Join(ammo, component.AmmoRoom);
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

        d = TopSpeeds.Resolved(d);
        return d with
        {
            TopSpeed = TopSpeeds.Of(d), Installed = kept, Fittings = fittings, Missing = missing, ComponentParts = drawn, Debris = debris, Plain = bare,
            Stations = stations, FittedAmmo = ammo,
        };
    }

    /// <summary>
    /// <paramref name="station"/> (in the vehicle's space) as the vehicle has it: its id after <paramref name="host"/> (the slot of the
    /// component that brings it; empty: the vehicle's own), its operator's seat counted from <paramref name="firstSeat"/> (that
    /// component's first seat among the vehicle's), and on each place the weapon built in or installed among <paramref name="kept"/> in
    /// the place's slot. One of the game's turrets stands only on a plain mount: on a station's own carriage it is left out.
    /// </summary>
    static WeaponStation Stationed(WeaponStationDefinition station, string host, int firstSeat, IReadOnlyDictionary<string, ComponentDefinition> kept)
    {
        var weapons = new List<MountedWeapon>();
        for (int i = 0; i < station.Places.Count; i++)
        {
            var place = station.Places[i];
            string slot = place.Slot is null ? "" : host.Length > 0 ? SlotDefinition.FittedId(host, place.Slot) : place.Slot;
            var weapon = place.Weapon ?? (slot.Length > 0 ? kept.GetValueOrDefault(slot)?.Weapon : null);
            if (weapon is null || weapon.Building is not null && station.Carriage is not null) continue;

            weapons.Add(new MountedWeapon(weapon, place, i, slot));
        }

        string id = host.Length > 0 ? SlotDefinition.FittedId(host, station.Id) : station.Id;
        return new WeaponStation(id, station, station.Operator.IsDriver ? -1 : firstSeat + station.Operator.SeatIndex, weapons);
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
    /// The vehicle's ramps (empty: none), each at a side of its deck (<see cref="RampDefinition.Side"/>), lowered and raised one by one. The
    /// first is the one a single-ramp vehicle's orders, saves and moving parts mean.
    /// </summary>
    public IReadOnlyList<RampDefinition> Ramps { get; init; } = [];
    /// <summary>
    /// Its one ramp: the first of <see cref="Ramps"/> (null: none); setting it makes it the only one.
    /// </summary>
    public RampDefinition? Ramp { get => Ramps.Count > 0 ? Ramps[0] : null; init => Ramps = value is null ? [] : [value]; }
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
    /// The name of weapon station <paramref name="station"/> (of <see cref="Stations"/>) in the player's language: its own, else its
    /// operator's seat's (the driver's for a driver's station), else its id.
    /// </summary>
    public string StationName(int station)
    {
        var s = Stations[station];
        int seat = s.Seat >= 0 ? s.Seat : DriverSeat;
        if (s.Definition.Name is { Length: > 0 } name) return Text(name);

        return seat >= 0 && seat < Seats.Count ? SeatName(seat) : s.Id;
    }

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
    /// where another of its boxes ends further out (a sidecar's). A walker's feet don't count: with a splayed one's, it found no way
    /// through gullies it walks through.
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
        if (BackShare is { } back && !(back is > 0 and <= 1)) return "The share it backs at must be over 0 and at most 1.";
        if (Gearing?.Problem() is { } gearing) return gearing;
        if (!(PictureSize >= 0) || !float.IsFinite(PictureSize)) return "The picture's size cannot be negative.";
        if (Slots.Count == 0) return Templates.Count > 0 ? "A vehicle without slots has no templates." : WithInstalled(Installed).FitProblem();
        if (Stocked.FitProblem() is { } stocked) return $"With its stock components: {stocked}";
        if (TemplateProblem() is { } templateProblem) return templateProblem;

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
        if (Ramps.Select(r => r.Problem()).FirstOrDefault(p => p is not null) is { } rampProblem) return rampProblem;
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
        if (NavigationLights.Select(l => l.Problem()).FirstOrDefault(p => p is not null) is { } navigationProblem) return navigationProblem;
        if (!(Crashes.MinG > 0 && Crashes.RiderFullG > Crashes.RiderMinG && Crashes.BreakSpeed > 0 && Crashes.RiderBlunt >= 0
              && Crashes.VerticalShare >= 0))
            return "A crash definition needs a positive least jolt and break speed, a full rider jolt above the rider's least, "
                + "and no negative damage.";
        if (Operable && (Power.Source == PowerSource.Engine ? !(Power.Watts > 0) : !(Power.Efficiency > 0))) return "The power must be positive.";
        if (!(Power.Generates >= 0) || !(Power.UnitWatts >= 0)) return "A generator's output and its cost cannot be negative.";
        if (Power.Problem() is { } powerProblem) return powerProblem;
        if (Burn > 0 && (Power.Steam is not null || Power.Electric is not null)) return "A steam engine and an electric drive burn no fuel.";
        if (Wheels.Any(w => !(w.Watts >= 0) || !float.IsFinite(w.Watts))) return "A wheel's own power cannot be negative.";
        if (Wheels.Any(w => w.Watts > 0 && !w.Driven)) return "A wheel with power of its own must be driven.";
        if (Wheels.Sum(w => w.Watts) is > 0 and var motors && (Power.Source != PowerSource.Engine || motors > Power.Watts * 1.001f))
            return "The wheels' own power is part of an engine's: together it can't be more.";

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
        if (flight.Gas is { } gas && !(gas.Lift > 0 && gas.Spare > 0 && gas.Radius > 0 && gas.PropellerRadius > 0 && gas.LeakSink > 0 && gas.Keel > 0 && gas.Astern is > 0 and <= 1))
            return "A gas lift needs a positive lift, spare lift, radius, propeller radius, leak sink and keel, and a share astern over 0 and at most 1.";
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
        if (Ramps.Select(r => r.Id).Distinct().Count() != Ramps.Count) return "Every ramp needs an id of its own.";
        if (Deck is not { } deck)
            return Mounts.Count > 0 ? "Mount nodes need a deck." : Ramps.Any(r => r.Side is RampSide.Port or RampSide.Starboard) ? "A ramp at a side needs a deck." : null;
        if (!(deck.TiltLimit > 0 && deck.KnockOutSeconds >= 0)) return "A deck needs a positive tilt limit.";
        if (!(deck.Step > 0)) return "A deck's step must be positive.";
        var half = Size / 2;
        if (deck.Levels.Any(l => !(l.Max.X > l.Min.X && l.Max.Y > l.Min.Y) || l.Min.X < -half.X || l.Max.X > half.X || l.Min.Y < -half.Z || l.Max.Y > half.Z))
            return "A deck level needs a positive size inside the body's box.";
        if (deck.Levels.Any(l => !(l.Aft >= deck.Height && l.Fore >= deck.Height && float.IsFinite(l.Aft) && float.IsFinite(l.Fore))))
            return "A deck level's floor may not lie under the deck's height.";
        if (Ramps.FirstOrDefault(r => r.Side is RampSide.Port or RampSide.Starboard && !VehicleDeckNav.OnSideEdge(deck, r)) is { } off)
            return $"The ramp '{off.Id}' must be hinged on its side's edge of the deck, its width within the deck's length.";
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
        if (AmmoStore?.Problem() is { } ammoProblem) return ammoProblem;
        if (!(DesignLoad >= 0)) return "The design load cannot be negative.";
        if (!(FuelCapacity >= 0) || !float.IsFinite(FuelCapacity) || !(FuelCargoCapacity >= 0) || !float.IsFinite(FuelCargoCapacity) || !(Burn >= 0)
            || !float.IsFinite(Burn))
            return "The fuel capacity, the fuel cargo capacity and the burn cannot be negative.";
        if (!(FuelUse > 0) || !float.IsFinite(FuelUse)) return "The fuel use must be positive.";
        if (!Held(WaterCapacity, s => s.Water) || !Held(CarbonCapacity, s => s.Carbon) || !Held(BatteryCapacity, s => s.Battery) || !Held(ChargeRate, s => s.ChargeRate))
            return "Water, carbon and charge are held by components only: the chassis has no store of its own for them.";
        if (BuiltInTanks.Count > 0 && (BuiltInTanks.Any(t => string.IsNullOrWhiteSpace(t.Name) || !(t.Capacity > 0) || !float.IsFinite(t.Capacity)
                || !float.IsFinite(t.Position.LengthSquared()))
            || !(MathF.Abs(BuiltInTanks.Sum(t => t.Capacity) - FuelTanks.Own(this, FuelPool.Tanks)) < 0.5f)))
            return "Built-in tanks need a name, a positive capacity and a finite place, and their litres must add up to the chassis' own fuel capacity.";
        if (EngineSound?.Problem() is { } soundProblem) return soundProblem;
        if (Horn is { } horn && !(horn.Pitch is > 20 and < 4000 && horn.Interval is >= 1 and <= 4 && horn.Harmonics is >= 1 and <= 32 && horn.Reach > 0))
            return "A horn needs a pitch from 20 to 4000 Hz, an interval from 1 to 4, 1 to 32 harmonics and a positive reach.";
        if (Exhausts.Any(p => !(p.Direction.LengthSquared() > 0) || !float.IsFinite(p.Position.LengthSquared())))
            return "An exhaust pipe needs a finite end and a direction.";
        if (Smoke is { } s && !(s.IdleSize > 0 && s.FullSize > 0 && s.Idle is >= 0 and <= 1 && s.Puff >= 0
                && s.Tint.X is >= 0 and <= 4 && s.Tint.Y is >= 0 and <= 4 && s.Tint.Z is >= 0 and <= 4))
            return "An exhaust smoke needs positive sizes, an idle density from 0 to 1, a puff of 0 or more and a tint from 0 to 4.";

        return WeaponStationDefinition.Problem(Bare.Weapons, Bare.Seats, Bare.Slots);

        bool Held(float capacity, Func<FuelSlot, float> of) => MathF.Abs(capacity - FuelSlots.Sum(of)) < 0.01f;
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
        // One whose axles are driven by what lies in its slots has none driven without it.
        if (Operable && !Wheels.Any(w => w.Driven)) return "No wheel is driven.";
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
        if (!(hull.Draft > 0 && hull.Draft < Size.Y) || !(hull.Drag > 0) || !(hull.SideDrag >= 1) || !(hull.TurnRate > 0) || hull.Astern is not (> 0 and <= 1))
            return "The hull's draft must lie within the body's height, its drag, side drag and turn rate must be positive, and its share astern over 0 and at most 1.";
        if (!(hull.RampRoughness >= 0)) return "The hull's ramp roughness must not be negative.";
        if (!(hull.SeaKeeping >= 0 && float.IsFinite(hull.SeaKeeping))) return "The hull's sea keeping must not be negative.";
        if (hull.ScrewDiameter is { } diameter && !(diameter > 0 && float.IsFinite(diameter))) return "The hull's screw diameter must be positive.";
        if (hull.ScrewPitch is { } pitch && !(pitch > 0 && float.IsFinite(pitch))) return "The hull's screw pitch must be positive.";
        if (hull.Response is { } response && !(response > 0 && float.IsFinite(response))) return "The hull's response must be positive.";
        if (hull.Screw is { } screw && !(float.IsFinite(screw.X) && float.IsFinite(screw.Y) && float.IsFinite(screw.Z))) return "The hull's screw must lie at a finite point.";
        foreach (var more in hull.MoreScrews)
        {
            if (!(more.Diameter > 0 && float.IsFinite(more.Diameter))) return "The hull's screw diameter must be positive.";
            if (more.Pitch is { } morePitch && !(morePitch > 0 && float.IsFinite(morePitch))) return "The hull's screw pitch must be positive.";
            if (!Finite(more.Position)) return "The hull's screw must lie at a finite point.";
        }

        if (hull.Thrusters is { } thrusters)
        {
            if (!(thrusters.Watts >= 0 && float.IsFinite(thrusters.Watts))) return "The hull's thrusters' power must not be negative.";
            if (thrusters.Diameter is { } tunnel && !(tunnel > 0 && float.IsFinite(tunnel))) return "The hull's thrusters' diameter must be positive.";
            if (!Finite(thrusters.Bow ?? default) || !Finite(thrusters.Stern ?? default)) return "The hull's thrusters must lie at finite points.";
        }

        if (hull.Form?.Problem() is { } form) return form;
        if (hull.Anchors?.Problem() is { } anchors) return anchors;

        return null;

        static bool Finite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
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
    /// The height it flies at over the ground (units) until the player sets another (<see cref="FlightHeights"/>), and the least it keeps over
    /// anything standing on the ground (buildings, trees, rocks, other vehicles).
    /// </summary>
    public float CruiseHeight { get; init; } = 300;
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
    /// The share of its propeller's push it has backwards: backing, and braking from way ahead, for which the propeller is turned
    /// the other way at once (way backwards is braked with the whole push).
    /// </summary>
    public float Astern { get; init; } = 0.6f;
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
