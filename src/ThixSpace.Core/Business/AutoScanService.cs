using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Models;
using ThixSpace.Core.Platform;

namespace ThixSpace.Core.Business;

/// <summary>What an analysis that ran by itself found: the analysis and how much the source changed since the one before.</summary>
public sealed record AutoScanResult(Analysis Analysis, long? Delta);

/// <summary>
/// The automatic analyses (<see cref="AppSettings.AutoScan"/>): once an hour ThixSpace looks which sources of this computer are due
/// and analyses them one after the other in the background. A share is only analysed when it can be reached without asking
/// (Windows, or mounted already / with a stored password on macOS). The app tells what changed (<see cref="Completed"/>).
/// </summary>
public static class AutoScanService
{
    private static Timer? _timer;
    private static int _running;

    /// <summary>An automatic analysis is done (any thread).</summary>
    public static event EventHandler<AutoScanResult>? Completed;

    public static void Start()
    {
        _timer ??= new Timer(_ => _ = RunDueAsync(), null, TimeSpan.FromMinutes(2), TimeSpan.FromHours(1));
    }

    public static void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>The sources that are due now (tests and the timer).</summary>
    public static List<ScanSource> DueSources(DateTimeOffset now)
    {
        var interval = SettingsService.Get().AutoScan switch
        {
            AutoScanInterval.Daily => TimeSpan.FromDays(1),
            AutoScanInterval.Weekly => TimeSpan.FromDays(7),
            AutoScanInterval.Monthly => TimeSpan.FromDays(30),
            _ => (TimeSpan?)null,
        };
        if (interval is not { } every)
        {
            return [];
        }

        return SourceService.List()
            .Where(source => SourceService.CanScanHere(source) && IsReachableWithoutAsking(source))
            .Where(source => AnalysisService.List(source.Id).Where(analysis => string.Equals(analysis.DeviceName, AppInfo.MachineName, StringComparison.OrdinalIgnoreCase))
                .Select(analysis => (DateTimeOffset?)analysis.StartedAt).FirstOrDefault() is not { } last || now - last >= every - TimeSpan.FromMinutes(30))
            .ToList();
    }

    private static async Task RunDueAsync()
    {
        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            return;
        }

        try
        {
            foreach (var source in DueSources(AppClock.UtcNow))
            {
                if (ScanService.IsScanning)
                {
                    return; // the user analyses right now; next hour
                }

                try
                {
                    var previous = AnalysisService.Latest(source.Id);
                    if (await ScanService.ScanAsync(source.Id, isAutomatic: true) is { } analysis)
                    {
                        Completed?.Invoke(null, new AutoScanResult(analysis, previous is null ? null : analysis.TotalBytes - previous.TotalBytes));
                    }
                }
                catch (BusinessException exception)
                {
                    Log.Warning($"Automatic analysis skipped: {exception.Message}");
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    private static bool IsReachableWithoutAsking(ScanSource source) =>
        !source.IsShare || OperatingSystem.IsWindows() || source.HasPassword
        || (NetworkShares.Parse(source.Path) is { } address && NetworkShares.LocalPathIfConnected(address) is not null);
}
