using System.IO.Compression;
using WinIslands.Services;
using Xunit;

namespace WinIslands.Tests;

/// <summary>诊断包：内容齐全、敏感字段必须脱敏、只读取应用自己的目录。</summary>
public sealed class DiagnosticsBundleTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "winislands-diag-tests", Guid.NewGuid().ToString("N"));

    public DiagnosticsBundleTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void RedactSettings_RemovesSecretsButKeepsOrdinaryValues()
    {
        var json = """
        {
          "Version": 8,
          "Language": "zh-CN",
          "CiderToken": "super-secret-token",
          "MailPassword": "hunter2",
          "IslandApiToken": "abc123",
          "Nested": { "apiKey": "xyz", "Keep": "ok" }
        }
        """;

        var redacted = DiagnosticsBundleService.RedactSettingsJson(json);

        Assert.DoesNotContain("super-secret-token", redacted);
        Assert.DoesNotContain("hunter2", redacted);
        Assert.DoesNotContain("abc123", redacted);
        Assert.DoesNotContain("\"xyz\"", redacted);
        Assert.Contains("\"zh-CN\"", redacted);
        Assert.Contains("\"ok\"", redacted);
        Assert.Contains("***", redacted);
    }

    [Fact]
    public void RedactSettings_InvalidJson_ReturnsEmptyObject()
    {
        var redacted = DiagnosticsBundleService.RedactSettingsJson("{ not json ");
        Assert.Equal("{ }", redacted);
    }

    [Fact]
    public void CreateBundle_ContainsExpectedEntries()
    {
        Directory.CreateDirectory(Path.Combine(_root, "logs"));
        File.WriteAllText(Path.Combine(_root, "logs", "app.log"), "hello log");
        Directory.CreateDirectory(Path.Combine(_root, "crashdumps"));
        File.WriteAllBytes(Path.Combine(_root, "crashdumps", "dump-00.dmp"), new byte[] { 1, 2, 3 });
        File.WriteAllText(Path.Combine(_root, "settings.json"),
            """{ "Version": 8, "CiderToken": "leak-me", "Language": "en-US" }""");

        var zip = Path.Combine(_root, "out", "bundle.zip");
        var created = DiagnosticsBundleService.CreateBundle(zip, _root, "extra report");

        Assert.True(File.Exists(created));
        using var archive = ZipFile.OpenRead(created);
        var names = archive.Entries.Select(e => e.FullName).ToList();

        Assert.Contains("system-info.txt", names);
        Assert.Contains("README.txt", names);
        Assert.Contains("settings.redacted.json", names);
        Assert.Contains("logs/app.log", names);
        Assert.Contains("crashdumps/dump-00.dmp", names);
        Assert.Contains("diagnostics.txt", names);

        var entry = archive.GetEntry("settings.redacted.json")!;
        using var reader = new StreamReader(entry.Open());
        var text = reader.ReadToEnd();
        Assert.DoesNotContain("leak-me", text);

        // 临时暂存目录必须清理干净
        var staging = Path.Combine(Path.GetTempPath(), "winislands-diagnostics");
        if (Directory.Exists(staging))
            Assert.Empty(Directory.GetDirectories(staging));
    }

    [Fact]
    public void CreateBundle_HandlesMissingDirectories()
    {
        var zip = Path.Combine(_root, "out2", "bundle.zip");
        var created = DiagnosticsBundleService.CreateBundle(zip, Path.Combine(_root, "does-not-exist"));
        Assert.True(File.Exists(created));
        using var archive = ZipFile.OpenRead(created);
        Assert.Contains("system-info.txt", archive.Entries.Select(e => e.FullName));
    }
}
