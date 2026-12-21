using System.Text.RegularExpressions;
using System.Xml.Linq;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Tests;

/// <summary>
/// Keeps src/HomelabDiagram.App/Resources/Strings.resx complete: every UI text used in the code (L["..."], N("..."),
/// Ctx.L("..."), import warnings (Warn("...")), refusals (Err("..."), see ErrorText), texts marked with N("...") in Core, command labels, legend texts) and the
/// names, groups and descriptions of the built-in templates (Templates/builtin.templates.json) must be a key there, so
/// translators get the full list.
/// Regenerate with: UPDATE_STRINGS=1 dotnet test
/// </summary>
public partial class StringsTests
{
    private static string Unescape(string s) => s.Replace("\\\"", "\"").Replace("\\\\", "\\");

    private static IEnumerable<string> Files(string dir, params string[] patterns) =>
        patterns.SelectMany(p => Directory.EnumerateFiles(dir, p, SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    public static SortedSet<string> CollectKeys()
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        void Add(IEnumerable<Match> ms)
        {
            foreach (var m in ms) keys.Add(Unescape(m.Groups[1].Value));
        }

        foreach (var f in Files(Repo.Path_("src", "HomelabDiagram.App"), "*.razor", "*.cs"))
        {
            var s = File.ReadAllText(f);
            Add(LocalizerCall().Matches(s));
            Add(MarkCall().Matches(s));
        }
        foreach (var f in Files(Repo.Path_("src", "HomelabDiagram.Core"), "*.cs"))
        {
            var s = File.ReadAllText(f);
            Add(CtxLCall().Matches(s));
            Add(BatchName().Matches(s));
            Add(WarnCall().Matches(s));
            Add(ErrorCall().Matches(s));
            Add(MarkCall().Matches(s));   // what the editor calls things, template file problems
            foreach (Match d in DescribeExpr().Matches(s)) Add(StringLiteral().Matches(d.Groups[1].Value));
            if (f.EndsWith("LegendInfo.cs")) Add(SwitchText().Matches(s));
        }
        foreach (var f in Files(Repo.Path_("src", "HomelabDiagram.App"), "*.cs"))
            Add(BatchName().Matches(File.ReadAllText(f)));
        // the built-in templates are data: their names, groups and descriptions are English keys too
        foreach (var t in TemplateSet.BuiltIn.All)
            keys.UnionWith(new[] { t.Name, t.Group, t.Description }.Where(text => text.Length > 0));
        return keys;
    }

    private static string ResxPath => Repo.Path_("src", "HomelabDiagram.App", "Resources", "Strings.resx");

    public static string Resx(IEnumerable<string> keys)
    {
        var root = new XElement("root",
            new XElement("resheader", new XAttribute("name", "resmimetype"), new XElement("value", "text/microsoft-resx")),
            new XElement("resheader", new XAttribute("name", "version"), new XElement("value", "2.0")),
            new XElement("resheader", new XAttribute("name", "reader"),
                new XElement("value", "System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089")),
            new XElement("resheader", new XAttribute("name", "writer"),
                new XElement("value", "System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089")),
            keys.Select(k => new XElement("data", new XAttribute("name", k), new XAttribute(XNamespace.Xml + "space", "preserve"),
                new XElement("value", k))));
        return new XDocument(new XDeclaration("1.0", "utf-8", null),
            new XComment(" UI texts. The English text is the key. Generated: UPDATE_STRINGS=1 dotnet test. Translations: Strings.<lang>.resx "),
            root).ToString() + "\n";
    }

    [Fact]
    public void Strings_resx_has_every_key_used_in_the_code()
    {
        var keys = CollectKeys();
        Assert.True(keys.Count > 200, $"only {keys.Count} keys found, the scan is broken");
        var expected = Resx(keys);
        if (Environment.GetEnvironmentVariable("UPDATE_STRINGS") == "1") File.WriteAllText(ResxPath, expected);
        var existing = XDocument.Load(ResxPath).Root!.Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet();
        var missing = keys.Where(k => !existing.Contains(k)).ToList();
        Assert.True(missing.Count == 0, "missing in Strings.resx (run UPDATE_STRINGS=1 dotnet test):\n" + string.Join("\n", missing));
        var unused = existing.Where(k => !keys.Contains(k)).ToList();
        Assert.True(unused.Count == 0, "unused keys in Strings.resx (run UPDATE_STRINGS=1 dotnet test):\n" + string.Join("\n", unused));
    }

    /// <summary>The build keeps one of them and drops the other ("free" beside "Free"), which then stays English everywhere.</summary>
    [Fact]
    public void No_two_texts_differ_only_in_capitals()
    {
        var twins = CollectKeys().GroupBy(k => k.ToLowerInvariant()).Where(g => g.Count() > 1).Select(g => string.Join(" / ", g)).ToList();
        Assert.True(twins.Count == 0, "word one of each pair differently:\n" + string.Join("\n", twins));
    }

    [Fact]
    public void Translations_have_no_unknown_keys()
    {
        var keys = XDocument.Load(ResxPath).Root!.Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet();
        foreach (var f in Directory.EnumerateFiles(Path.GetDirectoryName(ResxPath)!, "Strings.*.resx"))
        {
            var extra = XDocument.Load(f).Root!.Elements("data").Select(d => (string)d.Attribute("name")!).Where(k => !keys.Contains(k)).ToList();
            Assert.True(extra.Count == 0, $"{Path.GetFileName(f)} has keys that are no longer used:\n" + string.Join("\n", extra));
        }
    }

    [GeneratedRegex(@"\b[Ll]\[\s*""((?:[^""\\]|\\.)*)""")] private static partial Regex LocalizerCall();
    [GeneratedRegex(@"\bN\(""((?:[^""\\]|\\.)*)""\)")] private static partial Regex MarkCall();
    [GeneratedRegex(@"Ctx\.L\(""((?:[^""\\]|\\.)*)""\)")] private static partial Regex CtxLCall();
    [GeneratedRegex(@"\bWarn\(""((?:[^""\\]|\\.)*)""")] private static partial Regex WarnCall();
    [GeneratedRegex(@"\b(?:Err|new ErrorText|new ProjectFileException|new ImportException)\(""((?:[^""\\]|\\.)*)""")] private static partial Regex ErrorCall();
    [GeneratedRegex(@"new Batch \{[^}]*Name = ""([^""]+)""")] private static partial Regex BatchName();
    [GeneratedRegex(@"Describe\(\) => (.*);")] private static partial Regex DescribeExpr();
    [GeneratedRegex(@"""((?:[^""\\]|\\.)*)""")] private static partial Regex StringLiteral();
    [GeneratedRegex(@"""\w+"" => ""([^""]+)""")] private static partial Regex SwitchText();
}
