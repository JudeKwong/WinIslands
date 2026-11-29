using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace WinIslands.Services;

/// <summary>
/// 监听蓝牙设备的连接 / 断开。
/// 3.2.1 起主通道改为 Windows 原生 bthprops 枚举（<see cref="NativeDeviceEnumerator.GetConnectedBluetoothDevices"/>）：
/// 本机实测 WinRT 的 <c>GetDeviceSelectorFromConnectionStatus(Connected)</c> 条件查询会直接抛
/// FileNotFoundException(0x80070002)，导致旧的 WinRT 版本永远拿不到“已连接集合”，蓝牙通知从不出现。
/// 现在的策略：
///   - 原生已连接集合每 3 秒轮询一次，与上一轮快照做差量 → 触发连接/断开事件；
///   - 首次成功枚举只建立基线，不补发已在线的设备；
///   - 原生枚举失败时跳过本轮并保留快照，绝不把“枚举失败”误判成“全部断开”；
///   - WinRT 仅作为补充：watcher 用来让刷新更快发生，并顺带缓存 设备名 → WinRT 设备 ID，
///     供断开设备、读取电量使用。WinRT 不可用时这些附加能力静默降级，不影响通知主通道。
/// </summary>
public sealed class BluetoothMonitor : IDisposable
{
    private const string NameKey = "System.ItemNameDisplay";
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan WinRtIdCacheLifetime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan WinRtIdQueryTimeout = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private readonly DeviceSnapshotTracker _tracker = new();
    /// <summary>测试注入用枚举器；为 null 时走真实原生枚举。</summary>
    private readonly Func<Dictionary<string, string>>? _enumerate;
    /// <summary>设备名 → WinRT AssociationEndpoint 设备 ID，仅用于断开/电量等附加功能。</summary>
    private readonly Dictionary<string, string> _winRtIdByName = new(StringComparer.OrdinalIgnoreCase);

    private DeviceWatcher? _watcher;
    private Timer? _timer;
    private bool _started;
    private int _refreshRunning;
    private DateTime _winRtIdCacheAt = DateTime.MinValue;

    /// <summary>蓝牙设备连接（参数：设备名）。</summary>
    public event EventHandler<string>? DeviceConnected;
    /// <summary>蓝牙设备断开（参数：设备名）。</summary>
    public event EventHandler<string>? DeviceDisconnected;

    public BluetoothMonitor() : this(null) { }

    internal BluetoothMonitor(Func<Dictionary<string, string>>? enumerate)
    {
        _enumerate = enumerate;
    }

    /// <summary>测试用：不启动 watcher / 定时器，手动跑一轮原生差量刷新。</summary>
    internal void PollOnceForTest()
    {
        _started = true;
        Refresh();
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_started) return;
            _started = true;
            _tracker.Reset();
            _winRtIdByName.Clear();
            _winRtIdCacheAt = DateTime.MinValue;
        }

        // WinRT watcher 只是“尽快触发刷新”的加速器和设备 ID 来源，失败也不影响主通道。
        try
        {
            var selector = BluetoothDevice.GetDeviceSelector();
            _watcher = DeviceInformation.CreateWatcher(
                selector, new[] { NameKey }, DeviceInformationKind.AssociationEndpoint);
            _watcher.Added += OnWatcherChanged;
            _watcher.Updated += OnWatcherUpdated;
            _watcher.Removed += OnWatcherUpdated;
            _watcher.EnumerationCompleted += (_, _) =>
                AppLogger.Info("Bluetooth watcher: enumeration completed (supplement only).");
            _watcher.Start();
        }
        catch (Exception ex)
        {
            _watcher = null;
            AppLogger.Warn($"Bluetooth watcher unavailable (ignored, native poll only): {ex.Message}");
        }

        _timer?.Dispose();
        _timer = new Timer(_ => Refresh(), null, TimeSpan.FromMilliseconds(700), PollInterval);
        AppLogger.Info("Bluetooth monitor started (native bthprops + WinRT supplement).");
    }

    private void OnWatcherChanged(DeviceWatcher sender, DeviceInformation info)
    {
        try
        {
            var name = ReadName(info);
            if (!string.IsNullOrWhiteSpace(name))
            {
                lock (_gate) _winRtIdByName[name!] = info.Id;
            }
        }
        catch { /* 属性读取失败不影响刷新 */ }

        Refresh();
    }

    private void OnWatcherUpdated(DeviceWatcher sender, DeviceInformationUpdate update) => Refresh();

    private static string? ReadName(DeviceInformation info)
    {
        try
        {
            if (info.Properties.TryGetValue(NameKey, out var n) && n is string s && !string.IsNullOrWhiteSpace(s))
                return s.Trim();
        }
        catch { /* 属性不可读时退回 Name */ }
        var fallback = info.Name?.Trim();
        return string.IsNullOrEmpty(fallback) ? null : fallback;
    }

    /// <summary>原生枚举「当前已连接蓝牙设备」，与上一轮快照做差量后触发事件。</summary>
    private void Refresh()
    {
        if (!_started) return;
        if (BackgroundActivityGate.Current.BackgroundSuspended) return;
        if (Interlocked.Exchange(ref _refreshRunning, 1) == 1) return;

        try
        {
            Dictionary<string, string> current;
            try
            {
                current = (_enumerate ?? NativeDeviceEnumerator.GetConnectedBluetoothDevices)();
            }
            catch (Exception ex)
            {
                // 关键：枚举失败只跳过本轮，保留上一轮快照，避免误报“全部断开”。
                AppLogger.Debug($"Bluetooth native refresh skipped: {ex.Message}");
                return;
            }

            List<KeyValuePair<string, string>> added = new();
            List<KeyValuePair<string, string>> removed = new();
            bool hadBaseline;

            lock (_gate)
            {
                hadBaseline = _tracker.BaselineReady;
                _tracker.TryApply(current, out added, out removed);
            }

            if (!hadBaseline)
            {
                // 首次成功枚举（哪怕是 0 台）即为基线，已在线的设备不补发通知。
                AppLogger.Info($"Bluetooth baseline ready ({current.Count} connected).");
                return;
            }

            if (added.Count == 0 && removed.Count == 0) return;

            foreach (var kv in added)
            {
                AppLogger.Info($"Bluetooth event: connected '{kv.Value}'");
                try { DeviceConnected?.Invoke(this, kv.Value); }
                catch (Exception ex) { AppLogger.Warn($"BT connect handler failed: {ex.Message}"); }
            }

            foreach (var kv in removed)
            {
                AppLogger.Info($"Bluetooth event: disconnected '{kv.Value}'");
                try { DeviceDisconnected?.Invoke(this, kv.Value); }
                catch (Exception ex) { AppLogger.Warn($"BT disconnect handler failed: {ex.Message}"); }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _refreshRunning, 0);
        }
    }

    /// <summary>通过设备名反查 WinRT 设备 ID（仅在缓存命中时返回；未命中请用异步版本）。</summary>
    public string? FindDeviceId(string deviceName)
    {
        lock (_gate)
        {
            return _winRtIdByName.TryGetValue(deviceName, out var id) ? id : null;
        }
    }

    /// <summary>
    /// 异步解析 WinRT 设备 ID：先查缓存，未命中则枚举一次已配对设备并刷新缓存。
    /// 枚举失败返回 null，调用方优雅降级。
    /// </summary>
    private async System.Threading.Tasks.Task<string?> FindDeviceIdAsync(string deviceName, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_winRtIdByName.TryGetValue(deviceName, out var cached)) return cached;
        }

        await RefreshWinRtIdsAsync(ct).ConfigureAwait(false);

        lock (_gate)
        {
            return _winRtIdByName.TryGetValue(deviceName, out var id) ? id : null;
        }
    }

    /// <summary>枚举已配对蓝牙设备，刷新 设备名 → WinRT ID 缓存（2 分钟节流）。</summary>
    private async System.Threading.Tasks.Task RefreshWinRtIdsAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            if (_winRtIdByName.Count > 0 && DateTime.UtcNow - _winRtIdCacheAt < WinRtIdCacheLifetime)
                return;
        }

        try
        {
            var selector = BluetoothDevice.GetDeviceSelectorFromPairingState(true);
            var devices = await DeviceInformation.FindAllAsync(
                    selector, new[] { NameKey }, DeviceInformationKind.AssociationEndpoint)
                .AsTask().WaitAsync(WinRtIdQueryTimeout, ct).ConfigureAwait(false);

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in devices)
            {
                var name = ReadName(d);
                if (string.IsNullOrWhiteSpace(name) || map.ContainsKey(name!)) continue;
                map[name!] = d.Id;
            }

            lock (_gate)
            {
                _winRtIdByName.Clear();
                foreach (var kv in map) _winRtIdByName[kv.Key] = kv.Value;
                _winRtIdCacheAt = DateTime.UtcNow;
            }
        }
        catch (Exception ex)
        {
            // 本机 WinRT 条件查询可能整体不可用；只记录，不影响原生主通道。
            lock (_gate) _winRtIdCacheAt = DateTime.UtcNow;
            AppLogger.Debug($"Bluetooth WinRT id enumeration unavailable: {ex.Message}");
        }
    }

    /// <summary>
    /// #9 断开指定蓝牙设备。Windows 没有「仅断开」官方 API，
    /// 最接近的是解除配对（Unpair）；失败/未找到时返回 false，由调用方回退打开蓝牙设置页。
    /// </summary>
    public async System.Threading.Tasks.Task<bool> DisconnectAsync(string deviceName)
    {
        System.Threading.CancellationTokenSource? cts = null;
        try
        {
            cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(4));
            var id = await FindDeviceIdAsync(deviceName, cts.Token).ConfigureAwait(false);
            if (string.IsNullOrEmpty(id))
            {
                AppLogger.Warn($"BT disconnect: device not found: {deviceName}");
                return false;
            }

            var bt = await BluetoothDevice.FromIdAsync(id).AsTask().WaitAsync(cts.Token).ConfigureAwait(false);
            if (bt is null || bt.DeviceInformation is null) return false;

            var result = await bt.DeviceInformation.Pairing.UnpairAsync()
                .AsTask().WaitAsync(cts.Token).ConfigureAwait(false);
            AppLogger.Info($"BT disconnect (unpair) '{deviceName}' -> {result.Status}");
            return result.Status == DeviceUnpairingResultStatus.Unpaired;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"BT disconnect failed: {ex.Message}");
            return false;
        }
        finally
        {
            try { cts?.Dispose(); } catch { }
        }
    }

    /// <summary>
    /// 读取已连接蓝牙设备的电量百分比（0..100）— GATT Battery Service (0x180F) / Battery Level (0x2A19)。
    /// 仅适用于支持该服务的 Bluetooth LE 设备；经典蓝牙、桌面设备或不支持时返回 null，
    /// 调用方优雅降级为只显示设备名。全部异常/超时均吞掉，绝不影响主流程。
    /// </summary>
    public async System.Threading.Tasks.Task<int?> GetBatteryLevelAsync(string deviceName)
    {
        System.Threading.CancellationTokenSource? cts = null;
        try
        {
            cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(4));
            var id = await FindDeviceIdAsync(deviceName, cts.Token).ConfigureAwait(false);
            if (string.IsNullOrEmpty(id)) return null;

            // 第一次尝试：AEP id 直接解析 LE 设备（部分 AEP 本身就是 LE 接口，可省一次全量枚举）
            BluetoothLEDevice? le = null;
            try
            {
                le = await BluetoothLEDevice.FromIdAsync(id).AsTask().WaitAsync(cts.Token).ConfigureAwait(false);
            }
            catch { le = null; }

            // 兜底：按设备名在全部 LE 设备列表中匹配（经典蓝牙 AEP 无法直接转 LE，需按名称找）
            if (le is null)
            {
                try
                {
                    var allLe = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelector())
                        .AsTask().WaitAsync(cts.Token).ConfigureAwait(false);
                    foreach (var d in allLe)
                    {
                        if (!string.Equals(d.Name, deviceName, StringComparison.OrdinalIgnoreCase)) continue;
                        try
                        {
                            le = await BluetoothLEDevice.FromIdAsync(d.Id).AsTask().WaitAsync(cts.Token).ConfigureAwait(false);
                        }
                        catch { le = null; }
                        if (le is not null) break;
                    }
                }
                catch { le = null; }
            }
            if (le is null) return null;

            var svcResult = await le.GetGattServicesForUuidAsync(
                    Windows.Devices.Bluetooth.GenericAttributeProfile.GattServiceUuids.Battery)
                .AsTask().WaitAsync(cts.Token).ConfigureAwait(false);
            var svc = svcResult.Services.FirstOrDefault();
            if (svc is null) return null;

            var chResult = await svc.GetCharacteristicsForUuidAsync(
                    Windows.Devices.Bluetooth.GenericAttributeProfile.GattCharacteristicUuids.BatteryLevel)
                .AsTask().WaitAsync(cts.Token).ConfigureAwait(false);
            var ch = chResult.Characteristics.FirstOrDefault();
            if (ch is null) return null;

            var read = await ch.ReadValueAsync(BluetoothCacheMode.Uncached)
                .AsTask().WaitAsync(cts.Token).ConfigureAwait(false);
            if (read.Status != Windows.Devices.Bluetooth.GenericAttributeProfile.GattCommunicationStatus.Success)
                return null;
            if (read.Value is null || read.Value.Length == 0) return null;

            var reader = Windows.Storage.Streams.DataReader.FromBuffer(read.Value);
            return reader.ReadByte(); // 电池百分比 0..100
        }
        catch (Exception ex)
        {
            AppLogger.Debug($"BT battery read failed for '{deviceName}': {ex.Message}");
            return null;
        }
        finally
        {
            try { cts?.Dispose(); } catch { }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _started = false;
            _tracker.Reset();
            _winRtIdByName.Clear();
            _winRtIdCacheAt = DateTime.MinValue;
        }

        try
        {
            if (_watcher is not null)
            {
                _watcher.Added -= OnWatcherChanged;
                _watcher.Updated -= OnWatcherUpdated;
                _watcher.Removed -= OnWatcherUpdated;
                try { _watcher.Stop(); } catch { }
                _watcher = null;
            }
        }
        catch { /* ignore */ }

        try { _timer?.Dispose(); } catch { }
        _timer = null;
        AppLogger.Info("Bluetooth monitor stopped.");
    }

    public void Dispose() => Stop();
}