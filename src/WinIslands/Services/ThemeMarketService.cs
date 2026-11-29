using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinIslands.Services;

/// <summary>One theme published in the official theme marketplace index.</summary>
public sealed class ThemeMarketEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("author")]
    public string Author { get; set; } = "";

    [JsonPropertyName("download_url")]
    public string DownloadUrl { get; set; } = "";

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = "";

    [JsonPropertyName("homepage")]
    public string Homepage { get; set; } = "";

    /// <summary>Optional #RRGGBB preview colour shown in the marketplace card.</summary>
    [JsonPropertyName("accent")]
    public string Accent { get; set; } = "";
}

public sealed class ThemeMarketIndex
{
    [JsonPropertyName("schema")]
    public int Schema { get; set; }

    [JsonPropertyName("themes")]
    public List<ThemeMarketEntry> Themes { get; set; } = new();
}

public enum ThemeMarketStatus
{
    Success,
    InvalidEntry,
    DownloadFailed,
    TooLarge,
    HashMismatch,
    InvalidPack,
}

public sealed record ThemeMarketResult(ThemeMarketStatus Status, ThemePack? Pack = null, string? Error = null)
{
    public bool Success => Status == ThemeMarketStatus.Success && Pack is not null;
}

/// <summary>
/// Fetches the official theme index over HTTPS, downloads a theme pack, verifies its
/// SHA-256 and then runs it through <see cref="ThemePackService.Analyze(string)"/>.
/// Only the narrow appearance schema survives validation; no code or paths are applied.
/// </summary>
public sealed class ThemeMarketService : IDisposable
{
    public const string DefaultIndexUrl = "https://raw.githubusercontent.com/JudeKwong/WinIslands/main/themes/index.json";
    public const int IndexSchemaVersion = 1;
    public const int MaxIndexBytes = 1 * 1024 * 1024;
    public const int MaxPackBytes = 64 * 1024;
    public const int MaxEntries = 200;

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public ThemeMarketService(HttpClient? http = null)
    {
        _ownsHttp = http is null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("WinIslands-ThemeMarket/1.0");
    }

    /// <summary>Parse and validate a theme marketplace index.</summary>
    public static IReadOnlyList<ThemeMarketEntry> ParseIndex(string? json, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "index is empty";
            return Array.Empty<ThemeMarketEntry>();
        }
        if (Encoding.UTF8.GetByteCount(json) > MaxIndexBytes)
        {
            error = "index is too large";
            return Array.Empty<ThemeMarketEntry>();
        }

        ThemeMarketIndex? index;
        try
        {
            index = JsonSerializer.Deserialize<ThemeMarketIndex>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                MaxDepth = 16,
            });
        }
        catch (JsonException ex)
        {
            error = "invalid index JSON: " + ex.Message;
            return Array.Empty<ThemeMarketEntry>();
        }

        if (index is null || index.Schema != IndexSchemaVersion)
        {
            error = $"unsupported index schema (expected {IndexSchemaVersion})";
            return Array.Empty<ThemeMarketEntry>();
        }
        if (index.Themes is null)
        {
            error = "index is missing the themes array";
            return Array.Empty<ThemeMarketEntry>();
        }
        if (index.Themes.Count > MaxEntries)
        {
            error = "index contains too many themes";
            return Array.Empty<ThemeMarketEntry>();
        }

        var result = new List<ThemeMarketEntry>(index.Themes.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in index.Themes)
        {
            if (entry is null)
            {
                error = "invalid entry";
                return Array.Empty<ThemeMarketEntry>();
            }
            if (!TryNormalizeEntry(entry, out var normalized, out var entryError))
            {
                error = entryError ?? "invalid entry";
                return Array.Empty<ThemeMarketEntry>();
            }
            if (!seen.Add(normalized.Id))
            {
                error = $"duplicate theme id: {normalized.Id}";
                return Array.Empty<ThemeMarketEntry>();
            }
            result.Add(normalized);
        }
        return result;
    }

    private static bool TryNormalizeEntry(ThemeMarketEntry entry, out ThemeMarketEntry normalized, out string? error)
    {
        normalized = entry;
        error = null;
        entry.Id = (entry.Id ?? "").Trim();
        entry.Name = (entry.Name ?? "").Trim();
        entry.Version = (entry.Version ?? "").Trim();
        entry.Description = (entry.Description ?? "").Trim();
        entry.Author = (entry.Author ?? "").Trim();
        entry.DownloadUrl = (entry.DownloadUrl ?? "").Trim();
        entry.Sha256 = (entry.Sha256 ?? "").Replace("-", "").Trim().ToLowerInvariant();
        entry.Homepage = (entry.Homepage ?? "").Trim();
        entry.Accent = (entry.Accent ?? "").Trim();

        if (!IsValidId(entry.Id))
        {
            error = "invalid theme id";
            return false;
        }
        if (entry.Name.Length is 0 or > 100)
        {
            error = $"invalid theme name for {entry.Id}";
            return false;
        }
        if (!Version.TryParse(entry.Version, out _))
        {
            error = $"invalid theme version for {entry.Id}";
            return false;
        }
        if (entry.Description.Length > 2000 || entry.Author.Length > 100)
        {
            error = $"theme metadata too long for {entry.Id}";
            return false;
        }
        if (!IsHttpsUrl(entry.DownloadUrl))
        {
            error = $"download URL must be https for {entry.Id}";
            return false;
        }
        if (!IsSha256(entry.Sha256))
        {
            error = $"invalid sha256 for {entry.Id}";
            return false;
        }
        if (entry.Homepage.Length > 0 && !IsHttpsUrl(entry.Homepage))
        {
            error = $"homepage must be https for {entry.Id}";
            return false;
        }
        if (entry.Accent.Length > 0 && !IsHexColor(entry.Accent))
        {
            error = $"invalid accent colour for {entry.Id}";
            return false;
        }
        return true;
    }

    private static bool IsValidId(string id)
        => id.Length is > 0 and <= 80
           && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    private static bool IsHttpsUrl(string value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps
           && !string.IsNullOrWhiteSpace(uri.Host)
           && string.IsNullOrEmpty(uri.UserInfo);

    private static bool IsHexColor(string value)
        => value.Length == 7 && value[0] == '#'
           && value.Skip(1).All(char.IsAsciiHexDigit);

    private static bool IsSha256(string value)
        => value.Length == 64 && value.All(c => char.IsAsciiHexDigit(c));

    /// <summary>Download and validate the index from an https URL.</summary>
    public async Task<(IReadOnlyList<ThemeMarketEntry> Entries, string? Error)> LoadIndexAsync(
        string url, CancellationToken cancellationToken = default)
    {
        if (!IsHttpsUrl(url))
            return (Array.Empty<ThemeMarketEntry>(), "index URL must be https");
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return (Array.Empty<ThemeMarketEntry>(), $"index request failed ({(int)response.StatusCode})");
            if (response.RequestMessage?.RequestUri is { Scheme: not "https" })
                return (Array.Empty<ThemeMarketEntry>(), "index redirect must stay on https");
            if (response.Content.Headers.ContentLength is > MaxIndexBytes)
                return (Array.Empty<ThemeMarketEntry>(), "index is too large");

            var bytes = await ReadLimitedAsync(response, MaxIndexBytes, cancellationToken).ConfigureAwait(false);
            if (bytes is null)
                return (Array.Empty<ThemeMarketEntry>(), "index is too large");
            var entries = ParseIndex(Encoding.UTF8.GetString(bytes), out var error);
            return (entries, error);
        }
        catch (OperationCanceledException)
        {
            return (Array.Empty<ThemeMarketEntry>(), "index request timed out");
        }
        catch (Exception ex)
        {
            return (Array.Empty<ThemeMarketEntry>(), ex.Message);
        }
    }

    /// <summary>Download, hash-check and schema-validate one theme pack.</summary>
    public async Task<ThemeMarketResult> DownloadAsync(
        ThemeMarketEntry entry, CancellationToken cancellationToken = default)
    {
        if (entry is null || !TryNormalizeEntry(entry, out _, out _))
            return new ThemeMarketResult(ThemeMarketStatus.InvalidEntry, null, "invalid marketplace entry");

        byte[] bytes;
        try
        {
            bytes = await DownloadPackAsync(entry.DownloadUrl, cancellationToken).ConfigureAwait(false);
        }
        catch (ThemePackTooLargeException)
        {
            return new ThemeMarketResult(ThemeMarketStatus.TooLarge, null, "theme pack exceeds size limit");
        }
        catch (OperationCanceledException)
        {
            return new ThemeMarketResult(ThemeMarketStatus.DownloadFailed, null, "cancelled");
        }
        catch (Exception ex)
        {
            return new ThemeMarketResult(ThemeMarketStatus.DownloadFailed, null, ex.Message);
        }

        var actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (!string.Equals(actual, entry.Sha256, StringComparison.OrdinalIgnoreCase))
            return new ThemeMarketResult(ThemeMarketStatus.HashMismatch, null, "theme pack SHA-256 mismatch");

        var analysis = ThemePackService.Analyze(Encoding.UTF8.GetString(bytes));
        if (!analysis.Success)
            return new ThemeMarketResult(ThemeMarketStatus.InvalidPack, null,
                analysis.Error ?? analysis.Status.ToString());

        var pack = analysis.Pack!;
        if (string.IsNullOrWhiteSpace(pack.Name)) pack.Name = entry.Name;
        return new ThemeMarketResult(ThemeMarketStatus.Success, pack);
    }

    private async Task<byte[]> DownloadPackAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri is { Scheme: not "https" })
            throw new InvalidOperationException("theme pack redirect must stay on https");
        if (response.Content.Headers.ContentLength is > MaxPackBytes)
            throw new ThemePackTooLargeException();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > MaxPackBytes)
                throw new ThemePackTooLargeException();
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static async Task<byte[]?> ReadLimitedAsync(HttpResponseMessage response, int limit, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > limit) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }

    private sealed class ThemePackTooLargeException : Exception { }
}