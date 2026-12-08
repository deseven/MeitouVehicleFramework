using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Simulation.Items;

namespace VehicleFramework.Vehicles;

/// <summary>
/// A vehicle's installed components as the game has them: items in an inventory of the vehicle's own, apart from its storage, one
/// section per slot named by the slot's id (a component lies at its section's first cell), opened as a container by its key
/// (<see cref="Key"/>, as <see cref="VehicleInventories"/>'). That inventory is what is installed: the simulation fits the vehicle to
/// it (<see cref="VehicleFitting.Sync"/>), however an item got there. The items' records are made from the definitions
/// (<see cref="AddRecords"/>).
/// </summary>
public static class VehicleComponents
{
    /// <summary>
    /// The prefix of a components inventory's container key; no fixture id has it.
    /// </summary>
    const string Prefix = "vehicle-components:";

    /// <summary>
    /// The container key of vehicle <paramref name="id"/>'s components.
    /// </summary>
    public static string Key(VehicleId id) => Prefix + id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// An ITEM record for each of <paramref name="components"/>, from its definition: name, footprint, weight, value, its mesh (also
    /// on the ground) and its icon: the picture the mod ships as <c>icons/&lt;component id&gt;.png</c> in its folder, else one the
    /// game draws from the mesh (<see cref="ComponentDefinition.Icon"/>). Called from the mod's own data phase (<c>IModDataPhase.EditData</c>: the engine
    /// gives one only to the mod's entry type, so the framework cannot do it for its mods), with the definitions the mod registers
    /// later (<see cref="VehicleFrameworkMod.AddComponent"/>).
    /// </summary>
    public static void AddRecords(Meitou.Modding.ModDataContext data, IEnumerable<ComponentDefinition> components)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(components);
        foreach (var c in components)
        {
            if (c.Problem() is { } problem) throw new ArgumentException($"Component '{c.Id}': {problem}", nameof(components));

            var record = data.Add(c.Id, FcsRecordType.Item, c.Name);
            record.Floats["weight kg"] = c.Weight;
            record.Ints["inventory footprint width"] = c.Width;
            record.Ints["inventory footprint height"] = c.Height;
            record.Ints["value"] = c.Value;
            record.Ints["stackable"] = 1;
            // A picture the mod ships is found by its name in the game's icons, which a mod's icons folder is part of.
            bool shipped = File.Exists(Path.Combine(data.Folder, IconsFolder, c.Id + IconExtension));
            record.Bools["auto icon image"] = !shipped;
            if (shipped) record.Filenames["icon"] = c.Id + IconExtension;
            if (c.Description.Length > 0) record.Strings["description"] = c.Description;
            if (c.Mesh is { Length: > 0 } mesh)
            {
                record.Filenames["mesh"] = mesh;
                record.Filenames["ground mesh"] = mesh;
            }

            // Always written: the game's own defaults frame an item whose origin lies under it, a component's mesh has it at its mount.
            var icon = c.Icon ?? new ComponentIcon();
            record.Floats["icon zoom"] = icon.Zoom;
            record.Floats["icon offset H"] = icon.OffsetH;
            record.Floats["icon offset V"] = icon.OffsetV;
            record.Floats["icon offset pitch"] = icon.Pitch;
            record.Floats["icon offset yaw"] = icon.Yaw;
            record.Floats["icon offset roll"] = icon.Roll;
        }
    }

    /// <summary>
    /// Where a mod ships its components' icons, in its own folder, and what follows the component's id in a file's name.
    /// </summary>
    public const string IconsFolder = "icons", IconExtension = ".png";

    /// <summary>
    /// Lists each of <paramref name="components"/> that names a <see cref="ComponentDefinition.PickerCategory"/> under it in the
    /// debug menu's item picker, the names as the component gives them. Called from the mod's <c>IMod.Initialize</c> with its
    /// own context.
    /// </summary>
    public static void AddPickerCategories(Meitou.Modding.ModContext context, IEnumerable<ComponentDefinition> components)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(components);
        foreach (var c in components.Where(c => c.PickerCategory.Length > 0))
            context.AddItemPickerCategory(c.Id, c.PickerCategory, c.PickerSubCategory);
    }

    /// <summary>
    /// An empty components inventory: slots only (<see cref="Sections"/>), with no grid of its own.
    /// </summary>
    internal static Inventory Make() => new(0, 0) { Limited = true };

    /// <summary>
    /// The sections of the components inventory of a vehicle fitted as <paramref name="definition"/> is, as the engine shows and
    /// fills them: one per slot it has now (<see cref="VehicleDefinition.AllSlots"/>: its installed components' own too), named by
    /// the slot's id, of the slot's size, for one item.
    /// </summary>
    internal static IReadOnlyList<ContainerSection> Sections(VehicleDefinition definition) =>
        s_sections.GetValue(definition, d => [.. d.AllSlots.Select(s => new ContainerSection(s.Id, s.Width, s.Height))]);

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VehicleDefinition, ContainerSection[]> s_sections = [];

    /// <summary>
    /// The vehicle whose components inventory <paramref name="site"/> names (never a wreck); null for any other key.
    /// </summary>
    internal static Vehicle? Of(VehicleSystem system, string site)
    {
        if (!site.StartsWith(Prefix, StringComparison.Ordinal) || !int.TryParse(site.AsSpan(Prefix.Length), out int id)) return null;

        return system.Find(new VehicleId(id)) is { Destroyed: false } v ? v : null;
    }

    /// <summary>
    /// How far from a vehicle's box (units, over the ground) a character still reaches its components.
    /// </summary>
    internal const float Reach = 30;

    /// <summary>
    /// Whether the character in <paramref name="slot"/> changes the components of the vehicle <paramref name="site"/> names from
    /// where it is: seated in it, or within <see cref="Reach"/> of its box, anywhere round it.
    /// </summary>
    internal static bool Reaches(World world, VehicleSystem system, int slot, string site)
    {
        if (Of(system, site) is not { } v) return false;
        if (world.Characters.Cold(slot)?.Riding is { } seat && seat.Vehicle == v.Id) return true;

        var local = Vector3.Transform(world.Characters.Next[slot].Position - v.Position, Quaternion.Conjugate(v.Rotation));
        var half = v.Definition.Size / 2;
        float across = MathF.Max(MathF.Abs(local.X) - half.X, 0), along = MathF.Max(MathF.Abs(local.Z) - half.Z, 0);
        return across * across + along * along <= Reach * Reach;
    }

    /// <summary>
    /// A new item of <paramref name="component"/>: the game's, from its record (<paramref name="items"/>), else (a world without the
    /// game's data, or a mod that added no record) one with what the definition says.
    /// </summary>
    internal static ItemInstance Item(ItemFactory? items, ComponentDefinition component) =>
        items?.Create(component.Id) ?? new ItemInstance
        {
            Record = component.Id,
            Name = component.Name,
            Type = FcsRecordType.Item,
            Width = component.Width,
            Height = component.Height,
            UnitWeight = component.Weight,
        };

    /// <summary>
    /// The item in <paramref name="slot"/> of <paramref name="components"/> (null: empty).
    /// </summary>
    public static ItemInstance? In(Inventory components, string slot) => components.Items.Find(i => i.Section == slot);

    /// <summary>
    /// Puts <paramref name="item"/> into <paramref name="slot"/> of <paramref name="components"/>, at its first cell.
    /// </summary>
    internal static void Put(Inventory components, string slot, ItemInstance item)
    {
        (item.Section, item.X, item.Y) = (slot, 0, 0);
        components.Items.Add(item);
    }

    /// <summary>
    /// The container <paramref name="site"/> names when it is a components inventory's key (never a wreck's): the player's, standing
    /// beside the vehicle as its storage does; null otherwise.
    /// </summary>
    internal static Locks.Fixture? Find(World world, string site)
    {
        if (world.SystemOf<VehicleSystem>() is not { } system || Of(system, site) is not { } v) return null;

        return new Locks.Fixture
        {
            Id = site,
            Building = site,
            Kind = Locks.FixtureKind.Container,
            RecordId = "",
            Owner = world.Player.Faction,
            Position = VehicleInventories.Beside(world, v),
            Contents = v.Components,
        };
    }

    /// <summary>
    /// A spot on the ground <paramref name="k"/> places along the vehicle's left side, for what is taken out of it.
    /// </summary>
    internal static Vector3 Beside(World world, Vehicle v, int k)
    {
        var at = VehicleInventories.Beside(world, v) + Vector3.Transform(new Vector3(0, 0, (k % Row - Row / 2) * Apart), v.Rotation);
        return at with { Y = world.Walkability.GroundHeight(at.X, at.Z, at.Y) };
    }

    /// <summary>
    /// How many spots the row beside a vehicle has, and how far apart they are (units).
    /// </summary>
    const int Row = 5;
    const float Apart = 8;
}
