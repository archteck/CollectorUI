using ArchTeck.AppKit.Updates;

namespace CollectorUI.Services;

/// <summary>App updates from GitHub releases, through the shared AppKit updater.</summary>
public static class UpdateService
{
    private static readonly GitHubReleaseUpdater s_updater = new(new UpdateOptions(
        RepoOwner: "archteck",
        RepoName: "CollectorUI",
        AppName: "CollectorUI",
        UpdaterName: "CollectorUIUpdater",
        MainExecutableName: "CollectorUI"));

    public static Task<ReleaseInfo?> GetLatestReleaseAsync(CancellationToken ct = default) =>
        s_updater.GetLatestReleaseAsync(ct);

    public static bool IsUpdateAvailable(Version latest) => GitHubReleaseUpdater.IsUpdateAvailable(latest);

    public static Task<string> DownloadAssetAsync(string url, IProgress<double>? progress = null,
        CancellationToken ct = default) => s_updater.DownloadAssetAsync(url, progress, ct);

    public static string ExtractToNewFolder(string zipPath, string? versionLabel = null) =>
        GitHubReleaseUpdater.ExtractToNewFolder(zipPath, versionLabel);

    public static bool StartUpdaterAndExit(string extractedDir)
    {
        try
        {
            if (!s_updater.StartUpdater(extractedDir).Started)
            {
                return false;
            }

            (Avalonia.Application.Current?.ApplicationLifetime as
                Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
