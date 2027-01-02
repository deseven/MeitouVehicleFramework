namespace VehicleFramework.Vehicles;

/// <summary>
/// A named set of components a vehicle is fitted with all at once (<see cref="VehicleDefinition.Templates"/>): the dev tools spawn a
/// vehicle with one (<c>vehicle-spawn &lt;vehicle&gt;:&lt;template&gt;</c>) or refit one to it (<c>vehicle-template</c>). It is the whole
/// fit: a slot it doesn't name is left empty. Every vehicle also has <see cref="Stock"/> (its slots' stock components) and, with
/// slots, <see cref="Bare"/> (none), which a mod doesn't define.
/// </summary>
/// <param name="Name">Its name, unique to the vehicle (case aside): letters, digits, dashes and underscores. The console lists it as written.</param>
public sealed record VehicleTemplate(string Name)
{
    /// <summary>
    /// The built-in templates' names.
    /// </summary>
    public const string Bare = "bare", Stock = "stock";

    /// <summary>
    /// The component in each slot, by slot id: the vehicle's own slots, and the slots of the components it names
    /// (<see cref="SlotDefinition.FittedId"/>: an engine's upgrades, a kit's turrets). Each must be one the slot takes beside the rest.
    /// </summary>
    public IReadOnlyDictionary<string, ComponentDefinition> Components { get; init; } = new Dictionary<string, ComponentDefinition>();

    /// <summary>
    /// What a vehicle spawned with it carries, how many by item record id: ammunition in its ammo store (where it has one), anything else in its
    /// storage. A refit of a vehicle that exists leaves both alone, and what finds no room is not made.
    /// </summary>
    public IReadOnlyDictionary<string, int> Cargo { get; init; } = new Dictionary<string, int>();

    /// <summary>
    /// Whether <paramref name="name"/> may name a template.
    /// </summary>
    internal static bool Named(string name) =>
        name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
