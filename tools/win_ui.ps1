# Small Win32 helper used while developing / visually testing the launcher.
Add-Type -AssemblyName System.Drawing
if (-not ('NwsLauncherUi' -as [type])) {
    Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Drawing.Imaging;

public static class NwsLauncherUi
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();

    public static string ClickDip(IntPtr hwnd, double xDip, double yDip, double widthDip = 1200.0, double heightDip = 760.0)
    {
        RECT r;
        if (!GetWindowRect(hwnd, out r)) return "GetWindowRect failed";
        int w = r.Right - r.Left;
        int h = r.Bottom - r.Top;
        int x = r.Left + (int)Math.Round(xDip * w / widthDip);
        int y = r.Top + (int)Math.Round(yDip * h / heightDip);
        SetCursorPos(x, y);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(70);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        return string.Format("clicked ({0},{1}) in rect {2}x{3} at ({4},{5})", xDip, yDip, w, h, x, y);
    }

    public static string Capture(IntPtr hwnd, string path, int padding = 0)
    {
        RECT r;
        if (!GetWindowRect(hwnd, out r)) return "GetWindowRect failed";
        int w = r.Right - r.Left + padding * 2;
        int h = r.Bottom - r.Top + padding * 2;
        using (var bmp = new Bitmap(w, h))
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(r.Left - padding, r.Top - padding, 0, 0, new Size(w, h));
            bmp.Save(path, ImageFormat.Png);
        }
        return string.Format("screenshot {0} ({1}x{2})", path, w, h);
    }

    public static string Key(byte vk, int holdMs = 45)
    {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(holdMs);
        keybd_event(vk, 0, 2, UIntPtr.Zero);
        return "key " + vk;
    }
}
'@
}

function Get-NwsLauncherWindow([int]$ProcessId) {
    for ($i = 0; $i -lt 80; $i++) {
        $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
        if (-not $p) { return [IntPtr]::Zero }
        if ($p.MainWindowHandle -ne [IntPtr]::Zero) { return $p.MainWindowHandle }
        Start-Sleep -Milliseconds 150
    }
    return [IntPtr]::Zero
}

function Focus-NwsLauncherWindow([IntPtr]$Hwnd) {
    [NwsLauncherUi]::ShowWindow($Hwnd, 9) | Out-Null
    [NwsLauncherUi]::SetForegroundWindow($Hwnd) | Out-Null
    Start-Sleep -Milliseconds 250
}

function Save-NwsLauncherShot([IntPtr]$Hwnd, [string]$Path, [int]$Padding = 0) {
    [NwsLauncherUi]::Capture($Hwnd, $Path, $Padding)
}

function Click-NwsLauncherDip([IntPtr]$Hwnd, [double]$X, [double]$Y) {
    [NwsLauncherUi]::ClickDip($Hwnd, $X, $Y)
}
