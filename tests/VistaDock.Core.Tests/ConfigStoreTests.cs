using VistaDock.Core.Configuration;

namespace VistaDock.Core.Tests;

public sealed class ConfigStoreTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"VistaDockTests_{Guid.NewGuid():N}");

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
    public void CreateDefault_HasThreeExpectedOutOfTheBoxSections()
    {
        var cfg = DockConfig.CreateDefault();
        Assert.Equal(DockEdges.Top, cfg.Dock.Position);
        Assert.Equal(DockThemes.ClassicAeroBlue, cfg.Appearance.Theme);
        Assert.Equal(3, cfg.Sections.Count);
        Assert.Equal(["Default Apps", "Apps", "Files"], cfg.Sections.Select(s => s.Name).ToArray());
    }

    [Fact]
    public void SaveAndLoad_PersistsCustomSectionsAndAppearance()
    {
        var paths = new AppPaths(_tempRoot);
        var store = new ConfigStore(paths);

        var cfg = DockConfig.CreateDefault();
        cfg.Dock.Position = DockEdges.Bottom;
        cfg.Appearance.Theme = DockThemes.DarkAeroGlass;
        cfg.Sections.Add(new DockSection
        {
            Id = "games",
            Name = "Games",
            Items = [new DockItem { Id = "g1", Name = "Sample", Target = @"C:\Games\Sample.exe" }]
        });

        store.Save(cfg);
        var loaded = store.Load();

        Assert.True(loaded.LoadedFromDisk);
        Assert.False(loaded.HadParseError);
        Assert.Equal(DockEdges.Bottom, loaded.Config.Dock.Position);
        Assert.Equal(DockThemes.DarkAeroGlass, loaded.Config.Appearance.Theme);
        Assert.Contains(loaded.Config.Sections, s => s.Name == "Games");
    }

    [Fact]
    public void Load_CorruptJson_DoesNotOverwriteBrokenUserFile()
    {
        var paths = new AppPaths(_tempRoot);
        paths.EnsureDirectoriesExist();

        var store = new ConfigStore(paths);
        var valid = DockConfig.CreateDefault();
        valid.Dock.IconSize = 60;
        store.Save(valid);

        // Save second time so .bak gets valid snapshot
        valid.Dock.IconSize = 64;
        store.Save(valid);

        const string corruptContent = "{ \"version\": 1, \"appearance\": INVALID_JSON";
        File.WriteAllText(paths.ConfigFilePath, corruptContent);

        var loaded = store.Load();

        Assert.True(loaded.HadParseError);
        Assert.True(loaded.RecoveredFromBackup);
        Assert.Equal(60, loaded.Config.Dock.IconSize);
        Assert.Equal(corruptContent, File.ReadAllText(paths.ConfigFilePath));
    }

    [Fact]
    public void Load_CorruptJsonWithoutBackup_FallsBackInMemoryAndPreservesFile()
    {
        var paths = new AppPaths(_tempRoot);
        paths.EnsureDirectoriesExist();

        const string corruptContent = "{ broken json :::";
        File.WriteAllText(paths.ConfigFilePath, corruptContent);

        var store = new ConfigStore(paths);
        var loaded = store.Load();

        Assert.True(loaded.HadParseError);
        Assert.False(loaded.RecoveredFromBackup);
        Assert.Equal(DockEdges.Top, loaded.Config.Dock.Position);
        Assert.Equal(corruptContent, File.ReadAllText(paths.ConfigFilePath));
    }

    [Fact]
    public void Normalize_ClampsOutOfRangeValuesAndDeduplicatesIds()
    {
        var cfg = DockConfig.CreateDefault();
        cfg.Appearance.Opacity = 5.0;
        cfg.Appearance.TintColor = "not-a-color";
        cfg.Dock.IconSize = 5;
        cfg.Behaviour.Magnification = 10.0;
        cfg.Sections[0].Id = "dup";
        cfg.Sections[1].Id = "dup";

        var norm = ConfigStore.Normalize(cfg);

        Assert.Equal(1.0, norm.Appearance.Opacity);
        Assert.Equal("#5CA8EE", norm.Appearance.TintColor);
        Assert.Equal(24, norm.Dock.IconSize);
        Assert.Equal(2.6, norm.Behaviour.Magnification);
        Assert.NotEqual(norm.Sections[0].Id, norm.Sections[1].Id);
    }

    [Fact]
    public void ExportAndTryImportJson_RoundTripsSafelyAndRejectsInvalidInput()
    {
        var paths = new AppPaths(_tempRoot);
        var store = new ConfigStore(paths);
        var cfg = DockConfig.CreateDefault();
        cfg.Dock.Position = DockEdges.Right;

        var exported = store.ExportJson(cfg);
        Assert.True(store.TryImportJson(exported, out var imported, out _));
        Assert.NotNull(imported);
        Assert.Equal(DockEdges.Right, imported!.Dock.Position);

        Assert.False(store.TryImportJson("{ bad json", out _, out var err));
        Assert.NotEmpty(err);
    }
}
