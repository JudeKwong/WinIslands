using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using WinIslands.Services;

namespace WinIslands.Tests;

/// <summary>Plugin marketplace: index validation, hash pinning, signature checks, install and preset-preserving updates.</summary>
public sealed class PluginMarketServiceTests : IDisposable
{
    private readonly string? _orig = Environment.GetEnvironmentVariable("WINISLANDS_APPDATA");
    private readonly string _dir;
    private static readonly string EntryName = OperatingSystem.IsMacOS() ? "run.sh" : "run.ps1";
    private static readonly string EntryText = OperatingSystem.IsMacOS() ? "#!/bin/sh\nprintf '%s\\n' '{\"components\":[]}'\n" : "Write-Output '{}'";

    public PluginMarketServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "WinIslandsMacMarket-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("WINISLANDS_APPDATA", _dir);
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("WINISLANDS_APPDATA", _orig);
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void ParseIndex_AcceptsValidIndex()
    {
        var zip = CreatePluginZip("demo.clock", "1.0.0", EntryText);
        var json = BuildIndex("demo.clock", "1.0.0", zip);

        var entries = PluginMarketService.ParseIndex(json, out var error);

        Assert.Null(error);
        var entry = Assert.Single(entries);
        Assert.Equal("demo.clock", entry.Id);
        Assert.Equal("https://example.com/demo.zip", entry.DownloadUrl);
        Assert.Equal(64, entry.Sha256.Length);
    }

    [Theory]
    [InlineData("http://example.com/demo.zip", 64)]
    [InlineData("https://example.com/demo.zip", 63)]
    [InlineData("ftp://example.com/demo.zip", 64)]
    public void ParseIndex_RejectsUnsafeEntries(string url, int hashLength)
    {
        var hash = new string('a', hashLength);
        var json = $$"""
            {
              "schema": 1,
              "plugins": [{
                "id": "demo.clock", "name": "Clock", "version": "1.0.0",
                "download_url": "{{url}}", "sha256": "{{hash}}"
              }]
            }
            """;

        var entries = PluginMarketService.ParseIndex(json, out var error);

        Assert.Empty(entries);
        Assert.NotNull(error);
    }

    [Fact]
    public void ParseIndex_AcceptsEmptyCatalog()
    {
        var entries = PluginMarketService.ParseIndex("""{ "schema": 1, "plugins": [] }""", out var error);

        Assert.Null(error);
        Assert.Empty(entries);
    }

    [Fact]
    public void ParseIndex_RejectsDuplicateIds()
    {
        var hash = new string('a', 64);
        var json = $$"""
            {
              "schema": 1,
              "plugins": [
                { "id": "demo.clock", "name": "A", "version": "1.0.0", "download_url": "https://example.com/a.zip", "sha256": "{{hash}}" },
                { "id": "demo.clock", "name": "B", "version": "1.0.1", "download_url": "https://example.com/b.zip", "sha256": "{{hash}}" }
              ]
            }
            """;

        Assert.Empty(PluginMarketService.ParseIndex(json, out var error));
        Assert.Contains("duplicate", error);
    }

    [Fact]
    public void ParseIndex_RejectsWrongSchema()
    {
        Assert.Empty(PluginMarketService.ParseIndex("""{ "schema": 99, "plugins": [] }""", out var error));
        Assert.Contains("schema", error);
    }

    [Theory]
    [InlineData("1.0.1", "1.0.0", true)]
    [InlineData("2.0", "1.9.9", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("1.0", "1.0.0", false)]
    [InlineData("1.0.0-beta", "1.0.0", false)]
    [InlineData("bad", "1.0.0", false)]
    public void IsNewerVersion_ComparesNumericParts(string candidate, string installed, bool expected)
        => Assert.Equal(expected, PluginMarketService.IsNewerVersion(candidate, installed));

    [Fact]
    public async Task InstallAsync_DownloadsVerifiesAndInstalls()
    {
        var zip = CreatePluginZip("demo.clock", "1.0.0", EntryText);
        var entry = EntryFor(zip, "demo.clock", "1.0.0");
        using var http = new HttpClient(new StubHandler(_ => ZipResponse(zip)));
        using var market = new PluginMarketService(http);
        using var plugins = new PluginService();

        var result = await market.InstallAsync(entry, plugins);

        Assert.True(result.Success, result.Error);
        Assert.True(File.Exists(Path.Combine(AppPaths.PluginsDir, "demo.clock", EntryName)));
        Assert.Contains(plugins.Plugins, p => p.Id == "demo.clock" && p.Version == "1.0.0");
    }

    [Fact]
    public async Task InstallAsync_RejectsHashMismatchWithoutTouchingDisk()
    {
        var zip = CreatePluginZip("demo.clock", "1.0.0", EntryText);
        var entry = EntryFor(zip, "demo.clock", "1.0.0");
        entry.Sha256 = new string('b', 64);
        using var http = new HttpClient(new StubHandler(_ => ZipResponse(zip)));
        using var market = new PluginMarketService(http);
        using var plugins = new PluginService();

        var result = await market.InstallAsync(entry, plugins);

        Assert.Equal(PluginMarketInstallStatus.HashMismatch, result.Status);
        Assert.False(Directory.Exists(Path.Combine(AppPaths.PluginsDir, "demo.clock")));
    }

    [Fact]
    public async Task InstallAsync_RejectsOversizedPackage()
    {
        var entry = EntryFor(new byte[8], "demo.clock", "1.0.0");
        using var http = new HttpClient(new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Array.Empty<byte>()) };
            response.Content.Headers.ContentLength = PluginMarketService.MaxPackageBytes + 1;
            return response;
        }));
        using var market = new PluginMarketService(http);
        using var plugins = new PluginService();

        var result = await market.InstallAsync(entry, plugins);

        Assert.Equal(PluginMarketInstallStatus.TooLarge, result.Status);
    }

    [Fact]
    public async Task InstallAsync_UpdatesPluginAndPreservesUserState()
    {
        var v1 = CreatePluginZip("demo.clock", "1.0.0", EntryText, configJson: "\"enabled\":false,\"config\":{\"token\":\"abc\"},");
        var v2 = CreatePluginZip("demo.clock", "2.0.0", EntryText);
        using var http = new HttpClient(new StubHandler(request =>
            request.RequestUri!.AbsolutePath.EndsWith("2.0.0.zip", StringComparison.Ordinal) ? ZipResponse(v2) : ZipResponse(v1)));
        using var market = new PluginMarketService(http);
        using var plugins = new PluginService();

        Assert.True((await market.InstallAsync(EntryFor(v1, "demo.clock", "1.0.0"), plugins)).Success);
        var updated = await market.InstallAsync(EntryFor(v2, "demo.clock", "2.0.0"), plugins);

        Assert.True(updated.Success, updated.Error);
        var manifest = Assert.Single(plugins.Plugins);
        Assert.Equal("2.0.0", manifest.Version);
        Assert.Equal("abc", manifest.Config["token"]);
        Assert.False(manifest.Enabled);
    }

    [Fact]
    public async Task LoadIndexAsync_RejectsNonHttpsUrl()
    {
        using var market = new PluginMarketService(new HttpClient(new StubHandler(_ => ZipResponse(Array.Empty<byte>()))));
        var (entries, error) = await market.LoadIndexAsync("http://example.com/index.json");
        Assert.Empty(entries);
        Assert.Contains("https", error);
    }

    [Fact]
    public async Task LoadIndexAsync_ReadsValidatedIndex()
    {
        var zip = CreatePluginZip("demo.clock", "1.0.0", EntryText);
        var body = Encoding.UTF8.GetBytes(BuildIndex("demo.clock", "1.0.0", zip));
        using var market = new PluginMarketService(new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(body),
        })));
        var (entries, error) = await market.LoadIndexAsync("https://example.com/index.json");

        Assert.Null(error);
        Assert.Single(entries);
    }

    [Fact]
    public void ParseIndex_ReadsRatingDownloadsAndPublisherSignature()
    {
        var zip = CreatePluginZip("demo.clock", "1.0.0", EntryText);
        var sha = Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant();
        var (publicKey, signature) = SignSha256(sha);
        var json = $$"""
            {
              "schema": 1,
              "plugins": [{
                "id": "demo.clock", "name": "Clock", "version": "1.0.0",
                "download_url": "https://example.com/demo.zip", "sha256": "{{sha}}",
                "rating": 4.6, "downloads": 12345,
                "publisher_public_key": "{{publicKey}}", "signature": "{{signature}}"
              }]
            }
            """;

        var entry = Assert.Single(PluginMarketService.ParseIndex(json, out var error));

        Assert.Null(error);
        Assert.Equal(4.6, entry.Rating);
        Assert.Equal(12345, entry.Downloads);
        Assert.True(entry.HasPublisherSignature);
    }

    [Theory]
    [InlineData("-0.1")]
    [InlineData("5.5")]
    public void ParseIndex_RejectsRatingOutOfRange(string rating)
    {
        var hash = new string('a', 64);
        var json = $$"""
            {
              "schema": 1,
              "plugins": [{
                "id": "demo.clock", "name": "Clock", "version": "1.0.0",
                "download_url": "https://example.com/demo.zip", "sha256": "{{hash}}",
                "rating": {{rating}}
              }]
            }
            """;

        Assert.Empty(PluginMarketService.ParseIndex(json, out var error));
        Assert.Contains("rating", error);
    }

    [Fact]
    public void ParseIndex_RejectsSignatureWithoutPublicKey()
    {
        var hash = new string('a', 64);
        var json = $$"""
            {
              "schema": 1,
              "plugins": [{
                "id": "demo.clock", "name": "Clock", "version": "1.0.0",
                "download_url": "https://example.com/demo.zip", "sha256": "{{hash}}",
                "signature": "AAAA"
              }]
            }
            """;

        Assert.Empty(PluginMarketService.ParseIndex(json, out var error));
        Assert.Contains("signature", error);
    }

    [Fact]
    public void VerifyPublisherSignature_AcceptsValidAndRejectsTamperedPayload()
    {
        var sha = new string('a', 64);
        var (publicKey, signature) = SignSha256(sha);

        Assert.True(PluginMarketService.VerifyPublisherSignature(sha, publicKey, signature));
        Assert.False(PluginMarketService.VerifyPublisherSignature(new string('b', 64), publicKey, signature));
        Assert.False(PluginMarketService.VerifyPublisherSignature(sha, publicKey, "AAAA"));
    }

    [Fact]
    public async Task InstallAsync_RejectsInvalidPublisherSignatureWithoutTouchingDisk()
    {
        var zip = CreatePluginZip("demo.clock", "1.0.0", EntryText);
        var entry = EntryFor(zip, "demo.clock", "1.0.0");
        var (publicKey, signature) = SignSha256(new string('c', 64));
        entry.PublisherPublicKey = publicKey;
        entry.Signature = signature;
        using var http = new HttpClient(new StubHandler(_ => ZipResponse(zip)));
        using var market = new PluginMarketService(http);
        using var plugins = new PluginService();

        var result = await market.InstallAsync(entry, plugins);

        Assert.Equal(PluginMarketInstallStatus.SignatureInvalid, result.Status);
        Assert.False(Directory.Exists(Path.Combine(AppPaths.PluginsDir, "demo.clock")));
    }

    [Fact]
    public async Task InstallAsync_RejectsPathTraversalEntry()
    {
        var manifest = $$"""
            {
              "id": "demo.traversal", "name": "Traversal", "version": "1.0.0",
              "entry": "{{EntryName}}"
            }
            """;
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("plugin.json").Open(), new UTF8Encoding(false)))
                writer.Write(manifest);
            using (var writer = new StreamWriter(archive.CreateEntry("../../escape.txt").Open(), new UTF8Encoding(false)))
                writer.Write("escape");
            using (var writer = new StreamWriter(archive.CreateEntry(EntryName).Open(), new UTF8Encoding(false)))
                writer.Write(EntryText);
        }
        var zip = ms.ToArray();
        using var http = new HttpClient(new StubHandler(_ => ZipResponse(zip)));
        using var market = new PluginMarketService(http);
        using var plugins = new PluginService();

        var result = await market.InstallAsync(EntryFor(zip, "demo.traversal", "1.0.0"), plugins);

        Assert.Equal(PluginMarketInstallStatus.InstallFailed, result.Status);
        Assert.False(Directory.Exists(Path.Combine(AppPaths.PluginsDir, "demo.traversal")));
    }

    private static PluginMarketEntry EntryFor(byte[] zip, string id, string version) => new()
    {
        Id = id,
        Name = "Demo Clock",
        Version = version,
        Description = "demo",
        Author = "tests",
        DownloadUrl = $"https://example.com/{version}.zip",
        Sha256 = Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant(),
    };

    private static string BuildIndex(string id, string version, byte[] zip)
        => $$"""
            {
              "schema": 1,
              "plugins": [{
                "id": "{{id}}", "name": "Demo Clock", "version": "{{version}}",
                "description": "demo", "author": "tests",
                "download_url": "https://example.com/demo.zip",
                "sha256": "{{Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant()}}"
              }]
            }
            """;

    private static (string PublicKey, string Signature) SignSha256(string sha256Hex)
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signature = ecdsa.SignData(
            Encoding.ASCII.GetBytes(sha256Hex),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return (Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo()), Convert.ToBase64String(signature));
    }

    private static byte[] CreatePluginZip(string id, string version, string entryText, string configJson = "")
    {
        var entryBytes = Encoding.UTF8.GetBytes(entryText);
        var entryHash = Convert.ToHexString(SHA256.HashData(entryBytes)).ToLowerInvariant();
        var manifest = $$"""
            {
              "id": "{{id}}",
              "name": "Demo Clock",
              "version": "{{version}}",
              {{configJson}}
              "entry": "{{EntryName}}",
              "sha256": "{{entryHash}}"
            }
            """;
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("plugin.json").Open(), new UTF8Encoding(false)))
                writer.Write(manifest);
            using (var stream = archive.CreateEntry(EntryName).Open())
                stream.Write(entryBytes);
        }
        return ms.ToArray();
    }

    private static HttpResponseMessage ZipResponse(byte[] zip)
        => new(HttpStatusCode.OK) { Content = new ByteArrayContent(zip) };

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_handler(request));
    }
}
