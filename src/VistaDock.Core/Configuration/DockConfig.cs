using System.Text.Json.Serialization;

namespace VistaDock.Core.Configuration;

public static class DockThemes
{
    public const string ClassicAeroBlue = "aero-blue";
    public const string DarkAeroGlass = "dark-aero";
    public const string ClearGlass = "clear-glass";
    public const string FrostedGlass = "frosted-glass";
    public const string Custom = "custom";

    public static readonly IReadOnlyList<string> All =
    [
        ClassicAeroBlue,
        DarkAeroGlass,
        ClearGlass,
        FrostedGlass,
        Custom
    ];

    public static bool IsValid(string? theme) =>
        !string.IsNullOrWhiteSpace(theme) && All.Contains(theme, StringComparer.OrdinalIgnoreCase);

    public static string Normalize(string? theme) =>
        All.FirstOrDefault(t => t.Equals(theme, StringComparison.OrdinalIgnoreCase)) ?? ClassicAeroBlue;
}

public static class DockEdges
{
    public const string Top = "top";
    public const string Bottom = "bottom";
    public const string Left = "left";
    public const string Right = "right";

    public static readonly IReadOnlyList<string> All = [Top, Bottom, Left, Right];

    public static string Normalize(string? edge) =>
        All.FirstOrDefault(e => e.Equals(edge, StringComparison.OrdinalIgnoreCase)) ?? Top;

    public static bool IsHorizontal(string? edge)
    {
        var norm = Normalize(edge);
        return norm == Top || norm == Bottom;
    }
}

public static class DockAlignments
{
    public const string Center = "center";
    public const string Start = "start";
    public const string End = "end";
    public const string Custom = "custom";

    public static readonly IReadOnlyList<string> All = [Center, Start, End, Custom];

    public static string Normalize(string? alignment) =>
        All.FirstOrDefault(a => a.Equals(alignment, StringComparison.OrdinalIgnoreCase)) ?? Center;
}

public static class RunningIndicatorStyles
{
    public const string Glow = "glow";
    public const string Dot = "dot";
    public const string Underline = "underline";
    public const string Classic = "classic";
    public const string None = "none";

    public static readonly IReadOnlyList<string> All = [Glow, Dot, Underline, Classic, None];

    public static string Normalize(string? style) =>
        All.FirstOrDefault(s => s.Equals(style, StringComparison.OrdinalIgnoreCase)) ?? Glow;
}

public static class MultiMonitorModes
{
    public const string Single = "single";
    public const string All = "all";
    public const string Custom = "custom";

    public static readonly IReadOnlyList<string> Valid = [Single, All, Custom];

    public static string Normalize(string? mode) =>
        Valid.FirstOrDefault(m => m.Equals(mode, StringComparison.OrdinalIgnoreCase)) ?? Single;
}

public static class AutoHideModes
{
    public const string AlwaysVisible = "always-visible";
    public const string AutoHide = "auto-hide";
    public const string EdgeHover = "edge-hover";

    public static readonly IReadOnlyList<string> All = [AlwaysVisible, AutoHide, EdgeHover];

    public static string Normalize(string? mode) =>
        All.FirstOrDefault(m => m.Equals(mode, StringComparison.OrdinalIgnoreCase)) ?? AlwaysVisible;
}

public static class ZoomStyles
{
    public const string Bubble = "bubble";
    public const string Plateau = "plateau";
    public const string None = "none";

    public static readonly IReadOnlyList<string> All = [Bubble, Plateau, None];

    public static string Normalize(string? style) =>
        All.FirstOrDefault(s => s.Equals(style, StringComparison.OrdinalIgnoreCase)) ?? Bubble;
}

public static class LabelStyles
{
    public const string RocketDock = "rocketdock";
    public const string AeroPill = "aero-pill";
    public const string None = "none";

    public static readonly IReadOnlyList<string> All = [RocketDock, AeroPill, None];

    public static string Normalize(string? style) =>
        All.FirstOrDefault(s => s.Equals(style, StringComparison.OrdinalIgnoreCase)) ?? RocketDock;
}

public static class DockItemTypes
{
    public const string App = "app";
    public const string File = "file";
    public const string Folder = "folder";
    public const string Separator = "separator";
    public const string System = "system";

    public static readonly IReadOnlyList<string> All = [App, File, Folder, Separator, System];

    public static string Normalize(string? itemType) =>
        All.FirstOrDefault(t => t.Equals(itemType, StringComparison.OrdinalIgnoreCase)) ?? App;
}

public sealed class DockConfig
{
    public const int CurrentVersion = 4;

    public int Version { get; set; } = CurrentVersion;
    public GeneralSettings General { get; set; } = new();
    public AppearanceSettings Appearance { get; set; } = new();
    public BehaviourSettings Behaviour { get; set; } = new();
    public DockSettings Dock { get; set; } = new();
    public List<DockSection> Sections { get; set; } = [];

    public static DockConfig CreateDefault()
    {
        return new DockConfig
        {
            Version = CurrentVersion,
            General = new GeneralSettings(),
            Appearance = AppearanceSettings.FromPreset(DockThemes.ClassicAeroBlue),
            Behaviour = new BehaviourSettings(),
            Dock = new DockSettings(),
            Sections =
            [
                new DockSection
                {
                    Id = "default-apps",
                    Name = "Default Apps",
                    Visible = true,
                    SeparatorBefore = false,
                    Collapsible = true,
                    Collapsed = false,
                    Items =
                    [
                        new DockItem
                        {
                            Id = "default-explorer",
                            Type = DockItemTypes.System,
                            Name = "File Explorer",
                            Target = "explorer.exe",
                            IconPath = "builtin:explorer",
                            ResolvedExecutablePath = "explorer.exe"
                        },
                        new DockItem
                        {
                            Id = "default-settings",
                            Type = DockItemTypes.System,
                            Name = "Settings",
                            Target = "ms-settings:",
                            IconPath = "builtin:settings",
                            ResolvedExecutablePath = "SystemSettings.exe"
                        },
                        new DockItem
                        {
                            Id = "default-recycle-bin",
                            Type = DockItemTypes.System,
                            Name = "Recycle Bin",
                            Target = "shell:RecycleBinFolder",
                            IconPath = "builtin:recycle-bin"
                        },
                        new DockItem
                        {
                            Id = "default-browser",
                            Type = DockItemTypes.App,
                            Name = "Web Browser",
                            Target = "browser:default",
                            IconPath = "builtin:browser"
                        }
                    ]
                },
                new DockSection
                {
                    Id = "apps",
                    Name = "Apps",
                    Visible = true,
                    SeparatorBefore = true,
                    Collapsible = true,
                    Collapsed = false,
                    Items = []
                },
                new DockSection
                {
                    Id = "files",
                    Name = "Files",
                    Visible = true,
                    SeparatorBefore = true,
                    Collapsible = true,
                    Collapsed = false,
                    Items = []
                }
            ]
        };
    }
}

public sealed class GeneralSettings
{
    public bool StartWithWindows { get; set; }
    public bool ShowTrayIcon { get; set; } = true;
    public string Language { get; set; } = "en-US";
    public bool RespectReducedMotion { get; set; } = true;
}

public sealed class AppearanceSettings
{
    public string Theme { get; set; } = DockThemes.ClassicAeroBlue;
    public double Opacity { get; set; } = 0.88;
    public int Blur { get; set; } = 22;
    public string TintColor { get; set; } = "#5CA8EE";
    public double BorderBrightness { get; set; } = 0.86;
    public double HighlightIntensity { get; set; } = 0.88;
    public double ShadowIntensity { get; set; } = 0.65;
    public double DockTransparency { get; set; } = 0.78;
    public bool Reflection { get; set; } = true;
    public double ReflectionOpacity { get; set; } = 0.24;
    public bool Shadows { get; set; } = true;
    public bool UseNativeDwmBlur { get; set; }
    public int DockPadding { get; set; } = 7;
    public int CornerRadius { get; set; } = 9;
    public int ShelfHeight { get; set; }
    public int ShelfWidth { get; set; }
    public int SeparatorSpacing { get; set; } = 8;
    public bool ShowSectionLabels { get; set; }
    public string LabelStyle { get; set; } = LabelStyles.RocketDock;

    public static AppearanceSettings FromPreset(string presetName)
    {
        var preset = DockThemes.Normalize(presetName);
        return preset switch
        {
            DockThemes.DarkAeroGlass => new AppearanceSettings
            {
                Theme = DockThemes.DarkAeroGlass,
                Opacity = 0.90,
                Blur = 24,
                TintColor = "#1B2838",
                BorderBrightness = 0.72,
                HighlightIntensity = 0.62,
                ShadowIntensity = 0.78,
                DockTransparency = 0.82
            },
            DockThemes.ClearGlass => new AppearanceSettings
            {
                Theme = DockThemes.ClearGlass,
                Opacity = 0.72,
                Blur = 14,
                TintColor = "#DCEEFF",
                BorderBrightness = 0.94,
                HighlightIntensity = 0.96,
                ShadowIntensity = 0.50,
                DockTransparency = 0.68
            },
            DockThemes.FrostedGlass => new AppearanceSettings
            {
                Theme = DockThemes.FrostedGlass,
                Opacity = 0.92,
                Blur = 32,
                TintColor = "#B8D6F0",
                BorderBrightness = 0.88,
                HighlightIntensity = 0.74,
                ShadowIntensity = 0.58,
                DockTransparency = 0.88
            },
            _ => new AppearanceSettings
            {
                Theme = preset == DockThemes.Custom ? DockThemes.Custom : DockThemes.ClassicAeroBlue,
                Opacity = 0.88,
                Blur = 22,
                TintColor = "#5CA8EE",
                BorderBrightness = 0.86,
                HighlightIntensity = 0.88,
                ShadowIntensity = 0.65,
                DockTransparency = 0.78
            }
        };
    }
}

public sealed class BehaviourSettings
{
    public bool MagnificationEnabled { get; set; } = true;
    public string ZoomStyle { get; set; } = ZoomStyles.Bubble;
    public double Magnification { get; set; } = 1.75;
    public int MagnificationRadius { get; set; } = 132;
    public double CurveIntensity { get; set; } = 1.35;
    public double AnimationSmoothing { get; set; } = 0.45;
    public double NeighborInfluence { get; set; } = 1.0;
    public double MaxDockExpansion { get; set; } = 1.9;
    public bool AnimationsEnabled { get; set; } = true;
    public double AnimationSpeed { get; set; } = 1.0;
    public bool HoverLiftEnabled { get; set; } = true;
    public int HoverLiftPx { get; set; } = 6;
    public bool ClickBounceEnabled { get; set; } = true;
    public bool LaunchBounceEnabled { get; set; } = true;
    public int LaunchBounceTimeoutMs { get; set; } = 2200;
    public bool TooltipsEnabled { get; set; } = true;
    public string RunningIndicatorStyle { get; set; } = RunningIndicatorStyles.Glow;
    public bool AutoHide { get; set; }
    public string AutoHideMode { get; set; } = AutoHideModes.AlwaysVisible;
    public int AutoHideDelayMs { get; set; } = 450;
    public bool HideOnFullscreen { get; set; } = true;
    public bool DragOffToRemove { get; set; } = true;
    public bool LockIcons { get; set; }
}

public sealed class DockSettings
{
    public string Position { get; set; } = DockEdges.Top;
    public string Alignment { get; set; } = DockAlignments.Center;
    public int IconSize { get; set; } = 48;
    public int Offset { get; set; }
    public int EdgeSpacing { get; set; } = 6;
    public int TaskbarClearance { get; set; } = 8;
    public string MonitorDeviceName { get; set; } = string.Empty;
    public string MultiMonitorMode { get; set; } = MultiMonitorModes.Single;
    public List<MonitorDockOverride> Monitors { get; set; } = [];
    public bool ShowDragHandle { get; set; }

    // Legacy compatibility aliases matching illustrative prompt schema if user edits JSON manually
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Magnification { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MagnificationRadius { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AutoHide { get; set; }
}

public sealed class MonitorDockOverride
{
    public string DeviceName { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public string Position { get; set; } = DockEdges.Top;
    public string Alignment { get; set; } = DockAlignments.Center;
    public int Offset { get; set; }
    public int EdgeSpacing { get; set; } = 6;
    public int TaskbarClearance { get; set; } = 8;
}

public sealed class DockSection
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Section";
    public string? IconPath { get; set; }
    public bool Visible { get; set; } = true;
    public bool SeparatorBefore { get; set; } = true;
    public bool Collapsible { get; set; } = true;
    public bool Collapsed { get; set; }
    public List<DockItem> Items { get; set; } = [];
}

public sealed class DockItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Type { get; set; } = DockItemTypes.App;
    public string Name { get; set; } = "Item";
    public string Target { get; set; } = string.Empty;
    public string? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }
    public string? IconPath { get; set; }
    public string? ResolvedExecutablePath { get; set; }
    public bool RunAsAdmin { get; set; }
}
