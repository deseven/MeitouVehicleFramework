using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The Vehicle info window: opened from a vehicle's context menu, it shows what its definition gives and
/// how it is now (condition, mass, power, speeds, seats, inventory), a line per option slot whose dropdown makes another choice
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

    internal bool Shown => mod.Interface.IsWindowOpen(VehicleInfoLayout.Screen);

    internal void Register() => mod.AddWindow(VehicleInfoLayout.Screen, VehicleInfoLayout.Build(), Bind, Action);

    /// <summary>
    /// Opens the window on vehicle <paramref name="vehicle"/>, centred, its combo box's choice cleared.
    /// </summary>
    internal void Open(VehicleId vehicle)
    {
        _vehicle = vehicle;
        mod.Interface.OpenWindow(VehicleInfoLayout.Screen);
    }

    internal void Sync()
    {
        if (Shown && Snapshot() is null) mod.Interface.CloseWindow(VehicleInfoLayout.Screen);
    }

    void Bind(UiWindowBind bind)
    {
        if (Snapshot() is not { } v) return;

        var b = bind.Bindings;
        float scale = bind.UiScale;
        // Made at its full height, so its rows and lines stay where the layout has them, and cut to the lines this vehicle uses.
        var full = new Vector2(VehicleInfoLayout.WindowWidth, VehicleInfoLayout.WindowHeight) * scale;
        int lines = v.Definition.Bare.Options.Count + Math.Min(v.Definition.Bare.AttachmentPoints.Count, VehicleDefinition.MaxPoints);
        var size = full with { Y = VehicleInfoLayout.HeightFor(lines) * scale };
        b.TemplateScale = scale;
        b.WindowPosition = new((bind.ScreenSize.X - size.X) / 2, (bind.ScreenSize.Y - size.Y) / 3);
        b.Positions[VehicleInfoLayout.Root] = new(0, 0, size.X, size.Y);
        b.MadeSizes[VehicleInfoLayout.Root] = (full.X, full.Y);
        b.Text[VehicleInfoLayout.Root] = v.Definition.Text(v.Definition.Name).ToUpperInvariant();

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

    void Action(MyGuiEvent e)
    {
        if (e.Action != "select" || Snapshot() is not { } v) return;

        var slots = v.Definition.Bare.Options;
        var points = v.Definition.Bare.AttachmentPoints;
        int line = Enumerable.Range(0, VehicleInfoLayout.Lines).FirstOrDefault(l => e.Widget == VehicleInfoLayout.LineCombo(l), -1);
        if (line < 0) return;

        if (line < slots.Count)
        {
            if (!v.Definition.Chosen.TryGetValue(slots[line].Id, out var made) || made != e.Text)
                mod.Enqueue(new ConfigureVehicle(v.Id, slots[line].Id, e.Text) { Tick = mod.Tick });
            return;
        }

        int p = line - slots.Count;
        if (p >= points.Count) return;

        string? picked = e.Text == NoneId ? null : e.Text;
        if (picked != v.Definition.Fitted.GetValueOrDefault(points[p].Id)?.Id)
            mod.Enqueue(new AttachVehicle(v.Id, picked) { Point = points[p].Id, Tick = mod.Tick });
    }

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

    static string Storage(VehicleSnapshot v)
    {
        if (v.Definition.Inventory is not { } grid || v.Destroyed) return Texts.Tr("None");

        return Texts.Tr("{1} x {2}, {3} items", grid.Width, grid.Height, v.Items);
    }

    /// <summary>
    /// A line per option slot (its name and a dropdown of its choices by name, the one made picked; a slot of a single choice shows its name
    /// as text instead), then a line per attachment point (<see cref="BindAttachments"/>); the lines left over hidden.
    /// </summary>
    static void BindSlots(UiBindings b, VehicleSnapshot v)
    {
        var slots = v.Definition.Bare.Options;
        int used = slots.Count + Math.Min(v.Definition.Bare.AttachmentPoints.Count, VehicleDefinition.MaxPoints);
        for (int l = used; l < VehicleInfoLayout.Lines; l++)
        {
            b.Hidden.Add(VehicleInfoLayout.LineLabel(l));
            b.Hidden.Add(VehicleInfoLayout.LineCombo(l));
            b.Hidden.Add(VehicleInfoLayout.LineValue(l));
        }

        for (int s = 0; s < slots.Count; s++)
        {
            var slot = slots[s];
            b.Text[VehicleInfoLayout.LineLabel(s)] = slot.Name.Length > 0 ? v.Definition.Text(slot.Name) : slot.Id;
            if (slot.Choices.Count == 1)
            {
                var only = slot.Choices[0];
                b.Text[VehicleInfoLayout.LineValue(s)] = only.Name.Length > 0 ? v.Definition.Text(only.Name) : only.Id;
                b.Hidden.Add(VehicleInfoLayout.LineCombo(s));
                continue;
            }

            b.Hidden.Add(VehicleInfoLayout.LineValue(s));
            b.Lists[VehicleInfoLayout.LineCombo(s)] = [.. slot.Choices.Select(c => new UiListItem(c.Id, c.Name.Length > 0 ? v.Definition.Text(c.Name) : c.Id))];
            var made = v.Definition.Chosen.GetValueOrDefault(slot.Id);
            b.SelectedItems[VehicleInfoLayout.LineCombo(s)] = Math.Max(0, slot.Choices.ToList().FindIndex(c => c.Id == made));
        }
    }

    /// <summary>
    /// A dropdown for each attachment point, on the lines after the option slots': None, then the point's attachments by name, the fitted one
    /// picked.
    /// </summary>
    static void BindAttachments(UiBindings b, VehicleSnapshot v)
    {
        var points = v.Definition.Bare.AttachmentPoints;
        int first = v.Definition.Bare.Options.Count;
        for (int p = 0; p < points.Count && p < VehicleDefinition.MaxPoints; p++)
        {
            string label = VehicleInfoLayout.LineLabel(first + p), combo = VehicleInfoLayout.LineCombo(first + p);
            b.Hidden.Add(VehicleInfoLayout.LineValue(first + p));
            var attachments = points[p].Attachments;
            b.Text[label] = points[p].Name.Length > 0 ? v.Definition.Text(points[p].Name) : Texts.Tr("Attachment");
            // No None row for a point that is never empty.
            int none = points[p].Required ? 0 : 1;
            b.Lists[combo] =
            [
                .. none == 1 ? [new UiListItem(NoneId, Texts.Tr("None"))] : Array.Empty<UiListItem>(),
                .. attachments.Select(a => new UiListItem(a.Id, a.Name.Length > 0 ? v.Definition.Text(a.Name) : a.Id)),
            ];
            b.SelectedItems[combo] = v.Definition.Fitted.GetValueOrDefault(points[p].Id) is { } on
                ? attachments.ToList().FindIndex(a => a.Id == on.Id) + none
                : 0;
        }
    }

    VehicleSnapshot? Snapshot() => _vehicle.IsNone ? null : display.Shown?.Vehicles.FirstOrDefault(v => v.Id == _vehicle);

    static string N(float v) => MathF.Round(v).ToString("0", CultureInfo.InvariantCulture);
}
