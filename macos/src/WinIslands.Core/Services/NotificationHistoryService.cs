using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace WinIslands.Services;

/// <summary>一条上岛通知历史。仅在当前会话内保留，不落盘。</summary>
public sealed class NotificationHistoryItem : INotifyPropertyChanged
{
    private bool _read;

    public string Id { get; init; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Body { get; set; } = "";
    public string Icon { get; set; } = "";
    public string Type { get; set; } = "";
    public string Source { get; set; } = "";
    public DateTime TimeUtc { get; set; } = DateTime.UtcNow;

    public string TimeText => TimeUtc.ToLocalTime().ToString("HH:mm");
    public bool HasBody => !string.IsNullOrWhiteSpace(Body);
    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);

    public bool Read
    {
        get => _read;
        set
        {
            if (_read == value) return;
            _read = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Read)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// 上岛通知历史：按推送 Id 去重，心跳只更新原记录；最多保留 50 条。
/// 纯托管实现，不依赖 macOS 12+ API，Big Sur 兼容。
/// </summary>
public sealed class NotificationHistoryService : IDisposable
{
    private readonly object _gate = new();

    public ObservableCollection<NotificationHistoryItem> Items { get; } = new();

    public int MaxEntries { get; set; } = 50;

    public NotificationHistoryItem Record(IslandPush push)
    {
        lock (_gate)
        {
            var id = string.IsNullOrWhiteSpace(push.Id) ? Guid.NewGuid().ToString("N") : push.Id.Trim();
            var existing = Items.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
            if (existing is not null)
            {
                existing.Title = push.Title ?? "";
                existing.Subtitle = push.Subtitle ?? "";
                existing.Body = push.Body ?? "";
                existing.Icon = push.Icon ?? "";
                existing.Type = push.Type ?? "";
                return existing;
            }

            var item = new NotificationHistoryItem
            {
                Id = id,
                Title = push.Title ?? "",
                Subtitle = push.Subtitle ?? "",
                Body = push.Body ?? "",
                Icon = push.Icon ?? "",
                Type = push.Type ?? "",
                Source = "上岛 API",
                TimeUtc = DateTime.UtcNow,
            };
            Items.Insert(0, item);
            while (Items.Count > Math.Max(1, MaxEntries))
                Items.RemoveAt(Items.Count - 1);
            return item;
        }
    }

    public void MarkAllRead()
    {
        lock (_gate)
        {
            foreach (var item in Items) item.Read = true;
        }
    }

    public void Clear()
    {
        lock (_gate) Items.Clear();
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            var item = Items.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
            if (item is not null) Items.Remove(item);
        }
    }

    public void Dispose() => Clear();
}
