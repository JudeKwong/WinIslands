using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WinIslands.Services;

/// <summary>GitHub Release 中的一个可下载资产。</summary>
public sealed record ReleaseAssetInfo(string Name, string DownloadUrl, long SizeBytes, string Sha256Hex)
{
    /// <summary>是否带 SHA-256 校验值（来自 release digest 或同名 .sha256 文件）。</summary>
    public bool HasChecksum => !string.IsNullOrWhiteSpace(Sha256Hex);
}

/// <summary>
/// 更新资产选择：按 CPU 架构挑选 macOS DMG，并拒绝不完整/可疑的资产。
/// 纯逻辑，便于单元测试。
/// </summary>
public static class UpdateAssetSelector
{
    /// <summary>解析 GitHub Releases API 的 assets 数组（缺失字段安全跳过）。</summary>
    public static IReadOnlyList<ReleaseAssetInfo> ParseGitHubAssets(JsonElement root)
    {
        var list = new List<ReleaseAssetInfo>();
        if (root.ValueKind != JsonValueKind.Object) return list;
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return list;

        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object) continue;
            var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
            var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;
            long size = 0;
            if (asset.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number) s.TryGetInt64(out size);
            var sha = "";
            if (asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String)
            {
                var digest = d.GetString() ?? "";
                const string prefix = "sha256:";
                if (digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    sha = digest.Substring(prefix.Length).Trim();
            }
            list.Add(new ReleaseAssetInfo(name, url!, size, sha));
        }
        return list;
    }

    /// <summary>按目标机器选择 DMG：Apple Silicon 选 arm64 包，Intel 选 x64 包。</summary>
    public static ReleaseAssetInfo? SelectMacDmg(IEnumerable<ReleaseAssetInfo> assets, bool appleSilicon)
    {
        ReleaseAssetInfo? fallback = null;
        foreach (var asset in assets)
        {
            var name = asset.Name.ToLowerInvariant();
            if (!name.EndsWith(".dmg", StringComparison.Ordinal)) continue;
            if (!name.Contains("macos") && !name.Contains("mac-os")) continue;

            if (appleSilicon)
            {
                if (name.Contains("apple-silicon") || name.Contains("apple silicon") || name.Contains("arm64"))
                    return asset;
                if (fallback is null && !name.Contains("intel") && !name.Contains("x64") && !name.Contains("x86"))
                    fallback = asset; // 通用包可兜底
            }
            else
            {
                if (name.Contains("intel") || name.Contains("x64") || name.Contains("x86_64"))
                    return asset;
                if (fallback is null && !name.Contains("apple-silicon") && !name.Contains("arm64"))
                    fallback = asset;
            }
        }
        return fallback;
    }

    /// <summary>查找与 DMG 同名的 .sha256 附属文件。</summary>
    public static ReleaseAssetInfo? FindChecksumAsset(IEnumerable<ReleaseAssetInfo> assets, string dmgName)
    {
        var target = dmgName + ".sha256";
        foreach (var asset in assets)
        {
            if (string.Equals(asset.Name, target, StringComparison.OrdinalIgnoreCase)
                || string.Equals(asset.Name, target + ".txt", StringComparison.OrdinalIgnoreCase))
                return asset;
        }
        return null;
    }

    /// <summary>从 `hash  filename` 形式的校验文件中取出哈希。</summary>
    public static string ParseChecksumFile(string? content, string fileName)
    {
        if (string.IsNullOrWhiteSpace(content)) return "";
        foreach (var raw in content.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            var hash = parts[0].Trim();
            if (hash.Length != 64 || !IsHex(hash)) continue;
            // 有文件名时做一次匹配，避免拿到别的架构的哈希。
            if (parts.Length >= 2 && !parts[parts.Length - 1].TrimStart('*').EndsWith(fileName, StringComparison.OrdinalIgnoreCase))
                continue;
            return hash;
        }
        return "";
    }

    private static bool IsHex(string text)
    {
        foreach (var c in text)
        {
            if (!Uri.IsHexDigit(c)) return false;
        }
        return true;
    }
}

/// <summary>SHA-256 校验工具。</summary>
public static class UpdateVerifier
{
    /// <summary>固定时间比较两个十六进制哈希（大小写不敏感），空值一律判失败。</summary>
    public static bool ChecksumMatches(string? expectedHex, string? actualHex)
    {
        if (string.IsNullOrWhiteSpace(expectedHex) || string.IsNullOrWhiteSpace(actualHex)) return false;
        var a = expectedHex.Trim().ToLowerInvariant();
        var b = actualHex.Trim().ToLowerInvariant();
        if (a.Length != b.Length) return false;
        var diff = 0;
        for (var i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
        return diff == 0;
    }

    /// <summary>计算流的 SHA-256（小写十六进制）。</summary>
    public static async Task<string> ComputeSha256Async(Stream stream, CancellationToken cancellationToken = default)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
            if (read <= 0) break;
            hash.AppendData(buffer, 0, read);
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>计算文件的 SHA-256（小写十六进制）。</summary>
    public static async Task<string> ComputeFileSha256Async(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(path);
        return await ComputeSha256Async(stream, cancellationToken).ConfigureAwait(false);
    }
}
