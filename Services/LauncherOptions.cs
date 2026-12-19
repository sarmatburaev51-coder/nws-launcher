namespace NWSLauncher.Services;

public sealed class LauncherOptions
{
    public string? InstallDir { get; private set; }
    public string? Feed { get; private set; }
    public string? StateDir { get; private set; }

    public static LauncherOptions Parse(string[] args)
    {
        var result = new LauncherOptions();
        for (int i = 0; i < args.Length; i++)
        {
            var key = args[i];
            if (key == "--install-dir" && i + 1 < args.Length)
            {
                result.InstallDir = args[++i];
            }
            else if (key == "--feed" && i + 1 < args.Length)
            {
                result.Feed = args[++i];
            }
            else if (key == "--state-dir" && i + 1 < args.Length)
            {
                result.StateDir = args[++i];
            }
        }
        return result;
    }
}
