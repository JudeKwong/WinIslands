namespace WinIslands.Services;

/// <summary>
/// 媒体状态轮询节奏：前台/后台 × 正在播放/空闲 四档。
/// 纯托管策略，放在 Core 里是为了让 macOS 11 兼容通道与单元测试共用同一份逻辑。
/// </summary>
public static class MediaPollingPolicy
{
    /// <summary>前台且有媒体：跟手刷新进度。</summary>
    public static readonly TimeSpan ForegroundActive = TimeSpan.FromSeconds(1);

    /// <summary>前台但空闲：降低频率，保持切歌及时发现。</summary>
    public static readonly TimeSpan ForegroundIdle = TimeSpan.FromSeconds(2.5);

    /// <summary>后台且有媒体：省电优先，歌词/封面已缓存。</summary>
    public static readonly TimeSpan BackgroundActive = TimeSpan.FromSeconds(5);

    /// <summary>后台且空闲：最慢档，仅用于发现重新播放。</summary>
    public static readonly TimeSpan BackgroundIdle = TimeSpan.FromSeconds(10);

    public static TimeSpan Resolve(bool foreground, bool hasMedia)
    {
        if (foreground)
            return hasMedia ? ForegroundActive : ForegroundIdle;

        return hasMedia ? BackgroundActive : BackgroundIdle;
    }
}
