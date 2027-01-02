using System.Numerics;

namespace VehicleFramework.Vehicles;

/// <summary>
/// What makes a component a weapon (<see cref="ComponentDefinition.Weapon"/>), or a weapon built into a station
/// (<see cref="WeaponPlace.Weapon"/>): what it does (<see cref="Behaviour"/>), how it stands by itself and what it looks like. The
/// framework's own: <see cref="TurretWeapon.Of"/> (one of the game's turrets) and <see cref="GunWeapon.Of"/> (a gun that shoots bolts);
/// a mod's own behaviour is an <see cref="IVehicleWeapon"/>.
/// </summary>
public sealed record WeaponDefinition(IVehicleWeapon Behaviour)
{
    /// <summary>
    /// The electricity it draws while it is worked, in the game's power units (0: none). A station gets all its armed weapons ask for or none.
    /// </summary>
    public float Draw { get; init; }
    /// <summary>
    /// One of the game's turrets (null: none): the BUILDING record whose <c>gun turret</c> it is. Its carriage and its look are that
    /// building's, turned as the game turns them; it stands only on a plain mount.
    /// </summary>
    public string? Building { get; init; }
    /// <summary>
    /// The carriage it stands on by itself, on a plain mount (null with no <see cref="Building"/>: it does not turn there).
    /// </summary>
    public CarriageDefinition? Carriage { get; init; }
    /// <summary>
    /// The weapon itself as it is drawn where it stands: its origin its place, +z along the barrel.
    /// </summary>
    public IReadOnlyList<VehiclePart> Parts { get; init; } = [];
    /// <summary>
    /// Where its shots leave, in its own space.
    /// </summary>
    public Vector3 Muzzle { get; init; }
    /// <summary>
    /// The numbers of its own it keeps between ticks (<see cref="WeaponTick.Memory"/>): saved and hashed by the framework.
    /// </summary>
    public int Memory { get; init; }
    /// <summary>
    /// What a shot sounds like (null: silent; one of the game's turrets has the game's own sound). A weapon with a <see cref="SpinSound"/>
    /// plays none of it.
    /// </summary>
    public ShotSoundDefinition? Sound { get; init; }
    /// <summary>
    /// The continuous sound of a weapon that spins (a rotary gun: its motor, and its shots as one buzz while it fires), heard while it spins
    /// or fires (<see cref="WeaponLook"/>) instead of a sound a shot (null: none).
    /// </summary>
    public SpinSoundDefinition? SpinSound { get; init; }
    /// <summary>
    /// The particle effect a shot shows at the muzzle (a <c>.pu</c> system's name; null: none), and for how long (seconds).
    /// </summary>
    public string? Flash { get; init; }
    public float FlashSeconds { get; init; } = 0.3f;
    /// <summary>
    /// The least time between two flashes of this weapon (real seconds; 0: one each tick it fires): a gun firing many shots a second shows
    /// a flash every so often, not a burst of particles a shot.
    /// </summary>
    public float FlashGap { get; init; }
    /// <summary>
    /// What of it turns about its barrel's axis with its spin (<see cref="WeaponLook.Spin"/>; a rotary gun's barrels): drawn in its own space
    /// turned about the axis along +z through <see cref="SpinAxis"/>, at <see cref="SpinRate"/> radians a second at full spin.
    /// </summary>
    public IReadOnlyList<VehiclePart> Spinning { get; init; } = [];
    public Vector3 SpinAxis { get; init; }
    public float SpinRate { get; init; } = 30;
    /// <summary>
    /// The mod's own way of drawing it and its station's carriage, from a number its behaviour gives (<see cref="WeaponLook.Pose"/>): one
    /// that folds, sinks or opens (null: drawn as the station's angles have it). The first of a station's weapons that has one poses it.
    /// </summary>
    public IWeaponPose? Pose { get; init; }
    /// <summary>
    /// The sounds of its mechanism (null: none): a round loaded as its <see cref="WeaponLook.Loads"/> rises, and a motor's hum while its
    /// <see cref="WeaponLook.Pose"/> moves.
    /// </summary>
    public MechanismSoundDefinition? Mechanism { get; init; }
    /// <summary>
    /// How its shots shake its station and the vehicle's body as they are drawn (null: not at all). Display only.
    /// </summary>
    public RecoilDefinition? Recoil { get; init; }
    /// <summary>
    /// The shells it may launch (<see cref="WeaponTick.Launch(ShellDefinition, Vector3, Vector3?)"/>): a shell is known by its id to the save only as one of a registered weapon's.
    /// </summary>
    public IReadOnlyList<ShellDefinition> Shells { get; init; } = [];
    /// <summary>
    /// The items it uses as ammunition, by record id, in the order it takes them (none: it needs none). They come from the vehicle's ammo store
    /// (<see cref="VehicleDefinition.AmmoGrid"/>, <see cref="WeaponTick.TakeAmmo()"/>), which takes these items and the game's crossbow bolts and
    /// nothing else; worked from a seat whose rider loads them (<see cref="SeatDefinition.LoadsWeapons"/>), first from what that one carries.
    /// </summary>
    public IReadOnlyList<string> Ammo { get; init; } = [];

    /// <summary>
    /// Every weapon registered: the components' and those built into the vehicles' and the components' stations.
    /// </summary>
    internal static IEnumerable<WeaponDefinition> Registered(IEnumerable<VehicleDefinition> definitions, IEnumerable<ComponentDefinition> components)
    {
        foreach (var d in definitions)
            foreach (var weapon in BuiltIn(d.Weapons)) yield return weapon;

        foreach (var c in components)
        {
            if (c.Weapon is { } weapon) yield return weapon;
            foreach (var built in BuiltIn(c.Weapons)) yield return built;
        }
    }

    static IEnumerable<WeaponDefinition> BuiltIn(IReadOnlyList<WeaponStationDefinition> stations) =>
        stations.SelectMany(s => s.Places).Select(p => p.Weapon).OfType<WeaponDefinition>();

    internal string? Problem()
    {
        if (Behaviour is null) return "A weapon needs its behaviour.";
        if (!(Draw >= 0) || Memory < 0 || Memory > 64) return "A weapon's draw cannot be negative, and it keeps at most 64 numbers.";
        if (Building is not null && string.IsNullOrWhiteSpace(Building)) return "A turret weapon needs its building.";
        if (Ammo is null || Ammo.Any(string.IsNullOrWhiteSpace)) return "A weapon's ammunition needs item record ids.";
        if (!(FlashGap >= 0) || !float.IsFinite(SpinRate) || !float.IsFinite(SpinAxis.LengthSquared())) return "A weapon's flash gap and spin need finite figures.";
        if (Shells is null || Shells.Any(s => s is null)) return "A weapon's shells need definitions.";
        if (Shells.Select(s => s.Problem()).FirstOrDefault(p => p is not null) is { } shell) return shell;
        if (Recoil?.Problem() is { } recoil) return recoil;

        return Carriage?.Problem();
    }
}

/// <summary>
/// How a weapon's shots shake what carries it (<see cref="WeaponDefinition.Recoil"/>), as drawn only: nothing of it reaches the simulation.
/// Each shot (its station's shot count rising) gives a kick that comes and settles again in a spring's swing, the kicks of a burst or a
/// ripple adding up.
/// </summary>
public sealed record RecoilDefinition
{
    /// <summary>
    /// How far a shot throws its station's aim (radians): its carriage turned and tilted as drawn, or a weapon on no carriage turned about
    /// its place; the muzzle up by this, and to a side and up or down by up to <see cref="Shake"/> of it at random.
    /// </summary>
    public float Kick { get; init; }
    public float Shake { get; init; } = 1;
    /// <summary>
    /// How far a shot pushes the vehicle's body back along the barrel (units), and how far it tips the body about its middle the way a push
    /// at the weapon's place turns it (radians).
    /// </summary>
    public float Push { get; init; }
    public float Tip { get; init; }
    /// <summary>
    /// The seconds from a shot to its kick's full swing on the station and on the body: it has settled again in about four times that.
    /// </summary>
    public float KickSeconds { get; init; } = 0.03f;
    public float BodySeconds { get; init; } = 0.15f;

    internal string? Problem() =>
        Kick >= 0 && Shake >= 0 && Push >= 0 && Tip >= 0 && float.IsFinite(Kick + Shake + Push + Tip) && KickSeconds > 0 && BodySeconds > 0
            && float.IsFinite(KickSeconds + BodySeconds)
            ? null
            : "A weapon's recoil needs finite figures, 0 or more, and its seconds over 0.";
}
