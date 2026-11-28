using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using VistaDock.Core.Configuration;
using VistaDock.Core.Diagnostics;
using VistaDock.Host.Dock;
using VistaDock.Host.Monitors;
using VistaDock.Host.Services;
using VistaDock.Host.Shell;

namespace VistaDock.Host;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Any(a => a.Equals("--check-environment", StringComparison.OrdinalIgnoreCase) ||
                          a.Equals("--help", StringComparison.OrdinalIgnoreCase)))
        {
            if (!Console.IsOutputRedirected)
            {
                AttachConsole(-1);
            }
        }

        ApplicationConfiguration.Initialize();

        var paths = new AppPaths();
        paths.EnsureDirectoriesExist();
        var logger = new LocalLogger(paths);

        if (args.Contains("--check-environment", StringComparer.OrdinalIgnoreCase))
        {
            return RunEnvironmentCheck(paths, logger);
        }

        using var singleInstance = new SingleInstanceService(logger);
        if (!singleInstance.IsPrimaryInstance)
        {
            SingleInstanceService.SignalExistingInstance(
                args.Contains("--settings", StringComparer.OrdinalIgnoreCase) ? "open-settings" : "show-dock");
            return 0;
        }

        var configStore = new ConfigStore(paths);
        var monitorManager = new MonitorManager();
        var launchService = new ShellLaunchService(logger);
        var iconService = new IconExtractionService(paths, launchService, logger);
        var runningTracker = new RunningAppTracker();
        var startupService = new StartupRegistrationService(logger);

        using var controller = new DockController(
            paths,
            configStore,
            monitorManager,
            launchService,
            iconService,
            runningTracker,
            startupService,
            logger);

        Application.ThreadException += (_, exArgs) =>
        {
            logger.Error("UI thread exception", exArgs.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
        {
            logger.Error("Unhandled domain exception", exArgs.ExceptionObject as Exception);
        };

        using var uiContext = new ApplicationContext();

        singleInstance.CommandReceived += cmd =>
        {
            var openForm = Application.OpenForms.Cast<Form>().FirstOrDefault();
            if (openForm is null) return;
            openForm.BeginInvoke(() =>
            {
                if (cmd == "open-settings") controller.OpenSettingsWindow();
                else controller.ShowAllDocks();
            });
        };

        // Initialize WebView2 environment and dock windows once message loop starts
        var previewDirArgIdx = Array.FindIndex(args, a => a.Equals("--render-preview", StringComparison.OrdinalIgnoreCase));
        var previewDir = previewDirArgIdx >= 0 && previewDirArgIdx + 1 < args.Length
            ? args[previewDirArgIdx + 1]
            : null;

        var bootstrapTimer = new System.Windows.Forms.Timer { Interval = 10 };
        bootstrapTimer.Tick += async (_, _) =>
        {
            bootstrapTimer.Stop();
            bootstrapTimer.Dispose();
            try
            {
                await controller.InitializeAsync();
                if (!string.IsNullOrWhiteSpace(previewDir))
                {
                    await controller.CapturePreviewBundleAsync(previewDir);
                    Application.Exit();
                    return;
                }
                if (args.Contains("--settings", StringComparer.OrdinalIgnoreCase))
                {
                    controller.OpenSettingsWindow();
                }
            }
            catch (Exception ex)
            {
                logger.Error("VistaDock startup failed", ex);
                MessageBox.Show(
                    $"VistaDock failed to start:\n\n{ex.Message}",
                    "VistaDock Startup Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                Application.Exit();
            }
        };
        bootstrapTimer.Start();

        Application.Run(uiContext);
        return 0;
    }

    private static int RunEnvironmentCheck(AppPaths paths, LocalLogger logger)
    {
        try
        {
            string wvVersion = CoreWebView2Environment.GetAvailableBrowserVersionString();
            var monitorManager = new MonitorManager();
            var displays = monitorManager.GetAllDisplays();
            var taskbar = MonitorManager.GetPrimaryTaskbarBounds();
            var launchService = new ShellLaunchService(logger);
            var browser = launchService.ResolveDefaultBrowserExecutable();

            Console.WriteLine($"WebView2Version={wvVersion}");
            Console.WriteLine($"ConfigPath={paths.ConfigFilePath}");
            Console.WriteLine($"Displays={displays.Count}");
            foreach (var d in displays)
            {
                Console.WriteLine($"  Display: {d.DeviceName} Bounds={d.Bounds} Work={d.WorkingArea} DPI={d.Dpi} ({d.ScaleFactor:0.##}x) Primary={d.IsPrimary}");
            }
            Console.WriteLine($"TaskbarBounds={taskbar}");
            Console.WriteLine($"DefaultBrowser={browser ?? "none"}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Environment check failed: {ex.Message}");
            return 2;
        }
    }
}
