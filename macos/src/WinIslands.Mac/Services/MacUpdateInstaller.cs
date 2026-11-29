using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WinIslands.Services;

namespace WinIslands.Mac.Services;

/// <summary>更新下载结果。</summary>
public sealed record MacUpdateOutcome(bool Success, string Message, string? DmgPath = null);

/// <summary>
/// macOS 应用内更新：按当前 CPU 架构选择 DMG → 下载 → 校验 SHA-256 → 打开 DMG 引导安装。
/// 任何校验不通过都会删除文件并拒绝打开，绝不“先装了再说”。
/// </summary>
public sealed class MacUpdateInstaller
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(15) };
    private static readonly string UpdateDir = Path.Combine(Path.GetTempPath(), "WinIslandsUpdates");

    /// <summary>当前进程是否为 Apple Silicon。</summary>
    public static bool IsAppleSilicon => RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    public async Task<MacUpdateOutcome> DownloadLatestAsync(Action<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsMacOS())
            return new(false, "应用内更新仅在 macOS 上可用。");

        try
        {
            var json = await Http.GetStringAsync(
                $"https://api.github.com/repos/{UpdaterService.Repo}/releases/latest", cancellationToken)
                .ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var assets = UpdateAssetSelector.ParseGitHubAssets(doc.RootElement);
            var dmg = UpdateAssetSelector.SelectMacDmg(assets, IsAppleSilicon);
            if (dmg is null)
                return new(false, $"未在最新版本中找到适配{(IsAppleSilicon ? " Apple Silicon" : " Intel")} 的 DMG。");

            var expected = dmg.Sha256Hex;
            if (string.IsNullOrWhiteSpace(expected))
            {
                var checksumAsset = UpdateAssetSelector.FindChecksumAsset(assets, dmg.Name);
                if (checksumAsset is not null)
                {
                    var text = await Http.GetStringAsync(checksumAsset.DownloadUrl, cancellationToken).ConfigureAwait(false);
                    expected = UpdateAssetSelector.ParseChecksumFile(text, dmg.Name);
                }
            }
            if (string.IsNullOrWhiteSpace(expected))
                return new(false, "发布未提供 SHA-256 校验值，已阻止自动安装。请到发布页手动下载。");

            Directory.CreateDirectory(UpdateDir);
            foreach (var old in Directory.GetFiles(UpdateDir, "*.dmg"))
            {
                try { File.Delete(old); } catch { }
            }

            var target = Path.Combine(UpdateDir, Path.GetFileName(dmg.Name));
            progress?.Invoke(0);
            await DownloadAsync(dmg.DownloadUrl, target, progress, cancellationToken).ConfigureAwait(false);

            var actualSize = new FileInfo(target).Length;
            if (dmg.SizeBytes > 0 && actualSize != dmg.SizeBytes)
            {
                TryDelete(target);
                return new(false, $"下载大小不一致（{actualSize} ≠ {dmg.SizeBytes} 字节），已删除文件。");
            }

            var actualHash = await UpdateVerifier.ComputeFileSha256Async(target, cancellationToken).ConfigureAwait(false);
            if (!UpdateVerifier.ChecksumMatches(expected, actualHash))
            {
                TryDelete(target);
                return new(false, "SHA-256 校验失败，安装包可能被篡改或下载不完整，已删除文件。");
            }

            progress?.Invoke(1);
            try
            {
                Process.Start(new ProcessStartInfo("/usr/bin/open", $"\"{target}\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
            }
            catch (Exception ex)
            {
                return new(false, "已下载并校验通过，但自动打开 DMG 失败：" + ex.Message, target);
            }

            return new(true, "下载与校验完成，已打开 DMG。把 WinIslands 拖入“应用程序”即可完成更新。", target);
        }
        catch (OperationCanceledException)
        {
            return new(false, "更新下载已取消。");
        }
        catch (Exception ex)
        {
            AppLogger.Warn("mac update download failed: " + ex.Message);
            return new(false, "更新下载失败：" + ex.Message);
        }
    }

    private static async Task DownloadAsync(string url, string target, Action<double>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? 0;

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var destination = File.Create(target);
        var buffer = new byte[81920];
        long received = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
            if (read <= 0) break;
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            received += read;
            if (total > 0) progress?.Invoke(Math.Min(1d, received / (double)total));
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }
}
