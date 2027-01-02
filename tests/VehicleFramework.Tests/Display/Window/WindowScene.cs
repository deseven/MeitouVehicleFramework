using System.Numerics;
using System.Reflection;
using Meitou.Data.Ui;
using Meitou.Modding;
using VehicleFramework.Display;
using VehicleFramework.Tests.Simulation;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The vehicle window drawn without the game: vehicles as a tick publishes them, and what the window's binding fills for one.
/// </summary>
static class WindowScene
{
    /// <summary>
    /// The width of a letter as these tests measure a text, in every font (layout pixels).
    /// </summary>
    public const float Letter = 7;

    public const string Mount = "mount", LeftSide = "left", RightSide = "right";

    static readonly WeaponDefinition s_weapon = GunWeapon.Of(new GunDefinition());

    public static readonly ComponentDefinition Gun = new("window-gun") { Name = "Machine gun", Kind = "turret", Weapon = s_weapon };

    /// <summary>
    /// An arm with two guns, worked by whoever drives.
    /// </summary>
    public static readonly ComponentDefinition Arm = new("window-arm")
    {
        Name = "Arm", Kind = "arm",
        Slots = [new SlotDefinition("inner") { Name = "Inner gun", Kind = "turret" }, new SlotDefinition("outer") { Name = "Outer gun", Kind = "turret" }],
        Weapons =
        [
            new WeaponStationDefinition("arm", default, 0)
            {
                Carriage = new CarriageDefinition(), Places = [new WeaponPlace(default) { Slot = "inner" }, new WeaponPlace(default) { Slot = "outer" }],
            },
        ],
    };

    /// <summary>
    /// A car with everything the window has a tab for but weapons: fuel, electricity, storage and slots, those for a gunner's gun and two arms among them.
    /// </summary>
    static readonly VehicleDefinition s_car = FuelTests.FuelCarDefinition with
    {
        Id = "window-car",
        Seats =
        [
            new SeatDefinition(default) { Name = "Driver", Driver = true }, new SeatDefinition(default) { Name = "Gunner" },
        ],
        Slots =
        [
            .. FuelTests.FuelCarDefinition.Slots,
            new SlotDefinition(Mount) { Name = "Mount", Kind = "turret" },
            new SlotDefinition(LeftSide) { Name = "Left side", Kind = "arm" }, new SlotDefinition(RightSide) { Name = "Right side", Kind = "arm" },
        ],
        Weapons = [WeaponStationDefinition.Mount(Mount, Mount, default, 0, WeaponOperator.Seat(1))],
    };

    public static VehicleDefinition Unarmed => s_car.Stocked;

    /// <summary>
    /// The car with a gun on its gunner's mount.
    /// </summary>
    public static VehicleDefinition Armed => Fitted((Mount, Gun));

    /// <summary>
    /// The car with two arms of two guns each, alike but for where they are.
    /// </summary>
    public static VehicleDefinition TwoArmed => Fitted((LeftSide, Arm), (LeftSide + "/inner", Gun), (LeftSide + "/outer", Gun),
        (RightSide, Arm), (RightSide + "/inner", Gun), (RightSide + "/outer", Gun));

    static VehicleDefinition Fitted(params (string Slot, ComponentDefinition Component)[] fitted) =>
        s_car.WithInstalled(new Dictionary<string, ComponentDefinition>(Unarmed.Installed.Concat(fitted.Select(f => KeyValuePair.Create(f.Slot, f.Component)))));

    /// <summary>
    /// <paramref name="d"/> with <paramref name="names"/> for its only weapons, each built into the vehicle on a station of its own named so and
    /// worked by whoever drives.
    /// </summary>
    public static VehicleDefinition BuiltIn(VehicleDefinition d, params string[] names) => (d.Bare with
    {
        Weapons =
        [
            .. names.Select((name, i) => new WeaponStationDefinition("built-" + i, default, 0)
            {
                Name = name, Carriage = new CarriageDefinition(), Places = [new WeaponPlace(default) { Weapon = s_weapon }],
            }),
        ],
    }).Stocked;

    public static WeaponView Weapon(WeaponStatus status = WeaponStatus.Ready, bool armed = true, bool atWill = true, int stored = -1, int carried = -1) =>
        new(armed, atWill, status, stored, carried);

    /// <summary>
    /// A vehicle of <paramref name="d"/> with its weapons, in its stations' order, as <paramref name="weapons"/> say (the rest ready, both switches on).
    /// </summary>
    public static VehicleSnapshot Snapshot(VehicleDefinition d, params WeaponView[] weapons)
    {
        var views = new Queue<WeaponView>(weapons);
        return new(new VehicleId(1), d, Vector3.Zero, Quaternion.Identity, [], new Meitou.Simulation.CharacterId[d.Seats.Count])
        {
            Stations =
            [
                .. d.Stations.Select(s => new StationView([], true, false, false, false, [])
                {
                    Weapons = [.. s.Weapons.Select(_ => views.TryDequeue(out var view) ? view : Weapon())],
                }),
            ],
            Stores = d.Inventory is { } grid ? [new StoreView("hold", false, grid.Width, grid.Height, 0, 0)] : [],
        };
    }

    /// <summary>
    /// What a drawing of <paramref name="v"/>, with <paramref name="others"/> about, on tab <paramref name="tab"/> fills.
    /// </summary>
    public static UiWindowBind Draw(VehicleSnapshot v, VehicleTab tab, params VehicleSnapshot[] others)
    {
        var bind = Bind(VehicleWindowLayout.Build());
        var window = new VehicleWindow(null!, null!, new EngineRevs());
        window.Act("tab:" + tab);
        window.Draw(bind, v, [v, .. others]);
        return bind;
    }

    /// <summary>
    /// The rows a drawing of <paramref name="v"/>, with <paramref name="others"/> about, shows on tab <paramref name="tab"/>, one that is only figures.
    /// </summary>
    public static (string Name, string Value)[] Rows(VehicleSnapshot v, VehicleTab tab, params VehicleSnapshot[] others)
    {
        var bindings = Draw(v, tab, others).Bindings;
        Assert.DoesNotContain(VehicleWindowLayout.FiguresPage, bindings.Hidden);
        return
        [
            .. Enumerable.Range(0, VehicleWindowLayout.Rows).Where(row => !bindings.Hidden.Contains(VehicleWindowLayout.Name(row)))
                .Select(row => (bindings.Text[VehicleWindowLayout.Name(row)], bindings.Text[VehicleWindowLayout.Value(row)])),
        ];
    }

    /// <summary>
    /// What the game gives the binding of a window of <paramref name="layout"/> at each drawing.
    /// </summary>
    public static UiWindowBind Bind(MyGuiLayout layout)
    {
        var bindings = new UiBindings();
        // The game disables every button a window's binding does not enable.
        foreach (var button in layout.Widgets.Where(w => w.Type == "Button")) bindings.Disabled.Add(button.Name);
        var bind = new UiWindowBind(bindings, new Vector2(1920, 1080), 1, speed => speed.ToString("0"));
        typeof(UiWindowBind).GetProperty("Measure", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(bind, (Func<string, string, float, Vector2>)((_, text, scale) => new Vector2(text.Length * Letter, 2 * Letter) * scale));
        return bind;
    }
}
