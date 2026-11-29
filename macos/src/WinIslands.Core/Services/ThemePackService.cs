using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace WinIslands.Services;

public enum ThemePackStatus
{
    Success,
    Empty,
    TooLarge,
    InvalidJson,
    UnsupportedVersion,
    UnsafeValue,
    FileError,
}

/// <summary>Result of reading and validating a theme pack before it is applied.</summary>
public sealed record ThemePackAnalysis(ThemePackStatus Status, ThemePack? Pack, string? Error)
{
    public bool Success => Status == ThemePackStatus.Success && Pack is not null;
}

public sealed class ThemePackTheme
{
    public string? Preset { get; set; }
    public string? Tint { get; set; }
    public string? Accent { get; set; }
}

public sealed class ThemePackTypography
{
    public string? FontFamily { get; set; }
    public double? FontScale { get; set; }
}

public sealed class ThemePackShape
{
    public double? CornerRadius { get; set; }
}

public sealed class ThemePackLayout
{
    public string? ExpandedCardStyle { get; set; }
    public double? CompactWidth { get; set; }
    public double? CompactHeight { get; set; }
    public double? ExpandedWidth { get; set; }
    public double? MaxExpandedHeight { get; set; }
    public bool? SingleLineMode { get; set; }
    public bool? ShowArtTitle { get; set; }
    public bool? ShowProgress { get; set; }
    public bool? ShowControls { get; set; }
    public bool? ShowLyrics { get; set; }
}

/// <summary>
/// A portable theme pack. The schema is deliberately narrow: it can only change
/// colour, typography, corner radius and a few layout switches. It never carries
/// code, file paths, URLs, tokens or account data.
/// </summary>
public sealed class ThemePack
{
    public int SchemaVersion { get; set; } = ThemePackService.CurrentSchemaVersion;
    public string? Name { get; set; }
    public ThemePackTheme? Theme { get; set; }
    public ThemePackTypography? Typography { get; set; }
    public ThemePackShape? Shape { get; set; }
    public ThemePackLayout? Layout { get; set; }
}

/// <summary>
/// Hardened theme pack import/export. Parsing uses a strict DTO, a whitelist of
/// known properties at every level, a small file cap and explicit range checks.
/// Unknown fields (for example a "script" or "path" key) are rejected before
/// any value is applied.
/// </summary>
public static class ThemePackService
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxFileBytes = 64 * 1024;

    public static readonly IReadOnlyList<string> SupportedPresets = new[]
    {
        "Daozai", "Default", "Ocean", "Forest", "Sunset", "Neon", "Mono",
        "Grape", "Sky", "Rose", "Amber", "Lime", "Teal", "Lavender",
        "Crimson", "Midnight", "Coffee", "Sakura", "Aurora", "Custom",
    };

    private static readonly string[] SupportedCardStyles = { "Classic", "Hero" };

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            MaxDepth = 8,
            NumberHandling = JsonNumberHandling.Strict,
        };
#if NET8_0_OR_GREATER
        // System.Text.Json 8+ 才能直接在反序列化时拒绝未知字段；
        // macOS 11 兼容通道（net7.0）由 ValidateStructure 白名单兜底。
        options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
#endif
        return options;
    }

    public static ThemePackAnalysis ReadFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return Failure(ThemePackStatus.FileError, "file not found");
            if (info.Length == 0) return Failure(ThemePackStatus.Empty, "file is empty");
            if (info.Length > MaxFileBytes) return Failure(ThemePackStatus.TooLarge, "file exceeds size limit");
            return Analyze(File.ReadAllText(path, Encoding.UTF8));
        }
        catch (Exception ex)
        {
            return Failure(ThemePackStatus.FileError, ex.Message);
        }
    }

    /// <summary>异步版本：读取与校验主题包，供 UI 线程调用，避免同步磁盘 IO 卡住界面。</summary>
    public static async Task<ThemePackAnalysis> ReadFileAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return Failure(ThemePackStatus.FileError, "file not found");
            if (info.Length == 0) return Failure(ThemePackStatus.Empty, "file is empty");
            if (info.Length > MaxFileBytes) return Failure(ThemePackStatus.TooLarge, "file exceeds size limit");
            var text = await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            return Analyze(text);
        }
        catch (Exception ex)
        {
            return Failure(ThemePackStatus.FileError, ex.Message);
        }
    }
    public static ThemePackAnalysis Analyze(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Failure(ThemePackStatus.Empty, "empty JSON");
        if (Encoding.UTF8.GetByteCount(json) > MaxFileBytes)
            return Failure(ThemePackStatus.TooLarge, "JSON exceeds size limit");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        }
        catch (JsonException ex)
        {
            return Failure(ThemePackStatus.InvalidJson, ex.Message);
        }

        using (document)
        {
            if (!ValidateStructure(document.RootElement, out var structureError))
                return Failure(ThemePackStatus.UnsafeValue, structureError);

            ThemePack? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<ThemePack>(json, JsonOptions);
            }
            catch (JsonException ex)
            {
                return Failure(ThemePackStatus.InvalidJson, ex.Message);
            }

            if (parsed is null) return Failure(ThemePackStatus.InvalidJson, "JSON root is null");
            if (parsed.SchemaVersion > CurrentSchemaVersion)
                return Failure(ThemePackStatus.UnsupportedVersion,
                    $"theme pack schema v{parsed.SchemaVersion} is newer than v{CurrentSchemaVersion}");
            if (parsed.SchemaVersion < 1)
                return Failure(ThemePackStatus.UnsafeValue, "theme pack schema version must be at least 1");

            parsed.SchemaVersion = CurrentSchemaVersion;
            if (!ValidateValues(parsed, out var valueError))
                return Failure(ThemePackStatus.UnsafeValue, valueError);

            return new ThemePackAnalysis(ThemePackStatus.Success, parsed, null);
        }
    }

    /// <summary>Serialize the appearance-related part of the current settings.</summary>
    public static string Export(AppSettings settings, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var pack = new ThemePack
        {
            SchemaVersion = CurrentSchemaVersion,
            Name = string.IsNullOrWhiteSpace(name) ? "WinIslands Theme" : name.Trim(),
            Theme = new ThemePackTheme
            {
                Preset = settings.ThemePreset,
                Tint = settings.ThemeTint,
                Accent = settings.AccentColor,
            },
            Typography = new ThemePackTypography
            {
                FontFamily = settings.FontFamily,
                FontScale = settings.FontScale,
            },
            Shape = new ThemePackShape { CornerRadius = settings.CornerRadius },
            Layout = new ThemePackLayout
            {
                ExpandedCardStyle = settings.ExpandedCardStyle,
                CompactWidth = settings.CompactWidth,
                CompactHeight = settings.CompactHeight,
                ExpandedWidth = settings.ExpandedWidth,
                MaxExpandedHeight = settings.MaxExpandedHeight,
                SingleLineMode = settings.SingleLineMode,
                ShowArtTitle = settings.ExpandedShowArtTitle,
                ShowProgress = settings.ExpandedShowProgress,
                ShowControls = settings.ExpandedShowControls,
                ShowLyrics = settings.ExpandedShowLyrics,
            },
        };
        return JsonSerializer.Serialize(pack, JsonOptions) + Environment.NewLine;
    }

    public static void WriteFile(string path, AppSettings settings, string? name = null)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(path, Export(settings, name), new UTF8Encoding(false));
    }

    /// <summary>异步版本：导出主题包文件，供 UI 线程调用，避免同步磁盘 IO 卡住界面。</summary>
    public static async Task WriteFileAsync(
        string path, AppSettings settings, string? name = null, CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(path, Export(settings, name), new UTF8Encoding(false), cancellationToken)
            .ConfigureAwait(false);
    }
    /// <summary>Apply a validated theme pack onto an existing settings object.</summary>
    public static void Apply(AppSettings target, ThemePack pack)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(pack);

        if (pack.Theme is { } theme)
        {
            if (theme.Preset is not null) target.ThemePreset = theme.Preset;
            if (theme.Tint is not null) target.ThemeTint = theme.Tint;
            if (theme.Accent is not null) target.AccentColor = theme.Accent;
        }

        if (pack.Typography is { } typography)
        {
            if (typography.FontFamily is not null) target.FontFamily = typography.FontFamily;
            if (typography.FontScale is { } scale) target.FontScale = scale;
        }

        if (pack.Shape is { } shape)
        {
            if (shape.CornerRadius is { } radius) target.CornerRadius = radius;
        }

        if (pack.Layout is { } layout)
        {
            if (layout.ExpandedCardStyle is not null) target.ExpandedCardStyle = layout.ExpandedCardStyle;
            if (layout.CompactWidth is { } compactWidth)
            {
                target.CompactWidth = compactWidth;
                target.CompactWidthAuto = false;
            }
            if (layout.CompactHeight is { } compactHeight)
            {
                target.CompactHeight = compactHeight;
                target.CompactHeightAuto = false;
            }
            if (layout.ExpandedWidth is { } expandedWidth)
            {
                target.ExpandedWidth = expandedWidth;
                target.ExpandedWidthAuto = false;
            }
            if (layout.MaxExpandedHeight is { } maxHeight)
            {
                target.MaxExpandedHeight = maxHeight;
                target.MaxExpandedHeightAuto = false;
            }
            if (layout.SingleLineMode is { } singleLine) target.SingleLineMode = singleLine;
            if (layout.ShowArtTitle is { } artTitle) target.ExpandedShowArtTitle = artTitle;
            if (layout.ShowProgress is { } progress) target.ExpandedShowProgress = progress;
            if (layout.ShowControls is { } controls) target.ExpandedShowControls = controls;
            if (layout.ShowLyrics is { } lyrics) target.ExpandedShowLyrics = lyrics;
        }
    }

    private static ThemePackAnalysis Failure(ThemePackStatus status, string? error)
        => new(status, null, error);

    private static readonly string[] RootKeys = { "schemaVersion", "name", "theme", "typography", "shape", "layout" };
    private static readonly string[] ThemeKeys = { "preset", "tint", "accent" };
    private static readonly string[] TypographyKeys = { "fontFamily", "fontScale" };
    private static readonly string[] ShapeKeys = { "cornerRadius" };
    private static readonly string[] LayoutKeys =
    {
        "expandedCardStyle", "compactWidth", "compactHeight", "expandedWidth",
        "maxExpandedHeight", "singleLineMode", "showArtTitle", "showProgress",
        "showControls", "showLyrics",
    };

    /// <summary>
    /// Walk the JSON tree before deserialization so an unknown or mistyped field is
    /// reported as a rejected field instead of silently ignored.
    /// </summary>
    private static bool ValidateStructure(JsonElement element, out string? error)
    {
        error = null;
        if (element.ValueKind != JsonValueKind.Object)
        {
            error = "the theme pack root must be a JSON object";
            return false;
        }

        if (!CheckObject(element, RootKeys, "root", out error)) return false;

        if (element.TryGetProperty("theme", out var theme) || TryCaseInsensitive(element, "theme", out theme))
            if (!CheckObject(theme, ThemeKeys, "theme", out error)) return false;

        if (element.TryGetProperty("typography", out var typography) || TryCaseInsensitive(element, "typography", out typography))
            if (!CheckObject(typography, TypographyKeys, "typography", out error)) return false;

        if (element.TryGetProperty("shape", out var shape) || TryCaseInsensitive(element, "shape", out shape))
            if (!CheckObject(shape, ShapeKeys, "shape", out error)) return false;

        if (element.TryGetProperty("layout", out var layout) || TryCaseInsensitive(element, "layout", out layout))
            if (!CheckObject(layout, LayoutKeys, "layout", out error)) return false;

        return true;
    }

    private static bool CheckObject(JsonElement element, string[] allowed, string name, out string? error)
    {
        error = null;
        if (element.ValueKind != JsonValueKind.Object)
        {
            error = $"'{name}' must be a JSON object";
            return false;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.OrdinalIgnoreCase))
            {
                error = $"unknown field '{property.Name}' in '{name}'";
                return false;
            }
            if (property.Value.ValueKind == JsonValueKind.Array)
            {
                error = $"field '{property.Name}' in '{name}' must not be an array";
                return false;
            }
        }
        return true;
    }

    private static bool TryCaseInsensitive(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static bool ValidateValues(ThemePack pack, out string? error)
    {
        error = null;

        if (pack.Name is { Length: > 80 })
        {
            error = "name is longer than 80 characters";
            return false;
        }
        if (!IsSafeText(pack.Name, 80))
        {
            error = "name contains control characters";
            return false;
        }

        if (pack.Theme is { } theme)
        {
            if (theme.Preset is not null)
            {
                var preset = SupportedPresets.FirstOrDefault(p =>
                    string.Equals(p, theme.Preset, StringComparison.OrdinalIgnoreCase));
                if (preset is null)
                {
                    error = $"unsupported preset '{theme.Preset}'";
                    return false;
                }
                theme.Preset = preset;
            }
            if (theme.Accent is not null && !IsHexColor(theme.Accent, allowEmpty: false))
            {
                error = "theme.accent must be #RRGGBB";
                return false;
            }
            if (!IsHexColor(theme.Tint, allowEmpty: true))
            {
                error = "theme.tint must be #RRGGBB or empty";
                return false;
            }
        }

        if (pack.Typography is { } typography)
        {
            if (typography.FontFamily is not null)
            {
                var font = typography.FontFamily.Trim();
                if (!IsSafeFontFamily(font))
                {
                    error = "typography.fontFamily contains illegal characters or is too long";
                    return false;
                }
                typography.FontFamily = font;
            }
            if (!InRange(typography.FontScale, 0.8, 1.4, out error, "typography.fontScale")) return false;
        }

        if (pack.Shape is { } shape)
            if (!InRange(shape.CornerRadius, 16, 40, out error, "shape.cornerRadius")) return false;

        if (pack.Layout is { } layout)
        {
            if (layout.ExpandedCardStyle is not null)
            {
                var style = SupportedCardStyles.FirstOrDefault(s =>
                    string.Equals(s, layout.ExpandedCardStyle, StringComparison.OrdinalIgnoreCase));
                if (style is null)
                {
                    error = $"unsupported layout.expandedCardStyle '{layout.ExpandedCardStyle}'";
                    return false;
                }
                layout.ExpandedCardStyle = style;
            }
            if (!InRange(layout.CompactWidth, 260, 520, out error, "layout.compactWidth")) return false;
            if (!InRange(layout.CompactHeight, 48, 140, out error, "layout.compactHeight")) return false;
            if (!InRange(layout.ExpandedWidth, 340, 820, out error, "layout.expandedWidth")) return false;
            if (!InRange(layout.MaxExpandedHeight, 240, 820, out error, "layout.maxExpandedHeight")) return false;
        }

        return true;
    }

    private static bool InRange(double? value, double min, double max, out string? error, string field)
    {
        error = null;
        if (value is null) return true;
        if (value is not { } number || !double.IsFinite(number) || number < min || number > max)
        {
            error = $"{field} must be between {min.ToString(CultureInfo.InvariantCulture)} and {max.ToString(CultureInfo.InvariantCulture)}";
            return false;
        }
        return true;
    }

    private static bool IsSafeFontFamily(string font)
    {
        if (font.Length is 0 or > 64) return false;
        foreach (var ch in font)
        {
            if (char.IsControl(ch)) return false;
            if (ch is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|') return false;
        }
        return !font.Contains("..", StringComparison.Ordinal);
    }

    private static bool IsSafeText(string? value, int maxLength)
    {
        if (value is null) return true;
        if (value.Length > maxLength) return false;
        return !value.Any(char.IsControl);
    }

    private static bool IsHexColor(string? value, bool allowEmpty)
    {
        if (string.IsNullOrEmpty(value)) return allowEmpty;
        if (value.Length != 7 || value[0] != '#') return false;
        return int.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _);
    }
}
