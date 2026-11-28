using System.Drawing;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using VistaDock.Core.Configuration;
using VistaDock.Core.Diagnostics;
using VistaDock.Core.Dock;
using VistaDock.Core.Services;
using VistaDock.Host.Interop;
using VistaDock.Host.Shell;

namespace VistaDock.Host.Windows;

/// <summary>
/// Per-pixel transparent WebView2 dock host window.
/// Uses SetWindowRgn padded around the resting/hovered shelf so WebView2's child Chromium HWND
/// NEVER intercepts clicks outside the dock, and hides via SW_HIDE when auto-hidden.
/// </summary>
public sealed class DockWindowForm : Form
{
    private const int ShadowHaloPadPx = 12;

    private readonly AppPaths _paths;
    private readonly LocalLogger _logger;
    private readonly string _monitorDeviceName;
    private readonly CoreWebView2Environment _sharedEnvironment;
    private readonly WebView2 _webView;
    private readonly GlassBackdropForm _backdrop;
    private readonly System.Windows.Forms.Timer _hoverWatchdog;
    private readonly System.Windows.Forms.Timer _autoHideFinishTimer;

    private DockWindowPlacement _placement;
    private Rectangle _lastShelfScreenRect;
    private IntRect _restingHitRectLocal;
    private IntRect _activeHitRectLocal;
    private int _lastCornerRadiusPx = 9;
    private bool _webViewReady;
    private bool _isHoveredOrExpanded;
    private bool _isDockHidden;
    private bool _isFullscreenSuppressed;
    private bool _isDragHitExpanded;
    private bool _useNativeDwmBlur;
    private string? _pendingStateJson;
    private string? _pendingRunningJson;

    public string MonitorDeviceName => _monitorDeviceName;
    public DockWindowPlacement CurrentPlacement => _placement;
    public Rectangle InteractiveScreenRect =>
        new(
            _placement.WindowBounds.Left + (_isHoveredOrExpanded ? _activeHitRectLocal.Left : _restingHitRectLocal.Left),
            _placement.WindowBounds.Top + (_isHoveredOrExpanded ? _activeHitRectLocal.Top : _restingHitRectLocal.Top),
            _isHoveredOrExpanded ? _activeHitRectLocal.Width : _restingHitRectLocal.Width,
            _isHoveredOrExpanded ? _activeHitRectLocal.Height : _restingHitRectLocal.Height);
    public bool IsWebViewReady => _webViewReady;

    public event Action<string, ValidatedIpcMessage, IReadOnlyList<string>>? DockActionReceived;
    public event Action<string>? DisplayOrDpiChanged;
    public event Action? SystemSettingsChanged;
    public event Action<DockWindowForm>? DockReady;

    public DockWindowForm(
        AppPaths paths,
        LocalLogger logger,
        CoreWebView2Environment sharedEnvironment,
        string monitorDeviceName,
        DockWindowPlacement initialPlacement,
        bool startsHidden)
    {
        _paths = paths;
        _logger = logger;
        _sharedEnvironment = sharedEnvironment;
        _monitorDeviceName = monitorDeviceName;
        _placement = initialPlacement;
        _isDockHidden = startsHidden;
        _restingHitRectLocal = initialPlacement.ShelfBoundsInWindow;
        _activeHitRectLocal = initialPlacement.ShelfBoundsInWindow;

        SetStyle(ControlStyles.SupportsTransparentBackColor, true);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.Black;
        Text = $"VistaDock ({monitorDeviceName})";

        Bounds = ToRectangle(initialPlacement.WindowBounds);

        _backdrop = new GlassBackdropForm();

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.Transparent,
            AllowExternalDrop = true
        };
        Controls.Add(_webView);

        _hoverWatchdog = new System.Windows.Forms.Timer { Interval = 35 };
        _hoverWatchdog.Tick += (_, _) => CheckHoverAndExplorerDrag();

        _autoHideFinishTimer = new System.Windows.Forms.Timer { Interval = 220 };
        _autoHideFinishTimer.Tick += (_, _) =>
        {
            _autoHideFinishTimer.Stop();
            if (_isDockHidden && IsHandleCreated)
            {
                _backdrop.HideImmediate();
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_HIDE);
            }
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= unchecked((int)(
                NativeMethods.WS_EX_TOOLWINDOW |
                NativeMethods.WS_EX_NOACTIVATE |
                NativeMethods.WS_EX_TOPMOST));
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var margins = new NativeMethods.MARGINS(-1);
        _ = NativeMethods.DwmExtendFrameIntoClientArea(Handle, ref margins);

        int one = 1;
        _ = NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_EXCLUDED_FROM_PEEK, ref one, sizeof(int));

        // Keep hit region empty (0x0) if starting hidden until WebView2 finishes loading,
        // so EnsureCoreWebView2Async never stalls while remaining completely invisible & click-through.
        if (_isDockHidden)
        {
            ApplyEmptyHitRegion();
        }
        else
        {
            ApplyWindowHitRegion(_restingHitRectLocal, _lastCornerRadiusPx);
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (_useNativeDwmBlur)
        {
            _ = _backdrop.Handle;
        }
        if (_isDockHidden)
        {
            _backdrop.HideImmediate();
            ApplyEmptyHitRegion();
        }
        else
        {
            if (IsHandleCreated && !NativeMethods.IsWindowVisible(Handle))
            {
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNOACTIVATE);
            }
            SyncBackdropToPlacement();
        }
        _hoverWatchdog.Start();
        _ = InitializeWebViewAsync();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.Transparent);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            m.Result = (IntPtr)NativeMethods.MA_NOACTIVATE;
            return;
        }

        if (m.Msg == NativeMethods.WM_DISPLAYCHANGE || m.Msg == NativeMethods.WM_DPICHANGED)
        {
            base.WndProc(ref m);
            DisplayOrDpiChanged?.Invoke(_monitorDeviceName);
            return;
        }

        if (m.Msg == NativeMethods.WM_SETTINGCHANGE)
        {
            base.WndProc(ref m);
            SystemSettingsChanged?.Invoke();
            return;
        }

        base.WndProc(ref m);
    }

    public void UpdatePlacement(DockWindowPlacement placement, AppearanceSettings appearance, bool isHidden)
    {
        var prevBounds = Bounds;
        _placement = placement;
        _isDockHidden = isHidden;
        _lastCornerRadiusPx = (int)Math.Round(appearance.CornerRadius * placement.ScaleFactor);
        _useNativeDwmBlur = appearance.UseNativeDwmBlur && appearance.Blur > 0;

        var rect = ToRectangle(placement.WindowBounds);
        if (prevBounds != rect)
        {
            _lastShelfScreenRect = Rectangle.Empty;
            _restingHitRectLocal = placement.ShelfBoundsInWindow;
            _activeHitRectLocal = placement.ShelfBoundsInWindow;
            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HWND_TOPMOST,
                rect.Left,
                rect.Top,
                rect.Width,
                rect.Height,
                NativeMethods.SWP_NOACTIVATE | (isHidden || _isFullscreenSuppressed ? 0u : NativeMethods.SWP_SHOWWINDOW));
        }

        _backdrop.ConfigureStyle(
            appearance.UseNativeDwmBlur,
            appearance.Theme,
            appearance.TintColor,
            appearance.DockTransparency,
            appearance.Blur,
            _lastCornerRadiusPx);

        if (!_isHoveredOrExpanded)
        {
            ApplyWindowHitRegion(_restingHitRectLocal, _lastCornerRadiusPx);
        }

        if (isHidden || _isFullscreenSuppressed)
        {
            _backdrop.HideImmediate();
            if (_webViewReady && IsHandleCreated)
            {
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_HIDE);
            }
            else if (IsHandleCreated)
            {
                ApplyEmptyHitRegion();
            }
        }
        else
        {
            if (IsHandleCreated && !NativeMethods.IsWindowVisible(Handle))
            {
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNOACTIVATE);
            }
            ApplyWindowHitRegion(_restingHitRectLocal, _lastCornerRadiusPx);
            SyncBackdropToPlacement();
        }
    }

    public void SetAutoHideVisibility(bool hidden)
    {
        if (_isDockHidden == hidden) return;
        _isDockHidden = hidden;

        if (hidden)
        {
            _isHoveredOrExpanded = false;
            _backdrop.HideImmediate();
            PostEnvelope("autoHideState", new { hidden = true });
            _autoHideFinishTimer.Stop();
            _autoHideFinishTimer.Start();
        }
        else
        {
            _autoHideFinishTimer.Stop();
            if (!_isFullscreenSuppressed && IsHandleCreated)
            {
                ApplyWindowHitRegion(_restingHitRectLocal, _lastCornerRadiusPx);
                NativeMethods.SetWindowPos(
                    Handle,
                    NativeMethods.HWND_TOPMOST,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
                SyncBackdropToPlacement();
            }
            PostEnvelope("autoHideState", new { hidden = false });
        }
    }

    public void SetFullscreenSuppressed(bool suppressed)
    {
        _isFullscreenSuppressed = suppressed;
        if (!IsHandleCreated) return;
        if (suppressed)
        {
            _autoHideFinishTimer.Stop();
            _backdrop.HideImmediate();
            NativeMethods.ShowWindow(Handle, NativeMethods.SW_HIDE);
        }
        else if (!_isDockHidden)
        {
            NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNOACTIVATE);
            SyncBackdropToPlacement();
        }
    }

    public void SendStateJson(string stateJson)
    {
        if (!_webViewReady || _webView.CoreWebView2 is null)
        {
            _pendingStateJson = stateJson;
            return;
        }
        PostRawJson("syncState", stateJson);
    }

    public void SendRunningItemsJson(string runningJson)
    {
        if (!_webViewReady || _webView.CoreWebView2 is null)
        {
            _pendingRunningJson = runningJson;
            return;
        }
        PostRawJson("runningItems", runningJson);
    }

    public void SendRepositionMode(bool active) => PostEnvelope("repositionMode", new { active });

    public void NotifyLaunchResult(string itemId, bool success, string message) =>
        PostEnvelope("launchFeedback", new { itemId, success, message });

    public async Task CapturePreviewAsync(string outputPngPath, bool simulateHover = false)
    {
        if (!_webViewReady || _webView.CoreWebView2 is null) return;
        if (simulateHover)
        {
            await _webView.CoreWebView2.ExecuteScriptAsync("""
                (() => {
                  const shelf = document.getElementById('dock-shelf');
                  const items = document.querySelectorAll('.dock-item');
                  const mid = items[Math.floor(items.length / 2)];
                  if (shelf && mid) {
                    const r = mid.getBoundingClientRect();
                    shelf.dispatchEvent(new PointerEvent('pointerenter', { bubbles: true, clientX: r.left + r.width / 2, clientY: r.top + r.height / 2 }));
                    shelf.dispatchEvent(new PointerEvent('pointermove', { bubbles: true, clientX: r.left + r.width / 2, clientY: r.top + r.height / 2 }));
                    mid.dispatchEvent(new PointerEvent('pointerenter', { bubbles: true, clientX: r.left + r.width / 2, clientY: r.top + r.height / 2 }));
                  }
                })();
            """);
            await Task.Delay(380);
        }
        await using var fs = File.Create(outputPngPath);
        await _webView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            await _webView.EnsureCoreWebView2Async(_sharedEnvironment);
            var core = _webView.CoreWebView2;

            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = false;

            var uiDir = Path.Combine(AppContext.BaseDirectory, "ui");
            var assetsDir = Path.Combine(AppContext.BaseDirectory, "assets");

            core.SetVirtualHostNameToFolderMapping("vistadock.local", uiDir, CoreWebView2HostResourceAccessKind.Allow);
            core.SetVirtualHostNameToFolderMapping("vistadock-assets.local", assetsDir, CoreWebView2HostResourceAccessKind.Allow);
            core.SetVirtualHostNameToFolderMapping("vistadock-cache.local", _paths.IconCacheDirectory, CoreWebView2HostResourceAccessKind.Allow);
            core.SetVirtualHostNameToFolderMapping("vistadock-custom.local", _paths.CustomAssetsDirectory, CoreWebView2HostResourceAccessKind.Allow);

            core.NavigationStarting += (_, args) =>
            {
                if (!args.Uri.StartsWith(IconExtractionService.AppOrigin, StringComparison.OrdinalIgnoreCase) &&
                    !args.Uri.StartsWith(IconExtractionService.AssetsOrigin, StringComparison.OrdinalIgnoreCase))
                {
                    args.Cancel = true;
                }
            };

            core.NewWindowRequested += (_, args) => args.Handled = true;

            core.ProcessFailed += (_, args) =>
            {
                _logger.Error($"WebView2 process failed ({args.ProcessFailedKind}) on '{_monitorDeviceName}'.");
                if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    BeginInvoke(() => _ = InitializeWebViewAsync());
                }
                else
                {
                    BeginInvoke(() => core.Reload());
                }
            };

            core.WebMessageReceived += OnWebMessageReceived;
            core.Navigate($"{IconExtractionService.AppOrigin}/dock.html");
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed initializing WebView2 on '{_monitorDeviceName}'", ex);
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        var raw = args.WebMessageAsJson;
        if (raw.StartsWith('"'))
        {
            raw = JsonSerializer.Deserialize<string>(raw) ?? string.Empty;
        }

        if (!IpcValidator.TryParseDockMessage(raw, out var validated, out var err) || validated is null)
        {
            _logger.Warn($"Rejected dock IPC: {err}");
            return;
        }

        var droppedPaths = new List<string>();
        if (args.AdditionalObjects is not null)
        {
            foreach (var obj in args.AdditionalObjects)
            {
                if (obj is CoreWebView2File file && !string.IsNullOrWhiteSpace(file.Path))
                {
                    droppedPaths.Add(file.Path);
                }
                else if (obj is CoreWebView2FileSystemHandle fsHandle && !string.IsNullOrWhiteSpace(fsHandle.Path))
                {
                    droppedPaths.Add(fsHandle.Path);
                }
            }
        }

        switch (validated.Action)
        {
            case "rendererReady":
                _webViewReady = true;
                if (!string.IsNullOrEmpty(_pendingStateJson))
                {
                    PostRawJson("syncState", _pendingStateJson);
                    _pendingStateJson = null;
                }
                if (!string.IsNullOrEmpty(_pendingRunningJson))
                {
                    PostRawJson("runningItems", _pendingRunningJson);
                    _pendingRunningJson = null;
                }
                PostEnvelope("autoHideState", new { hidden = _isDockHidden });
                if (_isDockHidden)
                {
                    _backdrop.HideImmediate();
                    NativeMethods.ShowWindow(Handle, NativeMethods.SW_HIDE);
                }
                DockReady?.Invoke(this);
                return;

            case "updateHitRegion":
                HandleHitRegionUpdate(validated.Payload);
                return;

            case "updateShelfMetrics":
                HandleShelfMetricsUpdate(validated.Payload);
                return;

            case "hoverStateChanged":
                _isHoveredOrExpanded = validated.Payload.TryGetProperty("hovered", out var hProp) && hProp.ValueKind == JsonValueKind.True;
                break;
        }

        DockActionReceived?.Invoke(_monitorDeviceName, validated, droppedPaths);
    }

    private void HandleHitRegionUpdate(JsonElement payload)
    {
        if (!TryReadRect(payload, out var logicalRect, out int radiusLogical)) return;
        double scale = _placement.ScaleFactor;
        var pxRect = new IntRect(
            (int)Math.Floor(logicalRect.Left * scale),
            (int)Math.Floor(logicalRect.Top * scale),
            (int)Math.Ceiling(logicalRect.Width * scale),
            (int)Math.Ceiling(logicalRect.Height * scale));

        bool expanded = payload.TryGetProperty("expanded", out var exp) && exp.ValueKind == JsonValueKind.True;
        int radPx = (int)Math.Round(radiusLogical * scale);
        if (expanded)
        {
            _activeHitRectLocal = pxRect;
            ApplyWindowHitRegion(pxRect, radPx);
        }
        else
        {
            _restingHitRectLocal = pxRect;
            if (!_isDragHitExpanded)
            {
                ApplyWindowHitRegion(pxRect, radPx);
            }
        }
    }

    private void HandleShelfMetricsUpdate(JsonElement payload)
    {
        if (!TryReadRect(payload, out var logicalRect, out int radiusLogical)) return;
        double scale = _placement.ScaleFactor;
        var winBounds = _placement.WindowBounds;
        var screenRect = new Rectangle(
            winBounds.Left + (int)Math.Round(logicalRect.Left * scale),
            winBounds.Top + (int)Math.Round(logicalRect.Top * scale),
            (int)Math.Round(logicalRect.Width * scale),
            (int)Math.Round(logicalRect.Height * scale));

        _lastCornerRadiusPx = (int)Math.Round(radiusLogical * scale);
        _lastShelfScreenRect = screenRect;
        bool shouldShow = _useNativeDwmBlur && IsHandleCreated && NativeMethods.IsWindowVisible(Handle) && !_isDockHidden && !_isFullscreenSuppressed;
        _backdrop.SyncToShelf(Handle, screenRect, _lastCornerRadiusPx, visible: shouldShow);
    }

    private void CheckHoverAndExplorerDrag()
    {
        if (!IsHandleCreated || !NativeMethods.IsWindowVisible(Handle) || _isDockHidden || _isFullscreenSuppressed) return;
        if (!NativeMethods.GetCursorPos(out var pt)) return;

        var cursor = new Point(pt.X, pt.Y);
        bool leftButtonDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) & 0x8000) != 0;

        // Expand hit region briefly while dragging files from Explorer near the dock
        var restingScreen = new Rectangle(
            _placement.WindowBounds.Left + _restingHitRectLocal.Left,
            _placement.WindowBounds.Top + _restingHitRectLocal.Top,
            _restingHitRectLocal.Width,
            _restingHitRectLocal.Height);

        bool nearForDrag = leftButtonDown && Rectangle.Inflate(restingScreen, 36, 36).Contains(cursor);
        if (nearForDrag && !_isDragHitExpanded)
        {
            _isDragHitExpanded = true;
            var expanded = new IntRect(
                _restingHitRectLocal.Left - 36,
                _restingHitRectLocal.Top - 36,
                _restingHitRectLocal.Width + 72,
                _restingHitRectLocal.Height + 72);
            ApplyWindowHitRegion(expanded, _lastCornerRadiusPx);
        }
        else if (!nearForDrag && _isDragHitExpanded)
        {
            _isDragHitExpanded = false;
            if (!_isHoveredOrExpanded)
            {
                ApplyWindowHitRegion(_restingHitRectLocal, _lastCornerRadiusPx);
            }
        }

        if (_isHoveredOrExpanded && !leftButtonDown)
        {
            var activeScreen = Rectangle.Inflate(InteractiveScreenRect, 14, 14);
            if (!activeScreen.Contains(cursor))
            {
                _isHoveredOrExpanded = false;
                ApplyWindowHitRegion(_restingHitRectLocal, _lastCornerRadiusPx);
                PostEnvelope("forceLeave", new { });
            }
        }
    }

    private void ApplyEmptyHitRegion()
    {
        if (!IsHandleCreated) return;
        IntPtr rgn = NativeMethods.CreateRectRgn(0, 0, 0, 0);
        if (rgn != IntPtr.Zero)
        {
            if (NativeMethods.SetWindowRgn(Handle, rgn, false) == 0)
            {
                NativeMethods.DeleteObject(rgn);
            }
        }
    }

    private void ApplyWindowHitRegion(IntRect localRect, int cornerRadiusPx)
    {
        if (!IsHandleCreated) return;
        int pad = ShadowHaloPadPx;
        int x1 = Math.Clamp(localRect.Left - pad, 0, Math.Max(0, Width - 1));
        int y1 = Math.Clamp(localRect.Top - pad, 0, Math.Max(0, Height - 1));
        int x2 = Math.Clamp(localRect.Right + pad, x1 + 8, Math.Max(x1 + 8, Width));
        int y2 = Math.Clamp(localRect.Bottom + pad, y1 + 8, Math.Max(y1 + 8, Height));
        int rad = Math.Clamp((cornerRadiusPx + pad) * 2, 0, Math.Min(x2 - x1, y2 - y1));

        IntPtr rgn = rad > 0
            ? NativeMethods.CreateRoundRectRgn(x1, y1, x2 + 1, y2 + 1, rad, rad)
            : NativeMethods.CreateRectRgn(x1, y1, x2, y2);

        if (rgn != IntPtr.Zero)
        {
            if (NativeMethods.SetWindowRgn(Handle, rgn, true) == 0)
            {
                NativeMethods.DeleteObject(rgn);
            }
        }
    }

    private void SyncBackdropToPlacement()
    {
        if (!_useNativeDwmBlur || _isDockHidden || _isFullscreenSuppressed || !IsHandleCreated || !NativeMethods.IsWindowVisible(Handle))
        {
            _backdrop.HideImmediate();
            return;
        }
        var shelfRect = _lastShelfScreenRect.Width >= 16
            ? _lastShelfScreenRect
            : ToRectangle(_placement.ShelfBoundsScreen);
        _backdrop.SyncToShelf(Handle, shelfRect, _lastCornerRadiusPx, visible: true);
    }

    private void PostEnvelope(string type, object payload)
    {
        if (!_webViewReady || _webView.CoreWebView2 is null) return;
        var json = JsonSerializer.Serialize(new { type, payload }, ConfigStore.SerializerOptions);
        _webView.CoreWebView2.PostWebMessageAsJson(json);
    }

    private void PostRawJson(string type, string payloadJson)
    {
        if (!_webViewReady || _webView.CoreWebView2 is null) return;
        _webView.CoreWebView2.PostWebMessageAsJson($"{{\"type\":\"{type}\",\"payload\":{payloadJson}}}");
    }

    private static bool TryReadRect(JsonElement payload, out IntRect rect, out int radius)
    {
        rect = default;
        radius = 9;
        if (!payload.TryGetProperty("x", out var x) ||
            !payload.TryGetProperty("y", out var y) ||
            !payload.TryGetProperty("width", out var w) ||
            !payload.TryGetProperty("height", out var h))
        {
            return false;
        }
        rect = new IntRect(
            (int)Math.Round(x.GetDouble()),
            (int)Math.Round(y.GetDouble()),
            Math.Max(10, (int)Math.Round(w.GetDouble())),
            Math.Max(10, (int)Math.Round(h.GetDouble())));
        if (payload.TryGetProperty("radius", out var r) && r.ValueKind == JsonValueKind.Number)
        {
            radius = Math.Clamp((int)Math.Round(r.GetDouble()), 0, 48);
        }
        return true;
    }

    private static Rectangle ToRectangle(IntRect r) => new(r.Left, r.Top, r.Width, r.Height);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hoverWatchdog.Stop();
            _hoverWatchdog.Dispose();
            _autoHideFinishTimer.Stop();
            _autoHideFinishTimer.Dispose();
            _backdrop.Dispose();
            _webView.Dispose();
        }
        base.Dispose(disposing);
    }
}
