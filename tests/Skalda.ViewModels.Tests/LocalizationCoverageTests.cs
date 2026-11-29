using System.Text.RegularExpressions;
using Skalda.Core.Localization;
using Skalda.ViewModels.BlockEditor;
using Skalda.ViewModels.Databases;

namespace Skalda.ViewModels.Tests;

/// <summary>Guards "no hard-coded UI strings": every key used in code or XAML exists, and XAML has no literal user text.</summary>
public class LocalizationCoverageTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Skalda.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Skalda.sln not found above " + AppContext.BaseDirectory);
    }

    private static IEnumerable<string> Files(string pattern, string sub = "src") =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), sub), pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    private static HashSet<string> AllKeys()
    {
        var (plain, plurals) = LocalizationService.Inspect("en-US");
        return [.. plain.Keys, .. plurals.Keys];
    }

    [Fact]
    public void KeysUsedInCode_ExistInTheDictionary()
    {
        var keys = AllKeys();
        // Only complete literal keys: L.T("a.b") or L.T("a.b", args). Dynamic keys ("color." + id) are covered by DynamicKeyFamilies_AreComplete.
        var rx = new Regex("""\bL\.(?:T|Plural)\("([a-zA-Z0-9_.]+)"\s*[,)]|L\.Service\.(?:Get|Plural)\("([a-zA-Z0-9_.]+)"\s*[,)]""");
        var missing = new List<string>();
        foreach (var f in Files("*.cs"))
            foreach (Match m in rx.Matches(File.ReadAllText(f)))
            {
                var key = m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value;
                if (!keys.Contains(key)) missing.Add($"{Path.GetFileName(f)}: {key}");
            }
        Assert.Empty(missing);
    }

    [Fact]
    public void KeysUsedInXaml_ExistInTheDictionary()
    {
        var keys = AllKeys();
        var rx = new Regex("""h:Loc\.\w+="([^"]+)""");
        var missing = new List<string>();
        foreach (var f in Files("*.xaml"))
            foreach (Match m in rx.Matches(File.ReadAllText(f)))
                if (!keys.Contains(m.Groups[1].Value)) missing.Add($"{Path.GetFileName(f)}: {m.Groups[1].Value}");
        Assert.Empty(missing);
    }

    [Fact]
    public void Xaml_HasNoHardCodedUserText()
    {
        // Attributes whose literal value is shown to people. Brand name, shortcut hints and sample input are allowed.
        var allowed = new HashSet<string> { "Skalda", "Ctrl+P", "E = mc^2", "https://…", "·", "/" };
        var rx = new Regex(@"(?<![\w.:])(Text|Content|Header|PlaceholderText|ToolTipService\.ToolTip|AutomationProperties\.Name|Title|Label|PrimaryButtonText|CloseButtonText)=""([^""{][^""]*)""");
        var offenders = new List<string>();
        foreach (var f in Files("*.xaml"))
            foreach (Match m in rx.Matches(File.ReadAllText(f)))
            {
                var value = m.Groups[2].Value.Trim();
                if (allowed.Contains(value)) continue;
                if (!value.Any(char.IsLetter)) continue; // glyph codes, punctuation, numbers
                if (value.StartsWith("ms-appx", StringComparison.Ordinal)) continue;
                offenders.Add($"{Path.GetFileName(f)}: {m.Groups[1].Value}=\"{value}\"");
            }
        Assert.Empty(offenders);
    }

    [Fact]
    public void ViewModels_HaveNoUnlocalizedMessageLiterals()
    {
        // User-visible text in the view-model layer must go through L.T. Shown messages: ShowError/ShowInfo/Confirm/Prompt/Pick*.
        var rx = new Regex("""(ShowError|ShowInfo|ConfirmAsync|PromptAsync|PickFileAsync|PickFolderAsync|PickSaveFileAsync|ChooseAsync)\(\s*\$?"[^"]""");
        var offenders = new List<string>();
        foreach (var f in Files("*.cs").Where(f => f.Contains("Skalda.ViewModels") || f.Contains("Skalda.UI.WinUI")))
            foreach (Match m in rx.Matches(File.ReadAllText(f)))
                offenders.Add($"{Path.GetFileName(f)}: {m.Value}");
        Assert.Empty(offenders);
    }

    [Fact]
    public void DynamicKeyFamilies_AreComplete()
    {
        var keys = AllKeys();
        var missing = new List<string>();
        foreach (var k in BlockCatalog.All) { Need("blockkind." + k.Id.Replace("columns_", "columns")); Need("blockkind." + k.Id.Replace("columns_", "columns") + ".desc"); Need("blockgroup." + k.Group.ToLowerInvariant()); }
        foreach (var c in BlockCatalog.Colors) Need("color." + c);
        foreach (var t in new[] { "title", "text", "number", "select", "multi_select", "status", "date", "checkbox", "url", "email", "phone", "files", "relation", "rollup", "formula", "created_time", "last_edited_time" }) Need("ptype." + t);
        foreach (var f in new[] { "number", "number_with_commas", "percent", "dollar", "euro", "pound", "yen", "ruble", "rupee", "won", "yuan" }) Need("numfmt." + f);
        foreach (var g in new[] { "day", "week", "month", "year" }) Need("db.gran." + g);
        foreach (var s in new[] { "small", "medium", "large" }) Need("db.size." + s);
        foreach (var v in new[] { "table", "board", "gallery", "list", "calendar", "timeline" }) Need("db.view." + v);
        Assert.Empty(missing);

        void Need(string key) { if (!keys.Contains(key)) missing.Add(key); }
    }

    [Fact]
    public void EveryLanguage_TranslatesTheDynamicLabels()
    {
        // Uses private service instances: L.Service is global and other tests run in parallel with the English one.
        foreach (var tag in LocalizationService.SupportedLanguages.Select(l => l.Tag))
        {
            var svc = new LocalizationService(tag);
            foreach (var k in BlockCatalog.All)
            {
                var key = "blockkind." + k.Id.Replace("columns_", "columns");
                Assert.NotEqual(key, svc[key]);
                Assert.NotEqual(key + ".desc", svc[key + ".desc"]);
            }
            foreach (var t in new[] { "title", "multi_select", "created_time", "last_edited_time" }) Assert.NotEqual("ptype." + t, svc["ptype." + t]);
            foreach (var c in BlockCatalog.Colors) Assert.NotEqual("color." + c, svc["color." + c]);
        }
    }
}
