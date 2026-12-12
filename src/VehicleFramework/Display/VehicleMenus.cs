using System.Globalization;
using Meitou.Game.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// A vehicle's right-click rows and its selection panel. The rows, on the vehicle's menu and on a rider's (for its
/// vehicle): one per seat ("Sit: " and its name; unavailable while the seat is taken or the vehicle broken or overturned; chosen with Shift
/// held it gives the seat as a job, as the game's rows do; for one who carries somebody, "Put in: " for each free seat instead), its ramp's
/// for its driver, its lights' for one with lights, Repair while it
/// is damaged (with Shift held: the Engineer job), Recover while it lies flipped, Exit vehicle for the selected characters in it, Inventory for one with its own storage and Vehicle
/// info. The panel: its name, its speed over the ground, its engine's speed (one with an engine) and its status (Broken, else Normal), and its Condition bar.
/// </summary>
sealed class VehicleMenus(ModContext mod, VehicleDisplay display, EngineRevs revs) : IUiExtension
{
    const string Prefix = "vehicle ";

    /// <summary>
    /// Km/h for a speed in world units a second (10 units to a metre).
    /// </summary>
    internal const float UnitsPerSecondToKmh = 0.36f;

    public string Id => "vehicles";

    public void Register(UiRegistration registration)
    {
        registration.AddMenuVerbs(ObjectVerbs);
        registration.AddCharacterMenuVerbs(RiderVerbs);
    }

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
        return new UiObjectPanel(v.Definition.Text(v.Definition.Name))
        {
            Lines = PanelLines(v),
            Status = v.Destroyed ? "Destroyed" : v.Broken ? "Broken" : "Normal",
            Bad = v.Broken,
            Condition = new UiConditionRow(Texts.Tr("Condition"), Math.Clamp(v.Health, 0, 1), value, tip),
        };
    }

    List<(string, string)> PanelLines(VehicleSnapshot v)
    {
        var lines = new List<(string, string)> { (Texts.Tr("Speed:"), Texts.Tr("{1,num} km/h", (int)MathF.Round(MathF.Abs(v.Speed) * UnitsPerSecondToKmh))) };
        if (v.Definition.EngineSound is not null) lines.Add((Texts.Tr("RPM:"), VehicleWindow.Rpm(v, revs)));
        if (v.Flight is { } flight)
        {
            lines.Add((Texts.Tr("Mode:"), flight.Mode == FlightMode.Hover ? Texts.Tr("Fly and hover") : Texts.Tr("Fly and land")));
            lines.Add((Texts.Tr("Altitude:"), Texts.Tr("{1,num} m", (int)MathF.Round(MathF.Max(0, flight.Above) / 10))));
        }

        return lines;
    }

    List<UiMenuVerb> ObjectVerbs(UiMenuTargetContext context)
    {
        if (context.Target is not { Kind: UiMenuTargetKind.ModObject, Record: VehicleFrameworkMod.Id, Id: { } id }) return [];

        return Find(display.Shown, id) is { Destroyed: false } v ? Verbs(v, context.Selected, context.Tick, context.Enqueue, () => context.Shift) : [];
    }

    List<UiMenuVerb> RiderVerbs(UiMenuContext context)
    {
        var target = context.Target.Id;
        if (display.Shown?.Vehicles.FirstOrDefault(v => v.Riders.Contains(target)) is not { } vehicle) return [];

        return Verbs(vehicle, context.Selected, context.Tick, context.Enqueue, () => context.Shift);
    }

    /// <summary>
    /// The vehicle's rows for <paramref name="selected"/>; <paramref name="shift"/> is asked when a row is chosen.
    /// </summary>
    List<UiMenuVerb> Verbs(VehicleSnapshot vehicle, IReadOnlyList<CharacterId> selected, long tick, Action<SimCommand> enqueue, Func<bool> shift)
    {
        var verbs = new List<UiMenuVerb>();
        var shown = display.Shown;
        var characters = shown?.Characters.Where(c => selected.Contains(c.Id)).ToList() ?? [];
        if ((characters.FirstOrDefault(c => c.FirstSelected) ?? characters.FirstOrDefault()) is not { } lead) return verbs;

        if (lead.Carrying.IsNone) Seats(verbs, vehicle, lead, tick, enqueue, shift);
        else PutIn(verbs, vehicle, lead.Id, shown?.Characters.FirstOrDefault(c => c.Id == lead.Carrying)?.Animal ?? false, tick, enqueue);

        if (RampVerb(vehicle, selected, tick, enqueue) is { } ramp) verbs.Add(ramp);

        // Its lights: off, or back to auto.
        if (vehicle.Definition.Lights.Count > 0)
        {
            bool off = !vehicle.LightsOff;
            verbs.Add(new(off ? Texts.Tr("Turn lights off") : Texts.Tr("Turn lights on"),
                () => enqueue(new VehicleLightsOrder(vehicle.Id, off) { Tick = tick })));
        }

        // Its flight mode: what it does where it is sent.
        if (vehicle.Flight is { } flight)
        {
            var next = flight.Mode == FlightMode.Land ? FlightMode.Hover : FlightMode.Land;
            verbs.Add(new(next == FlightMode.Hover ? Texts.Tr("Set mode: fly and hover") : Texts.Tr("Set mode: fly and land"),
                () => enqueue(new FlightModeOrder(vehicle.Id, next) { Tick = tick })));
        }

        // Repair: the selected characters not seated walk to it and mend it.
        // With Shift held it is the game's Engineer job instead, as on a building.
        if (vehicle.Health < 1 && !vehicle.Destroyed)
        {
            verbs.Add(new(Texts.Tr("Repair"), () => enqueue(shift()
                ? new EngineerJobOrder([.. selected]) { Tick = tick }
                : new RepairVehicleOrder([.. selected], vehicle.Id) { Tick = tick })));
        }

        // Recover: a tilted vehicle is set upright nearby, a hull that touches the ground or lies capsized on the water.
        if (vehicle.Recoverable) verbs.Add(new(Texts.Tr("Recover"), () => enqueue(new RecoverVehicle(vehicle.Id) { Tick = tick })));

        var riders = characters.Where(c => vehicle.Riders.Contains(c.Id)).Select(c => c.Id).ToArray();
        bool walking = riders.Length > 0 && riders.All(id => Array.IndexOf(vehicle.Riders, id) is >= 0 and var s && vehicle.Definition.Seats[s].Walks);
        string exit = walking ? Texts.Tr("Let go") : Texts.Tr("Exit vehicle");
        if (riders.Length > 0) verbs.Add(new(exit, () => enqueue(new LeaveVehicleOrder(riders) { Tick = tick })));

        // Its own storage, each grid opened as a container is, and its window.
        if (vehicle.Definition.Inventory is { } grids && !vehicle.Destroyed)
            for (int grid = 0; grid < grids.Count; grid++)
            {
                string storage = VehicleInventories.Key(vehicle.Id, grid);
                verbs.Add(new(grids.Count == 1 ? Texts.Tr("Inventory") : Texts.Tr("Inventory {1}", grid + 1), () => mod.Interface.OpenContainer(storage)));
            }
        verbs.Add(new(Texts.Tr("Vehicle info"), () => display.Info.Open(vehicle.Id)));
        return verbs;
    }

    /// <summary>
    /// One row per seat that takes the lead, in the seats' order (none for a wreck): the lead walks there, or moves at once when it sits in the
    /// vehicle; with Shift held as it is chosen, the lead holds the seat as a job from then on. A seat it can't sit down in now (taken, or
    /// the vehicle unusable) is unavailable: only Shift chooses it.
    /// </summary>
    static void Seats(List<UiMenuVerb> verbs, VehicleSnapshot vehicle, CharacterSnapshot lead, long tick, Action<SimCommand> enqueue, Func<bool> shift)
    {
        for (int s = 0; s < vehicle.Riders.Length && !vehicle.Destroyed; s++)
        {
            var place = vehicle.Definition.Seats[s];
            if (lead.Animal && !place.Animals) continue;

            int seat = s;
            bool free = vehicle.Riders[s].IsNone && vehicle.Usable;
            void Choose()
            {
                if (shift()) enqueue(new SeatJobOrder([lead.Id], vehicle.Id, seat) { Tick = tick });
                else if (free) enqueue(new BoardOrder([lead.Id], vehicle.Id) { SeatIndex = seat, Tick = tick });
            }

            string caption = place.Walks ? vehicle.Definition.SeatName(s) : Texts.Tr("Sit: {1}", vehicle.Definition.SeatName(s));
            verbs.Add(new UiMenuVerb(caption, Choose) { Unavailable = !free });
        }
    }

    /// <summary>
    /// For a lead who carries somebody: one row per free seat that takes the carried one (an <paramref name="animal"/> only where animals
    /// may sit; no walking seat, none while the vehicle is unusable): the lead walks there and puts it in.
    /// </summary>
    static void PutIn(List<UiMenuVerb> verbs, VehicleSnapshot vehicle, CharacterId lead, bool animal, long tick, Action<SimCommand> enqueue)
    {
        for (int s = 0; s < vehicle.Riders.Length && vehicle.Usable; s++)
        {
            var place = vehicle.Definition.Seats[s];
            if (!vehicle.Riders[s].IsNone || place.Walks || animal && !place.Animals) continue;

            int seat = s;
            verbs.Add(new UiMenuVerb(Texts.Tr("Put in: {1}", vehicle.Definition.SeatName(s)), () => enqueue(new SeatBodyOrder([lead], vehicle.Id, seat) { Tick = tick })));
        }
    }

    /// <summary>
    /// Lower ramp / Raise ramp: offered when a selected character drives the vehicle and it has a ramp; the simulation says when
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
