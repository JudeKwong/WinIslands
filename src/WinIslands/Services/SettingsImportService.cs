using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinIslands.Services;

public enum SettingsImportStatus
{
    Success,
    Empty,
    TooLarge,
    InvalidJson,
    UnsupportedVersion,
    FileError,
}

/// <summary>Result of parsing and sanitizing a settings file before it is applied.</summary>
public sealed record SettingsImportAnalysis(
    SettingsImportStatus Status,
    AppSettings? Settings,
    int SourceVersion,
    bool Migrated,
    bool ContainsSensitiveValues,
    string? Error)
{
    public bool Success => Status == SettingsImportStatus.Success && Settings is not null;
}

/// <summary>
/// Hardened import/export support for settings JSON. The importer never applies a file
/// directly: it limits size, validates JSON, rejects newer schemas, runs the normal
/// migration chain, repairs nullable collections and clamps numeric values first.
/// </summary>
public static class SettingsImportService
{
    public const int MaxFileBytes = 2 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 32,
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static SettingsImportAnalysis ReadFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return Failure(SettingsImportStatus.FileError, "file not found");
            if (info.Length == 0)
                return Failure(SettingsImportStatus.Empty, "file is empty");
            if (info.Length > MaxFileBytes)
                return Failure(SettingsImportStatus.TooLarge, "file exceeds size limit");

            return Analyze(File.ReadAllText(path, Encoding.UTF8));
        }
        catch (Exception ex)
        {
            return Failure(SettingsImportStatus.FileError, ex.Message);
        }
    }

    /// <summary>Async variant of <see cref="ReadFile"/> so the UI thread never blocks on disk.</summary>
    public static async Task<SettingsImportAnalysis> ReadFileAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return Failure(SettingsImportStatus.FileError, "file not found");
            if (info.Length == 0)
                return Failure(SettingsImportStatus.Empty, "file is empty");
            if (info.Length > MaxFileBytes)
                return Failure(SettingsImportStatus.TooLarge, "file exceeds size limit");

            return Analyze(await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken));
        }
        catch (Exception ex)
        {
            return Failure(SettingsImportStatus.FileError, ex.Message);
        }
    }

    public static SettingsImportAnalysis Analyze(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Failure(SettingsImportStatus.Empty, "empty JSON");

        if (json.Length > MaxFileBytes || Encoding.UTF8.GetByteCount(json) > MaxFileBytes)
            return Failure(SettingsImportStatus.TooLarge, "JSON exceeds size limit");

        AppSettings? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Failure(SettingsImportStatus.InvalidJson, ex.Message);
        }

        if (parsed is null)
            return Failure(SettingsImportStatus.InvalidJson, "JSON root is null");

        var sourceVersion = parsed.Version;
        if (sourceVersion > AppSettings.CurrentVersion)
        {
            return new SettingsImportAnalysis(
                SettingsImportStatus.UnsupportedVersion,
                null,
                sourceVersion,
                false,
                false,
                "settings were written by a newer WinIslands version");
        }

        if (sourceVersion <= 0) parsed.Version = 1;
        SanitizeCollections(parsed);

        var migrated = parsed.Version < AppSettings.CurrentVersion;
        migrated |= AppSettings.ApplyLeanDefaultsV2(parsed);
        migrated |= AppSettings.ApplyDaozaiDefaultsV3(parsed);
        migrated |= AppSettings.ApplyBlackDaozaiV4(parsed);
        migrated |= AppSettings.ApplyNotificationAccessV5(parsed);
        migrated |= AppSettings.ApplyFeatureCleanupV6(parsed);
        migrated |= AppSettings.ApplyBlackIslandV7(parsed);
        migrated |= AppSettings.ApplyOnboardingV8(parsed);
        migrated |= AppSettings.ApplyDockVisibleByDefaultV11(parsed);
        migrated |= AppSettings.ApplyCompanionsOffByDefaultV12(parsed);
        parsed.Version = AppSettings.CurrentVersion;

        SanitizeCollections(parsed);
        ClampValues(parsed);
        parsed.NormalizeNonFiniteValues();

        return new SettingsImportAnalysis(
            SettingsImportStatus.Success,
            parsed,
            sourceVersion,
            migrated,
            HasSensitiveValues(parsed),
            null);
    }

    public static bool HasSensitiveValues(AppSettings? settings)
    {
        if (settings is null) return false;
        return !string.IsNullOrWhiteSpace(settings.CiderToken)
               || !string.IsNullOrWhiteSpace(settings.IslandApiToken)
               || !string.IsNullOrWhiteSpace(settings.MailPassword);
    }

    private static SettingsImportAnalysis Failure(SettingsImportStatus status, string error)
        => new(status, null, 0, false, false, error);

    private static void SanitizeCollections(AppSettings settings)
    {
        var defaults = new AppSettings();
        settings.Components ??= new ComponentFlags();
        settings.ComponentIcons ??= new Dictionary<string, string>();
        settings.QuickActions ??= new List<string>();
        settings.QuickActionsShown ??= new List<string>(defaults.QuickActionsShown);
        settings.CallNotifyApps ??= new List<string>(defaults.CallNotifyApps);
        settings.LyricTimeOffsets ??= new Dictionary<string, double>();
        settings.PageOrder ??= new List<string> { "Music" };
        settings.HiddenPages ??= new List<string>();
        settings.PluginComponents ??= new Dictionary<string, PluginComponentFlags>();
        settings.MediaApps ??= new List<MediaAppEntry>();
        settings.NotificationAppFilters ??= new List<string>();
        settings.DnDAllowlist ??= new List<string>();
        settings.UsageMergeItems ??= new List<string>(defaults.UsageMergeItems);

        foreach (var prop in typeof(AppSettings).GetProperties())
        {
            if (prop.PropertyType == typeof(string) && prop.CanWrite && prop.GetValue(settings) is null)
                prop.SetValue(settings, prop.GetValue(defaults));
        }

        settings.ComponentIcons = settings.ComponentIcons
            .Where(p => !string.IsNullOrWhiteSpace(p.Key))
            .ToDictionary(p => p.Key, p => p.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        settings.PluginComponents = settings.PluginComponents
            .Where(p => !string.IsNullOrWhiteSpace(p.Key) && p.Value is not null)
            .ToDictionary(p => p.Key, p => p.Value ?? new PluginComponentFlags(), StringComparer.OrdinalIgnoreCase);

        settings.LyricTimeOffsets = settings.LyricTimeOffsets
            .Where(p => !string.IsNullOrWhiteSpace(p.Key) && double.IsFinite(p.Value))
            .ToDictionary(
                p => p.Key,
                p => Math.Clamp(p.Value, -60d, 60d),
                StringComparer.OrdinalIgnoreCase);

        settings.MediaApps = settings.MediaApps
            .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Key))
            .Select(p => new MediaAppEntry { Key = p.Key.Trim(), Enabled = p.Enabled })
            .ToList();

        settings.QuickActions = CleanList(settings.QuickActions, defaults.QuickActions);
        settings.QuickActionsShown = CleanList(settings.QuickActionsShown, defaults.QuickActionsShown);
        settings.CallNotifyApps = CleanList(settings.CallNotifyApps, defaults.CallNotifyApps);
        settings.PageOrder = CleanList(settings.PageOrder, new[] { "Music" });
        settings.HiddenPages = CleanList(settings.HiddenPages, Array.Empty<string>());
        settings.NotificationAppFilters = CleanList(settings.NotificationAppFilters, Array.Empty<string>());
        settings.DnDAllowlist = CleanList(settings.DnDAllowlist, Array.Empty<string>());
        settings.UsageMergeItems = CleanList(settings.UsageMergeItems, defaults.UsageMergeItems);
    }

    private static List<string> CleanList(IEnumerable<string>? source, IEnumerable<string> fallback)
    {
        var list = (source ?? fallback)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return list.Count > 0 ? list : fallback.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void ClampValues(AppSettings s)
    {
        var defaults = new AppSettings();

        s.MonitorIndex = ClampInt(s.MonitorIndex, 0, 15, defaults.MonitorIndex);
        s.ThemeScheduleDarkStartHour = ClampInt(s.ThemeScheduleDarkStartHour, 0, 23, defaults.ThemeScheduleDarkStartHour);
        s.ThemeScheduleDarkEndHour = ClampInt(s.ThemeScheduleDarkEndHour, 0, 23, defaults.ThemeScheduleDarkEndHour);

        s.OffsetX = ClampDouble(s.OffsetX, -100000, 100000, defaults.OffsetX);
        s.OffsetY = ClampDouble(s.OffsetY, -100000, 100000, defaults.OffsetY);
        s.IslandManualLeft = ClampCoordinate(s.IslandManualLeft);
        s.IslandManualTop = ClampCoordinate(s.IslandManualTop);
        s.MiniPlayerLeft = ClampCoordinate(s.MiniPlayerLeft);
        s.MiniPlayerTop = ClampCoordinate(s.MiniPlayerTop);

        s.Opacity = ClampDouble(s.Opacity, 0.3, 1.0, defaults.Opacity);
        s.HoverExpandDelayMs = ClampInt(s.HoverExpandDelayMs, 0, 1500, defaults.HoverExpandDelayMs);
        s.HoverCollapseDelayMs = ClampInt(s.HoverCollapseDelayMs, 0, 2000, defaults.HoverCollapseDelayMs);
        s.IslandAnimationDuration = ClampInt(s.IslandAnimationDuration, 300, 1400, defaults.IslandAnimationDuration);
        s.LowBatteryThreshold = ClampInt(s.LowBatteryThreshold, 0, 50, defaults.LowBatteryThreshold);
        s.ChargedThreshold = ClampInt(s.ChargedThreshold, 0, 100, defaults.ChargedThreshold);
        s.DiskAlertThresholdGB = ClampInt(s.DiskAlertThresholdGB, 0, 100, defaults.DiskAlertThresholdGB);
        s.KeyIndicatorSeconds = ClampInt(s.KeyIndicatorSeconds, 1, 10, defaults.KeyIndicatorSeconds);
        s.VolumeTempIndicatorSeconds = ClampInt(s.VolumeTempIndicatorSeconds, 1, 10, defaults.VolumeTempIndicatorSeconds);

        s.LyricsWindowOpacity = ClampDouble(s.LyricsWindowOpacity, 0.3, 1.0, defaults.LyricsWindowOpacity);
        s.LyricFontSize = ClampDouble(s.LyricFontSize, 9, 28, defaults.LyricFontSize);
        s.LyricCurrentFontSize = ClampDouble(s.LyricCurrentFontSize, 12, 36, defaults.LyricCurrentFontSize);
        s.LyricLineSpacing = ClampDouble(s.LyricLineSpacing, 0.8, 2.0, defaults.LyricLineSpacing);
        s.KaraokeSpeed = ClampDouble(s.KaraokeSpeed, 0.5, 2.0, defaults.KaraokeSpeed);

        s.CompactWidth = ClampDouble(s.CompactWidth, 260, 520, defaults.CompactWidth);
        s.CompactHeight = ClampDouble(s.CompactHeight, 48, 140, defaults.CompactHeight);
        s.ExpandedWidth = ClampDouble(s.ExpandedWidth, 340, 820, defaults.ExpandedWidth);
        s.MaxExpandedHeight = ClampDouble(s.MaxExpandedHeight, 240, 820, defaults.MaxExpandedHeight);

        s.NotificationTimeoutSeconds = ClampInt(s.NotificationTimeoutSeconds, 2, 30, defaults.NotificationTimeoutSeconds);
        s.NotificationQueueMax = ClampInt(s.NotificationQueueMax, 3, 20, defaults.NotificationQueueMax);
        s.CiderPort = s.CiderPort == 0 ? 0 : ClampInt(s.CiderPort, 1, 65535, 0);
        s.IslandApiPort = ClampInt(s.IslandApiPort, 1, 65535, defaults.IslandApiPort);
        s.IslandApiDefaultDuration = ClampInt(s.IslandApiDefaultDuration, 5, 300, defaults.IslandApiDefaultDuration);

        s.FontScale = ClampDouble(s.FontScale, 0.8, 1.4, defaults.FontScale);
        s.CornerRadius = ClampDouble(s.CornerRadius, 16, 40, defaults.CornerRadius);
        s.WaveSensitivity = ClampDouble(s.WaveSensitivity, 0.2, 3.0, defaults.WaveSensitivity);
        s.WaveHeight = ClampDouble(s.WaveHeight, 0.4, 1.6, defaults.WaveHeight);

        s.DoNotDisturbStartHour = ClampInt(s.DoNotDisturbStartHour, 0, 23, defaults.DoNotDisturbStartHour);
        s.DoNotDisturbEndHour = ClampInt(s.DoNotDisturbEndHour, 0, 23, defaults.DoNotDisturbEndHour);
        s.DoNotDisturbStartMinute = ClampMinute(s.DoNotDisturbStartMinute);
        s.DoNotDisturbEndMinute = ClampMinute(s.DoNotDisturbEndMinute);

        s.CalendarAdvanceMinutes = ClampInt(s.CalendarAdvanceMinutes, 0, 120, defaults.CalendarAdvanceMinutes);
        s.RssIntervalMinutes = ClampInt(s.RssIntervalMinutes, 5, 120, defaults.RssIntervalMinutes);
        s.MailPop3Port = ClampInt(s.MailPop3Port, 1, 65535, defaults.MailPop3Port);
        s.MailCheckMinutes = ClampInt(s.MailCheckMinutes, 1, 60, defaults.MailCheckMinutes);

        if (!IsHexColorOrEmpty(s.AccentColor)) s.AccentColor = defaults.AccentColor;
        if (!IsHexColorOrEmpty(s.LyricHighlightColor)) s.LyricHighlightColor = defaults.LyricHighlightColor;
        if (!IsHexColorOrEmpty(s.LyricBaseColor)) s.LyricBaseColor = defaults.LyricBaseColor;
        if (!IsHexColorOrEmpty(s.ThemeTint)) s.ThemeTint = defaults.ThemeTint;
    }

    private static int ClampInt(int value, int min, int max, int fallback)
        => value < min || value > max ? fallback : value;

    private static int ClampMinute(int value)
    {
        if (value < 0 || value > 55) return 0;
        return value - value % 5;
    }

    private static double ClampDouble(double value, double min, double max, double fallback)
        => !double.IsFinite(value) ? fallback : Math.Clamp(value, min, max);

    private static double? ClampCoordinate(double? value)
    {
        if (value is not double v || !double.IsFinite(v)) return null;
        return Math.Clamp(v, -100000, 100000);
    }

    private static bool IsHexColorOrEmpty(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        return value.Length == 7 && value[0] == '#'
               && int.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _);
    }
}
