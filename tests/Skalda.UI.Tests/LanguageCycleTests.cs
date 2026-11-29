using FlaUI.Core.AutomationElements;

namespace Skalda.UI.Tests;

/// <summary>
/// Switching the language again and again through the real settings page: the app must stay alive and responsive and
/// every visible menu (the settings categories, the sidebar) must follow at once.
/// </summary>
[Collection("UI")]
public class LanguageCycleTests
{
    private static readonly (string Tag, string Native, string General, string Trash)[] Languages =
    [
        ("ru-RU", "Русский", "Общие и язык", "Корзина"),
        ("en-US", "English", "General & Language", "Trash"),
        ("de-DE", "Deutsch", "Allgemein und Sprache", "Papierkorb"),
        ("ar-SA", "العربية", "عام واللغة", "سلة المحذوفات"),
        ("zh-CN", "简体中文", "常规与语言", "回收站"),
        ("es-ES", "Español", "General e idioma", "Papelera"),
        ("fr-FR", "Français", "Général et langue", "Corbeille"),
        ("ja-JP", "日本語", "一般と言語", "ごみ箱"),
        ("ko-KR", "한국어", "일반 및 언어", "휴지통"),
        ("pt-BR", "Português (Brasil)", "Geral e idioma", "Lixeira"),
        ("tr-TR", "Türkçe", "Genel ve dil", "Çöp kutusu"),
        ("it-IT", "Italiano", "Generali e lingua", "Cestino"),
        ("ru-RU", "Русский", "Общие и язык", "Корзина"),
    ];

    private static void Pick(AppSession s, string tag, string native)
    {
        var search = s.ById("LanguageSearch").AsTextBox();
        search.Text = tag;
        var item = Flaui.Retry(() => s.ById("LanguageList").FindFirstDescendant(cf => cf.ByName(native)));
        Assert.True(item is not null, $"{native} is listed");
        item!.Click();
    }

    [Fact]
    public void CyclingThroughAllLanguages_NeverHangs_AndTranslatesTheSettingsMenuAndSidebar()
    {
        using var s = new AppSession(extraArgs: ["--language", "ru-RU"]);
        s.ById("SettingsButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("LanguageSearch") is not null), "the settings hub opens");

        foreach (var (tag, native, general, trash) in Languages.Skip(1))
        {
            Pick(s, tag, native);
            Assert.False(s.App.HasExited, $"the app is alive after switching to {tag}");
            Assert.True(AppSession.WaitUntil(() =>
                s.ById("SettingsNav").FindFirstDescendant(cf => cf.ByName(general)) is not null, 8),
                $"the settings menu is in {tag} ('{general}')");
            Assert.True(AppSession.WaitUntil(() => s.ById("TrashButton").Name == trash, 8), $"the sidebar is in {tag} ('{trash}')");
            // every language is complete now: the texts come from that language's own dictionary
            var (dict, _) = Skalda.Core.Localization.LocalizationService.Inspect(tag);
            var status = dict["id.statusNone"];
            var close = dict["tab.close"];
            Assert.True(AppSession.WaitUntil(() => s.ById("ProfileButton").Name == status, 8), $"the profile status follows {tag} ('{status}')");
            Assert.True(AppSession.WaitUntil(() => s.ById("CloseButton").Name == close, 8), $"the tab close button follows {tag} ('{close}')");
        }
        Assert.False(s.App.HasExited);
    }
}
