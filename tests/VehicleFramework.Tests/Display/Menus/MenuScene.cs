using System.Numerics;
using Meitou.Game.Ui;
using Meitou.Simulation;
using VehicleFramework.Display;
using VehicleFramework.Tests.Definitions;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// A snapshot made by hand for the menu's and the pickers' tests: one vehicle, the characters and other vehicles round it, what of them is selected, and
/// what the menu's rows did when they were chosen.
/// </summary>
sealed class MenuScene : IMenuWindows
{
    public static readonly VehicleId Vehicle = new(7);

    /// <summary>
    /// The tick the commands of a menu and of a picker are for.
    /// </summary>
    public const long Tick = 500;

    readonly List<CharacterSnapshot> _characters = [];
    readonly List<VehicleSnapshot> _others = [];
    VehicleSnapshot _vehicle;

    public MenuScene(VehicleDefinition definition) => _vehicle = Empty(Vehicle, definition);

    static VehicleSnapshot Empty(VehicleId id, VehicleDefinition definition)
    {
        var riders = new CharacterId[definition.Seats.Count];
        Array.Fill(riders, CharacterId.None);
        return new VehicleSnapshot(id, definition, Vector3.Zero, Quaternion.Identity, [], riders);
    }

    public CharacterId[] Selected { get; set; } = [];
    public bool Shift { get; set; }

    /// <summary>
    /// Whether the toolbar sets the vehicle.
    /// </summary>
    public bool OnToolbar { get; set; }

    public List<SimCommand> Sent { get; } = [];
    public List<string> Opened { get; } = [];
    public List<IPicker> Pickers { get; } = [];
    public int InfoShown { get; private set; }

    /// <summary>
    /// A character of the player's named <paramref name="name"/>, in seat <paramref name="seat"/> of the vehicle (-1: beside it), with the
    /// vehicle's seat <paramref name="job"/> as a job (-1: none).
    /// </summary>
    public CharacterId Add(string name, int seat = -1, int job = -1, bool animal = false, bool player = true, CharacterId? carrying = null)
    {
        var id = new CharacterId(_characters.Count + 1, 1);
        var c = new CharacterSnapshot(id, null, Vector3.Zero, 0, []);
        Set(c, nameof(c.Name), name);
        Set(c, nameof(c.IsPlayer), player);
        Set(c, nameof(c.Animal), animal);
        if (carrying is { } carried) Set(c, nameof(c.Carrying), carried);
        if (job >= 0) Set(c, nameof(c.Jobs), new Meitou.Simulation.Production.PermaJob[] { new(VehicleSeatJobs.Type, VehicleSeatJobs.Key(Vehicle, job)) });
        _characters.Add(c);
        if (seat >= 0) _vehicle.Riders[seat] = id;
        return id;
    }

    public void Change(Func<VehicleSnapshot, VehicleSnapshot> change) => _vehicle = change(_vehicle);

    /// <summary>
    /// Another vehicle named <paramref name="name"/> beside it, coupled as <paramref name="coupling"/> says.
    /// </summary>
    public VehicleId Park(string name, CouplingView? coupling = null)
    {
        var id = new VehicleId(Vehicle.Value + 1 + _others.Count);
        _others.Add(Empty(id, TestVehicles.Car() with { Name = name }) with { Coupling = coupling });
        return id;
    }

    public void Kill(CharacterId id) => Set(_characters.Single(c => c.Id == id), nameof(CharacterSnapshot.Body), new BodyStatus(0, 0, 0, Unconscious: false, Dead: true));

    public void Remove(CharacterId id) => _characters.RemoveAll(c => c.Id == id);

    public void PutDown(CharacterId id) => Set(_characters.Single(c => c.Id == id), nameof(CharacterSnapshot.Carrying), CharacterId.None);

    /// <summary>
    /// The engine alone fills a snapshot's characters: their setters are its own.
    /// </summary>
    static void Set(CharacterSnapshot c, string property, object? value) => typeof(CharacterSnapshot).GetProperty(property)!.SetValue(c, value);

    public WorldSnapshot Shown => new(Tick, [.. _characters]) { Extras = [new VehicleViews([_vehicle, .. _others])] };

    public PickerView View => new(Shown, Selected, Shift, Tick);

    /// <summary>
    /// The vehicle's rows for the characters selected.
    /// </summary>
    public List<UiMenuVerb> Rows() => VehicleMenuRows.Of(_vehicle, new MenuAsk(Shown, Selected, Tick, Sent.Add, () => Shift, this) { OnToolbar = OnToolbar });

    /// <summary>
    /// The rows' captions as the player reads them.
    /// </summary>
    public string[] Captions() => [.. Rows().Select(r => r.Caption.Trim())];

    public UiMenuVerb Row(string caption) => Rows().Single(r => r.Caption.Trim() == caption);

    void IMenuWindows.Pick(IPicker picker) => Pickers.Add(picker);
    void IMenuWindows.OpenContainer(string key) => Opened.Add(key);
    void IMenuWindows.ShowInfo(VehicleId vehicle) => InfoShown++;

    /// <summary>
    /// A car with a driver, a gunner at a weapon, a gunner's seat at an empty mount and a passenger's seat animals may use.
    /// </summary>
    public static VehicleDefinition ArmedCar { get; } = TestVehicles.Car() with
    {
        Seats =
        [
            TestVehicles.Driver() with { Name = "Driver" }, TestVehicles.Passenger("Bench") with { Animals = true },
            TestVehicles.Passenger("Turret"), TestVehicles.Passenger("Bare mount"),
        ],
        Stations = [Station("turret", 2, new MountedWeapon(new WeaponDefinition(new TurretWeapon()), new WeaponPlace(Vector3.Zero), 0)), Station("mount", 3)],
    };

    public const int DriverSeat = 0, Bench = 1, Turret = 2, BareMount = 3;

    static WeaponStation Station(string id, int seat, params MountedWeapon[] weapons) => new(id, new WeaponStationDefinition(id, Vector3.Zero, 0), seat, weapons);

    /// <summary>
    /// A cart with nothing but the shafts one walks in.
    /// </summary>
    public static VehicleDefinition Cart { get; } = TestVehicles.Car() with { Seats = [TestVehicles.Driver() with { Name = "Pull", Walks = true }] };
}
