using System.IO;
using WinIslands.Services;
using Xunit;

namespace WinIslands.Tests;

/// <summary>3.1.9 settings import hardening: size, schema, sanitizing and rollback backups.</summary>
public sealed class SettingsImportServiceTests : IDisposable
{
    private readonly string? _orig = Environment.GetEnvironmentVariable("WINISLANDS_APPDATA");
    private readonly string _dir;

    public SettingsImportServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "WinIslandsImport-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("WINISLANDS_APPDATA", _dir);
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("WINISLANDS_APPDATA", _orig);
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void Analyze_AcceptsCurrentVersion()
    {
        var json = SettingsService.Serialize(new AppSettings { Language = "en-US" });

        var result = SettingsImportService.Analyze(json);

        Assert.Equal(SettingsImportStatus.Success, result.Status);
        Assert.True(result.Success);
        Assert.Equal("en-US", result.Settings!.Language);
        Assert.Equal(AppSettings.CurrentVersion, result.Settings.Version);
        Assert.False(result.Migrated);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Analyze_RejectsEmptyJson(string json)
    {
        var result = SettingsImportService.Analyze(json);

        Assert.Equal(SettingsImportStatus.Empty, result.Status);
        Assert.Null(result.Settings);
    }

    [Fact]
    public void Analyze_RejectsBrokenJson()
    {
        var result = SettingsImportService.Analyze("{ \"Version\": 8, ");

        Assert.Equal(SettingsImportStatus.InvalidJson, result.Status);
        Assert.Null(result.Settings);
    }

    [Fact]
    public void Analyze_RejectsJsonOverSizeLimit()
    {
        var huge = new string('a', SettingsImportService.MaxFileBytes + 64);

        var result = SettingsImportService.Analyze(huge);

        Assert.Equal(SettingsImportStatus.TooLarge, result.Status);
    }

    [Fact]
    public void ReadFile_RejectsEmptyAndMissingFiles()
    {
        var empty = Path.Combine(_dir, "empty.json");
        File.WriteAllText(empty, string.Empty);

        Assert.Equal(SettingsImportStatus.Empty, SettingsImportService.ReadFile(empty).Status);
        Assert.Equal(SettingsImportStatus.FileError,
            SettingsImportService.ReadFile(Path.Combine(_dir, "nope.json")).Status);
    }

    [Fact]
    public void Analyze_RejectsNewerSchema()
    {
        var result = SettingsImportService.Analyze($"{{ \"Version\": {AppSettings.CurrentVersion + 1} }}");

        Assert.Equal(SettingsImportStatus.UnsupportedVersion, result.Status);
        Assert.Null(result.Settings);
    }

    [Fact]
    public void Analyze_MigratesOlderSchema()
    {
        var result = SettingsImportService.Analyze("{ \"Version\": 2, \"Language\": \"zh-CN\" }");

        Assert.True(result.Success);
        Assert.True(result.Migrated);
        Assert.Equal(2, result.SourceVersion);
        Assert.Equal(AppSettings.CurrentVersion, result.Settings!.Version);
    }

    [Fact]
    public void Analyze_RepairsNullCollections()
    {
        const string json = """
            {
              "Version": 8,
              "Components": null,
              "QuickActions": null,
              "QuickActionsShown": null,
              "PageOrder": null,
              "LyricTimeOffsets": null,
              "PluginComponents": null,
              "MediaApps": null,
              "NotificationAppFilters": null
            }
            """;

        var result = SettingsImportService.Analyze(json);

        Assert.True(result.Success);
        var s = result.Settings!;
        Assert.NotNull(s.Components);
        Assert.NotEmpty(s.QuickActions);
        Assert.NotEmpty(s.PageOrder);
        Assert.NotNull(s.LyricTimeOffsets);
        Assert.NotNull(s.PluginComponents);
        Assert.NotNull(s.MediaApps);
        Assert.NotNull(s.NotificationAppFilters);
    }

    [Fact]
    public void Analyze_ClampsOutOfRangeValues()
    {
        const string json = """
            {
              "Version": 8,
              "CompactWidth": 9999,
              "Opacity": 5.0,
              "HoverExpandDelayMs": 99999,
              "LyricFontSize": 400,
              "IslandManualLeft": 1e12,
              "LyricTimeOffsets": { "song": 999.0 }
            }
            """;

        var result = SettingsImportService.Analyze(json);

        Assert.True(result.Success);
        var s = result.Settings!;
        Assert.InRange(s.CompactWidth, 260, 520);
        Assert.Equal(1.0, s.Opacity);
        Assert.Equal(200, s.HoverExpandDelayMs);
        Assert.InRange(s.LyricFontSize, 9, 28);
        Assert.Equal(100000.0, s.IslandManualLeft);
        Assert.Equal(60.0, s.LyricTimeOffsets["song"]);
    }

    [Fact]
    public void Analyze_ResetsInvalidColors()
    {
        const string json = """
            {
              "Version": 8,
              "AccentColor": "red",
              "LyricHighlightColor": "#12",
              "LyricBaseColor": "#GGGGGG",
              "ThemeTint": "#112233"
            }
            """;

        var result = SettingsImportService.Analyze(json);

        Assert.True(result.Success);
        var s = result.Settings!;
        var defaults = new AppSettings();
        Assert.Equal(defaults.AccentColor, s.AccentColor);
        Assert.Equal(defaults.LyricHighlightColor, s.LyricHighlightColor);
        Assert.Equal(defaults.LyricBaseColor, s.LyricBaseColor);
        Assert.Equal("#112233", s.ThemeTint);
    }

    [Fact]
    public void HasSensitiveValues_DetectsTokensAndPasswords()
    {
        Assert.False(SettingsImportService.HasSensitiveValues(new AppSettings()));
        Assert.True(SettingsImportService.HasSensitiveValues(new AppSettings { CiderToken = "x" }));
        Assert.True(SettingsImportService.HasSensitiveValues(new AppSettings { IslandApiToken = "x" }));
        Assert.True(SettingsImportService.HasSensitiveValues(new AppSettings { MailPassword = "x" }));
    }

    [Fact]
    public void TryImport_BacksUpExistingFileBeforeApplying()
    {
        var service = new SettingsService();
        service.Apply(new AppSettings { Language = "en-US" });
        Assert.True(File.Exists(AppPaths.SettingsFile));

        var analysis = SettingsImportService.Analyze("""
            { "Version": 8, "Language": "ja-JP" }
            """);
        Assert.True(analysis.Success);

        Assert.True(service.TryImport(analysis, out var backupPath));
        Assert.NotNull(backupPath);
        Assert.True(File.Exists(backupPath));
        Assert.Contains("\"en-US\"", File.ReadAllText(backupPath!));
        Assert.Equal("ja-JP", service.Current.Language);
    }
}