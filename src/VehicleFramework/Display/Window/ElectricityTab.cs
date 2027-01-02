using VehicleFramework.Vehicles;

namespace VehicleFramework.Display;

/// <summary>
/// The vehicle window's Electricity tab.
/// </summary>
static class ElectricityTab
{
    /// <summary>
    /// A vehicle's electricity, for one that makes or draws any: what its generator makes now of the most it can and the drive power
    /// that takes, or what an electric drive's batteries give of what is used, what goes into the batteries on its deck and into the
    /// vehicles plugged in there, and what goes without (<see cref="VehicleElectrics"/>). A towed one is on one system with <paramref name="head"/>, the
    /// one that pulls the train: it shows what it uses of that itself.
    /// </summary>
    internal static IEnumerable<(string Name, string Value)> Rows(VehicleSnapshot v, string? head = null)
    {
        var d = v.Definition;
        float most = (d.Power.Source == PowerSource.Engine ? d.Power.Generates : 0) + v.DeckMakes;
        if (!(most > 0) && !(VehicleElectrics.LampDraw(d) > 0) && !d.Stations.Any(s => s.Draw > 0) && v.DeckDead == 0) yield break;

        // An electric drive's batteries are its own, towed or not.
        if (v.Coupling is { TowedBy.IsNone: false } && (d.Power.Electric is null || v.Dry))
        {
            yield return (Texts.Tr("In use"), VehicleTexts.Whole(v.ElectricLoad));
            yield return (Texts.Tr("Shared with"), head ?? "-");
        }
        else if (d.Power.Electric is not null)
        {
            yield return (Texts.Tr("In use"), VehicleTexts.Whole(v.ElectricLoad));
            yield return (Texts.Tr("From its batteries"), Texts.Tr("{1} kW", EnergyTab.Tenths(v.EngineLoad)));
        }
        else
        {
            yield return (Texts.Tr("In use"), Texts.Tr("{1} of {2}", VehicleTexts.Whole(v.ElectricLoad), VehicleTexts.Whole(most)));
            if (most > 0) yield return (Texts.Tr("Generator load"), VehicleTexts.Power(v.EngineLoad * d.Power.UnitWatts));
        }

        if (v.DeckFlow != 0) yield return (Texts.Tr("Batteries"), (v.DeckFlow > 0 ? "+" : "-") + VehicleTexts.Whole(MathF.Abs(v.DeckFlow)));
        if (v.FedLoad > 0) yield return (Texts.Tr("Charging vehicles"), VehicleTexts.Whole(v.FedLoad));
        int turrets = v.Stations.Count(s => s.Unpowered);
        string[] without =
        [
            .. v.LampsDead ? [Texts.Tr("lights")] : Array.Empty<string>(),
            .. turrets > 0 ? [Texts.Tr("turrets: {1}", turrets)] : Array.Empty<string>(),
            .. v.DeckDead > 0 ? [Texts.Tr("buildings: {1}", v.DeckDead)] : Array.Empty<string>(),
        ];
        if (without.Length > 0) yield return (Texts.Tr("Without power"), string.Join(", ", without));
    }
}
