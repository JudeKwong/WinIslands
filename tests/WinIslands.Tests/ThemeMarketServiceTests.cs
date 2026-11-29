using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WinIslands.Services;
using Xunit;

namespace WinIslands.Tests;

/// <summary>Theme marketplace: index hardening, HTTPS pinning, SHA-256 and pack validation.</summary>
public sealed class ThemeMarketServiceTests
{
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public void ParseIndex_AcceptsValidIndex()
    {
        var entries = ThemeMarketService.ParseIndex("""
            {
              "schema": 1,
              "themes": [{
                "id": "ocean-deep", "name": "Ocean Deep", "version": "1.0.0",
                "description": "demo", "author": "WinIslands",
                "download_url": "https://example.com/ocean.json",
                "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                "accent": "#0A84FF"
              }]
            }
            """, out var error);

        Assert.Null(error);
        var entry = Assert.Single(entries);
        Assert.Equal("ocean-deep", entry.Id);
        Assert.Equal("#0A84FF", entry.Accent);
    }

    [Fact]
    public void ParseIndex_AcceptsEmptyCatalog()
    {
        var entries = ThemeMarketService.ParseIndex("""{ "schema": 1, "themes": [] }""", out var error);
        Assert.Null(error);
        Assert.Empty(entries);
    }

    [Theory]
    [InlineData("http://example.com/ocean.json", Hash)]
    [InlineData("https://example.com/ocean.json", "abc")]
    [InlineData("ftp://example.com/ocean.json", Hash)]
    public void ParseIndex_RejectsUnsafeEntries(string url, string sha)
    {
        var json = $$"""
            {
              "schema": 1,
              "themes": [{
                "id": "ocean-deep", "name": "Ocean Deep", "version": "1.0.0",
                "download_url": "{{url}}", "sha256": "{{sha}}"
              }]
            }
            """;

        var entries = ThemeMarketService.ParseIndex(json, out var error);
        Assert.Empty(entries);
        Assert.NotNull(error);
    }

    [Fact]
    public void ParseIndex_RejectsDuplicateIds()
    {
        var json = $$"""
            {
              "schema": 1,
              "themes": [
                { "id": "dup", "name": "A", "version": "1.0.0", "download_url": "https://example.com/a.json", "sha256": "{{Hash}}" },
                { "id": "DUP", "name": "B", "version": "1.0.0", "download_url": "https://example.com/b.json", "sha256": "{{Hash}}" }
              ]
            }
            """;

        var entries = ThemeMarketService.ParseIndex(json, out var error);
        Assert.Empty(entries);
        Assert.Contains("duplicate", error);
    }

    [Fact]
    public void ParseIndex_RejectsInvalidAccent()
    {
        var json = $$"""
            {
              "schema": 1,
              "themes": [{
                "id": "ocean-deep", "name": "Ocean Deep", "version": "1.0.0",
                "download_url": "https://example.com/ocean.json", "sha256": "{{Hash}}",
                "accent": "blue"
              }]
            }
            """;

        var entries = ThemeMarketService.ParseIndex(json, out var error);
        Assert.Empty(entries);
        Assert.NotNull(error);
    }

    [Fact]
    public async Task DownloadAsync_AppliesValidatedPack()
    {
        var pack = PackJson("Ocean Deep");
        var entry = EntryFor(pack);
        using var http = new HttpClient(new StubHandler(_ => BytesResponse(Encoding.UTF8.GetBytes(pack))));
        using var market = new ThemeMarketService(http);

        var result = await market.DownloadAsync(entry);

        Assert.True(result.Success, result.Error);
        Assert.Equal("Ocean Deep", result.Pack!.Name);
        Assert.Equal("Ocean", result.Pack.Theme!.Preset);
    }

    [Fact]
    public async Task DownloadAsync_RejectsHashMismatch()
    {
        var pack = PackJson("Ocean Deep");
        var entry = EntryFor(pack);
        entry.Sha256 = new string('b', 64);
        using var http = new HttpClient(new StubHandler(_ => BytesResponse(Encoding.UTF8.GetBytes(pack))));
        using var market = new ThemeMarketService(http);

        var result = await market.DownloadAsync(entry);

        Assert.Equal(ThemeMarketStatus.HashMismatch, result.Status);
    }

    [Fact]
    public async Task DownloadAsync_RejectsOversizedPack()
    {
        var entry = EntryFor("");
        using var http = new HttpClient(new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Array.Empty<byte>()),
            };
            response.Content.Headers.ContentLength = ThemeMarketService.MaxPackBytes + 1;
            return response;
        }));
        using var market = new ThemeMarketService(http);

        var result = await market.DownloadAsync(entry);

        Assert.Equal(ThemeMarketStatus.TooLarge, result.Status);
    }

    [Fact]
    public async Task DownloadAsync_RejectsUnknownPackFields()
    {
        var pack = """
            { "SchemaVersion": 1, "Name": "Evil", "Script": "calc.exe" }
            """;
        var entry = EntryFor(pack);
        using var http = new HttpClient(new StubHandler(_ => BytesResponse(Encoding.UTF8.GetBytes(pack))));
        using var market = new ThemeMarketService(http);

        var result = await market.DownloadAsync(entry);

        Assert.Equal(ThemeMarketStatus.InvalidPack, result.Status);
    }

    [Fact]
    public async Task LoadIndexAsync_RejectsNonHttps()
    {
        using var market = new ThemeMarketService(new HttpClient(new StubHandler(_ => BytesResponse("{}"))));
        var (entries, error) = await market.LoadIndexAsync("http://example.com/index.json");
        Assert.Empty(entries);
        Assert.Contains("https", error);
    }

    [Fact]
    public void ShippedIndex_MatchesThemeFiles()
    {
        var root = FindRepositoryRoot();
        Assert.NotNull(root);
        var indexText = File.ReadAllText(Path.Combine(root!, "themes", "index.json"));
        var entries = ThemeMarketService.ParseIndex(indexText, out var error);
        Assert.Null(error);
        Assert.NotEmpty(entries);

        foreach (var entry in entries)
        {
            var fileName = new Uri(entry.DownloadUrl).Segments[^1];
            var path = Path.Combine(root!, "themes", fileName);
            Assert.True(File.Exists(path), "missing shipped theme file: " + fileName);
            var json = File.ReadAllText(path);
            var actual = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
            Assert.Equal(entry.Sha256, actual);
            Assert.True(ThemePackService.Analyze(json).Success, "invalid shipped theme: " + fileName);
        }
    }

    private static string PackJson(string name) => $$"""
        {
          "SchemaVersion": 1,
          "Name": "{{name}}",
          "Theme": { "Preset": "Ocean", "Tint": "", "Accent": "#0A84FF" },
          "Typography": { "FontFamily": "Segoe UI Variable Text", "FontScale": 1.0 },
          "Shape": { "CornerRadius": 28 },
          "Layout": { "CompactWidth": 360, "CompactHeight": 62, "ExpandedWidth": 420, "MaxExpandedHeight": 520 }
        }
        """;

    private static ThemeMarketEntry EntryFor(string pack) => new()
    {
        Id = "ocean-deep",
        Name = "Ocean Deep",
        Version = "1.0.0",
        Description = "demo",
        Author = "WinIslands",
        DownloadUrl = "https://example.com/ocean-deep.json",
        Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pack))).ToLowerInvariant(),
    };

    private static string? FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "themes", "index.json")))
                return dir.FullName;
        }
        return null;
    }

    private static HttpResponseMessage BytesResponse(string text)
        => BytesResponse(Encoding.UTF8.GetBytes(text));

    private static HttpResponseMessage BytesResponse(byte[] bytes)
        => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_handler(request));
    }
}
