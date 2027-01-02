using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// Where the driver of a vehicle is.
/// </summary>
enum DriverPlace
{
    /// <summary>
    /// At its controls: it takes orders.
    /// </summary>
    AtControls,
    /// <summary>
    /// Unconscious, at its controls or anywhere else.
    /// </summary>
    Down,
    /// <summary>
    /// In another seat of it, or standing on its deck.
    /// </summary>
    Aboard,
    /// <summary>
    /// In or on another vehicle.
    /// </summary>
    Elsewhere,
    OnFoot,
}

/// <summary>
/// A vehicle of the squad's and its driver: who is at its controls now, else who has them as a job.
/// </summary>
readonly record struct SquadVehicle(VehicleSnapshot Vehicle, CharacterSnapshot Driver, DriverPlace Place);

/// <summary>
/// The vehicles of the squad (<see cref="SquadVehicles"/>), in the order they are shown in, and what can be done with all of them.
/// </summary>
sealed record SquadFleet(IReadOnlyList<SquadVehicle> Vehicles)
{
    internal static readonly SquadFleet None = new([]);

    /// <summary>
    /// Who is at the controls of one, the shown squad's own first: selected in this order, they leave that squad shown (the engine shows the first one's).
    /// </summary>
    public IReadOnlyList<CharacterId> AtControls { get; init; } = [];
    /// <summary>
    /// Whether somebody alive has a seat of one of them as a job.
    /// </summary>
    public bool Crewed { get; init; }
    /// <summary>
    /// Whether one of those isn't in that seat and could get in (<see cref="BoardCrewsOrder"/>).
    /// </summary>
    public bool Missing { get; init; }
}

/// <summary>
/// The vehicles the vehicles' dock shows: those the members of the squad in the squad bar drive or have the controls of as a job, whoever is
/// selected, and after them the ones of the selected characters of other squads (decided with the user). They stand in the order of these people's
/// portraits, by who has the controls as a job, else by who is at them, so none moves when its driver gets in or out. Host thread.
/// </summary>
sealed class SquadVehicles
{
    WorldSnapshot? _shown;
    SquadFleet _fleet = SquadFleet.None;

    /// <summary>
    /// Those of <paramref name="shown"/>, found once a snapshot: the dock asks several times a frame.
    /// </summary>
    internal SquadFleet Of(WorldSnapshot shown)
    {
        if (!ReferenceEquals(shown, _shown)) (_shown, _fleet) = (shown, Find(shown));

        return _fleet;
    }

    static SquadFleet Find(WorldSnapshot shown)
    {
        if (shown.Vehicles.Count == 0) return SquadFleet.None;

        var people = shown.Characters.Where(c => c.IsPlayer).ToDictionary(c => c.Id);
        var squad = Squad(shown);
        CharacterId[] order = [.. squad, .. people.Values.Where(c => c.Selected && !squad.Contains(c.Id)).Select(c => c.Id)];
        int Rank(CharacterSnapshot c) => Array.IndexOf(order, c.Id) is >= 0 and var at ? at : int.MaxValue;

        var holders = SeatHolder.Of(shown).Where(h => h.Who.Body is not { Dead: true }).ToLookup(h => h.Vehicle);
        var found = new List<(int Rank, SquadVehicle Shown)>();
        foreach (var v in shown.Vehicles)
        {
            if (v.Destroyed) continue;

            CharacterSnapshot[] assigned = [.. holders[v.Id].Where(h => v.Definition.Drives(h.Seat)).Select(h => h.Who).OrderBy(Rank)];
            CharacterSnapshot[] seated = [.. v.Riders.Where((_, seat) => v.Definition.Drives(seat)).Select(id => people.GetValueOrDefault(id)).OfType<CharacterSnapshot>().OrderBy(Rank)];
            int rank = assigned.Concat(seated).Select(Rank).FirstOrDefault(r => r < int.MaxValue, -1);
            if (rank >= 0 && Of(shown, v, seated, assigned) is { } driven) found.Add((rank, driven));
        }

        SquadVehicle[] vehicles = [.. found.OrderBy(f => f.Rank).Select(f => f.Shown)];
        return new(vehicles)
        {
            AtControls = [.. vehicles.Where(s => s.Place == DriverPlace.AtControls).Select(s => s.Driver.Id).OrderBy(id => squad.Contains(id) ? 0 : 1)],
            Crewed = vehicles.Any(s => holders[s.Vehicle.Id].Any()),
            Missing = vehicles.Any(s => holders[s.Vehicle.Id].Any(h => Comes(shown, s.Vehicle, h))),
        };
    }

    /// <summary>
    /// The members of the squad in the squad bar, in the portraits' order: the active one, else the first selected character's, else the first (as the
    /// engine picks it).
    /// </summary>
    static IReadOnlyList<CharacterId> Squad(WorldSnapshot shown)
    {
        var lead = shown.Characters.FirstOrDefault(c => c.Selected)?.Id;
        var squad = shown.PlayerSquads.FirstOrDefault(s => s.Id == shown.ActiveSquad)
            ?? shown.PlayerSquads.FirstOrDefault(s => lead is { } id && s.Members.Contains(id)) ?? shown.PlayerSquads.FirstOrDefault();
        return squad?.Members ?? [];
    }

    /// <summary>
    /// <paramref name="v"/> with who is at its controls (a selected one before the others of a team), else who is down there, else who has them as a
    /// job (null: nobody, an animal in the seat aside).
    /// </summary>
    static SquadVehicle? Of(WorldSnapshot shown, VehicleSnapshot v, CharacterSnapshot[] seated, CharacterSnapshot[] assigned)
    {
        var driving = seated.Where(c => Array.IndexOf(v.Riders, c.Id) is var seat && !(seat < v.Passive.Length && v.Passive[seat])).OrderBy(c => c.Selected ? 0 : 1);
        if (driving.FirstOrDefault() is { } driver) return new(v, driver, DriverPlace.AtControls);
        if (Array.Find(seated, Down) is { } down) return new(v, down, DriverPlace.Down);

        return assigned.FirstOrDefault() is { } holder ? new(v, holder, Where(shown, v, holder)) : null;
    }

    static DriverPlace Where(WorldSnapshot shown, VehicleSnapshot v, CharacterSnapshot who) =>
        Down(who) ? DriverPlace.Down
        : Has(v, who.Id) ? DriverPlace.Aboard
        : shown.Vehicles.Any(other => Has(other, who.Id)) ? DriverPlace.Elsewhere
        : DriverPlace.OnFoot;

    /// <summary>
    /// Whether <paramref name="holder"/> of a seat of <paramref name="v"/> isn't in it and goes there when told to: from on foot, or from elsewhere
    /// on <paramref name="v"/> while nobody else has the seat.
    /// </summary>
    static bool Comes(WorldSnapshot shown, VehicleSnapshot v, SeatHolder holder) => Where(shown, v, holder.Who) switch
    {
        DriverPlace.OnFoot => true,
        DriverPlace.Aboard => holder.Seat < v.Riders.Length && v.Riders[holder.Seat].IsNone,
        _ => false,
    };

    static bool Has(VehicleSnapshot v, CharacterId who) => v.Riders.Contains(who) || v.Aboard.Contains(who);

    static bool Down(CharacterSnapshot who) => who.Body is { Unconscious: true };
}
