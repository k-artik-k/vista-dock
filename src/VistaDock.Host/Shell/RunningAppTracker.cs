using System.Diagnostics;
using System.Text;
using VistaDock.Core.Configuration;
using VistaDock.Host.Interop;

namespace VistaDock.Host.Shell;

/// <summary>
/// Lightweight tracker identifying which dock items correspond to currently running Windows processes
/// using safe QueryFullProcessImageName lookups without failing on elevated system processes.
/// </summary>
public sealed class RunningAppTracker
{
    public IReadOnlySet<string> GetRunningItemIds(DockConfig config)
    {
        var runningPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var runningNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    runningNames.Add(proc.ProcessName);
                    var fullPath = TryGetProcessImagePath(proc.Id);
                    if (!string.IsNullOrWhiteSpace(fullPath))
                    {
                        runningPaths.Add(Path.GetFullPath(fullPath));
                    }
                }
                catch
                {
                    // Ignore protected / exited processes
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
        }

        var activeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in config.Sections)
        {
            foreach (var item in section.Items)
            {
                if (item.Type is DockItemTypes.Separator or DockItemTypes.File or DockItemTypes.Folder)
                {
                    continue;
                }

                if (IsItemRunning(item, runningPaths, runningNames))
                {
                    activeIds.Add(item.Id);
                }
            }
        }

        return activeIds;
    }

    private static bool IsItemRunning(
        DockItem item,
        HashSet<string> runningPaths,
        HashSet<string> runningNames)
    {
        // Do not assume Recycle Bin or arbitrary shell folders map directly to a process,
        // except shell:AppsFolder apps that carry a resolved executable name.
        if (item.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) &&
            !item.Target.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(item.Target, "ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            return runningNames.Contains("SystemSettings");
        }

        if (string.Equals(item.Target, "explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            // Explorer is always the shell host; only treat as normal if desired? Actually classic Vista/Win7
            // docks either skip explorer or show when Explorer windows are open. Checking File Explorer windows
            // avoids a permanently-stuck dot when no Explorer folder is open!
            return false;
        }

        var candidatePath = item.ResolvedExecutablePath;
        if (string.IsNullOrWhiteSpace(candidatePath) &&
            item.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            candidatePath = Environment.ExpandEnvironmentVariables(item.Target);
        }

        if (!string.IsNullOrWhiteSpace(candidatePath))
        {
            try
            {
                if (Path.IsPathRooted(candidatePath))
                {
                    if (runningPaths.Contains(Path.GetFullPath(candidatePath)))
                    {
                        return true;
                    }
                }
                else
                {
                    var stem = Path.GetFileNameWithoutExtension(candidatePath);
                    if (!string.IsNullOrWhiteSpace(stem) && runningNames.Contains(stem))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }

            // WindowsApps stubs (e.g. wt.exe -> WindowsTerminal.exe)
            var exeName = Path.GetFileNameWithoutExtension(candidatePath);
            if (exeName.Equals("wt", StringComparison.OrdinalIgnoreCase) &&
                runningNames.Contains("WindowsTerminal"))
            {
                return true;
            }
        }

        return false;
    }

    private static string? TryGetProcessImagePath(int pid)
    {
        if (pid <= 4) return null;
        IntPtr handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return null;

        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            if (NativeMethods.QueryFullProcessImageName(handle, 0, sb, ref size) && size > 0)
            {
                return sb.ToString(0, size);
            }
            return null;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }
}
