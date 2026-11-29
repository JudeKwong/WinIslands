using System;
using System.Collections.Generic;

namespace WinIslands.Services;

/// <summary>
/// 设备快照差量器：记录上一轮快照，计算新增 / 移除。
/// 关键语义（这两个监控的“通知时有时无”都栽在这里，所以单独抽出来用测试锁死）：
///   1. 首次成功快照只建立基线，绝不补发已经在线的设备；
///   2. 调用方在“枚举失败”时必须跳过本轮、不调用本类，这样不会把失败误判成“全部断开”；
///   3. 差量按 Key 比较、忽略大小写。
/// 线程安全：本身不加锁，由调用方在自己的锁内使用。
/// </summary>
internal sealed class DeviceSnapshotTracker
{
    private readonly Dictionary<string, string> _previous = new(StringComparer.OrdinalIgnoreCase);

    public bool BaselineReady { get; private set; }

    public int Count => _previous.Count;

    /// <summary>
    /// 应用一轮新快照。返回 true 表示产生了差量（added/removed 非空）；
    /// 返回 false 表示“首次基线”或“无变化”。
    /// </summary>
    public bool TryApply(
        IReadOnlyDictionary<string, string> current,
        out List<KeyValuePair<string, string>> added,
        out List<KeyValuePair<string, string>> removed)
    {
        added = new List<KeyValuePair<string, string>>();
        removed = new List<KeyValuePair<string, string>>();
        if (current is null) return false;

        if (!BaselineReady)
        {
            _previous.Clear();
            foreach (var kv in current) _previous[kv.Key] = kv.Value;
            BaselineReady = true;
            return false;
        }

        foreach (var kv in current)
            if (!_previous.ContainsKey(kv.Key)) added.Add(kv);

        foreach (var kv in _previous)
            if (!current.ContainsKey(kv.Key)) removed.Add(kv);

        _previous.Clear();
        foreach (var kv in current) _previous[kv.Key] = kv.Value;

        return added.Count > 0 || removed.Count > 0;
    }

    public void Reset()
    {
        _previous.Clear();
        BaselineReady = false;
    }
}