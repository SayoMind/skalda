using Skalda.Core.Databases;
using Skalda.Core.Localization;
using Skalda.Core.Model;
using Skalda.Core.Theming;
using Skalda.ViewModels;
using Skalda.ViewModels.Databases;
using Xunit;

namespace Skalda.ViewModels.Tests;

[Collection("NonParallelGlobalLanguage")]
public sealed class Wave2ViewModelBugFixRegressionTests
{
    [Fact]
    public void WinBug14_SettingsViewModel_PersistsAndResetsAccentTheme_AndCustomHex()
    {
        using var h = new Harness();
        var main = h.Main;
        Assert.Equal("cranberry", main.Settings.AccentTheme);

        main.Settings.SelectAccentThemeCommand.Execute("moss");
        Assert.Equal("moss", main.Settings.AccentTheme);
        Assert.Equal("moss", h.Store.Load().Appearance.AccentTheme);

        Assert.False(main.Settings.TryApplyCustomAccentHex("not-hex"));
        Assert.Equal("moss", main.Settings.AccentTheme);

        Assert.True(main.Settings.TryApplyCustomAccentHex("#2277aa"));
        Assert.Equal("custom:#2277AA", main.Settings.AccentTheme);
        Assert.Equal("#2277AA", main.Settings.CustomAccentHex);
        Assert.Equal("custom:#2277AA", h.Store.Load().Appearance.AccentTheme);

        main.Settings.ResetAppearanceCommand.Execute(null);
        Assert.Equal(ConceptATokens.DefaultAccent.Id, main.Settings.AccentTheme);
    }

    [Fact]
    public void WinBug17_IsEmptyPage_FalseWhenRemoteReadOnly_AndQuickStartBlocked()
    {
        using var h = new Harness();
        h.Main.NewPageCommand.Execute(null);
        var tab = h.Main.SelectedTab!;
        Assert.True(tab.IsEmptyPage);

        tab.IsRemoteReadOnly = true;
        Assert.False(tab.IsEmptyPage);

        tab.MakeDatabaseCommand.Execute(ViewTypes.Table);
        Assert.False(tab.IsDatabase);
    }

    [Fact]
    public void WinBug18A_CalcText_FormatsCountAsNumber_AndPercentAsPercent_EvenOnCurrencyColumn()
    {
        var priceProp = new DbProperty("p1", "db1", "Price", PropertyTypes.Number, "{\"format\":\"dollar\"}", "V");
        var pctProp = new DbProperty("p2", "db1", "DoneRate", PropertyTypes.Number, "{\"format\":\"percent\"}", "V");
        var checkProp = new DbProperty("p3", "db1", "Checked", PropertyTypes.Checkbox, "{}", "V");

        var countCalcs = new Dictionary<string, Value>
        {
            ["p1"] = Value.OfNumber(5),
            ["p2"] = Value.OfNumber(5),
            ["p3"] = Value.OfNumber(0.75),
        };
        var pctCalcs = new Dictionary<string, Value>
        {
            ["p1"] = Value.OfNumber(0.75),
        };

        Assert.Equal("5", DatabaseViewModel.CalcText(countCalcs, priceProp, Aggregates.CountAll));
        Assert.Equal("5", DatabaseViewModel.CalcText(countCalcs, pctProp, Aggregates.CountAll));
        Assert.Equal("$5.00", DatabaseViewModel.CalcText(countCalcs, priceProp, Aggregates.Sum));
        Assert.Equal("75%", DatabaseViewModel.CalcText(countCalcs, checkProp, Aggregates.PercentChecked));
        Assert.Equal("75%", DatabaseViewModel.CalcText(pctCalcs, priceProp, Aggregates.PercentNotEmpty));
    }

    [Fact]
    public void WinBug18B_BuildCalendar_HandlesMultiCenturyRange_MaxDate_AndInvertedEndBeforeStart()
    {
        using var h = new Harness();
        var main = h.Main;
        var dbService = main.Workspace.Databases;
        var info = dbService.CreateDatabase(main.Editor, null, "V", "CalTest");
        var dateId = dbService.AddProperty(main.Editor, info.DatabaseId, "Dates", PropertyTypes.Date);
        var calViewId = dbService.AddView(main.Editor, info.DatabaseId, "Calendar", ViewTypes.Calendar);

        var vm = new DatabaseViewModel(main, info.DatabaseId);
        var anchor = vm.CalendarMonth.AddDays(10);

        var r1 = dbService.CreateRow(main.Editor, info.DatabaseId, "Century span");
        dbService.SetValue(main.Editor, r1, dateId, Cells.Date(new DateTime(1900, 1, 1), new DateTime(2100, 12, 31)));

        var r2 = dbService.CreateRow(main.Editor, info.DatabaseId, "Inverted range");
        dbService.SetValue(main.Editor, r2, dateId, Cells.Date(anchor.AddDays(2), anchor.AddDays(-2)));

        var r3 = dbService.CreateRow(main.Editor, info.DatabaseId, "Near MaxValue");
        dbService.SetValue(main.Editor, r3, dateId, Cells.Date(new DateTime(9999, 12, 30), new DateTime(9999, 12, 31)));

        vm.SelectedView = vm.Views.First(v => v.Id == calViewId);
        vm.SetDateProperty(dateId);

        Assert.Equal(6, vm.Weeks.Count);
        var anchorItems = vm.Weeks.SelectMany(w => w).Where(d => d.Date == anchor).SelectMany(d => d.Rows).ToList();
        Assert.Contains(anchorItems, r => r.PageId == r1);
        Assert.Contains(anchorItems, r => r.PageId == r2);
    }

    [Fact]
    public void WinBug20_DisplayFormatNumberFormats_UpdatesOnLanguageSwitch_AndAddViewLocalized()
    {
        var prevLoc = L.Service;
        try
        {
            using var h = new Harness();
            L.Service = h.Loc;
            h.Main.Settings.SelectLanguageCommand.Execute("en-US");
            var enPercent = DisplayFormat.NumberFormats.First(f => f.Id == "percent").Label;

            h.Main.Settings.SelectLanguageCommand.Execute("ru-RU");
            var ruPercent = DisplayFormat.NumberFormats.First(f => f.Id == "percent").Label;
            Assert.NotEqual(enPercent, ruPercent);

            var dbService = h.Main.Workspace.Databases;
            var info = dbService.CreateDatabase(h.Main.Editor, null, "V", "DB");
            var vm = new DatabaseViewModel(h.Main, info.DatabaseId);
            vm.AddView(ViewTypes.Board);
            Assert.Contains(vm.Views, v => v.Name == L.T("db.view.board"));
        }
        finally
        {
            L.Service = prevLoc;
        }
    }
}
