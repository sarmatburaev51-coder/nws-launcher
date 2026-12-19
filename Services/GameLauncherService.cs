using System.Diagnostics;
using System.IO;

namespace NWSLauncher.Services;

public static class GameLauncherService
{
    public static bool IsGameRunning()
    {
        try
        {
            foreach (var name in new[] { "NWS-Win64-Shipping", "NWS-Win64-Development", "NWS", "UnrealEditor" })
            {
                foreach (var process in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (!process.HasExited
                            && process.MainWindowTitle.Contains("Night with Sarmat", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        process.Dispose();
                    }
                }
            }
        }
        catch
        {
        }
        return false;
    }

    public static void Launch(string installDir)
    {
        var gameExe = InstallService.FindGameExecutable(installDir);
        if (!string.IsNullOrEmpty(gameExe))
        {
            var gameStart = new ProcessStartInfo
            {
                FileName = gameExe,
                WorkingDirectory = installDir,
                UseShellExecute = true
            };
            var gameProcess = Process.Start(gameStart);
            gameProcess?.Dispose();
            return;
        }

        // Old source-checkout installs still work if someone has one.
        var launcher = Path.Combine(installDir, "Start_Game.bat");
        if (!File.Exists(launcher))
        {
            throw new FileNotFoundException(
                "Не найден Start_Game.bat. Выберите папку с установленной версией NWS.", launcher);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"\"{launcher}\"\"",
            WorkingDirectory = installDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        var process = Process.Start(startInfo);
        process?.Dispose();
    }
}
