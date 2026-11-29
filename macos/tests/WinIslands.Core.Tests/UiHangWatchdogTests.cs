using WinIslands.Services;

namespace WinIslands.Tests;

public class UiHangWatchdogTests
{
    [Fact]
    public void Healthy_Heartbeat_Does_Not_Trigger()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        using var dog = new UiHangWatchdog(TimeSpan.FromSeconds(30), utcNow: () => now);
        dog.Beat();
        now = now.AddSeconds(20);

        var result = dog.Check();

        Assert.False(result.IsUnresponsive);
        Assert.False(result.TriggeredHardHang);
        Assert.Equal(TimeSpan.FromSeconds(20), result.HeartbeatAge);
    }

    [Fact]
    public void Hard_Hang_Triggers_Once_Per_Hang_Episode()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        using var dog = new UiHangWatchdog(TimeSpan.FromSeconds(30), utcNow: () => now);
        var events = 0;
        TimeSpan observed = default;
        dog.HardHangDetected += age => { events++; observed = age; };

        now = now.AddSeconds(31);
        var first = dog.Check();
        var second = dog.Check();

        Assert.True(first.TriggeredHardHang);
        Assert.False(second.TriggeredHardHang);
        Assert.True(second.IsUnresponsive);
        Assert.Equal(1, events);
        Assert.Equal(TimeSpan.FromSeconds(31), observed);
    }

    [Fact]
    public void Beat_Recovers_And_Allows_Next_Hang()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        using var dog = new UiHangWatchdog(TimeSpan.FromSeconds(5), utcNow: () => now);
        var events = 0;
        dog.HardHangDetected += _ => events++;

        now = now.AddSeconds(6);
        dog.Check();
        now = now.AddSeconds(1);
        dog.Beat();
        now = now.AddSeconds(6);
        dog.Check();

        Assert.Equal(2, events);
        Assert.True(dog.Check().IsUnresponsive);
    }

    [Fact]
    public void Invalid_Threshold_Is_Rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new UiHangWatchdog(TimeSpan.Zero));
    }

    [Fact]
    public void Dispose_Stops_Checks_And_Beat()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var dog = new UiHangWatchdog(TimeSpan.FromSeconds(1), utcNow: () => now);
        dog.Dispose();
        now = now.AddMinutes(1);

        var result = dog.Check();
        dog.Beat();

        Assert.False(result.IsUnresponsive);
        Assert.Equal(default, result.CheckedAtUtc);
    }
}