using WinIslands.Services;

namespace WinIslands.Tests;

public sealed class MediaPollingPolicyTests
{
    [Fact]
    public void ForegroundActive_PollsEverySecond()
        => Assert.Equal(TimeSpan.FromSeconds(1), MediaPollingPolicy.Resolve(foreground: true, hasMedia: true));

    [Fact]
    public void ForegroundIdle_SlowsDownToTwoAndAHalfSeconds()
        => Assert.Equal(TimeSpan.FromSeconds(2.5), MediaPollingPolicy.Resolve(foreground: true, hasMedia: false));

    [Fact]
    public void BackgroundActive_SlowsDownToFiveSeconds()
        => Assert.Equal(TimeSpan.FromSeconds(5), MediaPollingPolicy.Resolve(foreground: false, hasMedia: true));

    [Fact]
    public void BackgroundIdle_SlowsDownToTenSeconds()
        => Assert.Equal(TimeSpan.FromSeconds(10), MediaPollingPolicy.Resolve(foreground: false, hasMedia: false));

    [Fact]
    public void Intervals_MonotonicallyIncreaseWhenSlowingDown()
    {
        var foregroundActive = MediaPollingPolicy.Resolve(true, true);
        var foregroundIdle = MediaPollingPolicy.Resolve(true, false);
        var backgroundActive = MediaPollingPolicy.Resolve(false, true);
        var backgroundIdle = MediaPollingPolicy.Resolve(false, false);

        Assert.True(foregroundActive < foregroundIdle);
        Assert.True(foregroundIdle <= backgroundActive);
        Assert.True(backgroundActive < backgroundIdle);
    }
}
