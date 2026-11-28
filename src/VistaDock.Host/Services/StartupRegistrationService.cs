using Microsoft.Win32;
using VistaDock.Core.Diagnostics;

namespace VistaDock.Host.Services;

/// <summary>
/// Manages optional per-user Windows startup registration in HKCU Run without admin rights.
/// </summary>
public sealed class StartupRegistrationService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "VistaDock";

    private readonly LocalLogger _logger;

    public StartupRegistrationService(LocalLogger logger)
    {
        _logger = logger;
    }

    public void Apply(bool startWithWindows)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;

            if (startWithWindows)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                {
                    key.SetValue(AppValueName, $"\"{exePath}\"");
                }
            }
            else
            {
                if (key.GetValue(AppValueName) is not null)
                {
                    key.DeleteValue(AppValueName, throwOnMissingValue: false);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"Unable to update Windows startup registration: {ex.Message}");
        }
    }
}
