using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using NWSLauncher.Models;

namespace NWSLauncher.Services;

public static class InstallService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

    public static bool LooksLikeInstall(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return false;
        }
        return File.Exists(Path.Combine(dir, "NWS.exe"))
            || File.Exists(Path.Combine(dir, "NWS.uproject"))
            || File.Exists(Path.Combine(dir, "NWS", "Binaries", "Win64", "NWS-Win64-Shipping.exe"));
    }

    public static string FindGameExecutable(string dir)
    {
        var rootExe = Path.Combine(dir, "NWS.exe");
        if (File.Exists(rootExe))
        {
            return rootExe;
        }
        var shippingExe = Path.Combine(dir, "NWS", "Binaries", "Win64", "NWS-Win64-Shipping.exe");
        return File.Exists(shippingExe) ? shippingExe : "";
    }

    public static string DetectInstallDir()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.GetFullPath(Path.Combine(baseDir, "..", "NWS")),
            Path.GetFullPath(Path.Combine(baseDir, "NWS")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "NWS")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "NWS")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "NWS")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "NWS"))
        };
        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (LooksLikeInstall(candidate))
            {
                return candidate;
            }
        }
        return "";
    }

    public static string ReadInstalledVersion(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return "";
        }

        try
        {
            var manifestPath = Path.Combine(dir, "nws-install.json");
            if (File.Exists(manifestPath))
            {
                var manifest = JsonSerializer.Deserialize<InstallManifest>(
                    File.ReadAllText(manifestPath), JsonOptions);
                if (!string.IsNullOrWhiteSpace(manifest?.Version))
                {
                    return manifest!.Version.Trim();
                }
            }
        }
        catch
        {
            // Fall through to the README fallback.
        }

        try
        {
            var readme = Path.Combine(dir, "README_RU.md");
            if (File.Exists(readme))
            {
                var text = File.ReadAllText(readme);
                var match = Regex.Match(text, @"\u0412\u0435\u0440\u0441\u0438\u044f\s+(\d+\.\d+)", RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    return match.Groups[1].Value + ".0-alpha";
                }
            }
        }
        catch
        {
        }
        return "";
    }

    public static bool IsSafeToRecycle(string dir, string appBaseDir)
    {
        if (!LooksLikeInstall(dir))
        {
            return false;
        }
        var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar);
        if (string.IsNullOrWhiteSpace(full) || string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var appBase = Path.GetFullPath(appBaseDir).TrimEnd(Path.DirectorySeparatorChar);
        if (IsSameOrAncestor(full, appBase) || IsSameOrAncestor(appBase, full))
        {
            return false;
        }
        return true;
    }

    private static bool IsSameOrAncestor(string ancestor, string path)
    {
        var a = ancestor.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var p = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(p, a, StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public static Task<bool> RecycleDirectoryAsync(string dir)
    {
        return Task.Run(() =>
        {
            var operation = new SHFILEOPSTRUCT
            {
                hwnd = IntPtr.Zero,
                wFunc = FO_DELETE,
                pFrom = Path.GetFullPath(dir) + "\0\0",
                pTo = null,
                fFlags = FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI
            };
            int result = SHFileOperation(ref operation);
            return result == 0 && !operation.fAnyOperationsAborted;
        });
    }
}
