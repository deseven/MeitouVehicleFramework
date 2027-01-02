using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using VehicleFramework.Display;

namespace VehicleFramework.Tests.Display;

/// <summary>
/// The pickers' window (<see cref="PickerLayout"/>): its buttons apart and inside it, itself on the screen, and its widgets bound to what the
/// picker shows.
/// </summary>
public class PickerLayoutTests
{
    /// <summary>
    /// A letter's width and a line's height, about the interface font's (layout pixels).
    /// </summary>
    const float Letter = 8, Line = 20;

    /// <summary>
    /// The biggest vehicle's seats, the most of the screen its picker may cover each way, and the screen, which one of still more seats fits.
    /// </summary>
    const int Biggest = 21;
    static readonly Vector2 Small = new(620, 600), Screen = new(1920, 1080);

    static Vector2 Measure(string text, string font) => new(text.Length * Letter, Line);

    static PickerContent Seats(int seats, string name, int gunners = 0) => new("Board",
    [
        new("Driver", [new("0", "Driver")]),
        .. gunners > 0 ? [new PickerGroup("Gunners", [.. Enumerable.Range(1, gunners).Select(s => new PickerItem($"{s}", name))])] : Array.Empty<PickerGroup>(),
        .. seats > gunners + 1 ? [new PickerGroup("Passengers", [.. Enumerable.Range(gunners + 1, seats - gunners - 1).Select(s => new PickerItem($"{s}", name))])] : Array.Empty<PickerGroup>(),
    ])
    {
        Portraits = true, Note = "Hold Shift to give the seat as a job.",
    };

    public static TheoryData<int, string> Vehicles => new MatrixTheoryData<int, string>([1, 2, 8, Biggest, 40], ["Seat", "A seat with a very long name indeed, by the door"]);

    [Theory, MemberData(nameof(Vehicles))]
    public void NothingOverlapsOrLeavesTheWindow(int seats, string name)
    {
        var plan = PickerLayout.Arrange(Seats(seats, name, Math.Min(3, seats / 3)), Measure);

        List<DollBox> boxes = [.. plan.Headings.OfType<DollBox>(), .. plan.Items.SelectMany(i => new[] { i.Button, i.Frame!.Value }), plan.Note!.Value];
        Assert.Equal(seats, plan.Items.Count);
        for (int i = 0; i < boxes.Count; i++)
        {
            Assert.True(boxes[i] is { X: >= 0, Y: >= 0, Width: > 0, Height: > 0 } && boxes[i].Right <= plan.Size.X && boxes[i].Bottom <= plan.Size.Y, $"{boxes[i]} leaves {plan.Size}");
            for (int j = 0; j < i; j++) Assert.False(boxes[i].Near(boxes[j], 0), $"{boxes[i]} lies on {boxes[j]}");
        }

        var most = seats <= Biggest ? Small : Screen;
        Assert.True(plan.Size.X <= most.X && plan.Size.Y <= most.Y, $"{seats} seats take {plan.Size}");
    }

    [Fact]
    public void TheWindowOpensAtTheMenuButOnTheScreen()
    {
        Vector2 size = new(400, 300), screen = Screen;
        foreach (var cursor in new[] { new Vector2(500, 400), new(1900, 1070), new(0, 0), new(1700, 20) })
        {
            var at = PickerLayout.At(cursor, size, screen, 1);
            Assert.True(at is { X: >= 0, Y: >= 0 } && at.X + size.X <= screen.X && at.Y + size.Y <= screen.Y, $"{at} from {cursor}");
        }

        var free = PickerLayout.At(new(500, 400), size, screen, 1);
        Assert.InRange(Vector2.Distance(free, new(500, 400)), 0, 20);
    }

    [Fact]
    public void ItsWidgetsShowThePicker()
    {
        var scene = new MenuScene(MenuScene.ArmedCar);
        CharacterId ruka = scene.Add("Ruka"), hep = scene.Add("Hep", MenuScene.DriverSeat), agnu = scene.Add("Agnu", job: MenuScene.Turret);
        scene.Selected = [ruka];
        var content = new SeatPicker(MenuScene.Vehicle, ruka, CharacterId.None).Content(scene.View)!;

        // The engine hands every button over disabled.
        var bindings = new UiBindings();
        for (int i = 0; i < PickerLayout.Items; i++) bindings.Disabled.Add(PickerLayout.Button(i));
        PickerLayout.Bind(new UiWindowBind(bindings, new(1920, 1080), 1, _ => ""), content, new(500, 400));

        var items = content.Items.ToList();
        for (int i = 0; i < PickerLayout.Items; i++)
        {
            Assert.Equal(i >= items.Count, bindings.Hidden.Contains(PickerLayout.Button(i)));
            Assert.Equal(i >= items.Count || items[i].Face is null, bindings.Hidden.Contains(PickerLayout.Face(i)));
            if (i >= items.Count) continue;

            Assert.Equal(items[i].Text, bindings.Text[PickerLayout.Button(i)]);
            Assert.Equal(items[i].Id, bindings.Actions[PickerLayout.Button(i)]);
            Assert.Equal(items[i].Enabled, !bindings.Disabled.Contains(PickerLayout.Button(i)));
        }

        var driver = bindings.Properties[PickerLayout.Face(items.FindIndex(i => i.Text == "Driver"))];
        Assert.Equal((hep.ToString(), "Hep", false), (driver["PortraitOf"], driver["tooltip_text"], driver.ContainsKey("Alpha")));
        var turret = bindings.Properties[PickerLayout.Face(items.FindIndex(i => i.Text == "Turret"))];
        Assert.Equal((agnu.ToString(), PickerLayout.FadedAlpha), (turret["PortraitOf"], turret["Alpha"]));
    }
}
