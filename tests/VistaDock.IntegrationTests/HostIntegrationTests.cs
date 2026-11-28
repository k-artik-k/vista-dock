using Microsoft.Web.WebView2.Core;
using VistaDock.Core.Configuration;
using VistaDock.Core.Diagnostics;
using VistaDock.Host.Monitors;
using VistaDock.Host.Shell;

namespace VistaDock.IntegrationTests;

public sealed class HostIntegrationTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"VistaDockHostInt_{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch { }
    }

    [Fact]
    public void WebView2Runtime_IsAvailableOnHostSystem()
    {
        var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
        Assert.False(string.IsNullOrWhiteSpace(version));
    }

    [Fact]
    public void MonitorManager_EnumeratesAtLeastOneDisplayWithValidDpiAndTaskbar()
    {
        var mm = new MonitorManager();
        var displays = mm.GetAllDisplays();

        Assert.NotEmpty(displays);
        var primary = mm.GetPrimaryDisplay();
        Assert.True(primary.Dpi >= 96);
        Assert.True(primary.Bounds.Width > 0 && primary.Bounds.Height > 0);
        Assert.True(primary.WorkingArea.Width > 0 && primary.WorkingArea.Height > 0);
    }

    [Fact]
    public void IconExtractionService_ExtractsAndCachesRealShellIcons()
    {
        var paths = new AppPaths(_tempRoot);
        paths.EnsureDirectoriesExist();
        var logger = new LocalLogger(paths);
        var launcher = new ShellLaunchService(logger);
        var icons = new IconExtractionService(paths, launcher, logger);

        var explorerItem = new DockItem
        {
            Id = "exp",
            Type = DockItemTypes.System,
            Name = "File Explorer",
            Target = "explorer.exe",
            IconPath = "builtin:explorer"
        };

        var url1 = icons.ResolveIconUrl(explorerItem);
        var url2 = icons.ResolveIconUrl(explorerItem);

        Assert.Equal(url1, url2);
        Assert.StartsWith("https://vistadock-", url1);
        if (url1.StartsWith(IconExtractionService.CacheOrigin))
        {
            var cachedFiles = Directory.GetFiles(paths.IconCacheDirectory, "*.png");
            Assert.NotEmpty(cachedFiles);
        }
    }

    [Fact]
    public void RunningAppTracker_ExecutesSafelyWithoutElevatedExceptions()
    {
        var cfg = DockConfig.CreateDefault();
        var paths = new AppPaths(_tempRoot);
        var launcher = new ShellLaunchService(new LocalLogger(paths));
        launcher.PopulateInitialVerifiedDefaults(cfg);

        var tracker = new RunningAppTracker();
        var active = tracker.GetRunningItemIds(cfg);
        Assert.NotNull(active);
    }
}
