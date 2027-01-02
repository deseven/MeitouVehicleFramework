using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// What a picker is shown over: the snapshot on screen, the selected characters, whether Shift is held, and the tick its commands are for.
/// </summary>
sealed record PickerView(WorldSnapshot Shown, IReadOnlyList<CharacterId> Selected, bool Shift, long Tick)
{
    internal VehicleSnapshot? Vehicle(VehicleId id) => Shown.Vehicles.FirstOrDefault(v => v.Id == id);

    internal CharacterSnapshot? Character(CharacterId id) => id.IsNone ? null : Shown.Characters.FirstOrDefault(c => c.Id == id);
}

/// <summary>
/// The portrait beside a button: whose, and whether it is faded (somebody who is not there).
/// </summary>
readonly record struct PickerFace(CharacterId Who, bool Faded);

/// <summary>
/// A button of a picker: its id (what it sends), its caption, and what choosing it does, a command or a container opened; with neither it is
/// disabled.
/// </summary>
sealed record PickerItem(string Id, string Text)
{
    internal SimCommand? Order { get; init; }
    internal string? Container { get; init; }
    /// <summary>
    /// The tooltip of the button and its portrait ("": none), and the portrait (null: an empty frame).
    /// </summary>
    internal string Tip { get; init; } = "";
    internal PickerFace? Face { get; init; }

    internal bool Enabled => Order is not null || Container is not null;
}

/// <summary>
/// Buttons under a heading ("": no heading).
/// </summary>
sealed record PickerGroup(string Heading, IReadOnlyList<PickerItem> Items);

/// <summary>
/// What a picker shows now: its title, its buttons in groups, whether a portrait's frame stands beside each, and the note under them ("": none).
/// </summary>
sealed record PickerContent(string Title, IReadOnlyList<PickerGroup> Groups)
{
    internal bool Portraits { get; init; }
    internal string Note { get; init; } = "";

    internal IEnumerable<PickerItem> Items => Groups.SelectMany(g => g.Items);
}

/// <summary>
/// One thing to pick from (<see cref="VehiclePicker"/> shows it in its window): a vehicle's seat or inventory.
/// </summary>
interface IPicker
{
    /// <summary>
    /// What it shows over <paramref name="view"/>; null: it makes no sense any more, and its window closes.
    /// </summary>
    PickerContent? Content(PickerView view);
}
