using System.Numerics;

namespace VehicleFramework.Vehicles;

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
