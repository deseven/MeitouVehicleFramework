using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The framework's notice to the player, now the tech preview's welcome: a window with what is missing yet, how the vehicles are used and
/// where to leave feedback, closed by its one button. The notices are numbered and only the last one (<see cref="Latest"/>) is ever shown,
/// to a game whose save has not read it (<see cref="Vehicles.ReadVehicleNotice"/>): a new game or a save from before the mod once, and again
/// after an update that brings a notice of a higher number. Drawn with the game's own skins: painted headings over paper panels, as its stats
/// window.
/// </summary>
static class VehicleIntro
{
    /// <summary>
    /// The number of the notice this window shows: raise it when its text is replaced by a new notice that those who read the old one
    /// should see.
    /// </summary>
    internal const int Latest = 1;

    /// <summary>
    /// The ticks before a game that has not taken the read notice's number is told again (a load in between).
    /// </summary>
    const int TellAgainTicks = 60;

    const string Screen = "vehicle-intro", Root = "Root", Button = "Acknowledge", Welcome = "Welcome", Feedback = "Feedback";

    /// <summary>
    /// The window's width in layout pixels (at a 1080 line screen); its height follows from what is in it.
    /// </summary>
    const float Width = 660;

    /// <summary>
    /// The layout's measures in layout pixels: the side margin, the top, a text line, a heading, the gap between blocks, a panel's
    /// padding and the gap between its items, a bullet's indent, and the button with the room under it for the window's frame.
    /// </summary>
    const float Side = 24, Top = 14, Line = 23, HeadingHeight = 34, Gap = 12, Pad = 12, ItemGap = 8, Indent = 18,
        ButtonWidth = 240, ButtonHeight = 46, Bottom = 46;

    /// <summary>
    /// The ink on the dark window (the skins' own is dark, for paper).
    /// </summary>
    const string LightInk = "0.894737 0.860072 0.811019";

    /// <summary>
    /// The headings' ink: the rust of the game's own painted headings.
    /// </summary>
    const string RustInk = "0.8 0.47 0.27";

    /// <summary>
    /// What starts a list item in the catalogues' texts, drawn as a bullet of its own.
    /// </summary>
    const string Dash = "- ", Bullet = "\u2022";

    /// <summary>
    /// A titled list: its heading and its items, each with the lines it takes.
    /// </summary>
    readonly record struct Section(string Heading, (string Text, int Lines)[] Items)
    {
        public float PanelHeight => 2 * Pad + Items.Sum(i => i.Lines * Line) + (Items.Length - 1) * ItemGap;
    }

    static string WelcomeText() => Texts.Tr("Welcome to the tech preview of the Meitou Vehicle Framework.");

    static string FeedbackText() =>
        Texts.Tr("Feedback is welcome: on the Steam Workshop page, in the repository's issues or on the MeitouClient Discord.");

    /// <summary>
    /// The sections, in the player's language.
    /// </summary>
    static Section[] Sections() =>
    [
        new(Texts.Tr("Limitations"),
        [
            (Texts.Tr("- Vehicles are not part of the world yet: get them from the console (vehicle-spawn) or the debug menu (F10)."), 2),
            (Texts.Tr("- There is no fuel: every vehicle runs forever."), 1),
            (Texts.Tr("- NPCs can't use vehicles and have no good weapons against them."), 1),
        ]),
        new(Texts.Tr("Basics"),
        [
            (Texts.Tr("- Every way to interact with a vehicle is in its right-click menu."), 1),
            (Texts.Tr("- Two ways to drive: hold the right button to steer directly, or click once to let the driver find the way."), 2),
            (Texts.Tr("- A seat can be given to a character as a job."), 1),
            (Texts.Tr("- The Engineer job repairs stopped vehicles on its own."), 1),
        ]),
    ];

    const int WelcomeLines = 1, FeedbackLines = 2;

    static string Heading(int section) => "Heading" + section.ToString(CultureInfo.InvariantCulture);

    static string Item(int section, int item) =>
        "Item" + section.ToString(CultureInfo.InvariantCulture) + "_" + item.ToString(CultureInfo.InvariantCulture);

    static string Mark(int section, int item) => "Mark" + Item(section, item);

    /// <summary>
    /// The window's height for <paramref name="sections"/> (layout pixels).
    /// </summary>
    static float Height(Section[] sections) =>
        Top + WelcomeLines * Line + Gap + sections.Sum(s => HeadingHeight + s.PanelHeight + Gap) + FeedbackLines * Line + Gap + ButtonHeight + Bottom;

    /// <summary>
    /// Registers the window and shows it over a game that has not read the notice, once a session; its button closes it and has the game
    /// keep the notice's number. A game loaded later in the session that lacks the number is given it without the window again.
    /// </summary>
    internal static void Register(ModContext mod)
    {
        bool shown = false, read = false;
        long? told = null;
        mod.AddWindow(Screen, Layout(), Bind, e =>
        {
            if (e.Widget != Button) return;

            read = true;
            mod.Interface.CloseWindow(Screen);
        });
        mod.AddFrame(frame =>
        {
            // A world just loaded has published nothing yet: its snapshot would read as a game that never saw the notice.
            if (!frame.Snapshot.VehiclesPublished || frame.Snapshot.VehicleNoticeRead >= Latest) return;

            if (!read)
            {
                if (!shown) mod.Interface.OpenWindow(Screen);
                shown = true;
                return;
            }

            if (told is { } at && frame.Tick >= at && frame.Tick < at + TellAgainTicks) return;

            told = frame.Tick;
            mod.Enqueue(new ReadVehicleNotice(Latest) { Tick = mod.Tick });
        });
    }

    static MyGuiLayout Layout()
    {
        var sections = Sections();
        float height = Height(sections), inner = Width - 2 * Side, y = Top;
        var widgets = new List<string> { Text(Welcome, "Kenshi_TextboxStandardText_Large", Side, y, inner, WelcomeLines * Line, Width, height, "Center", LightInk) };
        y += WelcomeLines * Line + Gap;
        for (int s = 0; s < sections.Length; s++)
        {
            widgets.Add(Text(Heading(s), "Kenshi_TextboxPaintedText_Large", Side, y, inner, HeadingHeight, Width, height, "Left VCenter", RustInk));
            y += HeadingHeight;

            float panel = sections[s].PanelHeight, at = Pad;
            var items = new List<string>();
            for (int i = 0; i < sections[s].Items.Length; i++)
            {
                float lines = sections[s].Items[i].Lines * Line;
                items.Add(Text(Mark(s, i), "Kenshi_TextboxStandardText", Pad, at, Indent, Line, inner, panel, "Left Top", null));
                items.Add(Text(Item(s, i), "Kenshi_TextboxStandardText", Pad + Indent, at, inner - 2 * Pad - Indent, lines, inner, panel, "Left Top", null));
                at += lines + ItemGap;
            }

            widgets.Add($"""
                <Widget type="Widget" skin="Kenshi_GenericTextBoxSkin" position_real="{F(Side / Width)} {F(y / height)} {F(inner / Width)} {F(panel / height)}">
                  {string.Join('\n', items)}
                </Widget>
                """);
            y += panel + Gap;
        }

        widgets.Add(Text(Feedback, "Kenshi_TextboxStandardText", Side, y, inner, FeedbackLines * Line, Width, height, "Center", LightInk));
        y += FeedbackLines * Line + Gap;
        widgets.Add($"""<Widget type="Button" skin="Kenshi_Button1" position_real="{F((Width - ButtonWidth) / 2 / Width)} {F(y / height)} {F(ButtonWidth / Width)} {F(ButtonHeight / height)}" name="{Button}"/>""");
        return MyGuiReader.ParseLayout($"""
            <MyGUI type="Layout">
              <Widget type="Window" skin="Kenshi_WindowCX" position_real="0 0 0.34 0.6" layer="Window" name="{Root}">
                <Property key="Caption" value="VEHICLES"/>
                {string.Join('\n', widgets)}
              </Widget>
            </MyGUI>
            """);
    }

    /// <summary>
    /// A wrapped text box at a place given in layout pixels inside a parent of <paramref name="parentWidth"/> by
    /// <paramref name="parentHeight"/>; <paramref name="ink"/> null keeps the skin's own colour.
    /// </summary>
    static string Text(string name, string skin, float x, float y, float width, float height, float parentWidth, float parentHeight, string align, string? ink) => $"""
        <Widget type="TextBox" skin="{skin}" position_real="{F(x / parentWidth)} {F(y / parentHeight)} {F(width / parentWidth)} {F(height / parentHeight)}" name="{name}">
          <Property key="WordWrap" value="true"/><Property key="TextAlign" value="{align}"/>{(ink is null ? "" : $"""<Property key="TextColour" value="{ink}"/>""")}
        </Widget>
        """;

    static void Bind(UiWindowBind bind)
    {
        var sections = Sections();
        var b = bind.Bindings;
        var size = new Vector2(Width, Height(sections)) * bind.UiScale;
        b.TemplateScale = bind.UiScale;
        b.WindowPosition = (bind.ScreenSize - size) / 2;
        b.Positions[Root] = new(0, 0, size.X, size.Y);
        b.Text[Root] = Texts.Tr("Vehicles: tech preview").ToUpperInvariant();
        b.Text[Welcome] = WelcomeText();
        b.Text[Feedback] = FeedbackText();
        for (int s = 0; s < sections.Length; s++)
        {
            b.Text[Heading(s)] = sections[s].Heading.ToUpperInvariant();
            for (int i = 0; i < sections[s].Items.Length; i++)
            {
                string text = sections[s].Items[i].Text;
                b.Text[Mark(s, i)] = Bullet;
                b.Text[Item(s, i)] = text.StartsWith(Dash, StringComparison.Ordinal) ? text[Dash.Length..] : text;
            }
        }

        b.Text[Button] = Texts.Tr("Acknowledged").ToUpperInvariant();
        b.Disabled.Remove(Button);
        b.Actions[Button] = Button;
    }

    static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
}
