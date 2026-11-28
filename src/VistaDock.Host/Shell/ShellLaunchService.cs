using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using VistaDock.Core.Configuration;
using VistaDock.Core.Diagnostics;
using VistaDock.Host.Interop;

namespace VistaDock.Host.Shell;

public sealed record LaunchResult(bool Success, string Message);

/// <summary>
/// Safely launches applications, shortcuts, files, folders, and Windows Shell targets,
/// opens containing folders, invokes native Properties dialogs, and detects default system apps.
/// </summary>
public sealed class ShellLaunchService
{
    private readonly LocalLogger _logger;

    public ShellLaunchService(LocalLogger logger)
    {
        _logger = logger;
    }

    public LaunchResult LaunchItem(DockItem item, bool forceRunAsAdmin = false)
    {
        try
        {
            if (item.Type == DockItemTypes.Separator)
            {
                return new LaunchResult(false, "Cannot launch a separator.");
            }

            string target = ResolveLaunchTarget(item);
            if (string.IsNullOrWhiteSpace(target))
            {
                return new LaunchResult(false, $"No launch target configured for '{item.Name}'.");
            }

            bool isUriOrShell = target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) ||
                                target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ||
                                target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                                target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

            if (!isUriOrShell && !File.Exists(target) && !Directory.Exists(target))
            {
                // Allow bare system executable names like explorer.exe / notepad.exe
                if (!IsKnownSystemCommand(target))
                {
                    return new LaunchResult(false, $"Target not found: '{target}'.");
                }
            }

            if (target.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = target,
                    UseShellExecute = true
                });
                return new LaunchResult(true, $"Launched '{item.Name}'.");
            }

            var psi = new ProcessStartInfo
            {
                FileName = target,
                Arguments = item.Arguments ?? string.Empty,
                UseShellExecute = true
            };

            if (!string.IsNullOrWhiteSpace(item.WorkingDirectory) && Directory.Exists(item.WorkingDirectory))
            {
                psi.WorkingDirectory = item.WorkingDirectory;
            }
            else if (File.Exists(target))
            {
                psi.WorkingDirectory = Path.GetDirectoryName(target) ?? string.Empty;
            }

            if (forceRunAsAdmin || item.RunAsAdmin)
            {
                psi.Verb = "runas";
            }

            Process.Start(psi);
            return new LaunchResult(true, $"Launched '{item.Name}'.");
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to launch '{item.Name}' ({item.Target}): {ex.Message}");
            return new LaunchResult(false, ex.Message);
        }
    }

    public LaunchResult OpenContainingLocation(DockItem item)
    {
        try
        {
            string target = ResolveFileTargetForInspection(item);
            if (string.IsNullOrWhiteSpace(target))
            {
                return new LaunchResult(false, "This item does not have a local file path.");
            }

            if (File.Exists(target))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{target}\"",
                    UseShellExecute = true
                });
                return new LaunchResult(true, "Opened file location.");
            }

            if (Directory.Exists(target))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{target}\"",
                    UseShellExecute = true
                });
                return new LaunchResult(true, "Opened folder.");
            }

            return new LaunchResult(false, $"Path does not exist: '{target}'.");
        }
        catch (Exception ex)
        {
            _logger.Warn($"OpenContainingLocation error for '{item.Name}': {ex.Message}");
            return new LaunchResult(false, ex.Message);
        }
    }

    public LaunchResult ShowNativeProperties(DockItem item, IntPtr ownerHwnd)
    {
        try
        {
            string target = ResolveFileTargetForInspection(item);
            if (string.IsNullOrWhiteSpace(target) || (!File.Exists(target) && !Directory.Exists(target)))
            {
                return new LaunchResult(false, "Native Properties are only available for existing local files or folders.");
            }

            var sei = new NativeMethods.SHELLEXECUTEINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.SHELLEXECUTEINFO>(),
                fMask = NativeMethods.SEE_MASK_INVOKEIDLIST,
                hwnd = ownerHwnd,
                lpVerb = "properties",
                lpFile = target,
                nShow = NativeMethods.SW_SHOWNOACTIVATE
            };

            if (!NativeMethods.ShellExecuteEx(ref sei))
            {
                return new LaunchResult(false, "Windows could not open the Properties dialog.");
            }
            return new LaunchResult(true, "Opened Properties.");
        }
        catch (Exception ex)
        {
            return new LaunchResult(false, ex.Message);
        }
    }

    public DockItem CreateItemFromDroppedPath(string rawPath)
    {
        string path = rawPath.Trim();
        bool isDir = Directory.Exists(path);
        string ext = isDir ? string.Empty : Path.GetExtension(path).ToLowerInvariant();

        string type = isDir
            ? DockItemTypes.Folder
            : (ext is ".exe" or ".lnk" or ".bat" or ".cmd" or ".msc" ? DockItemTypes.App : DockItemTypes.File);

        string name = isDir
            ? new DirectoryInfo(path).Name
            : Path.GetFileNameWithoutExtension(path);
        if (string.IsNullOrWhiteSpace(name))
        {
            name = Path.GetFileName(path);
        }

        string? resolvedExe = null;
        if (ext == ".exe")
        {
            resolvedExe = path;
        }
        else if (ext == ".lnk")
        {
            var meta = ShellCom.TryReadShortcut(path);
            if (meta is not null && !string.IsNullOrWhiteSpace(meta.TargetPath) &&
                meta.TargetPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                resolvedExe = meta.TargetPath;
            }
        }

        return new DockItem
        {
            Id = $"item-{Guid.NewGuid().ToString("N")[..8]}",
            Type = type,
            Name = name,
            Target = path,
            ResolvedExecutablePath = resolvedExe
        };
    }

    public string? ResolveDefaultBrowserExecutable()
    {
        try
        {
            using var choice = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
            var progId = choice?.GetValue("ProgId") as string;
            if (!string.IsNullOrWhiteSpace(progId))
            {
                using var cmdKey = Registry.ClassesRoot.OpenSubKey($@"{progId}\shell\open\command");
                var command = cmdKey?.GetValue(null) as string;
                var exe = ExtractExecutableFromCommandLine(command);
                if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
                {
                    return exe;
                }
            }
        }
        catch
        {
        }

        string[] fallbacks =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Mozilla Firefox\firefox.exe")
        ];
        return fallbacks.FirstOrDefault(File.Exists);
    }

    public void PopulateInitialVerifiedDefaults(DockConfig config)
    {
        var defaultApps = config.Sections.FirstOrDefault(s => s.Id == "default-apps");
        if (defaultApps is not null)
        {
            var browserItem = defaultApps.Items.FirstOrDefault(i => i.Id == "default-browser");
            if (browserItem is not null)
            {
                var browserExe = ResolveDefaultBrowserExecutable();
                if (!string.IsNullOrWhiteSpace(browserExe))
                {
                    browserItem.ResolvedExecutablePath = browserExe;
                    browserItem.Name = Path.GetFileNameWithoutExtension(browserExe) switch
                    {
                        var n when n.Equals("msedge", StringComparison.OrdinalIgnoreCase) => "Microsoft Edge",
                        var n when n.Equals("chrome", StringComparison.OrdinalIgnoreCase) => "Google Chrome",
                        var n when n.Equals("firefox", StringComparison.OrdinalIgnoreCase) => "Firefox",
                        var n when n.Equals("brave", StringComparison.OrdinalIgnoreCase) => "Brave",
                        _ => "Web Browser"
                    };
                }
            }
        }

        var appsSection = config.Sections.FirstOrDefault(s => s.Id == "apps");
        if (appsSection is not null && appsSection.Items.Count == 0)
        {
            var shellApps = EnumerateShellApps();
            AddVerifiedSystemAppIfPresent(appsSection, "Notepad", Path.Combine(Environment.SystemDirectory, "notepad.exe"));
            AddVerifiedShellAppOrExe(appsSection, shellApps, "Windows Terminal", ["Terminal", "Windows Terminal"], Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\wt.exe"), "WindowsTerminal.exe");
            AddVerifiedShellAppOrExe(appsSection, shellApps, "Calculator", ["Calculator"], Path.Combine(Environment.SystemDirectory, "calc.exe"), "CalculatorApp.exe");
            AddVerifiedShellAppOrExe(appsSection, shellApps, "Snipping Tool", ["Snipping Tool"], Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\SnippingTool.exe"), "SnippingTool.exe");
        }

        var filesSection = config.Sections.FirstOrDefault(s => s.Id == "files");
        if (filesSection is not null && filesSection.Items.Count == 0)
        {
            AddVerifiedFolderIfPresent(filesSection, "Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            AddVerifiedFolderIfPresent(filesSection, "Downloads", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
            AddVerifiedFolderIfPresent(filesSection, "Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        }
    }

    private static void AddVerifiedSystemAppIfPresent(DockSection section, string name, string exePath)
    {
        if (!File.Exists(exePath)) return;
        section.Items.Add(new DockItem
        {
            Id = $"app-{Guid.NewGuid().ToString("N")[..8]}",
            Type = DockItemTypes.App,
            Name = name,
            Target = exePath,
            ResolvedExecutablePath = exePath
        });
    }

    private static void AddVerifiedShellAppOrExe(
        DockSection section,
        Dictionary<string, string> shellApps,
        string displayName,
        string[] candidateNames,
        string fallbackExePath,
        string? processExeName)
    {
        foreach (var cand in candidateNames)
        {
            if (shellApps.TryGetValue(cand, out var aumid))
            {
                section.Items.Add(new DockItem
                {
                    Id = $"app-{Guid.NewGuid().ToString("N")[..8]}",
                    Type = DockItemTypes.App,
                    Name = displayName,
                    Target = $@"shell:AppsFolder\{aumid}",
                    ResolvedExecutablePath = processExeName
                });
                return;
            }
        }
        AddVerifiedSystemAppIfPresent(section, displayName, fallbackExePath);
    }

    private static Dictionary<string, string> EnumerateShellApps()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return map;
            var shellObj = Activator.CreateInstance(shellType);
            if (shellObj is null) return map;

            var folder = shellType.InvokeMember("NameSpace", System.Reflection.BindingFlags.InvokeMethod, null, shellObj, ["shell:AppsFolder"]);
            if (folder is null) return map;

            var items = folder.GetType().InvokeMember("Items", System.Reflection.BindingFlags.InvokeMethod, null, folder, null);
            if (items is System.Collections.IEnumerable enumerable)
            {
                foreach (var item in enumerable)
                {
                    if (item is null) continue;
                    var t = item.GetType();
                    var name = t.InvokeMember("Name", System.Reflection.BindingFlags.GetProperty, null, item, null) as string;
                    var path = t.InvokeMember("Path", System.Reflection.BindingFlags.GetProperty, null, item, null) as string;
                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(path) && !map.ContainsKey(name.Trim()))
                    {
                        map[name.Trim()] = path.Trim();
                    }
                }
            }
        }
        catch
        {
        }
        return map;
    }

    private static void AddVerifiedFolderIfPresent(DockSection section, string name, string dirPath)
    {
        if (string.IsNullOrWhiteSpace(dirPath) || !Directory.Exists(dirPath)) return;
        section.Items.Add(new DockItem
        {
            Id = $"folder-{Guid.NewGuid().ToString("N")[..8]}",
            Type = DockItemTypes.Folder,
            Name = name,
            Target = dirPath
        });
    }

    public string ResolveLaunchTarget(DockItem item)
    {
        if (string.Equals(item.Target, "browser:default", StringComparison.OrdinalIgnoreCase))
        {
            return ResolveDefaultBrowserExecutable() ?? "https://";
        }
        return Environment.ExpandEnvironmentVariables(item.Target ?? string.Empty).Trim();
    }

    private string ResolveFileTargetForInspection(DockItem item)
    {
        var raw = ResolveLaunchTarget(item);
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        if (raw.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        }

        if (raw.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(raw))
        {
            var meta = ShellCom.TryReadShortcut(raw);
            if (meta is not null && !string.IsNullOrWhiteSpace(meta.TargetPath) &&
                (File.Exists(meta.TargetPath) || Directory.Exists(meta.TargetPath)))
            {
                return meta.TargetPath;
            }
        }
        return raw;
    }

    private static bool IsKnownSystemCommand(string target)
    {
        if (target.Contains('\\') || target.Contains('/')) return false;
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return File.Exists(Path.Combine(winDir, target)) ||
               File.Exists(Path.Combine(Environment.SystemDirectory, target));
    }

    private static string? ExtractExecutableFromCommandLine(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var trimmed = command.Trim();
        if (trimmed.StartsWith('"'))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1) return trimmed[1..endQuote];
        }
        int exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
        {
            return trimmed[..(exeIdx + 4)];
        }
        return trimmed.Split(' ')[0];
    }
}
