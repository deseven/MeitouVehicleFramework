using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The buttons of the vehicles' dock, for all of the squad's vehicles (<see cref="SquadVehicles"/>): their crews get in, their drivers are selected.
/// Each has a key too, unbound until the player gives it one: the game's own interface has no docks.
/// </summary>
static class SquadButtons
{
    /// <summary>
    /// The keys' names on the settings' Controls page, which the engine shows through the framework's catalogues.
    /// </summary>
    internal const string EnterKey = "Squad's vehicles: everyone gets in", DriversKey = "Squad's vehicles: select all drivers";

    /// <summary>
    /// The buttons in the dock's order (<see cref="VehicleHudLayout.Buttons"/> of them); <paramref name="add"/>: the drivers join the selection.
    /// </summary>
    internal static ToolbarButton[] Of(SquadFleet fleet, bool add) => [Enter(fleet), Drivers(fleet, add)];

    internal static ToolbarButton Enter(SquadFleet fleet) => new("enter", "enter",
        !fleet.Crewed ? Texts.Tr("Get in: nobody has a seat in these vehicles as a job. Hold Shift while choosing a seat to give it as one.")
        : !fleet.Missing ? Texts.Tr("Get in: everyone who can is in already.")
        : Texts.Tr("Get in: everyone who has a seat in these vehicles as a job, even with their jobs switched off."),
        (_, tick) => [new BoardCrewsOrder([.. fleet.Vehicles.Select(s => s.Vehicle.Id)]) { Tick = tick }])
    {
        Disabled = !fleet.Missing,
    };

    internal static ToolbarButton Drivers(SquadFleet fleet, bool add) => new("drivers", "drivers",
        fleet.AtControls.Count == 0 ? Texts.Tr("Select all drivers: nobody is at the controls.")
        : Texts.Tr("Select all drivers: everyone at the controls now.") + "\n" + Texts.Tr("Shift-click: add them to the selection"),
        (_, tick) => [new SelectCommand(fleet.AtControls, Additive: add) { Tick = tick }])
    {
        Disabled = fleet.AtControls.Count == 0,
    };
}
