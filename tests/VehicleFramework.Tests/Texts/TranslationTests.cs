using System.Text.RegularExpressions;
using VehicleFramework.Display;
using VehicleFramework.Vehicles;

namespace VehicleFramework.Tests.Texts;

public partial class TranslationTests
{
    const int Languages = 9;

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

    static Dictionary<string, PoCatalogue> Catalogues() => PoCatalogue.Files().Select(PoCatalogue.Read).ToDictionary(c => c.Language);

    static string[] Indices(string text) => [.. Placeholder().Matches(text).Select(m => m.Groups[1].Value).Order()];

    [Fact]
    public void ThereIsACatalogueForEveryLanguageTheFrameworkShips()
    {
        Assert.Equal(Languages, Catalogues().Count);
    }

    [Fact]
    public void TheCataloguesParseWithNoMessageGivenTwice()
    {
        foreach (var (language, catalogue) in Catalogues())
        {
            var repeated = catalogue.Entries.GroupBy(e => e.Id).Where(g => g.Count() > 1).Select(g => g.Key);
            Assert.True(!repeated.Any(), $"{language}: given twice: {string.Join(" | ", repeated)}");
        }
    }

    [Fact]
    public void TheSourcesHoldTheTextsTheTestsLookFor()
    {
        Assert.True(SourceTexts().Distinct().Count() > 40);
    }

    [Fact]
    public void EveryTextTheCodeTranslatesIsInEveryCatalogue()
    {
        var wanted = SourceTexts().Concat(RegisteredTexts()).Where(t => !TheGamesOwn.Contains(t)).Distinct().Order().ToList();

        foreach (var (language, catalogue) in Catalogues())
        {
            var ids = catalogue.Entries.Select(e => e.Id).ToHashSet();
            var missing = wanted.Where(t => !ids.Contains(t)).ToList();
            Assert.True(missing.Count == 0, $"{language} lacks: {string.Join(" | ", missing)}");
        }
    }

    [Fact]
    public void EveryCatalogueHoldsTheSameMessages()
    {
        var catalogues = Catalogues();
        var reference = catalogues.Values.First().Entries.Select(e => e.Id).ToHashSet();
        foreach (var (language, catalogue) in catalogues)
        {
            var ids = catalogue.Entries.Select(e => e.Id).ToHashSet();
            Assert.True(ids.SetEquals(reference), $"{language} differs: lacks {string.Join(" | ", reference.Except(ids))}; extra {string.Join(" | ", ids.Except(reference))}");
        }
    }

    [Fact]
    public void NoCatalogueKeepsAMessageTheCodeNoLongerAsksFor()
    {
        var asked = SourceTexts().Concat(RegisteredTexts()).ToHashSet();
        var reference = Catalogues().Values.First().Entries.Select(e => e.Id);
        var unused = reference.Where(id => !asked.Contains(id)).ToList();
        Assert.True(unused.Count == 0, $"nothing asks for: {string.Join(" | ", unused)}");
    }

    [Fact]
    public void ATranslationKeepsExactlyThePlaceholdersOfItsEnglishText()
    {
        foreach (var (language, catalogue) in Catalogues())
        {
            foreach (var (id, translation) in catalogue.Entries.Where(e => e.Translation.Length > 0))
                Assert.True(Indices(id).SequenceEqual(Indices(translation)), $"{language}: \"{id}\" -> \"{translation}\"");
        }
    }
}
