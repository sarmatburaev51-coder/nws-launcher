using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace NWSLauncher.Services;

public sealed record InstallProgress(string Stage, double Fraction = -1);

public static class PackageInstallerService
{
    public static async Task DownloadAsync(string url, string destination, IProgress<InstallProgress>? progress = null)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NWSLauncher/1.1");
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await using var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        await using var target = new FileStream(
            destination, FileMode.Create, FileAccess.Write, FileShare.None, 131072, useAsync: true);

        var buffer = new byte[131072];
        long received = 0;
        int lastPercent = -1;
        int read;
        while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length)).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
            received += read;
            if (total is > 0)
            {
                int percent = (int)Math.Clamp(received * 100 / total.Value, 0, 100);
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    progress?.Report(new InstallProgress($"ЗАГРУЗКА ИГРЫ: {percent}%", percent / 100.0));
                }
            }
        }
    }

    public static void ExtractToStaging(string zipPath, string stagingDirectory)
    {
        if (Directory.Exists(stagingDirectory))
        {
            Directory.Delete(stagingDirectory, true);
        }
        Directory.CreateDirectory(stagingDirectory);
        ZipFile.ExtractToDirectory(zipPath, stagingDirectory, overwriteFiles: true);
    }

    public static string ResolvePackageRoot(string stagingDirectory)
    {
        static bool IsGameRoot(string directory)
        {
            return File.Exists(Path.Combine(directory, "NWS.exe"))
                || File.Exists(Path.Combine(directory, "NWS.uproject"));
        }

        if (IsGameRoot(stagingDirectory))
        {
            return stagingDirectory;
        }
        var children = Directory.GetDirectories(stagingDirectory);
        if (children.Length == 1 && IsGameRoot(children[0]))
        {
            return children[0];
        }
        throw new InvalidDataException("Архив не похож на сборку NWS: внутри не найден NWS.exe или NWS.uproject.");
    }

    public static void InstallFromPackage(string packageRoot, string targetDirectory)
    {
        Directory.CreateDirectory(targetDirectory);
        CopyDirectory(packageRoot, targetDirectory, topLevel: true);
    }

    private static void CopyDirectory(string sourceDirectory, string targetDirectory, bool topLevel)
    {
        Directory.CreateDirectory(targetDirectory);
        foreach (var file in Directory.EnumerateFiles(sourceDirectory))
        {
            var destination = Path.Combine(targetDirectory, Path.GetFileName(file));
            File.Copy(file, destination, overwrite: true);
        }
        foreach (var directory in Directory.EnumerateDirectories(sourceDirectory))
        {
            var name = Path.GetFileName(directory);
            // Player saves are never shipped or overwritten by an update.
            if (topLevel && string.Equals(name, "Saved", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            CopyDirectory(directory, Path.Combine(targetDirectory, name), topLevel: false);
        }
    }

    public static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream));
    }
}
