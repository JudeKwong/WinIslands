using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinIslands.Services;

/// <summary>One plugin published in the official marketplace index.</summary>
public sealed class PluginMarketEntry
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

    /// <summary>Average user rating in the range 0..5, or null when not rated yet.</summary>
    [JsonPropertyName("rating")]
    public double? Rating { get; set; }

    /// <summary>Total download count reported by the index, or null when unknown.</summary>
    [JsonPropertyName("downloads")]
    public long? Downloads { get; set; }

    /// <summary>
    /// Optional publisher identity: base64 SubjectPublicKeyInfo (ECDSA P-256).
    /// When present, <see cref="Signature"/> must also be present and match the package hash.
    /// </summary>
    [JsonPropertyName("publisher_public_key")]
    public string PublisherPublicKey { get; set; } = "";

    /// <summary>Base64 detached ECDSA P-256 signature (IEEE P1363) over the lowercase SHA-256 hex string.</summary>
    [JsonPropertyName("signature")]
    public string Signature { get; set; } = "";

    public bool HasPublisherSignature =>
        !string.IsNullOrWhiteSpace(PublisherPublicKey) && !string.IsNullOrWhiteSpace(Signature);
}

public sealed class PluginMarketIndex
{
    [JsonPropertyName("schema")]
    public int Schema { get; set; }

    [JsonPropertyName("plugins")]
    public List<PluginMarketEntry> Plugins { get; set; } = new();
}

public enum PluginMarketInstallStatus
{
    Success,
    InvalidEntry,
    DownloadFailed,
    TooLarge,
    HashMismatch,
    InstallFailed,
    SignatureInvalid,
}

public sealed record PluginMarketInstallResult(PluginMarketInstallStatus Status, string? Error = null)
{
    public bool Success => Status == PluginMarketInstallStatus.Success;
}

/// <summary>
/// Fetches and validates the official plugin index, checks package SHA-256, and installs
/// packages through <see cref="PluginService.ImportPlugin(string, bool)"/>.
/// The service never executes plugin code; installation only copies a verified zip.
/// </summary>
public sealed class PluginMarketService : IDisposable
{
    public const string DefaultIndexUrl = "https://raw.githubusercontent.com/JudeKwong/WinIslands/main/plugins/index.json";
    public const int IndexSchemaVersion = 1;
    public const int MaxIndexBytes = 1 * 1024 * 1024;
    public const int MaxPackageBytes = 20 * 1024 * 1024;
    public const int MaxEntries = 200;

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public PluginMarketService(HttpClient? http = null)
    {
        _ownsHttp = http is null;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("WinIslands-PluginMarket/1.0");
    }

    /// <summary>Parse and validate a marketplace index. Returns an empty list plus error on failure.</summary>
    public static IReadOnlyList<PluginMarketEntry> ParseIndex(string? json, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "index is empty";
            return Array.Empty<PluginMarketEntry>();
        }
        if (Encoding.UTF8.GetByteCount(json) > MaxIndexBytes)
        {
            error = "index is too large";
            return Array.Empty<PluginMarketEntry>();
        }

        PluginMarketIndex? index;
        try
        {
            index = JsonSerializer.Deserialize<PluginMarketIndex>(json, new JsonSerializerOptions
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
            return Array.Empty<PluginMarketEntry>();
        }

        if (index is null || index.Schema != IndexSchemaVersion)
        {
            error = $"unsupported index schema (expected {IndexSchemaVersion})";
            return Array.Empty<PluginMarketEntry>();
        }
        if (index.Plugins is null)
        {
            error = "index is missing the plugins array";
            return Array.Empty<PluginMarketEntry>();
        }
        if (index.Plugins.Count > MaxEntries)
        {
            error = "index contains too many plugins";
            return Array.Empty<PluginMarketEntry>();
        }

        var result = new List<PluginMarketEntry>(index.Plugins.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in index.Plugins)
        {
            if (entry is null)
            {
                error = "invalid entry";
                return Array.Empty<PluginMarketEntry>();
            }
            if (!TryNormalizeEntry(entry, out var normalized, out var entryError))
            {
                error = entryError ?? "invalid entry";
                return Array.Empty<PluginMarketEntry>();
            }
            if (!seen.Add(normalized.Id))
            {
                error = $"duplicate plugin id: {normalized.Id}";
                return Array.Empty<PluginMarketEntry>();
            }
            result.Add(normalized);
        }
        return result;
    }

    private static bool TryNormalizeEntry(PluginMarketEntry entry, out PluginMarketEntry normalized, out string? error)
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
        entry.PublisherPublicKey = (entry.PublisherPublicKey ?? "").Trim();
        entry.Signature = (entry.Signature ?? "").Trim();
        if (entry.Rating is { } rating && (double.IsNaN(rating) || rating < 0 || rating > 5))
        {
            error = $"rating out of range for {entry.Id}";
            return false;
        }
        if (entry.Downloads is < 0)
        {
            error = $"downloads out of range for {entry.Id}";
            return false;
        }
        if (entry.PublisherPublicKey.Length == 0 ^ entry.Signature.Length == 0)
        {
            error = $"publisher signature requires both key and signature for {entry.Id}";
            return false;
        }
        if (entry.PublisherPublicKey.Length > 2048 || entry.Signature.Length > 512)
        {
            error = $"publisher signature metadata too long for {entry.Id}";
            return false;
        }
        if (entry.PublisherPublicKey.Length > 0 && !IsBase64(entry.PublisherPublicKey, maxBytes: 1024))
        {
            error = $"publisher public key is not valid base64 for {entry.Id}";
            return false;
        }
        if (entry.Signature.Length > 0 && !IsBase64(entry.Signature, maxBytes: 256))
        {
            error = $"publisher signature is not valid base64 for {entry.Id}";
            return false;
        }

        if (!IsValidPluginId(entry.Id))
        {
            error = "invalid plugin id";
            return false;
        }
        if (entry.Name.Length is 0 or > 100)
        {
            error = $"invalid plugin name for {entry.Id}";
            return false;
        }
        if (!TryParseVersion(entry.Version, out _))
        {
            error = $"invalid plugin version for {entry.Id}";
            return false;
        }
        if (entry.Description.Length > 2000 || entry.Author.Length > 100)
        {
            error = $"plugin metadata too long for {entry.Id}";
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
        return true;
    }

    private static bool IsValidPluginId(string id)
        => id.Length is > 0 and <= 80
           && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    private static bool IsHttpsUrl(string value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps
           && !string.IsNullOrWhiteSpace(uri.Host)
           && string.IsNullOrEmpty(uri.UserInfo);

    private static bool IsSha256(string value)
        => value.Length == 64 && value.All(c => char.IsAsciiHexDigit(c));

    private static bool IsBase64(string value, int maxBytes)
    {
        try
        {
            var bytes = Convert.FromBase64String(value);
            return bytes.Length > 0 && bytes.Length <= maxBytes;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Verifies an optional publisher signature. The signed payload is the lowercase
    /// SHA-256 hex string of the package, so verification never re-reads the zip.
    /// </summary>
    public static bool VerifyPublisherSignature(string sha256Hex, string publicKeyBase64, string signatureBase64)
    {
        sha256Hex ??= string.Empty;
        if (!IsSha256(sha256Hex) || string.IsNullOrWhiteSpace(publicKeyBase64) || string.IsNullOrWhiteSpace(signatureBase64))
            return false;
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            return ecdsa.VerifyData(
                Encoding.ASCII.GetBytes(sha256Hex.ToLowerInvariant()),
                Convert.FromBase64String(signatureBase64),
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Download and validate the index from an https URL.</summary>
    public async Task<(IReadOnlyList<PluginMarketEntry> Entries, string? Error)> LoadIndexAsync(
        string url, CancellationToken cancellationToken = default)
    {
        if (!IsHttpsUrl(url))
            return (Array.Empty<PluginMarketEntry>(), "index URL must be https");
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return (Array.Empty<PluginMarketEntry>(), $"index request failed ({(int)response.StatusCode})");
            if (response.RequestMessage?.RequestUri is { Scheme: not "https" })
                return (Array.Empty<PluginMarketEntry>(), "index redirect must stay on https");
            if (response.Content.Headers.ContentLength is > MaxIndexBytes)
                return (Array.Empty<PluginMarketEntry>(), "index is too large");

            var bytes = await ReadLimitedAsync(response, MaxIndexBytes, cancellationToken).ConfigureAwait(false);
            if (bytes is null)
                return (Array.Empty<PluginMarketEntry>(), "index is too large");
            var entries = ParseIndex(Encoding.UTF8.GetString(bytes), out var error);
            return (entries, error);
        }
        catch (OperationCanceledException)
        {
            return (Array.Empty<PluginMarketEntry>(), "index request timed out");
        }
        catch (Exception ex)
        {
            return (Array.Empty<PluginMarketEntry>(), ex.Message);
        }
    }

    /// <summary>Install or update one marketplace entry after downloading and checking its package hash.</summary>
    public async Task<PluginMarketInstallResult> InstallAsync(
        PluginMarketEntry entry, PluginService plugins, CancellationToken cancellationToken = default)
    {
        if (entry is null || !TryNormalizeEntry(entry, out _, out _))
            return new PluginMarketInstallResult(PluginMarketInstallStatus.InvalidEntry, "invalid marketplace entry");
        if (plugins is null)
            return new PluginMarketInstallResult(PluginMarketInstallStatus.InstallFailed, "plugin service unavailable");

        string? tempPath = null;
        try
        {
            byte[] package;
            try
            {
                package = await DownloadPackageAsync(entry.DownloadUrl, cancellationToken).ConfigureAwait(false);
            }
            catch (PluginPackageTooLargeException)
            {
                return new PluginMarketInstallResult(PluginMarketInstallStatus.TooLarge, "package exceeds size limit");
            }
            catch (Exception ex)
            {
                return new PluginMarketInstallResult(PluginMarketInstallStatus.DownloadFailed, ex.Message);
            }

            var actual = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant();
            if (!string.Equals(actual, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                return new PluginMarketInstallResult(PluginMarketInstallStatus.HashMismatch, "package SHA-256 mismatch");

            if (entry.HasPublisherSignature
                && !VerifyPublisherSignature(entry.Sha256, entry.PublisherPublicKey, entry.Signature))
            {
                return new PluginMarketInstallResult(
                    PluginMarketInstallStatus.SignatureInvalid, "publisher signature verification failed");
            }

            var cacheRoot = Path.Combine(AppPaths.AppDataDir, "market-cache");
            Directory.CreateDirectory(cacheRoot);
            tempPath = Path.Combine(cacheRoot, entry.Id + "-" + Guid.NewGuid().ToString("N") + ".zip");
            await File.WriteAllBytesAsync(tempPath, package, cancellationToken).ConfigureAwait(false);

            var installed = plugins.ImportPlugin(tempPath, replaceExisting: true, out var importError);
            return installed
                ? new PluginMarketInstallResult(PluginMarketInstallStatus.Success)
                : new PluginMarketInstallResult(PluginMarketInstallStatus.InstallFailed, importError ?? "plugin import was rejected");
        }
        catch (OperationCanceledException)
        {
            return new PluginMarketInstallResult(PluginMarketInstallStatus.DownloadFailed, "cancelled");
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Plugin market install failed [{entry.Id}]: {ex.Message}");
            return new PluginMarketInstallResult(PluginMarketInstallStatus.InstallFailed, ex.Message);
        }
        finally
        {
            if (tempPath is not null)
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
        }
    }

    private async Task<byte[]> DownloadPackageAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri is { Scheme: not "https" })
            throw new InvalidOperationException("package redirect must stay on https");
        if (response.Content.Headers.ContentLength is > MaxPackageBytes)
            throw new PluginPackageTooLargeException();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > MaxPackageBytes)
                throw new PluginPackageTooLargeException();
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

    /// <summary>Returns true when candidateVersion is strictly newer than installedVersion.</summary>
    public static bool IsNewerVersion(string candidateVersion, string installedVersion)
    {
        if (!TryParseVersion(candidateVersion, out var candidate) || !TryParseVersion(installedVersion, out var installed))
            return false;
        return candidate > installed;
    }

    private static bool TryParseVersion(string? value, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(value)) return false;
        var text = value.Trim();
        var cut = text.IndexOfAny(new[] { '-', '+' });
        if (cut > 0) text = text[..cut];
        var parts = text.Split('.');
        if (parts.Length is < 1 or > 4) return false;
        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 0)
                return false;
            numbers[i] = number;
        }
        version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }

    private sealed class PluginPackageTooLargeException : Exception
    {
    }
}