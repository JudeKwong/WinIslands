using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace WinIslands.Services;

/// <summary>
/// 本地上岛 API（类似 iOS 第三方 App 的“灵动岛”集成）。
/// 监听 http://127.0.0.1:{port}，其他软件可推送信息显示到灵动岛：
///   POST   /v1/island/push        推送/更新一条灵动岛卡片
///   DELETE /v1/island/push/{id}   移除一条
///   GET    /v1/island/active      查询当前活跃推送
///   GET    /v1/health             健康检查
/// 端口、可选 Token、默认显示时长等由设置控制；推送方可按条自定义时长与按钮。
/// </summary>
public sealed class IslandApiServer : IDisposable
{
    private readonly SettingsService _settings;
    private readonly HttpListener _listener = new();
    private CancellationTokenSource _cts = new();
    private Task? _loop;
    private readonly ConcurrentDictionary<string, IslandPush> _active = new();
    private readonly ConcurrentDictionary<string, long> _order = new();   // id -> 入队序号（同 id 更新保持原位）
    private readonly ConcurrentDictionary<WebSocket, byte> _wsClients = new();   // WebSocket 订阅端
    private long _seq;   // 入队序号计数器
    private System.Threading.Timer? _heartbeatTimer;   // 心跳保活检查
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public IslandApiServer(SettingsService settings)
    {
        _settings = settings;
    }

    /// <summary>收到新推送/更新时触发（参数：完整推送，含服务端计算的过期时间）。</summary>
    public event Action<IslandPush>? PushReceived;
    /// <summary>推送被移除或过期时触发。</summary>
    public event Action<string>? PushRemoved;
    /// <summary>Stream Deck / PowerShell / 手机端发起的界面动作（toggle-dnd、show、next-page…）。</summary>
    public event Action<string>? ActionRequested;
    /// <summary>由 App 注入：返回当前岛状态，供 /v1/status 与 MQTT 使用。</summary>
    public Func<IslandRuntimeStatus>? StatusProvider { get; set; }

    public bool IsRunning { get; private set; }
    public int RunningPort { get; private set; }
    public bool RunningLan { get; private set; }

    /// <summary>最近一次 Start() 请求的 LAN 模式（区别于实际监听结果 RunningLan）。</summary>
    private bool _requestedLan;

    /// <summary>Consecutive failed pairing attempts for the current code.</summary>
    private int _pairFailures;

    /// <summary>Pairing code the failure counter belongs to; changing the code resets the lockout.</summary>
    private string _pairCodeForFailures = "";
    private readonly SemaphoreSlim _pairGate = new(1, 1);

    public IReadOnlyList<IslandPush> ActivePushes
        => _active.Values
            .OrderByDescending(p => p.PriorityRank)
            .ThenBy(p => _order.TryGetValue(p.Id, out var s) ? s : long.MaxValue)
            .ToList();

    public void Start()
    {
        if (IsRunning) return;
        var port = Math.Clamp(_settings.Current.IslandApiPort, 1, 65535);
        var localPrefix = "http://127.0.0.1:" + port + "/";
        var lan = _settings.Current.IslandApiAllowLan;
        _requestedLan = lan;
        var startedPrefix = localPrefix;
        try
        {
            _listener.Prefixes.Clear();
            _listener.Prefixes.Add(localPrefix);
            if (lan)
            {
                try
                {
                    _listener.Prefixes.Add("http://*:" + port + "/");
                }
                catch (Exception ex)
                {
                    AppLogger.Warn($"Island API LAN prefix unavailable (URL ACL may be required): {ex.Message}");
                }
            }

            try
            {
                _listener.Start();
                if (lan) startedPrefix = "http://*:" + port + "/";
            }
            catch (Exception ex) when (lan)
            {
                AppLogger.Warn($"Island API LAN listen failed; falling back to loopback: {ex.Message}");
                try { _listener.Prefixes.Clear(); } catch { }
                _listener.Prefixes.Add(localPrefix);
                _listener.Start();
                startedPrefix = localPrefix;
            }

            IsRunning = true;
            RunningPort = port;
            RunningLan = startedPrefix.StartsWith("http://*", StringComparison.Ordinal);
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            _loop = Task.Run(() => AcceptLoopAsync(_cts.Token));
            _heartbeatTimer = new System.Threading.Timer(_ => CheckHeartbeats(), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5));
            AppLogger.Info($"Island API listening on {startedPrefix} (lan={RunningLan})");
        }
        catch (Exception ex)
        {
            IsRunning = false;
            RunningLan = false;
            AppLogger.Error($"Island API failed to start on {localPrefix}", ex);
        }
    }

    /// <summary>Restart only when enablement, port or LAN settings changed.</summary>
    public void SyncWithSettings()
    {
        var s = _settings.Current;
        if (!s.IslandApiEnabled)
        {
            Stop();
            return;
        }
        var port = Math.Clamp(s.IslandApiPort, 1, 65535);
        if (IsRunning && RunningPort == port && _requestedLan == s.IslandApiAllowLan) return;
        Stop();
        Start();
    }

    public static string GenerateToken()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string HashToken(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    public void Stop()
    {
        if (!IsRunning) return;
        try
        {
            _cts.Cancel();
            foreach (var ws in _wsClients.Keys) { try { ws.Abort(); } catch { /* ignore */ } }
            _wsClients.Clear();
            _heartbeatTimer?.Dispose();
            _heartbeatTimer = null;
            _listener.Stop();
            IsRunning = false;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Island API stop: {ex.Message}");
        }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var ctx = await _listener.GetContextAsync().ConfigureAwait(false);
                _ = Task.Run(() => HandleAsync(ctx, ct));
            }
            catch (HttpListenerException) { break; }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex) { AppLogger.Warn($"Island API accept: {ex.Message}"); }
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            var method = ctx.Request.HttpMethod;
            ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
            ctx.Response.Headers["Access-Control-Allow-Headers"] = "Content-Type, X-WinIslands-Token";
            ctx.Response.Headers["Access-Control-Allow-Methods"] = "GET, POST, PATCH, DELETE, OPTIONS";

            if (method == "OPTIONS")
            {
                ctx.Response.StatusCode = 204;
                ctx.Response.Close();
                return;
            }

            // Mobile companion web app (installable PWA): served without a token,
            // every API call it makes is authenticated.
            if (method == "GET" && (path == "/" || path == "/app" || path == "/index.html"))
            {
                await WriteTextAsync(ctx, 200, "text/html; charset=utf-8", MobileWebApp.Html, ct);
                return;
            }
            if (method == "GET" && path == "/manifest.webmanifest")
            {
                await WriteTextAsync(ctx, 200, "application/manifest+json; charset=utf-8", MobileWebApp.Manifest, ct);
                return;
            }
            if (method == "GET" && path == "/icon.svg")
            {
                await WriteTextAsync(ctx, 200, "image/svg+xml; charset=utf-8", MobileWebApp.Icon, ct);
                return;
            }

            if (method == "GET" && path == "/v1/health")
            {
                await WriteJsonAsync(ctx, 200, new
                {
                    status = "ok",
                    app = "WinIslands",
                    version = typeof(IslandApiServer).Assembly.GetName().Version?.ToString(3) ?? "3.2.2",
                    lan = _settings.Current.IslandApiAllowLan,
                    pair_required = NeedsToken(ctx)
                }, ct);
                return;
            }

            // 配对信息：不返回配对码本身，只告诉客户端是否需要配对。
            if (method == "GET" && path == "/v1/pair/info")
            {
                var s = _settings.Current;
                await WriteJsonAsync(ctx, 200, new
                {
                    requires_token = NeedsToken(ctx),
                    pairing_open = !string.IsNullOrWhiteSpace(s.IslandApiPairingCode)
                                    && s.IslandApiPairingExpiresAt > DateTime.Now,
                    device_count = s.IslandApiPairedDevices.Count,
                    port = s.IslandApiPort,
                    lan = s.IslandApiAllowLan
                }, ct);
                return;
            }

            // 手机 / 平板配对：一次性 6 位码换取长期设备令牌。
            if (method == "POST" && path == "/v1/pair")
            {
                // Serialize the whole attempt. Concurrent requests must not race the
                // check/increment pair-failure counter and bypass the 5-try budget.
                await _pairGate.WaitAsync(ct);
                try
                {
                    // A fresh pairing code starts with a clean failure budget.
                    var currentCode = _settings.Current.IslandApiPairingCode;
                    if (!string.Equals(currentCode, _pairCodeForFailures, StringComparison.Ordinal))
                    {
                        _pairCodeForFailures = currentCode;
                        _pairFailures = 0;
                    }
                    // A 6-digit code only has 1e6 combinations: lock the code after 5 failures.
                    if (_pairFailures >= 5)
                    {
                        _settings.Update(s => { s.IslandApiPairingCode = ""; s.IslandApiPairingExpiresAt = DateTime.MinValue; });
                        await WriteJsonAsync(ctx, 429, new { error = "too_many_attempts" }, ct);
                        return;
                    }

                    var body = await ReadBodyAsync(ctx);
                    string code = "", deviceName = "移动设备";
                    try
                    {
                        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
                        if (doc.RootElement.TryGetProperty("code", out var c)) code = c.GetString() ?? "";
                        if (doc.RootElement.TryGetProperty("device_name", out var n)) deviceName = n.GetString() ?? deviceName;
                        else if (doc.RootElement.TryGetProperty("name", out var n2)) deviceName = n2.GetString() ?? deviceName;
                    }
                    catch (JsonException)
                    {
                        await WriteJsonAsync(ctx, 400, new { error = "invalid json" }, ct);
                        return;
                    }

                    var settings = _settings.Current;
                    code = code.Trim();
                    if (string.IsNullOrWhiteSpace(code)
                        || settings.IslandApiPairingExpiresAt <= DateTime.Now
                        || !string.Equals(code, settings.IslandApiPairingCode, StringComparison.Ordinal))
                    {
                        _pairFailures++;
                        AppLogger.Warn($"Island API pairing failed from {ctx.Request.RemoteEndPoint?.Address} ({_pairFailures}/5)");
                        if (_pairFailures >= 5)
                        {
                            // Burn the code exactly when the fifth wrong try is observed.
                            _settings.Update(s => { s.IslandApiPairingCode = ""; s.IslandApiPairingExpiresAt = DateTime.MinValue; });
                            await WriteJsonAsync(ctx, 429, new { error = "too_many_attempts" }, ct);
                            return;
                        }
                        await WriteJsonAsync(ctx, 401, new { error = "invalid_or_expired_code" }, ct);
                        return;
                    }
                    if (settings.IslandApiPairedDevices.Count >= 16)
                    {
                        await WriteJsonAsync(ctx, 409, new { error = "device_limit_reached" }, ct);
                        return;
                    }

                    var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                    var device = new IslandPairedDevice
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Name = string.IsNullOrWhiteSpace(deviceName) ? "移动设备" : deviceName.Trim(),
                        TokenHash = HashToken(token),
                        CreatedAt = DateTime.Now,
                        LastSeenAt = DateTime.Now,
                        LastAddress = ctx.Request.RemoteEndPoint?.Address.ToString() ?? ""
                    };
                    _settings.Update(s =>
                    {
                        s.IslandApiPairedDevices.Add(device);
                        s.IslandApiPairingCode = "";
                        s.IslandApiPairingExpiresAt = DateTime.MinValue;
                    });
                    _pairFailures = 0;
                    _pairCodeForFailures = "";
                    AppLogger.Info($"Island API paired device '{device.Name}' from {device.LastAddress}");
                    await WriteJsonAsync(ctx, 200, new
                    {
                        token,
                        device_id = device.Id,
                        name = device.Name,
                        expires_at = (DateTime?)null
                    }, ct);
                    return;
                }
                finally
                {
                    _pairGate.Release();
                }
            }

            if (!IsAuthorized(ctx))
            {
                await WriteJsonAsync(ctx, 401, new { error = "unauthorized" }, ct);
                return;
            }

            if (method == "GET" && path == "/v1/status")
            {
                var status = StatusProvider?.Invoke();
                await WriteJsonAsync(ctx, 200, status ?? new IslandRuntimeStatus(), ct);
                return;
            }

            if (method == "POST" && path == "/v1/action")
            {
                var body = await ReadBodyAsync(ctx);
                string action = "";
                try
                {
                    using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
                    if (doc.RootElement.TryGetProperty("action", out var a)) action = (a.GetString() ?? "").Trim();
                }
                catch (JsonException)
                {
                    await WriteJsonAsync(ctx, 400, new { error = "invalid json" }, ct);
                    return;
                }
                var allowed = new[] { "toggle-dnd", "toggle-visible", "next-page", "prev-page", "open-settings", "open-lyrics", "clear-pushes", "test-notification" };
                if (!allowed.Contains(action, StringComparer.OrdinalIgnoreCase))
                {
                    await WriteJsonAsync(ctx, 400, new { error = "unknown_action", allowed }, ct);
                    return;
                }
                if (action.Equals("clear-pushes", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var id in _active.Keys.ToList())
                    {
                        _active.TryRemove(id, out _);
                        _order.TryRemove(id, out _);
                        _ = Task.Run(() => PushRemoved?.Invoke(id));
                    }
                    await WriteJsonAsync(ctx, 200, new { ok = true, action }, ct);
                    return;
                }
                ActionRequested?.Invoke(action);
                await WriteJsonAsync(ctx, 200, new { ok = true, action }, ct);
                return;
            }

            if (method == "GET" && path == "/v1/devices")
            {
                if (!IsLocalOrMaster(ctx))
                {
                    await WriteJsonAsync(ctx, 403, new { error = "master_token_required" }, ct);
                    return;
                }
                var devices = _settings.Current.IslandApiPairedDevices
                    .Select(d => new { d.Id, d.Name, d.CreatedAt, d.LastSeenAt, d.LastAddress })
                    .ToList();
                await WriteJsonAsync(ctx, 200, devices, ct);
                return;
            }

            if (method == "DELETE" && path.StartsWith("/v1/devices/"))
            {
                if (!IsLocalOrMaster(ctx))
                {
                    await WriteJsonAsync(ctx, 403, new { error = "master_token_required" }, ct);
                    return;
                }
                var id = Uri.UnescapeDataString(path.Substring("/v1/devices/".Length));
                var removed = false;
                _settings.Update(s => removed = s.IslandApiPairedDevices.RemoveAll(d => d.Id == id) > 0);
                await WriteJsonAsync(ctx, removed ? 200 : 404, new { ok = removed }, ct);
                return;
            }

            if (method == "GET" && (path == "/v1/island/active" || path == "/v3/island/active"))
            {
                await WriteJsonAsync(ctx, 200, ActivePushes, ct);
                return;
            }

            // WebSocket 推送通道（v3）：客户端连接后可通过 JSON 消息 push/update/remove
            if (method == "GET" && path == "/v3/ws" && ctx.Request.IsWebSocketRequest)
            {
                await HandleWebSocketAsync(ctx, ct);
                return;
            }

            if (method == "POST" && (path == "/v1/island/push" || path == "/v3/island/push"))
            {
                var body = await ReadBodyAsync(ctx);
                var push = JsonSerializer.Deserialize<IslandPush>(body, JsonOpts);
                if (push is null || string.IsNullOrWhiteSpace(push.Title))
                {
                    await WriteJsonAsync(ctx, 400, new { error = "title is required" }, ct);
                    return;
                }
                var added = AddOrUpdate(push);
                await WriteJsonAsync(ctx, 200, new { id = added.Id, position = PositionOf(added.Id), expires_at = added.ExpiresAt }, ct);
                return;
            }

            if (method == "PATCH" && path.StartsWith("/v3/island/push/"))
            {
                var id = Uri.UnescapeDataString(path.Substring("/v3/island/push/".Length));
                var body = await ReadBodyAsync(ctx);
                var merged = MergePatch(id, body);
                if (merged is null)
                {
                    await WriteJsonAsync(ctx, 404, new { error = "not found" }, ct);
                    return;
                }
                var updated = AddOrUpdate(merged);
                await WriteJsonAsync(ctx, 200, new { id = updated.Id, position = PositionOf(updated.Id), expires_at = updated.ExpiresAt }, ct);
                return;
            }

            if (method == "DELETE" && path.StartsWith("/v1/island/push/"))
            {
                var id = Uri.UnescapeDataString(path.Substring("/v1/island/push/".Length));
                _active.TryRemove(id, out _);
                _order.TryRemove(id, out _);
                _ = Task.Run(() => PushRemoved?.Invoke(id));
                BroadcastEvent("push_removed", id);
                await WriteJsonAsync(ctx, 200, new { ok = true }, ct);
                return;
            }

            await WriteJsonAsync(ctx, 404, new { error = "not found" }, ct);
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Island API handler: {ex.Message}");
            try { await WriteJsonAsync(ctx, 500, new { error = "internal error" }, ct); }
            catch { /* ignore */ }
        }
    }

    private static async Task<string> ReadBodyAsync(HttpListenerContext ctx)
    {
        using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
        return await reader.ReadToEndAsync();
    }

    private bool NeedsToken(HttpListenerContext ctx)
    {
        var s = _settings.Current;
        // LAN clients always need a credential; loopback stays trusted for native tools
        // (PowerShell / curl / Stream Deck) even after a phone is paired. Browser pages
        // on loopback are *not* trusted: any website could otherwise drive the island
        // through a cross-origin request, so an Origin header forces token auth.
        if (!IsLocalRequest(ctx)) return true;
        if (IsBrowserRequest(ctx)) return true;
        return !string.IsNullOrEmpty(s.IslandApiToken) || !string.IsNullOrEmpty(s.IslandApiLanToken);
    }

    private static bool IsBrowserRequest(HttpListenerContext ctx)
        => !string.IsNullOrEmpty(ctx.Request.Headers["Origin"]);
    private bool IsLocalRequest(HttpListenerContext ctx)
    {
        var addr = ctx.Request.RemoteEndPoint?.Address;
        return addr is not null && IPAddress.IsLoopback(addr);
    }

    private bool IsLocalOrMaster(HttpListenerContext ctx)
        => IsLocalRequest(ctx) || HasMasterToken(ctx);

    private bool HasMasterToken(HttpListenerContext ctx)
    {
        var got = ctx.Request.Headers["X-WinIslands-Token"] ?? ctx.Request.QueryString["token"];
        if (string.IsNullOrEmpty(got)) return false;
        var s = _settings.Current;
        return FixedEquals(got, s.IslandApiToken) || FixedEquals(got, s.IslandApiLanToken);
    }

    private bool IsAuthorized(HttpListenerContext ctx)
    {
        var token = ctx.Request.Headers["X-WinIslands-Token"] ?? ctx.Request.QueryString["token"];
        var ok = AuthorizeRequest(IsLocalRequest(ctx), _settings.Current, token, IsBrowserRequest(ctx));
        if (ok && !string.IsNullOrEmpty(token)) TouchDevice(token, ctx.Request.RemoteEndPoint?.Address.ToString());
        return ok;
    }

    /// <summary>刷新已配对设备的最后活跃时间（最多每分钟写一次配置）。</summary>
    private void TouchDevice(string token, string? address)
    {
        var s = _settings.Current;
        if (s.IslandApiPairedDevices.Count == 0) return;
        if (FixedEquals(token, s.IslandApiToken) || FixedEquals(token, s.IslandApiLanToken)) return;
        var hash = HashToken(token);
        foreach (var d in s.IslandApiPairedDevices)
        {
            if (!FixedEquals(hash, d.TokenHash)) continue;
            if (DateTime.Now - d.LastSeenAt < TimeSpan.FromMinutes(1)) return;
            d.LastSeenAt = DateTime.Now;
            if (!string.IsNullOrEmpty(address)) d.LastAddress = address;
            _settings.Save();
            return;
        }
    }

    /// <summary>
    /// Authorization rule shared by HTTP, WebSocket and unit tests:
    /// 本机请求在未配置任何凭据时放行（兼容旧版）；局域网请求必须携带主令牌或已配对设备令牌。
    /// </summary>
    public static bool AuthorizeRequest(bool isLocalRequest, AppSettings settings, string? presentedToken,
        bool isBrowserRequest = false)
    {
        // Only explicitly configured shared secrets force native loopback clients to authenticate;
        // paired phone tokens protect the LAN (and browser origins), not native tools.
        var hasSharedSecret = !string.IsNullOrEmpty(settings.IslandApiToken)
                              || !string.IsNullOrEmpty(settings.IslandApiLanToken);
        if (isLocalRequest && !isBrowserRequest && !hasSharedSecret) return true;
        if (string.IsNullOrEmpty(presentedToken)) return false;
        if (FixedEquals(presentedToken, settings.IslandApiToken)) return true;
        if (FixedEquals(presentedToken, settings.IslandApiLanToken)) return true;
        var hash = HashToken(presentedToken);
        foreach (var d in settings.IslandApiPairedDevices)
            if (FixedEquals(hash, d.TokenHash)) return true;
        return false;
    }

    private static bool FixedEquals(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        var ba = Encoding.UTF8.GetBytes(a);
        var bb = Encoding.UTF8.GetBytes(b);
        return ba.Length == bb.Length && CryptographicOperations.FixedTimeEquals(ba, bb);
    }

    /// <summary>新增或更新推送（供 HTTP 处理与测试复用）。同 id 保留原过期时间与队列位置。</summary>
    public IslandPush AddOrUpdate(IslandPush push)
    {
        if (string.IsNullOrWhiteSpace(push.Id)) push.Id = Guid.NewGuid().ToString("N");
        push.LastSeenUtc = DateTime.UtcNow;   // 心跳续期

        // v3 动态进度：每次完整更新重置锚点，进度条从 progress_from 自动推进到 progress_to
        if (push.ProgressDurationSeconds is int dur && dur > 0)
        {
            push.ProgressAnchorUtc = DateTime.UtcNow;
            push.Progress ??= Math.Clamp(push.ProgressFrom ?? 0, 0, 1);
        }
        else
        {
            push.ProgressAnchorUtc = null;
        }

        if (_active.TryGetValue(push.Id, out var existingPush))
        {
            // 同 id 更新：刷新内容、保留原过期时间与队列位置（位置不变）
            if (existingPush.ExpiresAt is DateTime oldExp) push.ExpiresAt = oldExp;
        }
        else
        {
            // 新推送：显示时长可自定义，留空用全局默认；分配入队序号
            var seconds = push.DurationSeconds ?? Math.Max(1, _settings.Current.IslandApiDefaultDuration);
            push.DurationSeconds = seconds;
            push.ExpiresAt = DateTime.UtcNow.AddSeconds(seconds);
            _order[push.Id] = Interlocked.Increment(ref _seq);
        }

        _active[push.Id] = push;
        _ = Task.Run(() => PushReceived?.Invoke(push));
        BroadcastEvent("push_updated", push);
        return push;
    }

    /// <summary>移除指定推送（过期/点击后）。</summary>
    public void Remove(string id)
    {
        if (_active.TryRemove(id, out _))
        {
            _order.TryRemove(id, out _);
            _ = Task.Run(() => PushRemoved?.Invoke(id));
            BroadcastEvent("push_removed", id);
        }
    }

    /// <summary>心跳保活检查：配置了 heartbeat_seconds 且超过 2 倍间隔未续期的推送自动移除。</summary>
    private void CheckHeartbeats()
    {
        var now = DateTime.UtcNow;
        foreach (var kv in _active.ToArray())
        {
            var p = kv.Value;
            if (p.HeartbeatSeconds is int hb && hb > 0 &&
                (now - p.LastSeenUtc).TotalSeconds > hb * 2.0)
            {
                Remove(kv.Key);
            }
        }
    }

    /// <summary>v3 PATCH 部分更新：把请求体字段合并到现有推送，返回合并结果（不存在返回 null）。</summary>
    private IslandPush? MergePatch(string id, string body)
    {
        if (!_active.TryGetValue(id, out var existing)) return null;
        var merged = JsonNode.Parse(JsonSerializer.Serialize(existing));
        if (merged is not JsonObject obj) return null;
        using var doc = JsonDocument.Parse(body);
        foreach (var prop in doc.RootElement.EnumerateObject())
            obj[prop.Name] = JsonNode.Parse(prop.Value.GetRawText());
        var result = obj.Deserialize<IslandPush>(JsonOpts);
        if (result is null) return null;
        // Preserve server-side state that is [JsonIgnore] and therefore lost in serialization,
        // so a PATCH that only changes e.g. the title does not restart the progress anchor.
        result.ProgressAnchorUtc = existing.ProgressAnchorUtc;
        result.LastSeenUtc = existing.LastSeenUtc;
        return result;
    }

    /// <summary>WebSocket 端点：双向通道，客户端发 JSON 消息（push/update/remove/ping），服务端回 ok/error 并广播事件。</summary>
    private async Task HandleWebSocketAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        WebSocket ws;
        try
        {
            var wsCtx = await ctx.AcceptWebSocketAsync(null);
            ws = wsCtx.WebSocket;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Island API WS accept: {ex.Message}");
            return;
        }
        _wsClients[ws] = 0;
        try
        {
            var buffer = new byte[128 * 1024];
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); } catch { /* ignore */ }
                    break;
                }
                if (result.MessageType != WebSocketMessageType.Text) continue;
                // Handle fragmented WebSocket messages: accumulate until EndOfMessage
                var sb = new StringBuilder();
                sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                while (!result.EndOfMessage)
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (result.MessageType != WebSocketMessageType.Text) break;
                    sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                }
                var text = sb.ToString();
                _ = Task.Run(() => HandleWsMessageAsync(ws, text));
            }
        }
        catch (OperationCanceledException) { /* stop */ }
        catch (Exception ex) { AppLogger.Warn($"Island API WS: {ex.Message}"); }
        finally
        {
            _wsClients.TryRemove(ws, out _);
            try { ws.Dispose(); } catch { /* ignore */ }
        }
    }

    private async Task HandleWsMessageAsync(WebSocket ws, string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var action = root.TryGetProperty("action", out var a) ? a.GetString() ?? "" : "push";
            if (action == "ping")
            {
                await SendWsAsync(ws, new { type = "ok", action = "ping" });
                return;
            }
            if (action == "remove")
            {
                var id = root.TryGetProperty("id", out var rp) ? rp.GetString() ?? "" : "";
                if (_active.ContainsKey(id))
                {
                    Remove(id);
                    await SendWsAsync(ws, new { type = "ok", action = "remove", id });
                }
                else
                {
                    await SendWsAsync(ws, new { type = "error", action = "remove", message = "not found" });
                }
                return;
            }
            // push / update：与 POST /v1/island/push 相同的 JSON 结构，放在 push 字段里
            var push = root.TryGetProperty("push", out var pr) ? pr.Deserialize<IslandPush>(JsonOpts) : null;
            if (push is null || string.IsNullOrWhiteSpace(push.Title))
            {
                await SendWsAsync(ws, new { type = "error", action = action, message = "title is required" });
                return;
            }
            AddOrUpdate(push);
            await SendWsAsync(ws, new { type = "ok", action = "push", id = push.Id, position = PositionOf(push.Id), expires_at = push.ExpiresAt });
        }
        catch (Exception ex)
        {
            try { await SendWsAsync(ws, new { type = "error", message = ex.Message }); } catch { /* ignore */ }
        }
    }

    private static async Task SendWsAsync(WebSocket ws, object payload)
        => await SendWsAsync(ws, JsonSerializer.Serialize(payload));

    private static async Task SendWsAsync(WebSocket ws, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None); }
        catch { /* 已断开 */ }
    }

    /// <summary>向所有 WebSocket 订阅端广播推送变更事件。</summary>
    private void BroadcastEvent(string evt, IslandPush push)
    {
        if (_wsClients.IsEmpty) return;
        var json = JsonSerializer.Serialize(new { type = "event", @event = evt, push });
        BroadcastJson(json);
    }

    private void BroadcastEvent(string evt, string id)
    {
        if (_wsClients.IsEmpty) return;
        var json = JsonSerializer.Serialize(new { type = "event", @event = evt, id });
        BroadcastJson(json);
    }

    /// <summary>
    /// #10 上岛按钮回调：推送方配置了 notify 动作的按钮被点击时，
    /// 向所有 WebSocket 订阅端广播 push_button 事件（推送方接收后自行处理）。
    /// value 为附加载荷：普通按钮为按钮值；输入框提交时为用户填写的文字（#11）。
    /// </summary>
    public void BroadcastPushButton(string pushId, string button, string? value = null)
    {
        if (_wsClients.IsEmpty) return;
        var payload = new { type = "event", @event = "push_button", push_id = pushId, button, value = string.IsNullOrEmpty(value) ? null : value };
        var json = JsonSerializer.Serialize(payload);
        BroadcastJson(json);
    }

    private void BroadcastJson(string json)
    {
        foreach (var ws in _wsClients.Keys)
            _ = Task.Run(() => SendWsAsync(ws, json));
    }

    /// <summary>推送在显示队列中的位置（从 1 开始；不在队列中返回 0），用于 POST push 响应。</summary>
    private int PositionOf(string id)
    {
        var list = ActivePushes;
        for (var i = 0; i < list.Count; i++)
            if (string.Equals(list[i].Id, id, StringComparison.Ordinal)) return i + 1;
        return 0;
    }

    private static async Task WriteTextAsync(HttpListenerContext ctx, int code, string contentType, string body, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        ctx.Response.StatusCode = code;
        ctx.Response.ContentType = contentType;
        ctx.Response.Headers["Cache-Control"] = "no-cache";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length, ct);
        ctx.Response.Close();
    }

    private static async Task WriteJsonAsync(HttpListenerContext ctx, int code, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload);
        var bytes = Encoding.UTF8.GetBytes(json);
        ctx.Response.StatusCode = code;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length, ct);
        ctx.Response.Close();
    }

    public void Dispose()
    {
        Stop();
        // HttpListener.Close() permanently disposes the listener; only do it here,
        // never in Stop(), so the server can be restarted (e.g. port change).
        try { _listener.Close(); } catch { /* ignore */ }
        _cts.Dispose();
        _heartbeatTimer?.Dispose();
    }
}
