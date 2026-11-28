using System.Drawing;
using VistaDock.Host.Interop;
using VistaDock.Host.Monitors;

namespace VistaDock.Host.Services;

/// <summary>
/// Detects fullscreen apps (games/videos) per monitor, session lock/unlock, and system power transitions
/// so VistaDock suppresses cleanly during fullscreen and recovers seamlessly on resume.
/// </summary>
public sealed class FullscreenMonitorService : NativeWindow, IDisposable
{
    private readonly MonitorManager _monitorManager;
    private readonly HashSet<IntPtr> _ownHandles = [];
    private readonly System.Windows.Forms.Timer _pollTimer;
    private readonly Func<bool> _isHideOnFullscreenEnabled;

    private IntPtr _displayNotify;
    private bool _wtsRegistered;
    private bool _sessionLocked;
    private bool _systemSuspended;
    private readonly HashSet<string> _fullscreenMonitors = new(StringComparer.OrdinalIgnoreCase);

    public event Action? FullscreenOrPowerChanged;

    public FullscreenMonitorService(MonitorManager monitorManager, Func<bool> isHideOnFullscreenEnabled)
    {
        _monitorManager = monitorManager;
        _isHideOnFullscreenEnabled = isHideOnFullscreenEnabled;

        CreateHandle(new CreateParams());
        _wtsRegistered = NativeMethods.WTSRegisterSessionNotification(Handle, NativeMethods.NOTIFY_FOR_THIS_SESSION);
        var g = NativeMethods.GUID_CONSOLE_DISPLAY_STATE;
        _displayNotify = NativeMethods.RegisterPowerSettingNotification(Handle, ref g, 0);

        _pollTimer = new System.Windows.Forms.Timer { Interval = 550 };
        _pollTimer.Tick += (_, _) => EvaluateFullscreen();
        _pollTimer.Start();
    }

    public void RegisterOwnHandle(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero) _ownHandles.Add(hwnd);
    }

    public bool IsSuppressedForMonitor(string deviceName)
    {
        if (_sessionLocked || _systemSuspended) return true;
        if (!_isHideOnFullscreenEnabled()) return false;
        return _fullscreenMonitors.Contains(deviceName);
    }

    private void EvaluateFullscreen()
    {
        var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_isHideOnFullscreenEnabled())
        {
            bool shellReportsFullscreen = false;
            if (NativeMethods.SHQueryUserNotificationState(out var quns) == 0)
            {
                shellReportsFullscreen = quns is
                    NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY or
                    NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN or
                    NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE;
            }

            var fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero &&
                !_ownHandles.Contains(fg) &&
                NativeMethods.IsWindowVisible(fg) &&
                !NativeMethods.IsIconic(fg))
            {
                var cls = NativeMethods.GetClassNameSafe(fg);
                if (cls is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                    or "NotifyIconOverflowWindow" or "Windows.UI.Core.CoreWindow"))
                {
                    if (NativeMethods.GetWindowRect(fg, out var rc))
                    {
                        var rect = new Rectangle(rc.Left, rc.Top, rc.Width, rc.Height);
                        foreach (var mon in _monitorManager.GetAllDisplays())
                        {
                            bool covers = rect.Left <= mon.Bounds.Left &&
                                          rect.Top <= mon.Bounds.Top &&
                                          rect.Right >= mon.Bounds.Right &&
                                          rect.Bottom >= mon.Bounds.Bottom;
                            // Only suppress when Windows reports true fullscreen/D3D/presentation mode,
                            // or a non-zoomed borderless window strictly spans the entire monitor bounds.
                            bool isTrueFullscreen = shellReportsFullscreen ||
                                (covers && !NativeMethods.IsZoomed(fg) && cls != "Chrome_WidgetWin_1" && cls != "ApplicationFrameWindow");
                            if (covers && isTrueFullscreen)
                            {
                                next.Add(mon.DeviceName);
                            }
                        }
                    }
                }
            }
        }

        if (!next.SetEquals(_fullscreenMonitors))
        {
            _fullscreenMonitors.Clear();
            foreach (var m in next) _fullscreenMonitors.Add(m);
            FullscreenOrPowerChanged?.Invoke();
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_WTSSESSION_CHANGE)
        {
            int code = m.WParam.ToInt32();
            if (code == NativeMethods.WTS_SESSION_LOCK)
            {
                _sessionLocked = true;
                FullscreenOrPowerChanged?.Invoke();
            }
            else if (code == NativeMethods.WTS_SESSION_UNLOCK)
            {
                _sessionLocked = false;
                FullscreenOrPowerChanged?.Invoke();
            }
        }
        else if (m.Msg == NativeMethods.WM_POWERBROADCAST)
        {
            int pbt = m.WParam.ToInt32();
            if (pbt == NativeMethods.PBT_APMSUSPEND)
            {
                _systemSuspended = true;
                FullscreenOrPowerChanged?.Invoke();
            }
            else if (pbt is NativeMethods.PBT_APMRESUMEAUTOMATIC or NativeMethods.PBT_APMRESUMESUSPEND)
            {
                _systemSuspended = false;
                FullscreenOrPowerChanged?.Invoke();
            }
        }
        else if (m.Msg == NativeMethods.WM_DISPLAYCHANGE)
        {
            FullscreenOrPowerChanged?.Invoke();
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
        _pollTimer.Stop();
        _pollTimer.Dispose();
        if (_wtsRegistered) NativeMethods.WTSUnRegisterSessionNotification(Handle);
        if (_displayNotify != IntPtr.Zero) NativeMethods.UnregisterPowerSettingNotification(_displayNotify);
        DestroyHandle();
    }
}
