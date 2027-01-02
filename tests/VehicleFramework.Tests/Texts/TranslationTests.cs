using System.Text.RegularExpressions;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Texts;

public partial class TranslationTests
{
    /// <summary>
    /// Labels the framework asks for through <c>Texts.Tr</c> that the game's own catalogue has (<c>Texts.Tr</c> falls back to it), so the
    /// framework's catalogues need not carry them.
    /// </summary>
    static readonly HashSet<string> TheGamesOwn = ["Repair", "Inventory", "Unconscious"];

    [GeneratedRegex(@"Texts\.Tr\(\s*""((?:[^""\\]|\\.)*)""")]
    private static partial Regex TrCall();

    [GeneratedRegex(@"\{(\d+)(?:,[a-z]+)?\}")]
    private static partial Regex Placeholder();

    static string[] Sources() => Directory.GetFiles(Path.Combine(GameAssemblies.RepoRoot, "src"), "*.cs", SearchOption.AllDirectories);

    static IEnumerable<string> SourceTexts() =>
        Sources().SelectMany(file => TrCall().Matches(File.ReadAllText(file)).Select(m => m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\")));

    static IEnumerable<string> RegisteredTexts() =>
        [VehicleSeatJobs.Name, VehicleRepairs.RowName, VehicleRefuels.Name, Refill.Boilers.Name, SquadButtons.EnterKey, SquadButtons.DriversKey, .. PlayerSettings.EveryText()];

    static string[] Indices(string text) => [.. Placeholder().Matches(text).Select(m => m.Groups[1].Value).Order()];

    public static TheoryData<string> Languages => [.. PoCatalogue.Files().Select(f => PoCatalogue.Read(f).Language)];

    static PoCatalogue Catalogue(string language) => PoCatalogue.Files().Select(PoCatalogue.Read).Single(c => c.Language == language);

    [Theory]
    [MemberData(nameof(Languages))]
    public void ACatalogueHoldsExactlyTheTextsTheCodeAsksFor(string language)
    {
        var asked = SourceTexts().Concat(RegisteredTexts()).ToHashSet();
        var held = Catalogue(language).Entries.Select(e => e.Id).ToList();

        // Were the calls no longer found in the sources, nothing would be missing.
        Assert.True(asked.Count > RegisteredTexts().Distinct().Count() + 40, $"only {asked.Count} texts found");
        Assert.Empty(asked.Except(TheGamesOwn).Except(held));
        Assert.Empty(held.Except(asked));
        Assert.Empty(held.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key));
    }

    /// <summary>
    /// One it lacks or has too many fails to format, and the player reads braces.
    /// </summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void ATranslationKeepsExactlyThePlaceholdersOfItsEnglishText(string language)
    {
        foreach (var (id, translation) in Catalogue(language).Entries.Where(e => e.Translation.Length > 0))
            Assert.True(Indices(id).SequenceEqual(Indices(translation)), $"\"{id}\" -> \"{translation}\"");
    }
}
