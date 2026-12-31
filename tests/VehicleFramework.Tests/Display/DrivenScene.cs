using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Production;
using VehicleFramework.Display;
using VehicleFramework.Tests.Definitions;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A snapshot made by hand for the HUD's tests: vehicles, the player's characters in and around them, in the order they are added, and their squads.
/// </summary>
sealed class DrivenScene
{
    readonly List<CharacterSnapshot> _characters = [];
    readonly List<VehicleSnapshot> _vehicles = [];
    readonly List<SquadView> _squads = [];

    /// <summary>
    /// The squad the squad bar shows, by its number (<see cref="Squad"/>; -1: none is chosen).
    /// </summary>
    public int ActiveSquad { get; set; } = -1;

    public WorldSnapshot Shown => new(0, [.. _characters])
    {
        Extras = [new VehicleViews([.. _vehicles])], PlayerSquads = [.. _squads], ActiveSquad = ActiveSquad,
    };

    /// <summary>
    /// What the settings' toolbar is for.
    /// </summary>
    public IReadOnlyList<DrivenVehicle> Driven => new DrivenVehicles().Of(Shown);

    /// <summary>
    /// What the vehicles' dock is for.
    /// </summary>
    public SquadFleet Fleet => new SquadVehicles().Of(Shown);

    /// <summary>
    /// A vehicle nobody is in, as <paramref name="change"/> makes it.
    /// </summary>
    public VehicleSnapshot Park(VehicleDefinition definition, Func<VehicleSnapshot, VehicleSnapshot>? change = null)
    {
        var riders = new CharacterId[definition.Seats.Count];
        Array.Fill(riders, CharacterId.None);
        var vehicle = new VehicleSnapshot(new VehicleId(_vehicles.Count + 1), definition, Vector3.Zero, Quaternion.Identity, [], riders);
        _vehicles.Add(change?.Invoke(vehicle) ?? vehicle);
        return _vehicles[^1];
    }

    public void Change(VehicleSnapshot vehicle, Func<VehicleSnapshot, VehicleSnapshot> change)
    {
        int at = _vehicles.FindIndex(v => v.Id == vehicle.Id);
        _vehicles[at] = change(_vehicles[at]);
    }

    /// <summary>
    /// A character of the player's named <paramref name="name"/>, on foot, with seat <paramref name="seat"/> of <paramref name="job"/> as a job
    /// (null: none).
    /// </summary>
    public CharacterId Add(string name, VehicleSnapshot? job = null, int seat = 0, bool selected = false)
    {
        var id = new CharacterId(_characters.Count + 1, 1);
        var c = new CharacterSnapshot(id, null, Vector3.Zero, 0, []);
        Set(c, nameof(c.Name), name);
        Set(c, nameof(c.IsPlayer), true);
        Set(c, nameof(c.Selected), selected);
        if (job is not null) Set(c, nameof(c.Jobs), new PermaJob[] { new(VehicleSeatJobs.Type, VehicleSeatJobs.Key(job.Id, seat)) });
        _characters.Add(c);
        return id;
    }

    /// <summary>
    /// A character named <paramref name="name"/> in seat <paramref name="seat"/> of <paramref name="vehicle"/>.
    /// </summary>
    public CharacterId Seat(string name, VehicleSnapshot vehicle, int seat, bool selected = true)
    {
        var id = Add(name, selected: selected);
        vehicle.Riders[seat] = id;
        return id;
    }

    /// <summary>
    /// A vehicle a selected character drives.
    /// </summary>
    public VehicleSnapshot Drive(VehicleDefinition definition, Func<VehicleSnapshot, VehicleSnapshot>? change = null)
    {
        var vehicle = Park(definition, change);
        Seat("Pilot " + vehicle.Id.Value, vehicle, definition.DriverSeat);
        return vehicle;
    }

    /// <summary>
    /// The next squad of the player's, with <paramref name="members"/> in its portraits' order; its number.
    /// </summary>
    public int Squad(params CharacterId[] members)
    {
        _squads.Add(new(10 + _squads.Count, "Squad", members));
        return _squads[^1].Id;
    }

    /// <summary>
    /// Selects <paramref name="who"/> and nobody else.
    /// </summary>
    public void Select(params CharacterId[] who)
    {
        foreach (var c in _characters) Set(c, nameof(c.Selected), who.Contains(c.Id));
    }

    public void KnockOut(CharacterId who) => Body(who, unconscious: true, dead: false);

    public void Kill(CharacterId who) => Body(who, unconscious: false, dead: true);

    void Body(CharacterId who, bool unconscious, bool dead) =>
        Set(_characters.Single(c => c.Id == who), nameof(CharacterSnapshot.Body), new BodyStatus(0, 0, 0, unconscious, dead));

    /// <summary>
    /// The engine alone fills a snapshot's characters: their setters are its own.
    /// </summary>
    static void Set(CharacterSnapshot c, string property, object? value) => typeof(CharacterSnapshot).GetProperty(property)!.SetValue(c, value);

    public static VehicleDefinition Car { get; } = TestVehicles.Car() with { Burn = 10 };

    /// <summary>
    /// A cart two pull, with a seat on it.
    /// </summary>
    public static VehicleDefinition TeamCart { get; } = TestVehicles.Car() with
    {
        Seats = [TestVehicles.Driver() with { Walks = true }, TestVehicles.Passenger("Second") with { Walks = true }, TestVehicles.Passenger("Bench")],
    };
}
