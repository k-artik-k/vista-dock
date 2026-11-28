using VistaDock.Core.Configuration;

namespace VistaDock.Core.Diagnostics;

/// <summary>
/// Thread-safe local rotating file logger under %LOCALAPPDATA%\VistaDock\logs.
/// </summary>
public sealed class LocalLogger
{
    private readonly Lock _sync = new();
    private readonly string _logFilePath;

    public LocalLogger(AppPaths paths)
    {
        paths.EnsureDirectoriesExist();
        _logFilePath = Path.Combine(paths.LogsDirectory, "vistadock.log");
        RotateIfOversized();
    }

    public void Info(string message) => Write("INFO", message, null);
    public void Warn(string message) => Write("WARN", message, null);
    public void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private void Write(string level, string message, Exception? ex)
    {
        try
        {
            var line = ex is null
                ? $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}"
                : $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message} | {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}";

            lock (_sync)
            {
                File.AppendAllText(_logFilePath, line + Environment.NewLine);
            }
        }
        catch
        {
            // Never crash host if log file is locked
        }
    }

    private void RotateIfOversized()
    {
        try
        {
            var fi = new FileInfo(_logFilePath);
            if (fi.Exists && fi.Length > 2 * 1024 * 1024)
            {
                var backup = _logFilePath + ".1";
                File.Move(_logFilePath, backup, overwrite: true);
            }
        }
        catch
        {
        }
    }
}
