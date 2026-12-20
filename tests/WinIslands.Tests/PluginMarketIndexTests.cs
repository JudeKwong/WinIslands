using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using WinIslands.Services;
using Xunit;

namespace WinIslands.Tests;

/// <summary>
/// 官方插件市场索引的守护测试：索引文件、插件包和哈希必须始终对得上。
/// 索引放在本仓库（plugins/index.json），包放在 plugins/packages/，
/// 客户端按 raw.githubusercontent.com 上的同一份文件下载——三处不一致，
/// 用户就会在插件市场里看到装不上的条目。
/// </summary>
public class PluginMarketIndexTests
{
    private const string RawPrefix =
        "https://raw.githubusercontent.com/JudeKwong/WinIslands/main/plugins/packages/";

    [Fact]
    public void OfficialIndex_ParsesWithoutError()
    {
        var entries = PluginMarketService.ParseIndex(ReadIndex(), out var error);

        Assert.Null(error);
        Assert.True(entries.Count >= 5, $"索引里只有 {entries.Count} 个插件");
        Assert.Equal(entries.Count, entries.Select(e => e.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(entries, e =>
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Name));
            Assert.False(string.IsNullOrWhiteSpace(e.Version));
            Assert.False(string.IsNullOrWhiteSpace(e.Description));
            Assert.Matches("^[0-9a-f]{64}$", e.Sha256);
            Assert.StartsWith(RawPrefix, e.DownloadUrl);
        });
    }

    [Fact]
    public void EveryIndexedPackage_ExistsAndMatchesItsHash()
    {
        var root = RepoRoot();
        var entries = PluginMarketService.ParseIndex(ReadIndex(), out var error);
        Assert.Null(error);

        foreach (var entry in entries)
        {
            var fileName = Path.GetFileName(new Uri(entry.DownloadUrl).AbsolutePath);
            var packagePath = Path.Combine(root.FullName, "plugins", "packages", fileName);
            Assert.True(File.Exists(packagePath), $"索引引用了不存在的包：{fileName}");

            var actual = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(packagePath))).ToLowerInvariant();
            Assert.Equal(entry.Sha256, actual);

            using var zip = ZipFile.OpenRead(packagePath);
            var manifest = zip.GetEntry("plugin.json");
            Assert.NotNull(manifest);
            using var reader = new StreamReader(manifest!.Open());
            using var document = JsonDocument.Parse(reader.ReadToEnd());
            Assert.Equal(entry.Id, document.RootElement.GetProperty("id").GetString());
            Assert.Equal(entry.Version, document.RootElement.GetProperty("version").GetString());
        }
    }

    [Fact]
    public void EveryPackageFolder_HasAnIndexEntry()
    {
        var root = RepoRoot();
        var entries = PluginMarketService.ParseIndex(ReadIndex(), out _);
        var indexed = entries
            .Select(e => Path.GetFileName(new Uri(e.DownloadUrl).AbsolutePath) ?? string.Empty)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var packages = Directory.GetFiles(Path.Combine(root.FullName, "plugins", "packages"), "*.zip")
            .Select(f => Path.GetFileName(f) ?? string.Empty);

        foreach (var package in packages)
            Assert.Contains(package, indexed);
    }

    private static string ReadIndex() =>
        File.ReadAllText(Path.Combine(RepoRoot().FullName, "plugins", "index.json"));

    /// <summary>测试程序在 bin/ 下运行：向上找到仓库根（WinIslands.slnx 所在目录）。</summary>
    private static DirectoryInfo RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WinIslands.slnx"))) return dir;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("找不到仓库根目录（WinIslands.slnx）");
    }
}