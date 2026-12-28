using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EraLauncher.Core.Launch;

internal readonly record struct WindowRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <summary>
/// Prevents the Windows GLFW / NeoForge EarlyDisplay off-screen restore bug where minimizing
/// a loading Minecraft window causes Windows to persist (-32000, -32000) into rcNormalPosition.
/// </summary>
internal static class GameWindowGuard
{
    private const int SentinelOffScreenCoord = -10000;
    private const int MinVisibleOverlapPx = 40;
    private const int DefaultFallbackWidth = 1280;
    private const int DefaultFallbackHeight = 720;
    private const int MinSanitizedWidth = 320;
    private const int MinSanitizedHeight = 240;
    private const uint MonitorInfoPrimaryFlag = 1;

    internal static bool IsOffScreen(WindowRect rect, IReadOnlyList<WindowRect> monitorWorkAreas)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return true;
        }

        if (rect.Left <= SentinelOffScreenCoord || rect.Top <= SentinelOffScreenCoord)
        {
            return true;
        }

        if (monitorWorkAreas.Count == 0)
        {
            return false;
        }

        foreach (var area in monitorWorkAreas)
        {
            var overlapW = Math.Min(rect.Right, area.Right) - Math.Max(rect.Left, area.Left);
            var overlapH = Math.Min(rect.Bottom, area.Bottom) - Math.Max(rect.Top, area.Top);
            if (overlapW >= MinVisibleOverlapPx && overlapH >= MinVisibleOverlapPx)
            {
                return false;
            }
        }

        return true;
    }

    internal static WindowRect? ComputeRepairedNormalRect(
        WindowRect currentNormal,
        IReadOnlyList<WindowRect> monitorWorkAreas,
        WindowRect primaryWorkArea)
    {
        if (!IsOffScreen(currentNormal, monitorWorkAreas))
        {
            return null;
        }

        if (primaryWorkArea.Width <= 0 || primaryWorkArea.Height <= 0)
        {
            return null;
        }

        var rawW = currentNormal.Width >= MinSanitizedWidth ? currentNormal.Width : DefaultFallbackWidth;
        var rawH = currentNormal.Height >= MinSanitizedHeight ? currentNormal.Height : DefaultFallbackHeight;
        var clampedW = Math.Min(rawW, primaryWorkArea.Width);
        var clampedH = Math.Min(rawH, primaryWorkArea.Height);
        var left = primaryWorkArea.Left + Math.Max(0, (primaryWorkArea.Width - clampedW) / 2);
        var top = primaryWorkArea.Top + Math.Max(0, (primaryWorkArea.Height - clampedH) / 2);
        return new WindowRect(left, top, left + clampedW, top + clampedH);
    }

    internal static void Watch(Process process)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        int pid;
        try
        {
            if (process.HasExited)
            {
                return;
            }

            pid = process.Id;
        }
        catch
        {
            return;
        }

        var cts = new CancellationTokenSource();
        try
        {
            process.Exited += (_, _) =>
            {
                try { cts.Cancel(); } catch { }
            };
            if (process.HasExited)
            {
                cts.Dispose();
                return;
            }
        }
        catch
        {
            cts.Dispose();
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var elapsedChecks = 0;
                while (!cts.IsCancellationRequested)
                {
                    var delayMs = elapsedChecks < 120 ? 1500 : 3000;
                    await Task.Delay(delayMs, cts.Token).ConfigureAwait(false);
                    elapsedChecks++;
                    if (!IsProcessRunning(pid))
                    {
                        break;
                    }

                    RepairProcessWindows(pid);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
            finally
            {
                cts.Dispose();
            }
        });
    }

    private static bool IsProcessRunning(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static void RepairProcessWindows(int pid)
    {
        var handles = FindVisibleTopLevelWindows(pid);
        if (handles.Count == 0)
        {
            return;
        }

        var (workAreas, primaryWork) = GetMonitorWorkAreas();
        if (workAreas.Count == 0)
        {
            return;
        }

        foreach (var hwnd in handles)
        {
            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(hwnd, ref wp))
            {
                continue;
            }

            var current = new WindowRect(
                wp.rcNormalPosition.Left,
                wp.rcNormalPosition.Top,
                wp.rcNormalPosition.Right,
                wp.rcNormalPosition.Bottom);
            var repaired = ComputeRepairedNormalRect(current, workAreas, primaryWork);
            if (repaired is null)
            {
                continue;
            }

            wp.rcNormalPosition = new RECT
            {
                Left = repaired.Value.Left,
                Top = repaired.Value.Top,
                Right = repaired.Value.Right,
                Bottom = repaired.Value.Bottom
            };
            _ = SetWindowPlacement(hwnd, ref wp);
        }
    }

    private static List<IntPtr> FindVisibleTopLevelWindows(int pid)
    {
        var handles = new List<IntPtr>();
        _ = EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd))
            {
                return true;
            }

            if (GetWindowThreadProcessId(hwnd, out var windowPid) != 0 && windowPid == (uint)pid)
            {
                handles.Add(hwnd);
            }

            return true;
        }, IntPtr.Zero);
        return handles;
    }

    private static (List<WindowRect> All, WindowRect Primary) GetMonitorWorkAreas()
    {
        var all = new List<WindowRect>();
        WindowRect? primary = null;
        _ = EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMonitor, _, _, _) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(hMonitor, ref info))
            {
                var work = new WindowRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);
                all.Add(work);
                if ((info.dwFlags & MonitorInfoPrimaryFlag) != 0)
                {
                    primary = work;
                }
            }

            return true;
        }, IntPtr.Zero);

        var fallbackPrimary = primary ?? (all.Count > 0 ? all[0] : default);
        return (all, fallbackPrimary);
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetWindowPlacement(IntPtr hWnd, [In] ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }
}
