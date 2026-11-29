using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using WinIslands.Services;

namespace WinIslands.Core.Tests;

public class UpdateAssetSelectorTests
{
    private const string Json = """
    {
      "tag_name": "3.1.9",
      "assets": [
        { "name": "WinIslands-3.1.9-for-MacOS-Apple-Silicon.dmg", "browser_download_url": "https://x/as.dmg", "size": 100, "digest": "sha256:AAAA" },
        { "name": "WinIslands-3.1.9-for-MacOS-Intel.dmg", "browser_download_url": "https://x/intel.dmg", "size": 90, "digest": "sha256:BBBB" },
        { "name": "WinIslands-3.1.9-win-x64.exe", "browser_download_url": "https://x/win.exe", "size": 80 },
        { "name": "WinIslands-3.1.9-for-MacOS-Apple-Silicon.dmg.sha256", "browser_download_url": "https://x/as.sha256", "size": 10 }
      ]
    }
    """;

    private static JsonElement Root()
    {
        using var doc = JsonDocument.Parse(Json);
        return doc.RootElement.Clone();
    }

    [Fact]
    public void ParseGitHubAssets_ReadsNamesUrlsSizesAndDigest()
    {
        var assets = UpdateAssetSelector.ParseGitHubAssets(Root());
        Assert.Equal(4, assets.Count);
        var dmg = assets[0];
        Assert.Equal("WinIslands-3.1.9-for-MacOS-Apple-Silicon.dmg", dmg.Name);
        Assert.Equal("https://x/as.dmg", dmg.DownloadUrl);
        Assert.Equal(100, dmg.SizeBytes);
        Assert.Equal("AAAA", dmg.Sha256Hex);
        Assert.True(dmg.HasChecksum);
        Assert.False(assets[2].HasChecksum);
    }

    [Fact]
    public void ParseGitHubAssets_NonObjectOrMissingAssetsIsEmpty()
    {
        using var doc = JsonDocument.Parse("[1,2,3]");
        Assert.Empty(UpdateAssetSelector.ParseGitHubAssets(doc.RootElement));
        using var doc2 = JsonDocument.Parse("{}");
        Assert.Empty(UpdateAssetSelector.ParseGitHubAssets(doc2.RootElement));
    }

    [Theory]
    [InlineData(true, "WinIslands-3.1.9-for-MacOS-Apple-Silicon.dmg")]
    [InlineData(false, "WinIslands-3.1.9-for-MacOS-Intel.dmg")]
    public void SelectMacDmg_PicksMatchingArchitecture(bool appleSilicon, string expected)
    {
        var assets = UpdateAssetSelector.ParseGitHubAssets(Root());
        Assert.Equal(expected, UpdateAssetSelector.SelectMacDmg(assets, appleSilicon)?.Name);
    }

    [Fact]
    public void SelectMacDmg_IgnoresNonDmgAssets()
    {
        var assets = new[] { new ReleaseAssetInfo("WinIslands-3.1.9-win-x64.exe", "https://x/a.exe", 1, "") };
        Assert.Null(UpdateAssetSelector.SelectMacDmg(assets, true));
    }

    [Fact]
    public void SelectMacDmg_FallsBackToGenericDmg()
    {
        var assets = new[] { new ReleaseAssetInfo("WinIslands-3.1.9-for-MacOS.dmg", "https://x/a.dmg", 1, "") };
        Assert.NotNull(UpdateAssetSelector.SelectMacDmg(assets, true));
        Assert.NotNull(UpdateAssetSelector.SelectMacDmg(assets, false));
    }

    [Fact]
    public void SelectMacDmg_DoesNotGiveIntelMacAnArmPackage()
    {
        var assets = new[] { new ReleaseAssetInfo("WinIslands-3.1.9-for-MacOS-Apple-Silicon.dmg", "https://x/a.dmg", 1, "") };
        Assert.Null(UpdateAssetSelector.SelectMacDmg(assets, false));
    }

    [Fact]
    public void FindChecksumAsset_MatchesExactDmgName()
    {
        var assets = UpdateAssetSelector.ParseGitHubAssets(Root());
        var found = UpdateAssetSelector.FindChecksumAsset(assets, "WinIslands-3.1.9-for-MacOS-Apple-Silicon.dmg");
        Assert.NotNull(found);
        Assert.EndsWith(".sha256", found!.Name);
    }

    [Fact]
    public void ParseChecksumFile_ExtractsHashForMatchingFile()
    {
        var hash = new string('a', 64);
        var text = $"{hash}  WinIslands-3.1.9-for-MacOS-Intel.dmg\n";
        Assert.Equal(hash, UpdateAssetSelector.ParseChecksumFile(text, "WinIslands-3.1.9-for-MacOS-Intel.dmg"));
    }

    [Fact]
    public void ParseChecksumFile_RejectsHashForOtherFile()
    {
        var hash = new string('b', 64);
        var text = $"{hash}  Other.dmg\n";
        Assert.Equal("", UpdateAssetSelector.ParseChecksumFile(text, "WinIslands-3.1.9-for-MacOS-Intel.dmg"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void ParseChecksumFile_RejectsInvalidContent(string? text)
        => Assert.Equal("", UpdateAssetSelector.ParseChecksumFile(text, "a.dmg"));
}

public class UpdateVerifierTests
{
    [Theory]
    [InlineData("abc", "ABC", true)]
    [InlineData(" abc ", "abc", true)]
    [InlineData("abc", "abd", false)]
    [InlineData("", "abc", false)]
    [InlineData("abc", null, false)]
    [InlineData(null, "abc", false)]
    public void ChecksumMatches_IsCaseInsensitiveAndRejectsEmpty(string? expected, string? actual, bool ok)
        => Assert.Equal(ok, UpdateVerifier.ChecksumMatches(expected, actual));

    [Fact]
    public async Task ComputeSha256Async_MatchesKnownVector()
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("abc"));
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            await UpdateVerifier.ComputeSha256Async(stream));
    }

    [Fact]
    public async Task ComputeFileSha256Async_MatchesStreamResult()
    {
        var path = Path.Combine(Path.GetTempPath(), "winislands-sha-" + Guid.NewGuid().ToString("N") + ".bin");
        try
        {
            await File.WriteAllBytesAsync(path, Encoding.UTF8.GetBytes("abc"));
            var fileHash = await UpdateVerifier.ComputeFileSha256Async(path);
            await using var stream = File.OpenRead(path);
            Assert.Equal(await UpdateVerifier.ComputeSha256Async(stream), fileHash);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
