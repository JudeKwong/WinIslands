using System.IO;
using System.Text.Json;
using WinIslands.Services;
using Xunit;

namespace WinIslands.Tests;

/// <summary>Theme pack import/export: strict schema, whitelist and range checks.</summary>
public sealed class ThemePackServiceTests
{
    private static AppSettings Customized() => new()
    {
        ThemePreset = "Ocean",
        ThemeTint = "#123456",
        AccentColor = "#00CEC9",
        FontFamily = "Segoe UI Variable Text",
        FontScale = 1.2,
        CornerRadius = 27,
        ExpandedCardStyle = "Hero",
        CompactWidth = 420,
        CompactHeight = 60,
        ExpandedWidth = 720,
        MaxExpandedHeight = 640,
        SingleLineMode = false,
        ExpandedShowArtTitle = false,
        ExpandedShowProgress = true,
        ExpandedShowControls = true,
        ExpandedShowLyrics = false,
    };

    [Fact]
    public void Export_RoundTripsThroughAnalyzeAndApply()
    {
        var original = Customized();

        var json = ThemePackService.Export(original, "Ocean Test");
        var analysis = ThemePackService.Analyze(json);

        Assert.True(analysis.Success, analysis.Error);
        Assert.Equal("Ocean Test", analysis.Pack!.Name);

        var target = new AppSettings();
        ThemePackService.Apply(target, analysis.Pack);

        Assert.Equal(original.ThemePreset, target.ThemePreset);
        Assert.Equal(original.ThemeTint, target.ThemeTint);
        Assert.Equal(original.AccentColor, target.AccentColor);
        Assert.Equal(original.FontFamily, target.FontFamily);
        Assert.Equal(original.FontScale, target.FontScale);
        Assert.Equal(original.CornerRadius, target.CornerRadius);
        Assert.Equal(original.ExpandedCardStyle, target.ExpandedCardStyle);
        Assert.Equal(original.CompactWidth, target.CompactWidth);
        Assert.False(target.CompactWidthAuto);
        Assert.Equal(original.MaxExpandedHeight, target.MaxExpandedHeight);
        Assert.False(target.ExpandedShowLyrics);
    }

    [Fact]
    public void Analyze_AcceptsPartialPack()
    {
        var json = "{ \"schemaVersion\": 1, \"name\": \"Tiny\", \"shape\": { \"cornerRadius\": 24 } }";

        var analysis = ThemePackService.Analyze(json);

        Assert.True(analysis.Success, analysis.Error);
        var target = new AppSettings { AccentColor = "#112233", CornerRadius = 33 };
        ThemePackService.Apply(target, analysis.Pack!);
        Assert.Equal("#112233", target.AccentColor);
        Assert.Equal(24, target.CornerRadius);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Analyze_RejectsEmpty(string json)
    {
        Assert.Equal(ThemePackStatus.Empty, ThemePackService.Analyze(json).Status);
    }

    [Fact]
    public void Analyze_RejectsBrokenJson()
    {
        Assert.Equal(ThemePackStatus.InvalidJson, ThemePackService.Analyze("{ \"name\": ").Status);
    }

    [Fact]
    public void Analyze_RejectsUnknownDangerousField()
    {
        var json = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            name = "Evil",
            script = "powershell -c calc",
            shape = new { cornerRadius = 30 },
        });

        var analysis = ThemePackService.Analyze(json);

        Assert.Equal(ThemePackStatus.UnsafeValue, analysis.Status);
        Assert.Contains("script", analysis.Error, StringComparison.Ordinal);
        Assert.Null(analysis.Pack);
    }

    [Fact]
    public void Analyze_RejectsUnknownNestedField()
    {
        var json = "{ \"schemaVersion\": 1, \"theme\": { \"accent\": \"#112233\", \"path\": \"C:\\\\Windows\" } }";

        var analysis = ThemePackService.Analyze(json);

        Assert.Equal(ThemePackStatus.UnsafeValue, analysis.Status);
        Assert.Contains("path", analysis.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Analyze_RejectsArrays()
    {
        var json = "{ \"schemaVersion\": 1, \"name\": [ \"x\" ] }";

        Assert.Equal(ThemePackStatus.UnsafeValue, ThemePackService.Analyze(json).Status);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1.8)]
    public void Analyze_RejectsFontScaleOutOfRange(double scale)
    {
        var json = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            typography = new { fontScale = scale },
        });

        Assert.Equal(ThemePackStatus.UnsafeValue, ThemePackService.Analyze(json).Status);
    }

    [Theory]
    [InlineData("C:\\Windows\\Fonts\\evil.ttf")]
    [InlineData("../../secret")]
    [InlineData("Segoe\u0000UI")]
    public void Analyze_RejectsUnsafeFontFamily(string family)
    {
        var json = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            typography = new { fontFamily = family },
        });

        Assert.Equal(ThemePackStatus.UnsafeValue, ThemePackService.Analyze(json).Status);
    }

    [Fact]
    public void Analyze_RejectsUnsupportedPreset()
    {
        var json = "{ \"schemaVersion\": 1, \"theme\": { \"preset\": \"NotAPreset\" } }";

        Assert.Equal(ThemePackStatus.UnsafeValue, ThemePackService.Analyze(json).Status);
    }

    [Theory]
    [InlineData("red")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    public void Analyze_RejectsInvalidAccent(string color)
    {
        var json = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            theme = new { accent = color },
        });

        Assert.Equal(ThemePackStatus.UnsafeValue, ThemePackService.Analyze(json).Status);
    }

    [Fact]
    public void Analyze_RejectsNewerSchema()
    {
        var json = "{ \"schemaVersion\": 99, \"name\": \"Future\" }";

        Assert.Equal(ThemePackStatus.UnsupportedVersion, ThemePackService.Analyze(json).Status);
    }

    [Fact]
    public void Analyze_RejectsJsonOverSizeLimit()
    {
        var huge = new string('a', ThemePackService.MaxFileBytes + 32);
        Assert.Equal(ThemePackStatus.TooLarge, ThemePackService.Analyze(huge).Status);
    }

    [Fact]
    public void ReadFile_RejectsOverSizeFile()
    {
        var path = Path.Combine(Path.GetTempPath(), "theme-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, new string(' ', ThemePackService.MaxFileBytes + 32));
            Assert.Equal(ThemePackStatus.TooLarge, ThemePackService.ReadFile(path).Status);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ReadFile_MissingReturnsFileError()
    {
        var path = Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid().ToString("N") + ".json");
        Assert.Equal(ThemePackStatus.FileError, ThemePackService.ReadFile(path).Status);
    }

    [Fact]
    public void WriteFile_WritesUtf8WithoutBom()
    {
        var path = Path.Combine(Path.GetTempPath(), "theme-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            ThemePackService.WriteFile(path, Customized(), "Writable");
            var bytes = File.ReadAllBytes(path);
            Assert.NotEqual(0xEF, bytes[0]);
            Assert.True(ThemePackService.Analyze(File.ReadAllText(path)).Success);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task WriteFileAsync_RoundTripsThroughReadFileAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), "theme-async-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await ThemePackService.WriteFileAsync(path, Customized(), "Async Theme");
            var analysis = await ThemePackService.ReadFileAsync(path);
            Assert.True(analysis.Success, analysis.Error);
            Assert.Equal("Async Theme", analysis.Pack!.Name);
            Assert.Equal("Ocean", analysis.Pack.Theme!.Preset);
        }
        finally
        {
            File.Delete(path);
        }
    }
    [Fact]
    public void Apply_DoesNotTouchUnrelatedSettings()
    {
        var json = "{ \"schemaVersion\": 1, \"shape\": { \"cornerRadius\": 20 } }";
        var pack = ThemePackService.Analyze(json).Pack!;
        var target = new AppSettings { Language = "ja-JP", NotificationTimeoutSeconds = 12 };

        ThemePackService.Apply(target, pack);

        Assert.Equal("ja-JP", target.Language);
        Assert.Equal(12, target.NotificationTimeoutSeconds);
        Assert.Equal(20, target.CornerRadius);
    }
    [Fact]
    public void Analyze_AcceptsPartialNestedObjects()
    {
        var json = "{ \"schemaVersion\": 1, \"theme\": { \"tint\": \"#112233\" }, \"typography\": { \"fontFamily\": \"Segoe UI\" }, \"layout\": { \"showLyrics\": false } }";

        var analysis = ThemePackService.Analyze(json);

        Assert.True(analysis.Success, analysis.Error);
        var target = new AppSettings();
        ThemePackService.Apply(target, analysis.Pack!);
        Assert.Equal("#112233", target.ThemeTint);
        Assert.Equal("Segoe UI", target.FontFamily);
        Assert.False(target.ExpandedShowLyrics);
    }

    [Fact]
    public void Analyze_RejectsSchemaVersionBelowOne()
    {
        Assert.Equal(ThemePackStatus.UnsafeValue,
            ThemePackService.Analyze("{ \"schemaVersion\": 0 }").Status);
    }

    [Fact]
    public void Export_AcceptsEverySupportedPreset()
    {
        foreach (var preset in ThemePackService.SupportedPresets)
        {
            var settings = Customized();
            settings.ThemePreset = preset;

            var analysis = ThemePackService.Analyze(ThemePackService.Export(settings));

            Assert.True(analysis.Success, $"{preset}: {analysis.Error}");
        }
    }
}