using ArchTeck.AppKit.Updates;

namespace CollectorUI.Services;

public interface IUpdateService
{
    Task<ReleaseInfo?> GetLatestReleaseAsync(CancellationToken ct = default);

    bool IsUpdateAvailable(Version latest);

    Task<string> DownloadAssetAsync(string url, IProgress<double>? progress = null, CancellationToken ct = default);

    string ExtractToNewFolder(string zipPath, string? versionLabel = null);

    bool StartUpdaterAndExit(string extractedDir);
}