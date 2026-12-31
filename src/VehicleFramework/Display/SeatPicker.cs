using System.Globalization;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The seats of <paramref name="vehicle"/> to pick from for <paramref name="who"/>, the one character selected, or for the
/// <paramref name="carried"/> one it carries (none: for itself): who drives, the gunners, the passengers. A free seat's button seats the
/// character; with Shift held every button gives its seat as a job, taken or not (not for a carried one). A seat that never takes the character
/// is left out. Beside each button is the portrait of who sits there, else a faded one of the player's character who has the seat as a job. It
/// goes when the vehicle or the character is gone or dead, another selection is made, or the character carries somebody else.
/// </summary>
sealed class SeatPicker(VehicleId vehicle, CharacterId who, CharacterId carried) : IPicker
{
    public PickerContent? Content(PickerView view)
    {
        if (view.Selected.Count != 1 || view.Selected[0] != who) return null;
        if (view.Vehicle(vehicle) is not { Destroyed: false } v) return null;
        if (view.Character(who) is not { } picked || Dead(picked) || picked.Carrying != carried) return null;
        if ((carried.IsNone ? picked : view.Character(carried)) is not { } sitter || Dead(sitter)) return null;

        int[] seats = [.. Enumerable.Range(0, v.Riders.Length).Where(s => Takes(v.Definition, s, sitter, !carried.IsNone)).Take(PickerLayout.Items)];
        if (seats.Length == 0) return null;

        var holders = Holders(view.Shown, v.Id);
        string title = !carried.IsNone ? Texts.Tr("Put in") : v.Riders.Contains(who) ? Texts.Tr("Change seat") : Texts.Tr("Board");
        return new PickerContent(title,
        [
            .. seats.GroupBy(s => Role(v.Definition, s)).OrderBy(g => g.Key)
                .Select(g => new PickerGroup(Heading(v.Definition, g.Key), [.. g.Select(s => Item(view, v, s, holders))])),
        ])
        {
            Portraits = true,
            Note = carried.IsNone ? Texts.Tr("Hold Shift to give the seat as a job.") : "",
        };
    }

    PickerItem Item(PickerView view, VehicleSnapshot v, int seat, Dictionary<int, CharacterSnapshot> holders)
    {
        var rider = v.Riders[seat];
        var holder = rider.IsNone ? holders.GetValueOrDefault(seat) : null;
        return new PickerItem(seat.ToString(CultureInfo.InvariantCulture), v.Definition.SeatName(seat))
        {
            Order = Order(view, v, seat),
            Face = !rider.IsNone ? new PickerFace(rider, Faded: false) : holder is not null ? new PickerFace(holder.Id, Faded: true) : null,
            Tip = holder is not null ? Texts.Tr("{1} has this seat as a job", holder.Name) : view.Character(rider)?.Name ?? "",
        };
    }

    SimCommand? Order(PickerView view, VehicleSnapshot v, int seat)
    {
        if (carried.IsNone && view.Shift) return new SeatJobOrder([who], v.Id, seat) { Tick = view.Tick };
        if (!Free(v, seat)) return null;

        return carried.IsNone
            ? new BoardOrder([who], v.Id) { SeatIndex = seat, Tick = view.Tick }
            : new SeatBodyOrder([who], v.Id, seat) { Tick = view.Tick };
    }

    /// <summary>
    /// The player's characters who have a seat of <paramref name="vehicle"/> as a job, by the seat.
    /// </summary>
    static Dictionary<int, CharacterSnapshot> Holders(WorldSnapshot shown, VehicleId vehicle)
    {
        var holders = new Dictionary<int, CharacterSnapshot>();
        foreach (var holder in SeatHolder.Of(shown))
            if (holder.Vehicle == vehicle) holders.TryAdd(holder.Seat, holder.Who);

        return holders;
    }

    /// <summary>
    /// Whether seat <paramref name="seat"/> ever takes <paramref name="sitter"/>: an animal only where animals may sit, and one who is
    /// <paramref name="carried"/> there in no walking seat.
    /// </summary>
    internal static bool Takes(VehicleDefinition d, int seat, CharacterSnapshot sitter, bool carried) =>
        (d.Seats[seat].Animals || !sitter.Animal) && !(carried && d.Seats[seat].Walks);

    /// <summary>
    /// Whether somebody could sit down in seat <paramref name="seat"/> now.
    /// </summary>
    internal static bool Free(VehicleSnapshot v, int seat) => v.Usable && v.Riders[seat].IsNone;

    internal static bool Dead(CharacterSnapshot c) => c.Body is { Dead: true };

    /// <summary>
    /// What a seat's rider does, in the order the groups stand in.
    /// </summary>
    enum SeatRole { Driver, Gunner, Passenger }

    static SeatRole Role(VehicleDefinition d, int seat) =>
        d.Drives(seat) ? SeatRole.Driver
        : d.Stations.Any(s => s.Seat == seat && s.Weapons.Count > 0) ? SeatRole.Gunner
        : SeatRole.Passenger;

    /// <summary>
    /// A group's heading. Who drives is a pilot in an aircraft and in a walker, a helmsman on a hull, a driver in any other.
    /// </summary>
    static string Heading(VehicleDefinition d, SeatRole role) => role switch
    {
        SeatRole.Gunner => Texts.Tr("Gunners"),
        SeatRole.Passenger => Texts.Tr("Passengers"),
        _ => d.Flight is not null || d.Walker is not null ? Texts.Tr("Pilot") : d.Hull is not null ? Texts.Tr("Helmsman") : Texts.Tr("Driver"),
    };
}
