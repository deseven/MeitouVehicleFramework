using System.Globalization;
using System.Numerics;
using Meitou.Game.Ui;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The casualty counter on screen (only with <see cref="CasualtyWatch.On"/>): "Casualties: X" in large letters, centred near the top of the screen over the
/// HUD, shown from the start of a fight at 0, briefly grown each time the number goes up, kept for <see cref="HoldSeconds"/> after the fight
/// ends and then faded out; a new fight shows at once, whatever is fading, and a new world (a load, a new game) takes it away at once. Host thread; it reads <see cref="CasualtyWatch.Latest"/> only and
/// times itself by the wall clock.
/// </summary>
sealed class CasualtyCounter : IUiExtension
{
    /// <summary>
    /// How long the counter stays after the fight and then fades (s), and how long a pulse eases back (s).
    /// </summary>
    const float HoldSeconds = 5, FadeSeconds = 1, PulseSeconds = 0.4f;

    /// <summary>
    /// The text's scale and how much bigger it starts a pulse (a share of it): the peak stays under the interface's largest scale
    /// (<see cref="UiHost.MaxTextScale"/>).
    /// </summary>
    const float Scale = 6, PulseGrowth = 0.32f;

    /// <summary>
    /// The text's top from the top of the screen and the room under it (for the pulse's peak), in pixels of a 1080 line screen.
    /// </summary>
    const float Top = 100, Room = 400, ReferenceHeight = 1080;

    const string Root = "vehicle-casualties";

    string _style = "";
    int _fight, _count;
    long _pulseAt = long.MinValue, _endedAt = long.MinValue;

    public string Id => Root;

    public void Register(UiRegistration registration)
    {
        _style = registration.RegisterStyle("casualties", new UiStyle
        {
            FontName = "Kenshi_StandardFont_Large", TextAlign = "HCenter Top", Text = new Vector4(0.95f, 0.86f, 0.62f, 1),
        });
        registration.Contribute(UiSlots.Overlay, Build);
    }

    UiNode Build(UiFrameContext context)
    {
        long now = Environment.TickCount64;
        if (CasualtyWatch.Latest is { } report)
        {
            if (report.Fight != _fight) (_fight, _count, _pulseAt, _endedAt) = (report.Fight, report.Count, report.Count > 0 ? now : long.MinValue, long.MinValue);
            if (report.Count > _count) _pulseAt = now;
            _count = report.Count;
            _endedAt = report.Fighting ? long.MinValue : _endedAt == long.MinValue ? now : _endedAt;
        }

        float after = _endedAt == long.MinValue ? 0 : (now - _endedAt) / 1000f;
        if (_fight == 0 || after >= HoldSeconds + FadeSeconds) return new UiNode(Root) { Visible = false, Pickable = false };

        float pulse = _pulseAt == long.MinValue ? 0 : Math.Clamp(1 - (now - _pulseAt) / (PulseSeconds * 1000), 0, 1);
        float unit = context.Viewport.Height / ReferenceHeight;
        var root = new UiNode(Root)
        {
            Flow = UiFlow.Absolute, Pickable = false, Animated = true, Layer = UiOverlayLayer.Hud,
            Opacity = Math.Clamp(1 - (after - HoldSeconds) / FadeSeconds, 0, 1),
        };
        root.Children.Add(new UiNode(Root + "-text", UiNodeKind.Label)
        {
            Style = _style, Pickable = false, Text = Texts.Tr("Casualties: {1}", _count.ToString(CultureInfo.InvariantCulture)),
            // Eased out: the pulse falls fast at first, then settles.
            TextScale = Scale * (1 + PulseGrowth * pulse * pulse),
            Placement = new UiPlacement(UiLength.Fill, Room * unit, 0, Top * unit),
        });
        return root;
    }
}
