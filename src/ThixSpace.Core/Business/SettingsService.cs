using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Models;

namespace ThixSpace.Core.Business;

/// <summary>
/// Reading and changing the settings of this computer. Every change is checked here (values, policy) before it is
/// saved; the UI only offers. <see cref="Changed"/> tells the app (theme, automatic analyses) what is new.
/// </summary>
public static class SettingsService
{
    /// <summary>Raised after every saved change (any thread).</summary>
    public static event EventHandler<AppSettings>? Changed;

    public static AppSettings Get() => SettingsStore.Read();

    /// <summary>Changes general settings (not the cloud connection: <see cref="SyncService"/>).</summary>
    public static AppSettings Update(Func<AppSettings, AppSettings> change)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var current = SettingsStore.Read();
        var next = change(current) with { Cloud = current.Cloud };
        Validate(next);
        var saved = Save(_ => next);
        if (saved.KeepAnalyses != current.KeepAnalyses)
        {
            AnalysisService.ApplyKeepRule();
        }

        return saved;
    }

    /// <summary>The modes of the main window that are remembered (MatDesktop's MatWindowMode): never minimised.</summary>
    private static readonly HashSet<string> WindowModes = new(StringComparer.Ordinal) { "Normal", "Maximized", "FullScreen" };

    /// <summary>Things the app remembers by itself (window place, size and mode, folded menu, the source of the map, the colouring): no configuration lock.</summary>
    public static AppSettings Remember(Func<AppSettings, AppSettings> change)
    {
        var current = SettingsStore.Read();
        var next = change(current);
        return Save(_ => current with
        {
            WindowWidth = Math.Clamp(next.WindowWidth, 720, 4000),
            WindowHeight = Math.Clamp(next.WindowHeight, 480, 3000),
            WindowX = next.WindowX,
            WindowY = next.WindowY,
            WindowMode = WindowModes.Contains(next.WindowMode) ? next.WindowMode : "Normal",
            TreeWidth = Math.Clamp(next.TreeWidth, 260, 1400),
            IsSidebarCollapsed = next.IsSidebarCollapsed,
            LastSourceId = next.LastSourceId,
            MapColoring = Enum.IsDefined(next.MapColoring) ? next.MapColoring : MapColoring.ByType,
            DrivesOffered = next.DrivesOffered,
        });
    }

    /// <summary>The cloud part (only <see cref="SyncService"/>).</summary>
    internal static AppSettings UpdateCloud(Func<CloudSettings, CloudSettings> change) =>
        Save(settings => settings with { Cloud = change(settings.Cloud) });

    private static AppSettings Save(Func<AppSettings, AppSettings> change)
    {
        var saved = SettingsStore.Update(change);
        Changed?.Invoke(null, saved);
        return saved;
    }

    private static void Validate(AppSettings settings)
    {
        if (!AppSettings.KeepAnalysesChoices.Contains(settings.KeepAnalyses))
        {
            throw new BusinessException(T("Diese Anzahl gibt es nicht.", "This number is not available."), nameof(AppSettings.KeepAnalyses));
        }

        if (!Enum.IsDefined(settings.AutoScan))
        {
            throw new BusinessException(T("Diesen Abstand gibt es nicht.", "This interval is not available."), nameof(AppSettings.AutoScan));
        }

        if (!Enum.IsDefined(settings.Theme) || !Enum.IsDefined(settings.MapColoring))
        {
            throw new BusinessException(T("Diese Auswahl gibt es nicht.", "This choice is not available."));
        }
    }
}
