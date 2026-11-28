using System.Drawing;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using VistaDock.Core.Configuration;
using VistaDock.Core.Diagnostics;
using VistaDock.Host.Interop;

namespace VistaDock.Host.Shell;

/// <summary>
/// Extracts, normalizes, and caches high-resolution application/file/folder icons locally
/// so WebView2 renders crisp icons without repeated Shell extraction.
/// </summary>
public sealed class IconExtractionService
{
    public const string CacheOrigin = "https://vistadock-cache.local";
    public const string AppOrigin = "https://vistadock.local";
    public const string AssetsOrigin = "https://vistadock-assets.local";
    public const string CustomAssetsOrigin = "https://vistadock-custom.local";

    private readonly AppPaths _paths;
    private readonly ShellLaunchService _launchService;
    private readonly LocalLogger _logger;
    private readonly Lock _cacheLock = new();
    private readonly Dictionary<string, string> _memoryUrlMap = new(StringComparer.OrdinalIgnoreCase);

    public IconExtractionService(AppPaths paths, ShellLaunchService launchService, LocalLogger logger)
    {
        _paths = paths;
        _launchService = launchService;
        _logger = logger;
    }

    public string ResolveIconUrl(DockItem item)
    {
        if (item.Type == DockItemTypes.Separator)
        {
            return string.Empty;
        }

        string key = $"{item.IconPath}|{item.Target}|{item.Type}";
        lock (_cacheLock)
        {
            if (_memoryUrlMap.TryGetValue(key, out var existing))
            {
                return existing;
            }
        }

        string url = ComputeOrExtractIconUrl(item);
        lock (_cacheLock)
        {
            _memoryUrlMap[key] = url;
        }
        return url;
    }

    public void InvalidateCache()
    {
        lock (_cacheLock)
        {
            _memoryUrlMap.Clear();
        }
    }

    private string ComputeOrExtractIconUrl(DockItem item)
    {
        try
        {
            // 1. Explicit custom icon path (PNG, SVG, ICO, EXE, DLL)
            if (!string.IsNullOrWhiteSpace(item.IconPath) &&
                !item.IconPath.StartsWith("builtin:", StringComparison.OrdinalIgnoreCase))
            {
                var expandedCustom = Environment.ExpandEnvironmentVariables(item.IconPath);
                if (File.Exists(expandedCustom))
                {
                    var url = CacheFileIconOrImage(expandedCustom, item.Type);
                    if (!string.IsNullOrEmpty(url)) return url;
                }
            }

            // 2. Builtin system shortcuts (try real native Windows Shell icon first, SVG fallback)
            if (string.Equals(item.IconPath, "builtin:explorer", StringComparison.OrdinalIgnoreCase))
            {
                var expPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                return ExtractToCacheUrl(expPath, isShellItem: false) ?? $"{AssetsOrigin}/icons/explorer.svg";
            }

            if (string.Equals(item.IconPath, "builtin:settings", StringComparison.OrdinalIgnoreCase))
            {
                // Immersive Control Panel AUMID or SystemSettings.exe
                var aumid = @"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.settings";
                var fromShell = ExtractToCacheUrl(aumid, isShellItem: true);
                if (fromShell is not null) return fromShell;

                var settingsExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ImmersiveControlPanel", "SystemSettings.exe");
                return ExtractToCacheUrl(settingsExe, isShellItem: false) ?? $"{AssetsOrigin}/icons/settings.svg";
            }

            if (string.Equals(item.IconPath, "builtin:recycle-bin", StringComparison.OrdinalIgnoreCase))
            {
                return ExtractToCacheUrl("shell:RecycleBinFolder", isShellItem: true)
                    ?? ExtractToCacheUrl("::{645FF040-5081-101B-9F08-00AA002F954E}", isShellItem: true)
                    ?? $"{AssetsOrigin}/icons/recycle-bin.svg";
            }

            if (string.Equals(item.IconPath, "builtin:browser", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.Target, "browser:default", StringComparison.OrdinalIgnoreCase))
            {
                var browserExe = _launchService.ResolveDefaultBrowserExecutable();
                if (!string.IsNullOrWhiteSpace(browserExe) && File.Exists(browserExe))
                {
                    return ExtractToCacheUrl(browserExe, isShellItem: false) ?? $"{AssetsOrigin}/icons/browser.svg";
                }
                return $"{AssetsOrigin}/icons/browser.svg";
            }

            // 3. Target path (EXE, LNK, folder, file, shell: URI)
            var target = Environment.ExpandEnvironmentVariables(item.Target ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(target))
            {
                if (target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(target))
                {
                    // IShellItemImageFactory directly on .lnk honors custom shortcut icons cleanly
                    var lnkUrl = ExtractToCacheUrl(target, isShellItem: true);
                    if (lnkUrl is not null) return lnkUrl;

                    var meta = ShellCom.TryReadShortcut(target);
                    if (meta is not null)
                    {
                        if (!string.IsNullOrWhiteSpace(meta.IconLocation) && File.Exists(meta.IconLocation))
                        {
                            var fromLoc = ExtractIndexedIconToCacheUrl(meta.IconLocation, meta.IconIndex);
                            if (fromLoc is not null) return fromLoc;
                        }
                        if (!string.IsNullOrWhiteSpace(meta.TargetPath) &&
                            (File.Exists(meta.TargetPath) || Directory.Exists(meta.TargetPath)))
                        {
                            var fromTarget = ExtractToCacheUrl(meta.TargetPath, isShellItem: true);
                            if (fromTarget is not null) return fromTarget;
                        }
                    }
                }

                if (File.Exists(target) || Directory.Exists(target) ||
                    target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                {
                    var url = CacheFileIconOrImage(target, item.Type);
                    if (!string.IsNullOrEmpty(url)) return url;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Icon extraction fallback for '{item.Name}': {ex.Message}");
        }

        return item.Type switch
        {
            DockItemTypes.Folder => $"{AssetsOrigin}/icons/folder-default.svg",
            DockItemTypes.File => $"{AssetsOrigin}/icons/file-default.svg",
            _ => $"{AssetsOrigin}/icons/app-default.svg"
        };
    }

    private string CacheFileIconOrImage(string path, string itemType)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".svg")
        {
            var hash = ComputeHash(path + File.GetLastWriteTimeUtc(path).Ticks);
            var dest = Path.Combine(_paths.CustomIconsDirectory, $"{hash}.svg");
            if (!File.Exists(dest))
            {
                File.Copy(path, dest, overwrite: true);
            }
            return $"{CustomAssetsOrigin}/icons/{hash}.svg";
        }

        if (ext == ".png")
        {
            var hash = ComputeHash(path + File.GetLastWriteTimeUtc(path).Ticks);
            var dest = Path.Combine(_paths.IconCacheDirectory, $"{hash}.png");
            if (!File.Exists(dest))
            {
                File.Copy(path, dest, overwrite: true);
            }
            return $"{CacheOrigin}/{hash}.png";
        }

        if (ext == ".ico")
        {
            var icoUrl = ExtractIcoHighestFrameToCacheUrl(path);
            if (icoUrl is not null) return icoUrl;
        }

        return ExtractToCacheUrl(path, isShellItem: true)
            ?? (itemType == DockItemTypes.Folder
                ? $"{AssetsOrigin}/icons/folder-default.svg"
                : $"{AssetsOrigin}/icons/file-default.svg");
    }

    private string? ExtractToCacheUrl(string path, bool isShellItem)
    {
        _paths.EnsureDirectoriesExist();
        string stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks.ToString() : "shell";
        string hash = ComputeHash($"{path}|{stamp}|128");
        string cacheFile = Path.Combine(_paths.IconCacheDirectory, $"{hash}.png");

        if (File.Exists(cacheFile))
        {
            return $"{CacheOrigin}/{hash}.png";
        }

        using var bmp = ShellCom.TryGetShellBitmap(path, 128, iconOnly: true)
            ?? (isShellItem ? ShellCom.TryGetShellBitmap(path, 128, iconOnly: false) : null);
        if (bmp is not null)
        {
            bmp.Save(cacheFile, ImageFormat.Png);
            return $"{CacheOrigin}/{hash}.png";
        }

        if (!isShellItem && File.Exists(path))
        {
            return ExtractIndexedIconToCacheUrl(path, 0);
        }

        return null;
    }

    private string? ExtractIndexedIconToCacheUrl(string filePath, int iconIndex)
    {
        _paths.EnsureDirectoriesExist();
        string hash = ComputeHash($"{filePath}#{iconIndex}|128");
        string cacheFile = Path.Combine(_paths.IconCacheDirectory, $"{hash}.png");
        if (File.Exists(cacheFile))
        {
            return $"{CacheOrigin}/{hash}.png";
        }

        var handles = new IntPtr[1];
        var ids = new uint[1];
        uint count = NativeMethods.PrivateExtractIcons(filePath, iconIndex, 128, 128, handles, ids, 1, 0);
        if (count > 0 && handles[0] != IntPtr.Zero)
        {
            try
            {
                using var icon = Icon.FromHandle(handles[0]);
                using var bmp = icon.ToBitmap();
                bmp.Save(cacheFile, ImageFormat.Png);
                return $"{CacheOrigin}/{hash}.png";
            }
            finally
            {
                NativeMethods.DestroyIcon(handles[0]);
            }
        }
        return null;
    }

    private string? ExtractIcoHighestFrameToCacheUrl(string icoPath)
    {
        _paths.EnsureDirectoriesExist();
        string hash = ComputeHash($"{icoPath}|{File.GetLastWriteTimeUtc(icoPath).Ticks}|ico");
        string cacheFile = Path.Combine(_paths.IconCacheDirectory, $"{hash}.png");
        if (File.Exists(cacheFile))
        {
            return $"{CacheOrigin}/{hash}.png";
        }

        try
        {
            using var icon = new Icon(icoPath, new Size(256, 256));
            using var bmp = icon.ToBitmap();
            bmp.Save(cacheFile, ImageFormat.Png);
            return $"{CacheOrigin}/{hash}.png";
        }
        catch
        {
            return null;
        }
    }

    private static string ComputeHash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes)[..20].ToLowerInvariant();
    }
}
