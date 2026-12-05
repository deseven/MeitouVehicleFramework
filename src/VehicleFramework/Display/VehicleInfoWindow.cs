using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The Vehicle info window (README.md "Vehicle info", Meitou's): opened from a vehicle's context menu, it shows what its definition gives and
/// how it is now (condition, mass, power, speeds, seats, inventory), a dropdown per option slot that makes another choice
/// (<see cref="ConfigureVehicle"/>; a slot of one choice shows it as text), and for a vehicle with attachments a dropdown that fits another (<see cref="AttachVehicle"/>). It closes when the vehicle is gone.
/// </summary>
sealed class VehicleInfoWindow(ModContext mod, VehicleDisplay display, EngineRevs revs)
{
    /// <summary>
    /// The id the attachment dropdown gives "None".
    /// </summary>
    const string NoneId = "none";

    /// <summary>
    /// The vehicle shown (none: closed).
    /// </summary>
    VehicleId _vehicle;

    /// <summary>
    /// The window is open.
    /// </summary>
    internal bool Shown => mod.Interface.IsWindowOpen(VehicleInfoLayout.Screen);

    /// <summary>
    /// The window registered with the engine (its layout, binding and combo box).
    /// </summary>
    internal void Register() => mod.AddWindow(VehicleInfoLayout.Screen, VehicleInfoLayout.Build(), Bind, Action);

    /// <summary>
    /// Opens the window on vehicle <paramref name="vehicle"/>, centred, its combo box's choice cleared.
    /// </summary>
    internal void Open(VehicleId vehicle)
    {
        _vehicle = vehicle;
        mod.Interface.OpenWindow(VehicleInfoLayout.Screen);
    }

    /// <summary>
    /// Once a frame: the window closes once its vehicle is gone.
    /// </summary>
    internal void Sync()
    {
        if (Shown && Snapshot() is null) mod.Interface.CloseWindow(VehicleInfoLayout.Screen);
    }

    void Bind(UiWindowBind bind)
    {
        if (Snapshot() is not { } v) return;

        var b = bind.Bindings;
        float scale = bind.UiScale;
        var size = new Vector2(VehicleInfoLayout.WindowWidth, VehicleInfoLayout.WindowHeight) * scale;
        b.TemplateScale = scale;
        b.WindowPosition = new((bind.ScreenSize.X - size.X) / 2, (bind.ScreenSize.Y - size.Y) / 3);
        b.Positions[VehicleInfoLayout.Root] = new(0, 0, size.X, size.Y);
        b.Text[VehicleInfoLayout.Root] = v.Definition.Name.ToUpperInvariant();

        var rows = Rows(v, revs, bind);
        for (int r = 0; r < VehicleInfoLayout.Rows; r++)
        {
            var (name, value) = r < rows.Count ? rows[r] : ("", "");
            b.Text[VehicleInfoLayout.Name(r)] = name;
            b.Text[VehicleInfoLayout.Value(r)] = value;
        }

        BindSlots(b, v);
        BindAttachments(b, v);
    }

    /// <summary>
    /// A widget's event: an option slot's choice or an attachment picked.
    /// </summary>
    void Action(MyGuiEvent e)
    {
        if (e.Action != "select" || Snapshot() is not { } v) return;

        var slots = v.Definition.Bare.Options;
        for (int s = 0; s < slots.Count; s++)
        {
            if (e.Widget != VehicleInfoLayout.SlotCombo(s)) continue;

            if (!v.Definition.Chosen.TryGetValue(slots[s].Id, out var made) || made != e.Text)
                mod.Enqueue(new ConfigureVehicle(v.Id, slots[s].Id, e.Text) { Tick = mod.Tick });
            return;
        }

        var points = v.Definition.Bare.AttachmentPoints;
        for (int p = 0; p < points.Count && p < VehicleDefinition.MaxPoints; p++)
        {
            if (e.Widget != VehicleInfoLayout.PointCombo(p)) continue;

            string? picked = e.Text == NoneId ? null : e.Text;
            if (picked != v.Definition.Fitted.GetValueOrDefault(points[p].Id)?.Id)
                mod.Enqueue(new AttachVehicle(v.Id, picked) { Point = points[p].Id, Tick = mod.Tick });
            return;
        }
    }

    /// <summary>
    /// The rows of <paramref name="v"/>: condition, mass, power, top speed, speed, its engine's speed, seats and inventory.
    /// </summary>
    static List<(string Name, string Value)> Rows(VehicleSnapshot v, EngineRevs revs, UiWindowBind bind)
    {
        var d = v.Definition;
        string health = N(v.Health * d.Health), most = N(d.Health);
        int taken = v.Riders.Count(r => !r.IsNone);
        return
        [
            (Texts.Tr("Condition"), v.Destroyed ? Texts.Tr("Destroyed") : v.Broken ? Texts.Tr("{1} of {2}, broken", health, most) : Texts.Tr("{1} of {2}", health, most)),
            (Texts.Tr("Mass"), Texts.Tr("{1} kg (base {2}, load {3})", N(d.Mass + v.Load), N(d.Mass), N(v.Load))),
            (Texts.Tr("Power"), d.Power.Source == PowerSource.Engine ? Power(d.Power.Watts) : d.Seats.Any(s => s.Walks) ? Power(v.Watts) : Texts.Tr("Pedalled")),
            (Texts.Tr("Top speed"), d.DriverSeat >= 0 && d.Seats[d.DriverSeat].Walks ? "-" : bind.SpeedText(d.TopSpeed)),
            (Texts.Tr("Speed"), bind.SpeedText(MathF.Abs(v.Speed))),
            (Texts.Tr("RPM"), Rpm(v, revs)),
            (Texts.Tr("Seats"), Texts.Tr("{1} of {2} taken", taken, d.Seats.Count)),
            (Texts.Tr("Storage"), Storage(v)),
        ];
    }

    /// <summary>
    /// Mechanical horsepower in watts (550 ft lbf/s).
    /// </summary>
    const float WattsPerHorsepower = 745.7f;

    /// <summary>
    /// An engine's power in kW and in mechanical horsepower.
    /// </summary>
    static string Power(float watts) => Texts.Tr("{1} kW ({2} hp)", N(watts / 1000), N(watts / WattsPerHorsepower));

    /// <summary>
    /// The engine's speed, rounded to tens: off while it does not run, none for a vehicle without an engine.
    /// </summary>
    internal static string Rpm(VehicleSnapshot v, EngineRevs revs)
    {
        if (v.Definition.EngineSound is null) return Texts.Tr("None");
        if (revs.Of(v.Id) is not { } engine) return Texts.Tr("Off");

        return (MathF.Round(engine.Rpm / 10) * 10).ToString("0", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The inventory row's value: its size and how many items it holds, or none.
    /// </summary>
    static string Storage(VehicleSnapshot v)
    {
        if (v.Definition.Inventory is not { } grid || v.Destroyed) return Texts.Tr("None");

        return Texts.Tr("{1} x {2}, {3} items", grid.Width, grid.Height, v.Items);
    }

    /// <summary>
    /// A dropdown per option slot: its name, its choices by name, the one made picked; a slot of a single choice shows its name as text instead;
    /// the lines past the definition's slots hidden.
    /// </summary>
    static void BindSlots(UiBindings b, VehicleSnapshot v)
    {
        var slots = v.Definition.Bare.Options;
        for (int s = 0; s < VehicleDefinition.MaxOptionSlots; s++)
        {
            if (s >= slots.Count)
            {
                b.Hidden.Add(VehicleInfoLayout.SlotLabel(s));
                b.Hidden.Add(VehicleInfoLayout.SlotCombo(s));
                b.Hidden.Add(VehicleInfoLayout.SlotValue(s));
                continue;
            }

            var slot = slots[s];
            b.Text[VehicleInfoLayout.SlotLabel(s)] = slot.Name.Length > 0 ? slot.Name : slot.Id;
            if (slot.Choices.Count == 1)
            {
                var only = slot.Choices[0];
                b.Text[VehicleInfoLayout.SlotValue(s)] = only.Name.Length > 0 ? only.Name : only.Id;
                b.Hidden.Add(VehicleInfoLayout.SlotCombo(s));
                continue;
            }

            b.Hidden.Add(VehicleInfoLayout.SlotValue(s));
            b.Lists[VehicleInfoLayout.SlotCombo(s)] = [.. slot.Choices.Select(c => new UiListItem(c.Id, c.Name.Length > 0 ? c.Name : c.Id))];
            var made = v.Definition.Chosen.GetValueOrDefault(slot.Id);
            b.SelectedItems[VehicleInfoLayout.SlotCombo(s)] = Math.Max(0, slot.Choices.ToList().FindIndex(c => c.Id == made));
        }
    }

    /// <summary>
    /// A dropdown for each attachment point: None, then the point's attachments by name, the fitted one picked; a point the vehicle does not
    /// have is hidden.
    /// </summary>
    static void BindAttachments(UiBindings b, VehicleSnapshot v)
    {
        var points = v.Definition.Bare.AttachmentPoints;
        for (int p = 0; p < VehicleDefinition.MaxPoints; p++)
        {
            string label = VehicleInfoLayout.PointLabel(p), combo = VehicleInfoLayout.PointCombo(p);
            if (p >= points.Count)
            {
                b.Hidden.Add(label);
                b.Hidden.Add(combo);
                continue;
            }

            var attachments = points[p].Attachments;
            b.Text[label] = points[p].Name.Length > 0 ? points[p].Name : Texts.Tr("Attachment");
            // No None row for a point that is never empty.
            int first = points[p].Required ? 0 : 1;
            b.Lists[combo] =
            [
                .. first == 1 ? [new UiListItem(NoneId, Texts.Tr("None"))] : Array.Empty<UiListItem>(),
                .. attachments.Select(a => new UiListItem(a.Id, a.Name.Length > 0 ? a.Name : a.Id)),
            ];
            b.SelectedItems[combo] = v.Definition.Fitted.GetValueOrDefault(points[p].Id) is { } on
                ? attachments.ToList().FindIndex(a => a.Id == on.Id) + first
                : 0;
        }
    }

    /// <summary>
    /// The shown vehicle in this frame's snapshot, or null when it is gone.
    /// </summary>
    VehicleSnapshot? Snapshot() => _vehicle.IsNone ? null : display.Shown?.Vehicles.FirstOrDefault(v => v.Id == _vehicle);

    /// <summary>
    /// A whole number, invariant.
    /// </summary>
    static string N(float v) => MathF.Round(v).ToString("0", CultureInfo.InvariantCulture);
}
