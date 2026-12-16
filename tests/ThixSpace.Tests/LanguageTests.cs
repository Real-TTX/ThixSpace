using System.Text.RegularExpressions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MatDesktop;
using ThixSpace.Core.Business;
using ThixSpace.Core.Models;
using ThixSpace.Pages;

namespace ThixSpace.Tests;

/// <summary>
/// ThixSpace in English (MatDesign docs/LANGUAGES.md, section 6): the map of the sample with every tab of its list and both colourings, the sources, the form of a
/// share and of a new source, the analyses, every tab of the settings and About show no German text: no ä, ö, ü or ß and none of the German words of
/// <see cref="GermanWord"/>. The texts read are what a person reads or hears: the text of a text block, the content and header of a control, a watermark, a tooltip,
/// the name for a screen reader, the title, description, label and hint of MatDesktop's rows and fields. The names of the sample's sources, devices, files and
/// folders are data (<see cref="DataTexts"/>). The tests run one after another (TestData: DisableTestParallelization), so switching the process to English here
/// touches no other test.
/// </summary>
public sealed partial class LanguageTests : IDisposable
{
    /// <summary>Texts that are German on purpose: the name of a language in itself.</summary>
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "Deutsch" };

    private readonly TestData _data;

    public LanguageTests()
    {
        // English before the test data, so what the fresh data folder makes is made in the language of the program
        App.ApplyLanguage("en");
        _data = new TestData();
    }

    public void Dispose()
    {
        App.ApplyLanguage("de");
        _data.Dispose();
    }

    [GeneratedRegex(@"[äöüÄÖÜß]|\b(?:und|oder|nicht|kein|keine|keinen|mit|ohne|für|bei|auf|von|vom|zum|zur|der|die|das|den|dem|des|ist|sind|wird|werden|alle|Karte|Quelle|Quellen|Analyse|Analysen|Analysieren|Vergleich|Veränderungen|Dateitypen|Sonstige|Laufwerk|Freigabe|Netzwerkfreigabe|Belegt|Frei|Größe|Datei|Dateien|Ordner|Pfad|Einstellungen|Speichern|Zurück|Abbrechen|Löschen|Öffnen|Papierkorb|Neu|Strg|Uhr|Heute|Gestern|Anmelden|Trennen|Verbinden|Verbindungen?)\b")]
    private static partial Regex GermanWord();

    [AvaloniaFact]
    public void Every_page_and_form_speak_english()
    {
        Assert.False(MatLanguage.IsGerman);
        SampleSpace.Create();
        var data = DataTexts();
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var window = new MainWindow { Width = 1360, Height = 860 }.HiddenOnExit();
        window.ShowFromTray();
        Settle(window);

        void Look(string where, bool waitLonger = false)
        {
            Settle(window, waitLonger);
            foreach (var text in TextsOf(window))
            {
                var rest = data.Aggregate(text, (left, name) => left.Replace(name, "", StringComparison.Ordinal));
                if (!Allowed.Contains(text) && GermanWord().IsMatch(rest))
                {
                    found.Add($"{where}: {text}");
                }
            }
        }

        window.ShowMap(SampleSpace.DriveId);
        for (var until = DateTime.UtcNow.AddSeconds(10); DateTime.UtcNow < until && window.MapPage.Map.Tiles.Count < 100;)
        {
            Settle(window);
        }

        var map = window.MapPage;
        if (map.Analysis is { } analysis && AnalysisService.LoadTree(analysis.Id) is { } tree && tree.FindByKey("Users/Anna/Videos") is { } videos)
        {
            map.SelectNode(videos);
        }

        foreach (var coloring in Enum.GetValues<MapColoring>())
        {
            map.SetColoring(coloring);
            for (var tab = 0; tab < 4; tab++)
            {
                map.SelectListTab(tab);
                Look($"Map, {coloring}, tab {tab}", waitLonger: true);
            }
        }

        map.SetColoring(MapColoring.ByType);
        map.SelectListTab(0);

        window.ShowSources();
        Look("Sources");
        window.SourcesPage.ShowEdit(SampleSpace.NasId);
        Look("Source form, share");
        window.SourcesPage.ShowEdit(SampleSpace.DriveId);
        Look("Source form, drive");
        window.SourcesPage.ShowNew();
        Look("Source form, new");
        window.SourcesPage.ShowList();

        window.ShowAnalyses();
        Look("Analyses");

        window.ShowSettings();
        var tabs = window.SettingsPage.Tabs;
        for (var tab = 0; tab < tabs.ItemCount; tab++)
        {
            tabs.SelectedIndex = tab;
            Look($"Settings, tab {tab}");
        }

        window.ShowAbout();
        Look("About");

        window.Close();
        Assert.True(found.Count == 0, "German texts in the English program:\n" + string.Join("\n", found));
    }

    [AvaloniaFact]
    public void The_setting_row_offers_the_system_deutsch_and_english_in_english()
    {
        var page = new SettingsPage();
        var row = page.FindControl<MatLanguageRow>("LanguageRow")!;
        Assert.Equal(["Deutsch", "English"], row.Choice.Items.OfType<MatLanguageChoice>().Skip(1).Select(choice => choice.Label));
        Assert.StartsWith("Like the system", row.Choice.Items.OfType<MatLanguageChoice>().First().Label, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Sizes_and_counts_follow_the_culture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            Assert.Equal("1.50 KB", Ui.FormatSize(1536));
            Assert.Equal("1,234,567", Ui.FormatCount(1_234_567));
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("1,50 KB", Ui.FormatSize(1536));
            Assert.Equal("1.234.567", Ui.FormatCount(1_234_567));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// The names of the sample (sources, their paths and devices, every file and folder of every analysis): data, not texts of the program - collected, not typed,
    /// longest first so that a long name goes before a part of it.
    /// </summary>
    private static List<string> DataTexts()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in SourceService.List())
        {
            names.Add(source.Name);
            names.Add(source.Path);
            names.Add(source.DeviceName);
        }

        foreach (var analysis in AnalysisService.List())
        {
            names.Add(analysis.SourceName);
            names.Add(analysis.Path);
            names.Add(analysis.DeviceName);
            if (AnalysisService.LoadTree(analysis.Id) is { } tree)
            {
                var stack = new Stack<ScanNode>([tree]);
                while (stack.TryPop(out var node))
                {
                    names.Add(node.Name);
                    names.Add(node.FullPath);
                    foreach (var child in node.Children)
                    {
                        stack.Push(child);
                    }
                }
            }
        }

        names.RemoveWhere(name => string.IsNullOrWhiteSpace(name) || name.Length < 3);
        return [.. names.OrderByDescending(name => name.Length)];
    }

    private static void Settle(Window window, bool waitLonger = false)
    {
        for (var round = 0; round < (waitLonger ? 30 : 8); round++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(waitLonger ? 30 : 15);
        }

        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>What a person reads or hears in a window, as it is drawn now.</summary>
    private static IEnumerable<string> TextsOf(Window window)
    {
        var controls = window.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible)
            .Concat(window.GetLogicalDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible))
            .Distinct();
        foreach (var control in controls)
        {
            foreach (var text in TextsOf(control))
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    yield return text.Trim();
                }
            }
        }
    }

    private static IEnumerable<string?> TextsOf(Control control)
    {
        yield return AutomationProperties.GetName(control);
        yield return ToolTip.GetTip(control) as string;
        switch (control)
        {
            case TextBlock block:
                yield return block.Text;
                break;
            case TextBox box:
                yield return box.Watermark;
                break;
            case MatSettingRow row:
                yield return row.Title;
                yield return row.Description;
                break;
            case MatFormField field:
                yield return field.Label;
                yield return field.Hint;
                break;
            case Avalonia.Controls.Primitives.HeaderedContentControl headered:
                yield return headered.Header as string;
                yield return headered.Content as string;
                break;
            case ContentControl content:
                yield return content.Content as string;
                break;
        }
    }
}
