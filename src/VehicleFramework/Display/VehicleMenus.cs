using System.Globalization;
using Meitou.Game.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A vehicle's right-click rows and its selection panel (README.md "Interface"). The rows, on the vehicle's menu and on a rider's (for its
/// vehicle): one per free seat ("Sit: " and its name, none while the vehicle is broken or overturned), its ramp's for its driver, its lights' for one
/// with lights, Repair while it
/// is damaged, Recover while it lies flipped, Exit vehicle for the selected characters in it, Inventory for one with its own storage and Vehicle
/// info. The panel: its name, its speed over the ground, its engine's speed (one with an engine) and its status (Broken, else Normal), and its Condition bar.
/// </summary>
sealed class VehicleMenus(ModContext mod, VehicleDisplay display, EngineRevs revs) : IUiExtension
{
    /// <summary>
    /// The prefix of a vehicle's world-object id.
    /// </summary>
    const string Prefix = "vehicle ";

    /// <summary>
    /// The extension's id.
    /// </summary>
    public string Id => "vehicles";

    /// <summary>
    /// The vehicle's rows on its own menu and on its riders'.
    /// </summary>
    public void Register(UiRegistration registration)
    {
        registration.AddMenuVerbs(ObjectVerbs);
        registration.AddCharacterMenuVerbs(RiderVerbs);
    }

    /// <summary>
    /// A vehicle's world-object id.
    /// </summary>
    internal static string ObjectId(VehicleId id) => Prefix + id.Value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The vehicle a world-object id names, in the snapshot shown; null when it is gone or the id is not a vehicle's.
    /// </summary>
    internal static VehicleSnapshot? Find(WorldSnapshot? snapshot, string id)
    {
        if (snapshot is null || !id.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        if (!int.TryParse(id.AsSpan(Prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) return null;

        return snapshot.Vehicles.FirstOrDefault(v => v.Id.Value == value);
    }

    /// <summary>
    /// A selected vehicle's panel, null once it is gone or a wreck.
    /// </summary>
    internal UiObjectPanel? Panel(string id)
    {
        if (Find(display.Shown, id) is not { Destroyed: false } v) return null;

        display.PanelAsked(v.Id);
        string value = ((int)MathF.Ceiling(v.Health * v.Definition.Health)).ToString(CultureInfo.InvariantCulture);
        string tip = v.Destroyed ? Texts.Tr("The vehicle is destroyed and can't be repaired.")
            : v.Broken ? Texts.Tr("The vehicle is broken and needs repair.")
            : v.Health >= 1 ? Texts.Tr("The vehicle is in good condition.") : Texts.Tr("The vehicle is damaged.");
        return new UiObjectPanel(v.Definition.Name)
        {
            Lines = PanelLines(v),
            Status = v.Destroyed ? "Destroyed" : v.Broken ? "Broken" : "Normal",
            Bad = v.Broken,
            Condition = new UiConditionRow(Texts.Tr("Condition"), Math.Clamp(v.Health, 0, 1), value, tip),
        };
    }

    /// <summary>
    /// The panel's lines: its speed, and its engine's speed for one with an engine.
    /// </summary>
    List<(string, string)> PanelLines(VehicleSnapshot v)
    {
        var lines = new List<(string, string)> { (Texts.Tr("Speed:"), Texts.Tr("{1,num} km/h", (int)MathF.Round(MathF.Abs(v.Speed) * 0.36f))) };
        if (v.Definition.EngineSound is not null) lines.Add((Texts.Tr("RPM:"), VehicleInfoWindow.Rpm(v, revs)));
        if (v.Flight is { } flight)
        {
            lines.Add((Texts.Tr("Mode:"), flight.Mode == FlightMode.Hover ? Texts.Tr("Fly and hover") : Texts.Tr("Fly and land")));
            lines.Add((Texts.Tr("Height:"), Texts.Tr("{1,num} m", (int)MathF.Round(MathF.Max(0, flight.Above) / 10))));
        }

        return lines;
    }

    /// <summary>
    /// The rows of a vehicle's own menu.
    /// </summary>
    List<UiMenuVerb> ObjectVerbs(UiMenuTargetContext context)
    {
        if (context.Target is not { Kind: UiMenuTargetKind.ModObject, Record: VehicleFrameworkMod.Id, Id: { } id }) return [];

        return Find(display.Shown, id) is { Destroyed: false } v ? Verbs(v, context.Selected, context.Tick, context.Enqueue, context.Shift) : [];
    }

    /// <summary>
    /// A rider's vehicle's rows on the rider's menu.
    /// </summary>
    List<UiMenuVerb> RiderVerbs(UiMenuContext context)
    {
        var target = context.Target.Id;
        if (display.Shown?.Vehicles.FirstOrDefault(v => v.Riders.Contains(target)) is not { } vehicle) return [];

        return Verbs(vehicle, context.Selected, context.Tick, context.Enqueue, context.Shift);
    }

    /// <summary>
    /// The vehicle's rows for <paramref name="selected"/>; with <paramref name="shift"/> held, its seats as jobs instead.
    /// </summary>
    List<UiMenuVerb> Verbs(VehicleSnapshot vehicle, IReadOnlyList<CharacterId> selected, long tick, Action<SimCommand> enqueue, bool shift)
    {
        var verbs = new List<UiMenuVerb>();
        var shown = display.Shown;
        var characters = shown?.Characters.Where(c => selected.Contains(c.Id)).ToList() ?? [];
        if ((characters.FirstOrDefault(c => c.FirstSelected) ?? characters.FirstOrDefault()) is not { } lead) return verbs;

        // With Shift held the menu gives jobs, as the game's does (README.md "Seat jobs"): a row per seat, and nothing else.
        if (shift)
        {
            SeatJobs(verbs, vehicle, lead.Id, tick, enqueue);
            return verbs;
        }

        Seats(verbs, vehicle, lead.Id, tick, enqueue);
        if (RampVerb(vehicle, selected, tick, enqueue) is { } ramp) verbs.Add(ramp);

        // Its lights (README.md "Lights"): off, or back to auto.
        if (vehicle.Definition.Lights.Count > 0)
        {
            bool off = !vehicle.LightsOff;
            verbs.Add(new(off ? Texts.Tr("Turn lights off") : Texts.Tr("Turn lights on"),
                () => enqueue(new VehicleLightsOrder(vehicle.Id, off) { Tick = tick })));
        }

        // Its flight mode (README.md "Flight"): what it does where it is sent.
        if (vehicle.Flight is { } flight)
        {
            var next = flight.Mode == FlightMode.Land ? FlightMode.Hover : FlightMode.Land;
            verbs.Add(new(next == FlightMode.Hover ? Texts.Tr("Set mode: fly and hover") : Texts.Tr("Set mode: fly and land"),
                () => enqueue(new FlightModeOrder(vehicle.Id, next) { Tick = tick })));
        }

        // Repair (README.md "Health"): the selected characters not seated walk to it and mend it.
        if (vehicle.Health < 1 && !vehicle.Destroyed) verbs.Add(new(Texts.Tr("Repair"), () => enqueue(new RepairVehicleOrder([.. selected], vehicle.Id) { Tick = tick })));

        // Recover (README.md "Recover"): a flipped vehicle without a deck is set back on its wheels nearby, a stranded hull on the water.
        if ((vehicle.Recoverable || vehicle.Stranded) && !vehicle.Destroyed) verbs.Add(new(Texts.Tr("Recover"), () => enqueue(new RecoverVehicle(vehicle.Id) { Tick = tick })));

        var riders = characters.Where(c => vehicle.Riders.Contains(c.Id)).Select(c => c.Id).ToArray();
        bool walking = riders.Length > 0 && riders.All(id => Array.IndexOf(vehicle.Riders, id) is >= 0 and var s && vehicle.Definition.Seats[s].Walks);
        string exit = walking ? Texts.Tr("Let go") : Texts.Tr("Exit vehicle");
        if (riders.Length > 0) verbs.Add(new(exit, () => enqueue(new LeaveVehicleOrder(riders) { Tick = tick })));

        // Its own storage (README.md "Inventory"), opened as a container is, and its info window (README.md "Vehicle info").
        string storage = VehicleInventories.Key(vehicle.Id);
        if (vehicle.Definition.Inventory is not null && !vehicle.Destroyed) verbs.Add(new(Texts.Tr("Inventory"), () => mod.Interface.OpenContainer(storage)));
        verbs.Add(new(Texts.Tr("Vehicle info"), () => display.Info.Open(vehicle.Id)));
        return verbs;
    }

    /// <summary>
    /// One row per free seat in the seats' order (none while the vehicle is unusable): the lead walks there, or moves at once when it sits in it.
    /// </summary>
    static void Seats(List<UiMenuVerb> verbs, VehicleSnapshot vehicle, CharacterId lead, long tick, Action<SimCommand> enqueue)
    {
        for (int s = 0; s < vehicle.Riders.Length && vehicle.Usable; s++)
        {
            if (!vehicle.Riders[s].IsNone) continue;

            int seat = s;
            void Sit() => enqueue(new BoardOrder([lead], vehicle.Id) { Seat = seat, Tick = tick });
            verbs.Add(new UiMenuVerb(vehicle.Definition.Seats[s].Walks ? vehicle.Definition.SeatName(s) : Texts.Tr("Sit: {1}", vehicle.Definition.SeatName(s)), Sit));
        }
    }

    /// <summary>
    /// One row per seat, taken or not (none for a destroyed vehicle): the lead holds that seat as a job from then on.
    /// </summary>
    static void SeatJobs(List<UiMenuVerb> verbs, VehicleSnapshot vehicle, CharacterId lead, long tick, Action<SimCommand> enqueue)
    {
        for (int s = 0; s < vehicle.Riders.Length && !vehicle.Destroyed; s++)
        {
            int seat = s;
            void Give() => enqueue(new SeatJobOrder([lead], vehicle.Id, seat) { Tick = tick });
            verbs.Add(new UiMenuVerb(Texts.Tr("Job: {1}", vehicle.Definition.SeatName(s)), Give));
        }
    }

    /// <summary>
    /// Lower ramp / Raise ramp (README.md "Ramp"): offered when a selected character drives the vehicle and it has a ramp; the simulation says when
    /// the rules refuse it. Null otherwise.
    /// </summary>
    static UiMenuVerb? RampVerb(VehicleSnapshot vehicle, IReadOnlyList<CharacterId> selected, long tick, Action<SimCommand> enqueue)
    {
        int driverSeat = vehicle.Definition.DriverSeat;
        if (vehicle.Definition.Ramp is null || driverSeat < 0 || !selected.Contains(vehicle.Riders[driverSeat])) return null;

        bool lower = !vehicle.RampDown;
        void Give() => enqueue(new RampOrder(vehicle.Id, lower) { Tick = tick });
        return new UiMenuVerb(lower ? Texts.Tr("Lower ramp") : Texts.Tr("Raise ramp"), Give);
    }
}
