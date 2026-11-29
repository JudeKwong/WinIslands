using System.Linq;
using WinIslands.Services;
using Xunit;

namespace WinIslands.Core.Tests;

public sealed class NotificationHistoryServiceTests
{
    private static IslandPush Push(string id, string title, string subtitle = "", string body = "") => new()
    {
        Id = id,
        Title = title,
        Subtitle = subtitle,
        Body = body,
    };

    [Fact]
    public void Record_AddsNewestFirst()
    {
        using var service = new NotificationHistoryService();
        service.Record(Push("a", "A"));
        service.Record(Push("b", "B"));

        Assert.Equal(2, service.Items.Count);
        Assert.Equal("b", service.Items[0].Id);
        Assert.Equal("a", service.Items[1].Id);
    }

    [Fact]
    public void Record_SameIdUpdatesInsteadOfDuplicating()
    {
        using var service = new NotificationHistoryService();
        service.Record(Push("a", "下载中", body: "10%"));
        var item = service.Record(Push("a", "下载中", body: "80%"));

        Assert.Single(service.Items);
        Assert.Equal("80%", item.Body);
        Assert.Same(item, service.Items[0]);
    }

    [Fact]
    public void Record_TrimsToMaxEntries()
    {
        using var service = new NotificationHistoryService { MaxEntries = 3 };
        for (var i = 0; i < 6; i++) service.Record(Push($"id{i}", $"T{i}"));

        Assert.Equal(3, service.Items.Count);
        Assert.Equal("id5", service.Items[0].Id);
        Assert.Equal("id3", service.Items[2].Id);
    }

    [Fact]
    public void Record_EmptyIdGeneratesUniqueEntries()
    {
        using var service = new NotificationHistoryService();
        service.Record(Push("", "A"));
        service.Record(Push("", "B"));

        Assert.Equal(2, service.Items.Count);
        Assert.All(service.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.Id)));
        Assert.NotEqual(service.Items[0].Id, service.Items[1].Id);
    }

    [Fact]
    public void MarkAllRead_MarksEveryItem()
    {
        using var service = new NotificationHistoryService();
        service.Record(Push("a", "A"));
        service.Record(Push("b", "B"));

        service.MarkAllRead();

        Assert.All(service.Items, item => Assert.True(item.Read));
    }

    [Fact]
    public void RemoveAndClear_Work()
    {
        using var service = new NotificationHistoryService();
        service.Record(Push("a", "A"));
        service.Record(Push("b", "B"));

        service.Remove("a");
        Assert.Single(service.Items);
        Assert.Equal("b", service.Items[0].Id);

        service.Clear();
        Assert.Empty(service.Items);
    }

    [Fact]
    public void Item_ExposesTimeAndBodyFlags()
    {
        using var service = new NotificationHistoryService();
        var item = service.Record(Push("a", "A", "sub", "body"));

        Assert.True(item.HasBody);
        Assert.True(item.HasSubtitle);
        Assert.Matches(@"^\d{2}:\d{2}$", item.TimeText);
    }
}
