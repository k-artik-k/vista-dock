namespace VistaDock.Core.Configuration;

/// <summary>
/// Resolves all local file paths used by VistaDock under %LOCALAPPDATA%\VistaDock.
/// </summary>
public sealed class AppPaths
{
    public string RootDirectory { get; }
    public string ConfigDirectory => Path.Combine(RootDirectory, "config");
    public string ConfigFilePath => Path.Combine(ConfigDirectory, "config.json");
    public string ConfigBackupPath => Path.Combine(ConfigDirectory, "config.json.bak");
    public string CacheDirectory => Path.Combine(RootDirectory, "cache");
    public string IconCacheDirectory => Path.Combine(CacheDirectory, "icons");
    public string CustomAssetsDirectory => Path.Combine(RootDirectory, "assets");
    public string CustomIconsDirectory => Path.Combine(CustomAssetsDirectory, "icons");
    public string LogsDirectory => Path.Combine(RootDirectory, "logs");
    public string WebViewDataDirectory => Path.Combine(RootDirectory, "webview");

    public AppPaths(string? customRoot = null)
    {
        RootDirectory = string.IsNullOrWhiteSpace(customRoot)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VistaDock")
            : customRoot;
    }

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(IconCacheDirectory);
        Directory.CreateDirectory(CustomIconsDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(WebViewDataDirectory);
    }
}
