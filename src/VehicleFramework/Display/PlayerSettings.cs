using System.Reflection;
using Meitou.Modding;

namespace VehicleFramework.Display;

/// <summary>
/// The player's choices for the whole framework: rows on the settings' Mods page, kept by the game with its own settings (by the properties' names,
/// so a renamed one loses what was chosen). One object holds them all, since the engine takes one from a mod. The HUD docks' own are kept the same way
/// but are no rows there: they are buttons beside each dock in HUD Edit Mode (<see cref="Options"/>), and only the Meitou interface has the docks.
/// A dock's place, scale and whether it is there are the engine's to keep.
/// </summary>
sealed class PlayerSettings
{
    /// <summary>
    /// The titles the settings are grouped under; the last two are the docks' own.
    /// </summary>
    internal const string Behaviour = "Behaviour", Effects = "Effects", Sounds = "Sounds", Status = "Vehicle status", Toolbar = "Vehicle toolbar";

    /// <summary>
    /// The loudest a group of sounds can be set to, and the step of its slider (percent).
    /// </summary>
    const int Loudest = 150, VolumeStep = 5;

    /// <summary>
    /// Read once, as the game starts (<see cref="Vehicles.FoliageCollision.Install"/>): the engine keeps the collision it has gathered, over loads too.
    /// </summary>
    [Setting("Tree and rock collisions", Hint = "Trees, boulders and ruins stop vehicles. Off: only those the game itself gives a collision do. Takes effect after a restart of the game.", SubGroup = Behaviour)]
    public bool TreeCollisions { get; set; } = true;

    /// <summary>
    /// Real seconds (<see cref="Vehicles.RoutePlanner.Ask.Limit"/>).
    /// </summary>
    [Setting("Route search limit (seconds)", Hint = "How long the search for a ground vehicle's way may take. After that the best way found so far is taken, or the order is given up.", Min = 10, Max = 120, Step = 5, SubGroup = Behaviour)]
    public int SearchLimit { get; set; } = 60;

    [Setting("Show current routes on the map", Hint = "The ways of the vehicles under way, as lines on the world map with a marker on each goal.", SubGroup = Behaviour)]
    public bool MapRoutes { get; set; } = true;

    /// <summary>
    /// The console's vehicle-debug sets this one too (<see cref="VehicleDebug"/>).
    /// </summary>
    [Setting("Developer tools", Hint = "The Vehicles window that spawns vehicles and switches cheats, the test keys and the test commands. The same as vehicle-debug in the console.", SubGroup = Behaviour)]
    public bool DeveloperTools { get => VehicleDebug.On; set => VehicleDebug.On = value; }

    [Setting("Tracks", Hint = "Tracks of tyres and belts and the footprints of walkers on soft ground. They need Ground trails in the graphics settings.", SubGroup = Effects)]
    public bool Tracks { get; set; } = true;

    [Setting("Dust", Hint = "Dust from wheels that spin or slide, and from the ground under a helicopter's rotor.", SubGroup = Effects)]
    public bool Dust { get; set; } = true;

    [Setting("Water spray", Hint = "Spray at the bow, waves breaking on the hull, and the water that side thrusters churn up.", SubGroup = Effects)]
    public bool WaterSpray { get; set; } = true;

    [Setting("Wakes", Hint = "The foam a moving hull leaves on the water.", SubGroup = Effects)]
    public bool Wakes { get; set; } = true;

    [Setting("Exhaust smoke", Hint = "Smoke from the exhausts of running engines.", SubGroup = Effects)]
    public bool ExhaustSmoke { get; set; } = true;

    [Setting("Engines (%)", Hint = "Engines and rotors.", Min = 0, Max = Loudest, Step = VolumeStep, SubGroup = Sounds)]
    public int EngineVolume { get; set; } = 100;

    [Setting("Weapons (%)", Hint = "Shots of the vehicles' own weapons. The game's turrets on a vehicle go by the game's volume.", Min = 0, Max = Loudest, Step = VolumeStep, SubGroup = Sounds)]
    public int WeaponVolume { get; set; } = 100;

    [Setting("Explosions (%)", Hint = "Exploding vehicles and shells.", Min = 0, Max = Loudest, Step = VolumeStep, SubGroup = Sounds)]
    public int ExplosionVolume { get; set; } = 100;

    [Setting("Other sounds (%)", Hint = "Horns, walkers' steps, reloading, turret motors and breakdowns.", Min = 0, Max = Loudest, Step = VolumeStep, SubGroup = Sounds)]
    public int OtherVolume { get; set; } = 100;

    /// <summary>
    /// Whether the docks' settings are rows on the Mods page: never. The engine keeps a hidden setting as any other.
    /// </summary>
    public bool DocksOnModsPage => false;

    [Setting("Vertical", Hint = "The vehicles stand one under the other instead of side by side.", SubGroup = Status, VisibleWhen = nameof(DocksOnModsPage))]
    public bool StatusVertical { get; set; } = true;

    [Setting("Compact", Hint = "One line a vehicle: its driver's name and percentages in place of the bars.", SubGroup = Status, VisibleWhen = nameof(DocksOnModsPage))]
    public bool StatusCompact { get; set; }

    [Setting("Frameless", Hint = "No plate behind it, and clicks between the vehicles reach the world.", SubGroup = Status, VisibleWhen = nameof(DocksOnModsPage))]
    public bool StatusFrameless { get; set; }

    [Setting("Vertical", Hint = "The icons stand one under the other instead of side by side.", SubGroup = Toolbar, VisibleWhen = nameof(DocksOnModsPage))]
    public bool ToolbarVertical { get; set; }

    /// <summary>
    /// What the button of a setting that is off says, where it is not the setting's own label.
    /// </summary>
    static string OffLabel(string label) => label == "Vertical" ? Texts.Tr("Horizontal") : Texts.Tr(label);

    /// <summary>
    /// The buttons of the dock with the title <paramref name="dock"/>, in the settings' order; <paramref name="group"/> is these settings as registered.
    /// </summary>
    internal static MeitouDockOption[] Options(ModSettingsGroup group, string dock) =>
    [
        .. group.Settings.Where(s => s.SubGroup == dock).Select(s => MeitouDockOption.Toggle(s.Key, s.Label, Texts.Tr(s.Hint), () => s.Get() is true,
            on => s.Set(on), onLabel: Texts.Tr(s.Label), offLabel: OffLabel(s.Label))),
    ];

    /// <summary>
    /// Every text of the settings, which the engine shows through the framework's catalogues.
    /// </summary>
    internal static IEnumerable<string> EveryText() => typeof(PlayerSettings).GetProperties().Select(p => p.GetCustomAttribute<SettingAttribute>())
        .OfType<SettingAttribute>().SelectMany(s => new[] { s.SubGroup, s.Label, s.Hint }).Distinct();
}
