namespace NWSLauncher.Models;

public sealed class UpdateFeed
{
    public int FeedVersion { get; set; } = 1;
    public string Product { get; set; } = "NWS";
    public string Latest { get; set; } = "";
    public List<ReleaseInfo> Releases { get; set; } = new();
}

public sealed class ReleaseInfo
{
    public string Version { get; set; } = "";
    public string Date { get; set; } = "";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<string> Changes { get; set; } = new();
    public string? Channel { get; set; }
    public string? DownloadUrl { get; set; }
    public string? FileName { get; set; }
    public string? Sha256 { get; set; }
    public long? SizeBytes { get; set; }
}

public sealed class InstallManifest
{
    public string Product { get; set; } = "";
    public string Version { get; set; } = "";
    public string Channel { get; set; } = "";
}

public sealed class LauncherState
{
    public bool Initialized { get; set; }
    public string InstallDir { get; set; } = "";
    public DateTimeOffset? LastUpdateCheck { get; set; }
    public string? LatestSeen { get; set; }
}
