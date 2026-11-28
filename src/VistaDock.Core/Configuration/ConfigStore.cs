using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VistaDock.Core.Configuration;

public sealed record ConfigLoadResult(
    DockConfig Config,
    bool LoadedFromDisk,
    bool RecoveredFromBackup,
    bool HadParseError,
    string? WarningMessage);

/// <summary>
/// Loads, validates, migrates, and atomically persists VistaDock JSON configuration.
/// Never overwrites an invalid user config file when parsing fails.
/// </summary>
public sealed class ConfigStore
{
    private static readonly Regex HexColorRegex = new(@"^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly AppPaths _paths;

    public ConfigStore(AppPaths paths)
    {
        _paths = paths;
    }

    public ConfigLoadResult Load()
    {
        _paths.EnsureDirectoriesExist();

        if (!File.Exists(_paths.ConfigFilePath))
        {
            var defaults = Normalize(DockConfig.CreateDefault());
            return new ConfigLoadResult(defaults, false, false, false, null);
        }

        try
        {
            var json = File.ReadAllText(_paths.ConfigFilePath);
            var parsed = JsonSerializer.Deserialize<DockConfig>(json, SerializerOptions);
            if (parsed is null)
            {
                return HandleCorruptConfig("Configuration file deserialized to null.");
            }

            var migrated = MigrateAndNormalize(parsed);
            return new ConfigLoadResult(migrated, true, false, false, null);
        }
        catch (Exception ex)
        {
            return HandleCorruptConfig($"Failed to parse '{_paths.ConfigFilePath}': {ex.Message}");
        }
    }

    private ConfigLoadResult HandleCorruptConfig(string reason)
    {
        if (File.Exists(_paths.ConfigBackupPath))
        {
            try
            {
                var bakJson = File.ReadAllText(_paths.ConfigBackupPath);
                var bakParsed = JsonSerializer.Deserialize<DockConfig>(bakJson, SerializerOptions);
                if (bakParsed is not null)
                {
                    var recovered = MigrateAndNormalize(bakParsed);
                    return new ConfigLoadResult(
                        recovered,
                        true,
                        true,
                        true,
                        $"{reason} Loaded last valid backup without modifying the corrupt config file.");
                }
            }
            catch
            {
                // Backup also corrupt; fall back to in-memory defaults without overwriting config.json
            }
        }

        return new ConfigLoadResult(
            Normalize(DockConfig.CreateDefault()),
            false,
            false,
            true,
            $"{reason} Running with safe defaults in memory without overwriting your config file.");
    }

    public void Save(DockConfig config, bool forceEvenIfHadParseError = false)
    {
        ArgumentNullException.ThrowIfNull(config);
        _paths.EnsureDirectoriesExist();

        var normalized = MigrateAndNormalize(config);
        var json = JsonSerializer.Serialize(normalized, SerializerOptions);

        var tempPath = _paths.ConfigFilePath + ".tmp";
        File.WriteAllText(tempPath, json);

        if (File.Exists(_paths.ConfigFilePath))
        {
            if (IsFileValidJson(_paths.ConfigFilePath))
            {
                File.Copy(_paths.ConfigFilePath, _paths.ConfigBackupPath, overwrite: true);
            }
            else if (!forceEvenIfHadParseError)
            {
                // Preserve user's invalid file alongside timestamped snapshot before replacing if explicitly requested
                var corruptSnapshot = $"{_paths.ConfigFilePath}.corrupt-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}";
                File.Copy(_paths.ConfigFilePath, corruptSnapshot, overwrite: true);
            }
        }

        File.Move(tempPath, _paths.ConfigFilePath, overwrite: true);
    }

    public string ExportJson(DockConfig config)
    {
        var normalized = MigrateAndNormalize(config);
        return JsonSerializer.Serialize(normalized, SerializerOptions);
    }

    public bool TryImportJson(string json, out DockConfig? config, out string error)
    {
        config = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(json))
        {
            error = "Configuration JSON is empty.";
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<DockConfig>(json, SerializerOptions);
            if (parsed is null)
            {
                error = "Configuration JSON did not contain a valid object.";
                return false;
            }

            config = MigrateAndNormalize(parsed);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static DockConfig MigrateAndNormalize(DockConfig input)
    {
        var cfg = input;
        if (cfg.Version < 4)
        {
            // Upgrade v1-v3 configs to consistent translucent Vista glass without flickering DWM backdrop
            cfg.Appearance ??= new AppearanceSettings();
            if (cfg.Version < 2)
            {
                cfg.Appearance.ShowSectionLabels = false;
                cfg.Appearance.LabelStyle = LabelStyles.RocketDock;
                if (cfg.Appearance.DockPadding == 10) cfg.Appearance.DockPadding = 7;
            }
            if (cfg.Appearance.CornerRadius is 12 or 15) cfg.Appearance.CornerRadius = 9;
            cfg.Appearance.UseNativeDwmBlur = false;

            cfg.Behaviour ??= new BehaviourSettings();
            if (cfg.Version < 2)
            {
                cfg.Behaviour.ZoomStyle = ZoomStyles.Bubble;
                cfg.Behaviour.DragOffToRemove = true;
            }
            cfg.Version = DockConfig.CurrentVersion;
        }

        // Apply legacy flat fields if specified on DockSettings
        if (cfg.Dock.Magnification.HasValue)
        {
            cfg.Behaviour.Magnification = cfg.Dock.Magnification.Value;
            cfg.Dock.Magnification = null;
        }
        if (cfg.Dock.MagnificationRadius.HasValue)
        {
            cfg.Behaviour.MagnificationRadius = cfg.Dock.MagnificationRadius.Value;
            cfg.Dock.MagnificationRadius = null;
        }
        if (cfg.Dock.AutoHide.HasValue)
        {
            cfg.Behaviour.AutoHide = cfg.Dock.AutoHide.Value;
            cfg.Behaviour.AutoHideMode = cfg.Dock.AutoHide.Value
                ? AutoHideModes.AutoHide
                : AutoHideModes.AlwaysVisible;
            cfg.Dock.AutoHide = null;
        }

        return Normalize(cfg);
    }

    public static DockConfig Normalize(DockConfig cfg)
    {
        cfg.Version = DockConfig.CurrentVersion;
        cfg.General ??= new GeneralSettings();
        cfg.Appearance ??= new AppearanceSettings();
        cfg.Behaviour ??= new BehaviourSettings();
        cfg.Dock ??= new DockSettings();
        cfg.Sections ??= [];

        cfg.General.Language = string.IsNullOrWhiteSpace(cfg.General.Language) ? "en-US" : cfg.General.Language.Trim();

        var a = cfg.Appearance;
        a.Theme = DockThemes.Normalize(a.Theme);
        a.Opacity = Math.Clamp(a.Opacity, 0.15, 1.0);
        a.Blur = Math.Clamp(a.Blur, 0, 40);
        a.TintColor = HexColorRegex.IsMatch(a.TintColor ?? string.Empty) ? a.TintColor!.ToUpperInvariant() : "#5CA8EE";
        a.BorderBrightness = Math.Clamp(a.BorderBrightness, 0.0, 1.0);
        a.HighlightIntensity = Math.Clamp(a.HighlightIntensity, 0.0, 1.0);
        a.ShadowIntensity = Math.Clamp(a.ShadowIntensity, 0.0, 1.0);
        a.DockTransparency = Math.Clamp(a.DockTransparency, 0.10, 1.0);
        a.ReflectionOpacity = Math.Clamp(a.ReflectionOpacity, 0.04, 0.60);
        a.DockPadding = Math.Clamp(a.DockPadding, 4, 24);
        a.CornerRadius = Math.Clamp(a.CornerRadius, 0, 32);
        a.ShelfHeight = Math.Clamp(a.ShelfHeight, 0, 160);
        a.ShelfWidth = Math.Clamp(a.ShelfWidth, 0, 3200);
        a.SeparatorSpacing = Math.Clamp(a.SeparatorSpacing, 4, 28);
        a.LabelStyle = LabelStyles.Normalize(a.LabelStyle);

        var b = cfg.Behaviour;
        b.ZoomStyle = ZoomStyles.Normalize(b.ZoomStyle);
        if (b.ZoomStyle == ZoomStyles.None) b.MagnificationEnabled = false;
        b.Magnification = Math.Clamp(b.Magnification, 1.0, 2.6);
        b.MagnificationRadius = Math.Clamp(b.MagnificationRadius, 40, 300);
        b.CurveIntensity = Math.Clamp(b.CurveIntensity, 0.5, 3.0);
        b.AnimationSmoothing = Math.Clamp(b.AnimationSmoothing, 0.10, 1.0);
        b.NeighborInfluence = Math.Clamp(b.NeighborInfluence, 0.2, 2.0);
        b.MaxDockExpansion = Math.Clamp(b.MaxDockExpansion, 1.0, 2.6);
        b.AnimationSpeed = Math.Clamp(b.AnimationSpeed, 0.4, 2.5);
        b.HoverLiftPx = Math.Clamp(b.HoverLiftPx, 0, 18);
        b.LaunchBounceTimeoutMs = Math.Clamp(b.LaunchBounceTimeoutMs, 400, 10000);
        b.RunningIndicatorStyle = RunningIndicatorStyles.Normalize(b.RunningIndicatorStyle);
        b.AutoHideMode = AutoHideModes.Normalize(b.AutoHideMode);
        if (b.AutoHide && b.AutoHideMode == AutoHideModes.AlwaysVisible)
        {
            b.AutoHideMode = AutoHideModes.AutoHide;
        }
        else if (!b.AutoHide && b.AutoHideMode != AutoHideModes.AlwaysVisible)
        {
            b.AutoHide = true;
        }
        b.AutoHideDelayMs = Math.Clamp(b.AutoHideDelayMs, 80, 4000);

        var d = cfg.Dock;
        d.Position = DockEdges.Normalize(d.Position);
        d.Alignment = DockAlignments.Normalize(d.Alignment);
        d.IconSize = Math.Clamp(d.IconSize, 24, 96);
        d.Offset = Math.Clamp(d.Offset, -2500, 2500);
        d.EdgeSpacing = Math.Clamp(d.EdgeSpacing, 0, 64);
        d.TaskbarClearance = Math.Clamp(d.TaskbarClearance, 0, 64);
        d.MonitorDeviceName ??= string.Empty;
        d.MultiMonitorMode = MultiMonitorModes.Normalize(d.MultiMonitorMode);
        d.Monitors ??= [];
        foreach (var mon in d.Monitors)
        {
            mon.Position = DockEdges.Normalize(mon.Position);
            mon.Alignment = DockAlignments.Normalize(mon.Alignment);
            mon.Offset = Math.Clamp(mon.Offset, -2500, 2500);
            mon.EdgeSpacing = Math.Clamp(mon.EdgeSpacing, 0, 64);
            mon.TaskbarClearance = Math.Clamp(mon.TaskbarClearance, 0, 64);
        }

        if (cfg.Sections.Count == 0)
        {
            cfg.Sections = DockConfig.CreateDefault().Sections;
        }

        var usedSectionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedItemIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sec in cfg.Sections)
        {
            sec.Id = EnsureUniqueId(sec.Id, usedSectionIds, "section");
            sec.Name = string.IsNullOrWhiteSpace(sec.Name) ? "Section" : sec.Name.Trim();
            sec.Items ??= [];
            foreach (var item in sec.Items)
            {
                item.Id = EnsureUniqueId(item.Id, usedItemIds, "item");
                item.Type = DockItemTypes.Normalize(item.Type);
                item.Name = item.Type == DockItemTypes.Separator
                    ? "Separator"
                    : (string.IsNullOrWhiteSpace(item.Name) ? "Shortcut" : item.Name.Trim());
                item.Target ??= string.Empty;
            }
        }

        return cfg;
    }

    private static string EnsureUniqueId(string? candidate, HashSet<string> used, string prefix)
    {
        var clean = string.IsNullOrWhiteSpace(candidate)
            ? $"{prefix}-{Guid.NewGuid().ToString("N")[..6]}"
            : candidate.Trim();

        while (!used.Add(clean))
        {
            clean = $"{prefix}-{Guid.NewGuid().ToString("N")[..6]}";
        }
        return clean;
    }

    private static bool IsFileValidJson(string path)
    {
        try
        {
            var raw = File.ReadAllText(path);
            return JsonSerializer.Deserialize<DockConfig>(raw, SerializerOptions) is not null;
        }
        catch
        {
            return false;
        }
    }
}
