using System.Drawing;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using VistaDock.Core.Configuration;
using VistaDock.Core.Diagnostics;
using VistaDock.Core.Dock;
using VistaDock.Core.Services;
using VistaDock.Host.Interop;
using VistaDock.Host.Monitors;
using VistaDock.Host.Services;
using VistaDock.Host.Shell;
using VistaDock.Host.Windows;

namespace VistaDock.Host.Dock;

/// <summary>
/// Central VistaDock runtime controller managing multi-monitor dock windows,
/// configuration persistence, auto-hide, fullscreen suppression, running indicators, and Settings.
/// </summary>
public sealed class DockController : IDisposable
{
    private readonly AppPaths _paths;
    private readonly ConfigStore _configStore;
    private readonly MonitorManager _monitorManager;
    private readonly ShellLaunchService _launchService;
    private readonly IconExtractionService _iconService;
    private readonly RunningAppTracker _runningTracker;
    private readonly StartupRegistrationService _startupService;
    private readonly FullscreenMonitorService _fullscreenService;
    private readonly LocalLogger _logger;

    private readonly Dictionary<string, DockWindowForm> _dockWindows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _autoHideHiddenState = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _lastPointerInsideAt = new(StringComparer.OrdinalIgnoreCase);

    private readonly System.Windows.Forms.Timer _autoHideTimer;
    private readonly System.Windows.Forms.Timer _runningAppsTimer;

    private CoreWebView2Environment? _sharedWebViewEnv;
    private DockConfig _config;
    private string? _startupConfigWarning;
    private bool _manuallyHiddenByTray;
    private bool _repositionModeActive;
    private HashSet<string> _lastRunningIds = new(StringComparer.Ordinal);
    private SettingsWindowForm? _settingsWindow;
    private TrayController? _trayController;

    public DockConfig Config => _config;
    public event Action? StateSynced;

    public async Task CapturePreviewBundleAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var originalPos = _config.Dock.Position;
        var originalAutoHide = _config.Behaviour.AutoHide;
        _config.Behaviour.AutoHide = false;

        // Capture Top edge (default RocketDock orientation) first
        _config.Dock.Position = DockEdges.Top;
        foreach (var (mon, win) in _dockWindows)
        {
            _autoHideHiddenState[mon] = false;
            win.SetAutoHideVisibility(false);
        }
        SyncAllWindows();
        OpenSettingsWindow();

        for (int i = 0; i < 80; i++)
        {
            bool dockReady = _dockWindows.Values.Any(w => w.IsWebViewReady);
            bool settingsReady = _settingsWindow?.IsWebViewReady ?? false;
            if (dockReady && settingsReady) break;
            await Task.Delay(100);
        }
        await Task.Delay(450);

        var primaryDock = _dockWindows.Values.FirstOrDefault();
        if (primaryDock is not null)
        {
            await primaryDock.CapturePreviewAsync(Path.Combine(outputDir, "dock-top-rest.png"), simulateHover: false);
            await primaryDock.CapturePreviewAsync(Path.Combine(outputDir, "dock-top-hover.png"), simulateHover: true);

            // Also preview Right vertical dock in memory without touching saved config
            _config.Dock.Position = DockEdges.Right;
            SyncAllWindows();
            await Task.Delay(450);
            await primaryDock.CapturePreviewAsync(Path.Combine(outputDir, "dock-right-rest.png"), simulateHover: false);
        }
        if (_settingsWindow is not null)
        {
            await _settingsWindow.CapturePreviewAsync(Path.Combine(outputDir, "settings-preview.png"));
        }

        _config.Dock.Position = originalPos;
        _config.Behaviour.AutoHide = originalAutoHide;
    }

    public DockController(
        AppPaths paths,
        ConfigStore configStore,
        MonitorManager monitorManager,
        ShellLaunchService launchService,
        IconExtractionService iconService,
        RunningAppTracker runningTracker,
        StartupRegistrationService startupService,
        LocalLogger logger)
    {
        _paths = paths;
        _configStore = configStore;
        _monitorManager = monitorManager;
        _launchService = launchService;
        _iconService = iconService;
        _runningTracker = runningTracker;
        _startupService = startupService;
        _logger = logger;

        var loadResult = _configStore.Load();
        _config = loadResult.Config;
        _startupConfigWarning = loadResult.WarningMessage;

        if (!loadResult.LoadedFromDisk && !loadResult.HadParseError)
        {
            _launchService.PopulateInitialVerifiedDefaults(_config);
            _configStore.Save(_config);
        }
        else if (loadResult.HadParseError)
        {
            _logger.Warn(_startupConfigWarning ?? "Configuration had parse error.");
        }

        _fullscreenService = new FullscreenMonitorService(_monitorManager, () => _config.Behaviour.HideOnFullscreen);
        _fullscreenService.FullscreenOrPowerChanged += SyncFullscreenSuppression;

        _autoHideTimer = new System.Windows.Forms.Timer { Interval = 65 };
        _autoHideTimer.Tick += (_, _) => EvaluateAutoHide();

        _runningAppsTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _runningAppsTimer.Tick += (_, _) => PollRunningApps();

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public async Task InitializeAsync()
    {
        _paths.EnsureDirectoriesExist();
        Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "00000000");

        var envOptions = new CoreWebView2EnvironmentOptions
        {
            AdditionalBrowserArguments = "--disable-background-timer-throttling=false"
        };
        _sharedWebViewEnv = await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: _paths.WebViewDataDirectory,
            options: envOptions);

        _startupService.Apply(_config.General.StartWithWindows);

        _trayController = new TrayController(
            showDock: ShowAllDocks,
            hideDock: HideAllDocks,
            openSettings: OpenSettingsWindow,
            restartDock: RestartDockWindows,
            exitApp: () => Application.Exit());
        _trayController.SetVisible(_config.General.ShowTrayIcon);
        _trayController.UpdateDockVisibilityState(isDockVisible: true);

        if (!string.IsNullOrWhiteSpace(_startupConfigWarning))
        {
            _trayController.ShowInfoBalloon("VistaDock Configuration Warning", _startupConfigWarning);
        }

        RebuildDockWindows();
        _autoHideTimer.Start();
        _runningAppsTimer.Start();
        PollRunningApps();
    }

    public void ShowAllDocks()
    {
        _manuallyHiddenByTray = false;
        _trayController?.UpdateDockVisibilityState(true);
        foreach (var (mon, win) in _dockWindows)
        {
            _autoHideHiddenState[mon] = false;
            win.Show();
            win.SetAutoHideVisibility(false);
            UpdateWindowPlacement(mon, win);
        }
        SyncFullscreenSuppression();
    }

    public void HideAllDocks()
    {
        _manuallyHiddenByTray = true;
        _trayController?.UpdateDockVisibilityState(false);
        foreach (var win in _dockWindows.Values)
        {
            win.SetFullscreenSuppressed(true);
        }
    }

    public void RestartDockWindows()
    {
        _iconService.InvalidateCache();
        RebuildDockWindows();
        PollRunningApps();
    }

    public void OpenSettingsWindow()
    {
        if (_sharedWebViewEnv is null) return;
        if (_settingsWindow is { IsDisposed: false })
        {
            if (_settingsWindow.WindowState == FormWindowState.Minimized)
            {
                _settingsWindow.WindowState = FormWindowState.Normal;
            }
            _settingsWindow.Activate();
            _settingsWindow.BringToFront();
            return;
        }

        _settingsWindow = new SettingsWindowForm(_paths, _logger, _sharedWebViewEnv, this);
        _settingsWindow.FormClosed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _fullscreenService.RegisterOwnHandle(_settingsWindow.Handle);
    }

    public void ToggleRepositionMode()
    {
        _repositionModeActive = !_repositionModeActive;
        if (_repositionModeActive)
        {
            ShowAllDocks();
        }
        foreach (var win in _dockWindows.Values)
        {
            win.SendRepositionMode(_repositionModeActive);
        }
    }

    public void ApplyConfigPatch(JsonElement patch)
    {
        var json = JsonSerializer.Serialize(_config, ConfigStore.SerializerOptions);
        var cloned = JsonSerializer.Deserialize<DockConfig>(json, ConfigStore.SerializerOptions) ?? DockConfig.CreateDefault();

        // Patch can replace entire sections or sub-objects safely
        var patchRoot = patch;
        if (patch.TryGetProperty("general", out var g))
        {
            cloned.General = JsonSerializer.Deserialize<GeneralSettings>(g.GetRawText(), ConfigStore.SerializerOptions) ?? cloned.General;
        }
        if (patch.TryGetProperty("appearance", out var a))
        {
            cloned.Appearance = JsonSerializer.Deserialize<AppearanceSettings>(a.GetRawText(), ConfigStore.SerializerOptions) ?? cloned.Appearance;
        }
        if (patch.TryGetProperty("behaviour", out var b))
        {
            cloned.Behaviour = JsonSerializer.Deserialize<BehaviourSettings>(b.GetRawText(), ConfigStore.SerializerOptions) ?? cloned.Behaviour;
        }
        if (patch.TryGetProperty("dock", out var d))
        {
            cloned.Dock = JsonSerializer.Deserialize<DockSettings>(d.GetRawText(), ConfigStore.SerializerOptions) ?? cloned.Dock;
        }
        if (patch.TryGetProperty("sections", out var s))
        {
            cloned.Sections = JsonSerializer.Deserialize<List<DockSection>>(s.GetRawText(), ConfigStore.SerializerOptions) ?? cloned.Sections;
        }

        bool monitorTopologyChanged =
            !string.Equals(_config.Dock.MultiMonitorMode, cloned.Dock.MultiMonitorMode, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_config.Dock.MonitorDeviceName, cloned.Dock.MonitorDeviceName, StringComparison.OrdinalIgnoreCase) ||
            _config.Dock.Monitors.Count != cloned.Dock.Monitors.Count;

        _config = ConfigStore.MigrateAndNormalize(cloned);
        _configStore.Save(_config);
        _startupService.Apply(_config.General.StartWithWindows);
        _trayController?.SetVisible(_config.General.ShowTrayIcon);

        if (monitorTopologyChanged)
        {
            RebuildDockWindows();
        }
        else
        {
            SyncAllWindows();
        }
        StateSynced?.Invoke();
    }

    public void ApplyThemePreset(string theme)
    {
        var preset = AppearanceSettings.FromPreset(theme);
        preset.Reflection = _config.Appearance.Reflection;
        preset.ReflectionOpacity = _config.Appearance.ReflectionOpacity;
        preset.Shadows = _config.Appearance.Shadows;
        preset.UseNativeDwmBlur = _config.Appearance.UseNativeDwmBlur;
        preset.DockPadding = _config.Appearance.DockPadding;
        preset.CornerRadius = _config.Appearance.CornerRadius;
        preset.ShelfHeight = _config.Appearance.ShelfHeight;
        preset.ShelfWidth = _config.Appearance.ShelfWidth;
        preset.SeparatorSpacing = _config.Appearance.SeparatorSpacing;
        preset.ShowSectionLabels = _config.Appearance.ShowSectionLabels;

        _config.Appearance = preset;
        SaveAndSyncAll();
    }

    public void ResetAppearanceAndBehaviourOnly()
    {
        var defaults = DockConfig.CreateDefault();
        _config.General = defaults.General;
        _config.Appearance = defaults.Appearance;
        _config.Behaviour = defaults.Behaviour;
        _config.Dock = defaults.Dock;
        _startupService.Apply(_config.General.StartWithWindows);
        _trayController?.SetVisible(_config.General.ShowTrayIcon);
        SaveAndSyncAll();
        RebuildDockWindows();
    }

    public void RestoreFactoryDefaults()
    {
        _config = DockConfig.CreateDefault();
        _launchService.PopulateInitialVerifiedDefaults(_config);
        _iconService.InvalidateCache();
        _startupService.Apply(_config.General.StartWithWindows);
        _trayController?.SetVisible(_config.General.ShowTrayIcon);
        SaveAndSyncAll();
        RebuildDockWindows();
    }

    public string ExportConfigJson() => _configStore.ExportJson(_config);

    public bool TryImportConfigJson(string json, out string error)
    {
        if (_configStore.TryImportJson(json, out var imported, out error) && imported is not null)
        {
            _config = imported;
            _iconService.InvalidateCache();
            _startupService.Apply(_config.General.StartWithWindows);
            _trayController?.SetVisible(_config.General.ShowTrayIcon);
            SaveAndSyncAll();
            RebuildDockWindows();
            return true;
        }
        return false;
    }

    public void AddSection(string name)
    {
        var clean = string.IsNullOrWhiteSpace(name) ? "New Section" : name.Trim();
        _config.Sections.Add(new DockSection
        {
            Id = $"sec-{Guid.NewGuid().ToString("N")[..6]}",
            Name = clean,
            Visible = true,
            SeparatorBefore = true,
            Collapsible = true,
            Items = []
        });
        SaveAndSyncAll();
    }

    public void RenameSection(string sectionId, string newName)
    {
        var sec = _config.Sections.FirstOrDefault(s => s.Id == sectionId);
        if (sec is null || string.IsNullOrWhiteSpace(newName)) return;
        sec.Name = newName.Trim();
        SaveAndSyncAll();
    }

    public void DeleteSection(string sectionId)
    {
        if (_config.Sections.Count <= 1) return;
        if (_config.Sections.RemoveAll(s => s.Id == sectionId) > 0)
        {
            SaveAndSyncAll();
        }
    }

    public void AddPathsToSection(string sectionId, IReadOnlyList<string> paths, int? insertIndex)
    {
        var sec = _config.Sections.FirstOrDefault(s => s.Id == sectionId) ?? _config.Sections.FirstOrDefault();
        if (sec is null || paths.Count == 0) return;

        int idx = insertIndex.HasValue ? Math.Clamp(insertIndex.Value, 0, sec.Items.Count) : sec.Items.Count;
        foreach (var rawPath in paths)
        {
            if (string.IsNullOrWhiteSpace(rawPath) || (!File.Exists(rawPath) && !Directory.Exists(rawPath)))
            {
                continue;
            }
            var item = _launchService.CreateItemFromDroppedPath(rawPath);
            sec.Items.Insert(idx++, item);
        }

        SaveAndSyncAll();
    }

    public void AddItemFromPayload(JsonElement payload)
    {
        var sectionId = payload.TryGetProperty("sectionId", out var s) ? s.GetString() : "apps";
        var sec = _config.Sections.FirstOrDefault(x => x.Id == sectionId) ?? _config.Sections.FirstOrDefault();
        if (sec is null) return;

        var type = payload.TryGetProperty("type", out var t) ? DockItemTypes.Normalize(t.GetString()) : DockItemTypes.App;
        var name = payload.TryGetProperty("name", out var n) ? (n.GetString() ?? "Shortcut").Trim() : "Shortcut";
        var target = payload.TryGetProperty("target", out var tg) ? (tg.GetString() ?? string.Empty).Trim() : string.Empty;
        var iconPath = payload.TryGetProperty("iconPath", out var ic) ? ic.GetString() : null;

        if (type != DockItemTypes.Separator && string.IsNullOrWhiteSpace(target)) return;

        var item = type == DockItemTypes.Separator
            ? new DockItem { Id = $"sep-{Guid.NewGuid().ToString("N")[..6]}", Type = DockItemTypes.Separator, Name = "Separator" }
            : new DockItem
            {
                Id = $"item-{Guid.NewGuid().ToString("N")[..8]}",
                Type = type,
                Name = name,
                Target = target,
                IconPath = string.IsNullOrWhiteSpace(iconPath) ? null : iconPath,
                ResolvedExecutablePath = target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? target : null
            };

        sec.Items.Add(item);
        SaveAndSyncAll();
    }

    public void RemoveItem(string sectionId, string itemId)
    {
        var sec = _config.Sections.FirstOrDefault(s => s.Id == sectionId);
        if (sec is null) return;
        if (sec.Items.RemoveAll(i => i.Id == itemId) > 0)
        {
            SaveAndSyncAll();
        }
    }

    public void SetItemIcon(string sectionId, string itemId, string iconPath)
    {
        var item = FindItem(sectionId, itemId);
        if (item is null) return;
        item.IconPath = iconPath;
        _iconService.InvalidateCache();
        SaveAndSyncAll();
    }

    public void MoveItemFromPayload(JsonElement payload)
    {
        if (!payload.TryGetProperty("sourceSectionId", out var ss) ||
            !payload.TryGetProperty("itemId", out var idProp) ||
            !payload.TryGetProperty("targetSectionId", out var ts) ||
            !payload.TryGetProperty("targetIndex", out var idxProp))
        {
            return;
        }

        MoveItem(
            ss.GetString() ?? string.Empty,
            idProp.GetString() ?? string.Empty,
            ts.GetString() ?? string.Empty,
            idxProp.GetInt32());
    }

    private void MoveItem(string sourceSectionId, string itemId, string targetSectionId, int targetIndex)
    {
        var src = _config.Sections.FirstOrDefault(s => s.Id == sourceSectionId);
        var dst = _config.Sections.FirstOrDefault(s => s.Id == targetSectionId);
        if (src is null || dst is null) return;

        int srcIdx = src.Items.FindIndex(i => i.Id == itemId);
        if (srcIdx < 0) return;

        var item = src.Items[srcIdx];
        src.Items.RemoveAt(srcIdx);

        if (src == dst && srcIdx < targetIndex)
        {
            targetIndex--;
        }
        int clamped = Math.Clamp(targetIndex, 0, dst.Items.Count);
        dst.Items.Insert(clamped, item);
        SaveAndSyncAll();
    }

    private void SaveAndSyncAll()
    {
        _config = ConfigStore.MigrateAndNormalize(_config);
        _configStore.Save(_config);
        SyncAllWindows();
        StateSynced?.Invoke();
    }

    private void RebuildDockWindows()
    {
        if (_sharedWebViewEnv is null) return;

        foreach (var existing in _dockWindows.Values)
        {
            existing.Close();
            existing.Dispose();
        }
        _dockWindows.Clear();

        var targets = ResolveTargetMonitors();
        foreach (var display in targets)
        {
            bool startHidden = _config.Behaviour.AutoHide;
            _autoHideHiddenState[display.DeviceName] = startHidden;
            var placement = CalculatePlacementForDisplay(display, startHidden);
            var win = new DockWindowForm(_paths, _logger, _sharedWebViewEnv, display.DeviceName, placement, startHidden);

            win.DockActionReceived += OnDockActionReceived;
            win.DisplayOrDpiChanged += _ => RebuildDockWindows();
            win.SystemSettingsChanged += () => SyncAllWindows();
            win.DockReady += w =>
            {
                w.SendStateJson(BuildDockStateJson(w.MonitorDeviceName));
                w.SendRunningItemsJson(JsonSerializer.Serialize(new { runningIds = _lastRunningIds.ToArray() }, ConfigStore.SerializerOptions));
            };

            _dockWindows[display.DeviceName] = win;
            // Show briefly so WinForms runs OnLoad & initializes WebView2; OnLoad immediately hides if startHidden
            win.Show();
            _fullscreenService.RegisterOwnHandle(win.Handle);
            UpdateWindowPlacement(display.DeviceName, win);
        }

        SyncFullscreenSuppression();
    }

    private void SyncAllWindows()
    {
        foreach (var (mon, win) in _dockWindows)
        {
            UpdateWindowPlacement(mon, win);
            win.SendStateJson(BuildDockStateJson(mon));
        }
        PollRunningApps();
    }

    private void UpdateWindowPlacement(string deviceName, DockWindowForm win)
    {
        var display = _monitorManager.ResolveDisplay(deviceName);
        bool hidden = _config.Behaviour.AutoHide && _autoHideHiddenState.GetValueOrDefault(deviceName, false);
        var placement = CalculatePlacementForDisplay(display, hidden);
        win.UpdatePlacement(placement, _config.Appearance, hidden);
    }

    private DockWindowPlacement CalculatePlacementForDisplay(DisplayDescriptor display, bool isHidden)
    {
        var eff = ResolveEffectivePosition(display.DeviceName);
        var (estimatedLen, estimatedThick, expandAllowance) = EstimateDockDimensions(eff.Position);

        // Keep DockWindowForm anchored at the edge even during auto-hide so CSS slides the shelf seamlessly without HWND flicker
        var request = new DockPlacementRequest(
            Position: eff.Position,
            Alignment: eff.Alignment,
            Offset: eff.Offset,
            EdgeSpacing: eff.EdgeSpacing,
            TaskbarClearance: eff.TaskbarClearance,
            ContentLengthLogical: estimatedLen,
            ShelfThicknessLogical: estimatedThick,
            ExpansionAllowanceLogical: expandAllowance,
            WindowSlackLogical: 260,
            IsHidden: false,
            AutoHidePeekPx: 8);

        return DockLayoutCalculator.Calculate(display.ToGeometry(), request);
    }

    private (int Len, int Thick, int Expand) EstimateDockDimensions(string edge)
    {
        int iconSize = _config.Dock.IconSize;
        int pad = _config.Appearance.DockPadding;
        int itemCount = 0;
        int sepCount = 0;
        int visibleSections = 0;

        foreach (var sec in _config.Sections)
        {
            if (!sec.Visible) continue;
            if (visibleSections > 0 && sec.SeparatorBefore) sepCount++;
            visibleSections++;
            if (sec.Collapsed) continue;
            foreach (var item in sec.Items)
            {
                if (item.Type == DockItemTypes.Separator) sepCount++;
                else itemCount++;
            }
        }

        int slotStep = iconSize + 8;
        int computedLen = pad * 2 + Math.Max(1, itemCount) * slotStep + sepCount * (_config.Appearance.SeparatorSpacing + 4) + (_repositionModeActive || _config.Dock.ShowDragHandle ? 24 : 0);
        if (_config.Appearance.ShowSectionLabels && visibleSections > 0)
        {
            computedLen += visibleSections * 18;
        }

        int customLen = DockEdges.IsHorizontal(edge) ? _config.Appearance.ShelfWidth : _config.Appearance.ShelfHeight;
        int len = customLen > 0 ? customLen : Math.Max(160, computedLen);

        int customThick = DockEdges.IsHorizontal(edge) ? _config.Appearance.ShelfHeight : _config.Appearance.ShelfWidth;
        int labelReserve = _config.Appearance.ShowSectionLabels ? 16 : 0;
        int thick = customThick > 0 ? customThick : (iconSize + pad * 2 + 4 + labelReserve);

        int maxMag = _config.Behaviour.MagnificationEnabled && _config.Behaviour.ZoomStyle != ZoomStyles.None
            ? (int)Math.Ceiling(iconSize * (_config.Behaviour.Magnification - 1.0)) + 56
            : 44;

        return (len, thick, maxMag);
    }

    private IReadOnlyList<DisplayDescriptor> ResolveTargetMonitors()
    {
        var all = _monitorManager.GetAllDisplays();
        if (_config.Dock.MultiMonitorMode == MultiMonitorModes.All)
        {
            return all;
        }
        if (_config.Dock.MultiMonitorMode == MultiMonitorModes.Custom && _config.Dock.Monitors.Count > 0)
        {
            var matched = all.Where(d =>
                _config.Dock.Monitors.Any(m => m.Enabled && m.DeviceName.Equals(d.DeviceName, StringComparison.OrdinalIgnoreCase))).ToList();
            if (matched.Count > 0) return matched;
        }
        return [_monitorManager.ResolveDisplay(_config.Dock.MonitorDeviceName)];
    }

    private (string Position, string Alignment, int Offset, int EdgeSpacing, int TaskbarClearance) ResolveEffectivePosition(string deviceName)
    {
        if (_config.Dock.MultiMonitorMode != MultiMonitorModes.Single)
        {
            var monCfg = _config.Dock.Monitors.FirstOrDefault(m =>
                m.DeviceName.Equals(deviceName, StringComparison.OrdinalIgnoreCase));
            if (monCfg is not null)
            {
                return (monCfg.Position, monCfg.Alignment, monCfg.Offset, monCfg.EdgeSpacing, monCfg.TaskbarClearance);
            }
        }
        return (_config.Dock.Position, _config.Dock.Alignment, _config.Dock.Offset, _config.Dock.EdgeSpacing, _config.Dock.TaskbarClearance);
    }

    private void OnDockActionReceived(string monitorDeviceName, ValidatedIpcMessage msg, IReadOnlyList<string> droppedPaths)
    {
        switch (msg.Action)
        {
            case "launchItem":
                if (msg.Payload.TryGetProperty("sectionId", out var sId) &&
                    msg.Payload.TryGetProperty("itemId", out var iId))
                {
                    var item = FindItem(sId.GetString() ?? string.Empty, iId.GetString() ?? string.Empty);
                    if (item is not null)
                    {
                        var res = _launchService.LaunchItem(item);
                        if (_dockWindows.TryGetValue(monitorDeviceName, out var win))
                        {
                            win.NotifyLaunchResult(item.Id, res.Success, res.Message);
                        }
                        if (!res.Success)
                        {
                            _trayController?.ShowInfoBalloon("VistaDock Launch Error", res.Message);
                        }
                    }
                }
                break;

            case "openContextMenu":
                HandleItemContextMenu(monitorDeviceName, msg.Payload);
                break;

            case "openEmptyContextMenu":
                HandleEmptyContextMenu(monitorDeviceName, msg.Payload);
                break;

            case "reorderItem":
                MoveItemFromPayload(msg.Payload);
                break;

            case "removeItemFromDock":
                if (!_config.Behaviour.LockIcons &&
                    _config.Behaviour.DragOffToRemove &&
                    msg.Payload.TryGetProperty("sectionId", out var rmSec) &&
                    msg.Payload.TryGetProperty("itemId", out var rmId))
                {
                    RemoveItem(rmSec.GetString() ?? string.Empty, rmId.GetString() ?? string.Empty);
                }
                break;

            case "toggleSectionCollapse":
                if (msg.Payload.TryGetProperty("sectionId", out var csId))
                {
                    var sec = _config.Sections.FirstOrDefault(s => s.Id == csId.GetString());
                    if (sec is not null && sec.Collapsible)
                    {
                        sec.Collapsed = !sec.Collapsed;
                        SaveAndSyncAll();
                    }
                }
                break;

            case "dropFiles":
                if (droppedPaths.Count > 0)
                {
                    string targetSection = msg.Payload.TryGetProperty("sectionId", out var dSec)
                        ? (dSec.GetString() ?? "apps")
                        : "apps";
                    int? idx = msg.Payload.TryGetProperty("insertIndex", out var dIdx) && dIdx.ValueKind == JsonValueKind.Number
                        ? dIdx.GetInt32()
                        : null;
                    AddPathsToSection(targetSection, droppedPaths, idx);
                }
                break;

            case "addSeparatorAt":
                string sepSecId = msg.Payload.TryGetProperty("sectionId", out var sp) ? (sp.GetString() ?? "apps") : "apps";
                var sepSec = _config.Sections.FirstOrDefault(s => s.Id == sepSecId) ?? _config.Sections.FirstOrDefault();
                if (sepSec is not null)
                {
                    sepSec.Items.Add(new DockItem
                    {
                        Id = $"sep-{Guid.NewGuid().ToString("N")[..6]}",
                        Type = DockItemTypes.Separator,
                        Name = "Separator"
                    });
                    SaveAndSyncAll();
                }
                break;

            case "dragRepositionStep":
            case "dragRepositionCommit":
                HandleRepositionDrag(monitorDeviceName, commit: msg.Action == "dragRepositionCommit");
                break;

            case "openSettings":
                OpenSettingsWindow();
                break;
        }
    }

    private void HandleRepositionDrag(string sourceDeviceName, bool commit)
    {
        if (!NativeMethods.GetCursorPos(out var pt)) return;
        var cursorPt = new Point(pt.X, pt.Y);
        var display = _monitorManager.GetDisplayContainingPoint(cursorPt);
        var bounds = display.WorkingArea;

        int distTop = Math.Abs(cursorPt.Y - bounds.Top);
        int distBottom = Math.Abs(bounds.Bottom - cursorPt.Y);
        int distLeft = Math.Abs(cursorPt.X - bounds.Left);
        int distRight = Math.Abs(bounds.Right - cursorPt.X);

        int minDist = Math.Min(Math.Min(distTop, distBottom), Math.Min(distLeft, distRight));
        string newEdge = minDist == distTop ? DockEdges.Top
            : minDist == distBottom ? DockEdges.Bottom
            : minDist == distLeft ? DockEdges.Left
            : DockEdges.Right;

        int newOffset = DockEdges.IsHorizontal(newEdge)
            ? cursorPt.X - (bounds.Left + bounds.Width / 2)
            : cursorPt.Y - (bounds.Top + bounds.Height / 2);

        if (_config.Dock.MultiMonitorMode == MultiMonitorModes.Single)
        {
            _config.Dock.MonitorDeviceName = display.DeviceName;
            _config.Dock.Position = newEdge;
            _config.Dock.Alignment = DockAlignments.Center;
            _config.Dock.Offset = (int)Math.Round(newOffset / display.ScaleFactor);
        }
        else
        {
            var monCfg = _config.Dock.Monitors.FirstOrDefault(m => m.DeviceName.Equals(sourceDeviceName, StringComparison.OrdinalIgnoreCase));
            if (monCfg is null)
            {
                monCfg = new MonitorDockOverride { DeviceName = sourceDeviceName };
                _config.Dock.Monitors.Add(monCfg);
            }
            monCfg.Position = newEdge;
            monCfg.Alignment = DockAlignments.Center;
            monCfg.Offset = (int)Math.Round(newOffset / display.ScaleFactor);
        }

        if (commit)
        {
            _repositionModeActive = false;
            SaveAndSyncAll();
            RebuildDockWindows();
        }
        else
        {
            SyncAllWindows();
        }
    }

    private void HandleItemContextMenu(string monitorDeviceName, JsonElement payload)
    {
        if (!payload.TryGetProperty("sectionId", out var sProp) ||
            !payload.TryGetProperty("itemId", out var iProp))
        {
            return;
        }
        string secId = sProp.GetString() ?? string.Empty;
        string itemId = iProp.GetString() ?? string.Empty;
        var item = FindItem(secId, itemId);
        if (item is null) return;

        var screenPt = ReadScreenPointFromPayload(monitorDeviceName, payload);
        var entries = new List<AeroMenuEntry>();

        if (item.Type == DockItemTypes.Separator)
        {
            entries.Add(new AeroMenuEntry("Remove Separator", () => RemoveItem(secId, itemId), Glyph: "✕"));
            entries.Add(new AeroMenuEntry("", null, IsSeparator: true));
            entries.Add(new AeroMenuEntry("Dock Settings...", OpenSettingsWindow, Glyph: "⚙"));
            AeroContextMenuForm.ShowAt(screenPt, _monitorManager, entries);
            return;
        }

        entries.Add(new AeroMenuEntry("Open", () => _launchService.LaunchItem(item), Glyph: "▶"));

        if (item.Type == DockItemTypes.App)
        {
            entries.Add(new AeroMenuEntry("Run as Administrator", () => _launchService.LaunchItem(item, forceRunAsAdmin: true), Glyph: "🛡"));
            entries.Add(new AeroMenuEntry("Open File Location", () => _launchService.OpenContainingLocation(item), Glyph: "📁"));
        }
        else if (item.Type is DockItemTypes.File or DockItemTypes.Folder)
        {
            entries.Add(new AeroMenuEntry("Open Containing Folder", () => _launchService.OpenContainingLocation(item), Glyph: "📁"));
        }

        entries.Add(new AeroMenuEntry("", null, IsSeparator: true));
        entries.Add(new AeroMenuEntry("Change Icon...", () =>
        {
            using var ofd = new OpenFileDialog
            {
                Title = $"Choose Icon for {item.Name}",
                Filter = "Icons & Images (*.ico;*.png;*.svg;*.exe)|*.ico;*.png;*.svg;*.exe|All files (*.*)|*.*"
            };
            if (ofd.ShowDialog() == DialogResult.OK)
            {
                SetItemIcon(secId, itemId, ofd.FileName);
            }
        }, Glyph: "🖼"));
        entries.Add(new AeroMenuEntry("Rename...", () =>
        {
            var next = RenameDialogForm.Prompt("Rename Dock Entry", $"Rename \"{item.Name}\":", item.Name);
            if (!string.IsNullOrWhiteSpace(next))
            {
                item.Name = next;
                SaveAndSyncAll();
            }
        }, Glyph: "✎"));
        entries.Add(new AeroMenuEntry("Remove from Dock", () => RemoveItem(secId, itemId), Glyph: "✕"));

        if (item.Type is DockItemTypes.App or DockItemTypes.File or DockItemTypes.Folder)
        {
            entries.Add(new AeroMenuEntry("", null, IsSeparator: true));
            entries.Add(new AeroMenuEntry("Properties", () =>
            {
                var owner = _dockWindows.TryGetValue(monitorDeviceName, out var w) ? w.Handle : IntPtr.Zero;
                var res = _launchService.ShowNativeProperties(item, owner);
                if (!res.Success)
                {
                    OpenSettingsWindow();
                }
            }, Glyph: "ℹ"));
        }

        AeroContextMenuForm.ShowAt(screenPt, _monitorManager, entries);
    }

    private void HandleEmptyContextMenu(string monitorDeviceName, JsonElement payload)
    {
        var screenPt = ReadScreenPointFromPayload(monitorDeviceName, payload);
        string defaultSection = payload.TryGetProperty("sectionId", out var s) ? (s.GetString() ?? "apps") : "apps";

        var entries = new List<AeroMenuEntry>
        {
            new("Add Application...", () =>
            {
                using var ofd = new OpenFileDialog
                {
                    Title = "Add Application or Shortcut to VistaDock",
                    Filter = "Applications & Shortcuts (*.exe;*.lnk)|*.exe;*.lnk|All files (*.*)|*.*",
                    DereferenceLinks = false
                };
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    AddPathsToSection(defaultSection, [ofd.FileName], null);
                }
            }, Glyph: "+"),
            new("Add File or Folder...", () =>
            {
                using var fbd = new FolderBrowserDialog { Description = "Select Folder to Pin", UseDescriptionForTitle = true };
                if (fbd.ShowDialog() == DialogResult.OK)
                {
                    AddPathsToSection("files", [fbd.SelectedPath], null);
                }
            }, Glyph: "📁"),
            new("Add Separator", () =>
            {
                var sec = _config.Sections.FirstOrDefault(x => x.Id == defaultSection) ?? _config.Sections.FirstOrDefault();
                if (sec is not null)
                {
                    sec.Items.Add(new DockItem { Id = $"sep-{Guid.NewGuid().ToString("N")[..6]}", Type = DockItemTypes.Separator, Name = "Separator" });
                    SaveAndSyncAll();
                }
            }, Glyph: "│"),
            new("Add Section...", () =>
            {
                var name = RenameDialogForm.Prompt("New Dock Section", "Enter section name:", "Utilities");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    AddSection(name);
                }
            }, Glyph: "▤"),
            new("", null, IsSeparator: true),
            new(_repositionModeActive ? "Done Repositioning" : "Reposition Dock", ToggleRepositionMode, Glyph: "✥"),
            new("Dock Settings...", OpenSettingsWindow, Glyph: "⚙"),
            new("", null, IsSeparator: true),
            new("Exit VistaDock", () => Application.Exit(), Glyph: "⏻")
        };

        AeroContextMenuForm.ShowAt(screenPt, _monitorManager, entries);
    }

    private Point ReadScreenPointFromPayload(string monitorDeviceName, JsonElement payload)
    {
        if (NativeMethods.GetCursorPos(out var pt))
        {
            return new Point(pt.X, pt.Y);
        }
        var win = _dockWindows.GetValueOrDefault(monitorDeviceName);
        if (win is not null && payload.TryGetProperty("x", out var x) && payload.TryGetProperty("y", out var y))
        {
            double s = win.CurrentPlacement.ScaleFactor;
            return new Point(win.Left + (int)(x.GetDouble() * s), win.Top + (int)(y.GetDouble() * s));
        }
        return Cursor.Position;
    }

    private void EvaluateAutoHide()
    {
        if (!_config.Behaviour.AutoHide || _manuallyHiddenByTray || _repositionModeActive)
        {
            foreach (var (mon, win) in _dockWindows)
            {
                if (_autoHideHiddenState.GetValueOrDefault(mon, false))
                {
                    _autoHideHiddenState[mon] = false;
                    win.SetAutoHideVisibility(false);
                }
            }
            return;
        }
        if (!NativeMethods.GetCursorPos(out var pt)) return;
        var cursorPt = new Point(pt.X, pt.Y);

        foreach (var (deviceName, win) in _dockWindows)
        {
            if (_fullscreenService.IsSuppressedForMonitor(deviceName)) continue;

            var placement = win.CurrentPlacement;
            bool currentlyHidden = _autoHideHiddenState.GetValueOrDefault(deviceName, false);
            var display = _monitorManager.ResolveDisplay(deviceName);
            var rawTrigger = ToRectangle(placement.EdgeTriggerBoundsScreen);
            Rectangle triggerEdge;
            if (placement.IsHorizontal)
            {
                int left = Math.Max(display.WorkingArea.Left + 40, rawTrigger.Left - 140);
                int right = Math.Min(display.WorkingArea.Right - 40, rawTrigger.Right + 140);
                triggerEdge = new Rectangle(left, rawTrigger.Top, Math.Max(rawTrigger.Width, right - left), rawTrigger.Height);
            }
            else
            {
                int top = Math.Max(display.WorkingArea.Top + 40, rawTrigger.Top - 140);
                int bottom = Math.Min(display.WorkingArea.Bottom - 40, rawTrigger.Bottom + 140);
                triggerEdge = new Rectangle(rawTrigger.Left, top, rawTrigger.Width, Math.Max(rawTrigger.Height, bottom - top));
            }

            bool inTrigger = triggerEdge.Contains(cursorPt);
            bool inDock = Rectangle.Inflate(win.InteractiveScreenRect, 10, 10).Contains(cursorPt);

            if (currentlyHidden)
            {
                if (inTrigger)
                {
                    _autoHideHiddenState[deviceName] = false;
                    _lastPointerInsideAt[deviceName] = DateTimeOffset.UtcNow;
                    win.SetAutoHideVisibility(false);
                }
            }
            else
            {
                if (inDock || inTrigger)
                {
                    _lastPointerInsideAt[deviceName] = DateTimeOffset.UtcNow;
                }
                else
                {
                    var lastSeen = _lastPointerInsideAt.GetValueOrDefault(deviceName, DateTimeOffset.UtcNow);
                    if ((DateTimeOffset.UtcNow - lastSeen).TotalMilliseconds >= _config.Behaviour.AutoHideDelayMs)
                    {
                        _autoHideHiddenState[deviceName] = true;
                        win.SetAutoHideVisibility(true);
                    }
                }
            }
        }
    }

    private static Rectangle ToRectangle(IntRect r) => new(r.Left, r.Top, r.Width, r.Height);

    private void SyncFullscreenSuppression()
    {
        foreach (var (deviceName, win) in _dockWindows)
        {
            bool suppressed = _manuallyHiddenByTray || _fullscreenService.IsSuppressedForMonitor(deviceName);
            win.SetFullscreenSuppressed(suppressed);
        }
    }

    private void PollRunningApps()
    {
        if (_config.Behaviour.RunningIndicatorStyle == RunningIndicatorStyles.None)
        {
            if (_lastRunningIds.Count > 0)
            {
                _lastRunningIds.Clear();
                BroadcastRunningIds();
            }
            return;
        }

        var next = _runningTracker.GetRunningItemIds(_config);
        if (!next.SetEquals(_lastRunningIds))
        {
            _lastRunningIds = new HashSet<string>(next, StringComparer.Ordinal);
            BroadcastRunningIds();
        }
    }

    private void BroadcastRunningIds()
    {
        var json = JsonSerializer.Serialize(new { runningIds = _lastRunningIds.ToArray() }, ConfigStore.SerializerOptions);
        foreach (var win in _dockWindows.Values)
        {
            win.SendRunningItemsJson(json);
        }
    }

    private string BuildDockStateJson(string monitorDeviceName)
    {
        var eff = ResolveEffectivePosition(monitorDeviceName);
        var display = _monitorManager.ResolveDisplay(monitorDeviceName);
        bool reducedMotion = _config.General.RespectReducedMotion && NativeMethods.IsReducedMotionPreferred();
        bool osTransparencyEnabled = IsOsTransparencyEnabled();

        var resolvedSections = _config.Sections.Select(sec => new
        {
            sec.Id,
            sec.Name,
            sec.IconPath,
            sec.Visible,
            sec.SeparatorBefore,
            sec.Collapsible,
            sec.Collapsed,
            Items = sec.Items.Select(item => new
            {
                item.Id,
                item.Type,
                item.Name,
                item.Target,
                item.IconPath,
                item.RunAsAdmin,
                IconUrl = _iconService.ResolveIconUrl(item)
            }).ToArray()
        }).ToArray();

        var win = _dockWindows.GetValueOrDefault(monitorDeviceName);
        var placement = win?.CurrentPlacement ?? CalculatePlacementForDisplay(display, false);

        var payload = new
        {
            config = _config,
            effectiveDock = new
            {
                position = eff.Position,
                alignment = eff.Alignment,
                offset = eff.Offset,
                edgeSpacing = eff.EdgeSpacing,
                taskbarClearance = eff.TaskbarClearance,
                monitorDeviceName,
                scaleFactor = display.ScaleFactor,
                isHorizontal = DockEdges.IsHorizontal(eff.Position),
                windowWidthLogical = placement.WindowBounds.Width / display.ScaleFactor,
                windowHeightLogical = placement.WindowBounds.Height / display.ScaleFactor,
                shelfXLogical = placement.ShelfBoundsInWindow.Left / display.ScaleFactor,
                shelfYLogical = placement.ShelfBoundsInWindow.Top / display.ScaleFactor
            },
            sections = resolvedSections,
            systemFlags = new
            {
                reducedMotion,
                osTransparencyEnabled,
                repositionMode = _repositionModeActive
            }
        };

        return JsonSerializer.Serialize(payload, ConfigStore.SerializerOptions);
    }

    public string BuildSettingsPayloadJson()
    {
        var resolvedSections = _config.Sections.Select(sec => new
        {
            sec.Id,
            sec.Name,
            sec.IconPath,
            sec.Visible,
            sec.SeparatorBefore,
            sec.Collapsible,
            sec.Collapsed,
            Items = sec.Items.Select(item => new
            {
                item.Id,
                item.Type,
                item.Name,
                item.Target,
                item.IconPath,
                item.RunAsAdmin,
                IconUrl = _iconService.ResolveIconUrl(item)
            }).ToArray()
        }).ToArray();

        var monitors = _monitorManager.GetAllDisplays().Select(d => new
        {
            d.DeviceName,
            d.FriendlyName,
            width = d.Bounds.Width,
            height = d.Bounds.Height,
            d.IsPrimary,
            d.Dpi,
            d.ScaleFactor
        }).ToArray();

        return JsonSerializer.Serialize(new
        {
            config = _config,
            sections = resolvedSections,
            monitors,
            configPath = _paths.ConfigFilePath,
            warning = _startupConfigWarning,
            appVersion = "1.0.0"
        }, ConfigStore.SerializerOptions);
    }

    private DockItem? FindItem(string sectionId, string itemId) =>
        _config.Sections.FirstOrDefault(s => s.Id == sectionId)?.Items.FirstOrDefault(i => i.Id == itemId);

    private static bool IsOsTransparencyEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("EnableTransparency");
            return val is null || Convert.ToInt32(val) != 0;
        }
        catch
        {
            return true;
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_dockWindows.Count == 0) return;
        var any = _dockWindows.Values.First();
        if (!any.IsDisposed && any.IsHandleCreated)
        {
            any.BeginInvoke(RebuildDockWindows);
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume && _dockWindows.Count > 0)
        {
            var any = _dockWindows.Values.First();
            if (!any.IsDisposed && any.IsHandleCreated)
            {
                any.BeginInvoke(() =>
                {
                    SyncAllWindows();
                    SyncFullscreenSuppression();
                });
            }
        }
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;

        _autoHideTimer.Stop();
        _autoHideTimer.Dispose();
        _runningAppsTimer.Stop();
        _runningAppsTimer.Dispose();

        _fullscreenService.Dispose();
        _trayController?.Dispose();
        _settingsWindow?.Dispose();

        foreach (var win in _dockWindows.Values)
        {
            win.Dispose();
        }
        _dockWindows.Clear();
    }
}
