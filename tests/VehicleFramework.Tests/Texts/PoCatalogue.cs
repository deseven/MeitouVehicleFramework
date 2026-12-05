using System.Text;

namespace VehicleFramework.Tests.Texts;

/// <summary>
/// A gettext catalogue as written in the repository's <c>.po</c> files: the entries in file order (the header, whose id is empty, left out),
/// a message's continued lines joined.
/// </summary>
sealed record PoCatalogue(string Language, IReadOnlyList<(string Id, string Translation)> Entries)
{
    public static string LocaleFolder => Path.Combine(GameAssemblies.RepoRoot, "mod", "locale");

    public static IEnumerable<string> Files() => Directory.GetFiles(LocaleFolder, "*.po", SearchOption.AllDirectories).Order();

    public static PoCatalogue Read(string file)
    {
        var entries = new List<(string, string)>();
        var id = new StringBuilder();
        var translation = new StringBuilder();
        bool inTranslation = false, started = false;
        void Finish()
        {
            if (started && id.Length > 0) entries.Add((id.ToString(), translation.ToString()));

            id.Clear();
            translation.Clear();
        }

        foreach (string raw in File.ReadAllLines(file, Encoding.UTF8))
        {
            string line = raw.Trim();
            if (line.StartsWith("msgid "))
            {
                Finish();
                (started, inTranslation) = (true, false);
                id.Append(Unquote(line[6..]));
            }
            else if (line.StartsWith("msgstr "))
            {
                inTranslation = true;
                translation.Append(Unquote(line[7..]));
            }
            else if (line.StartsWith('"')) (inTranslation ? translation : id).Append(Unquote(line));
        }

        Finish();
        return new PoCatalogue(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))!), entries);
    }

    static string Unquote(string quoted) => quoted.Trim()[1..^1].Replace("\\\"", "\"").Replace("\\n", "\n").Replace("\\\\", "\\");
}
