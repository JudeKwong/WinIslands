using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WinIslands.Services;

public readonly record struct IntegrationTestResult(bool Success, string Message);

/// <summary>
/// Webhook / MQTT / Home Assistant bridge. Everything is opt-in and talks only to
/// endpoints configured by the user; no telemetry or cloud service is involved.
/// </summary>
public sealed class IntegrationsService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly object _gate = new();
    private Timer? _timer;
    private MqttLite? _mqtt;
    private IslandApiServer? _api;
    private string _fingerprint = "";
    private string _webhookUrl = "";
    private string _webhookSecret = "";
    private bool _webhookEnabled;
    private string _baseTopic = "winislands";
    private bool _disposed;

    public event Action<string>? ActionRequested;

    public bool MqttConnected => _mqtt?.IsConnected == true;

    /// <summary>Snapshot of the live client, so a concurrent reconfiguration cannot dispose it mid-publish.</summary>
    private MqttLite? CurrentMqtt()
    {
        lock (_gate) return _mqtt;
    }

    /// <summary>Last MQTT connection error, or an empty string when connected/idle.</summary>
    public string MqttLastError => _mqtt?.LastError ?? "";

    /// <summary>True when MQTT is configured, regardless of the current socket state.</summary>
    public bool MqttConfigured => _mqtt is not null;

    public void Apply(AppSettings s, IslandApiServer? api = null)
    {
        if (_disposed) return;
        if (api is not null)
        {
            _api = api;
            api.StatusProvider ??= () => new IslandRuntimeStatus();
        }

        var fp = string.Join("|", s.WebhookEnabled, s.WebhookUrl, s.MqttEnabled, s.MqttHost,
            s.MqttPort, s.MqttUser, s.MqttPassword, s.MqttBaseTopic, s.HomeAssistantDiscoveryEnabled,
            s.IslandApiAllowLan, s.WebhookSecret);
        if (fp == _fingerprint) return;
        _fingerprint = fp;
        _webhookUrl = s.WebhookUrl?.Trim() ?? "";
        _webhookSecret = s.WebhookSecret ?? "";
        _webhookEnabled = s.WebhookEnabled;
        _baseTopic = NormalizeTopic(s.MqttBaseTopic);

        lock (_gate)
        {
            _mqtt?.Dispose();
            _mqtt = null;
            _timer?.Dispose();
            _timer = null;

            if (s.MqttEnabled && !string.IsNullOrWhiteSpace(s.MqttHost))
            {
                _mqtt = new MqttLite(s.MqttHost.Trim(), Math.Clamp(s.MqttPort, 1, 65535),
                    s.MqttUser, s.MqttPassword, _baseTopic, _baseTopic + "/command", OnMqttCommand);
                _mqtt.Start(); // background connect + auto reconnect: never blocks the UI thread
                if (s.HomeAssistantDiscoveryEnabled) PublishHomeAssistantDiscovery(_mqtt, s);
                _timer = new Timer(_ => PublishStatus(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(15));
            }
        }

    }

    public void PublishPush(IslandPush push)
    {
        _ = SendWebhookAsync("push", push);
        try
        {
            var mqtt = CurrentMqtt();
            if (mqtt is null) return;
            var json = JsonSerializer.Serialize(push);
            mqtt.Publish(_baseTopic + "/push/" + SafeTopicPart(push.Id), json, retain: true);
            mqtt.Publish(_baseTopic + "/state", json, retain: true);
        }
        catch (Exception ex) { AppLogger.Warn($"MQTT push publish failed: {ex.Message}"); }
    }

    public void PublishRemoved(string id)
    {
        _ = SendWebhookAsync("push_removed", new { id });
        try
        {
            // Empty retained payload deletes the retained topic on the broker.
            var mqtt = CurrentMqtt();
            mqtt?.Publish(_baseTopic + "/push/" + SafeTopicPart(id), "", retain: true);
            mqtt?.Publish(_baseTopic + "/state", "", retain: true);
        }
        catch { }
    }

    public void PublishStatus()
    {
        if (_disposed) return;
        try
        {
            var status = _api?.StatusProvider?.Invoke();
            if (status is null) return;
            var json = JsonSerializer.Serialize(status);
            var mqtt = CurrentMqtt();
            mqtt?.Publish(_baseTopic + "/status", json, retain: true);
            if (status.HasMedia)
            {
                var media = new Dictionary<string, object?>
                {
                    ["title"] = status.Title,
                    ["artist"] = status.Artist,
                    ["playing"] = status.Playing,
                    ["page"] = status.Page,
                };
                mqtt?.Publish(_baseTopic + "/media", JsonSerializer.Serialize(media), retain: true);
            }
        }
        catch (Exception ex) { AppLogger.Warn($"Integration status publish failed: {ex.Message}"); }
    }

    public Task SendWebhookAsync(string evt, object payload)
    {
        if (!_webhookEnabled)
            return Task.FromResult(new IntegrationTestResult(false, "Webhook is disabled"));
        return SendWebhookCoreAsync(evt, payload, _webhookUrl, _webhookSecret, CancellationToken.None, logFailure: true);
    }

    /// <summary>Sends a one-off test event using the current (possibly unsaved) editor values.</summary>
    public Task<IntegrationTestResult> TestWebhookAsync(AppSettings s, CancellationToken ct = default)
    {
        var url = s.WebhookUrl?.Trim() ?? "";
        if (!IsHttpUrl(url))
            return Task.FromResult(new IntegrationTestResult(false, "Webhook URL is empty or invalid"));
        var payload = new { message = "WinIslands webhook test", version = typeof(IntegrationsService).Assembly.GetName().Version?.ToString(3) ?? "3" };
        return SendWebhookCoreAsync("test", payload, url, s.WebhookSecret ?? "", ct, logFailure: false);
    }

    /// <summary>
    /// Applies the current editor values and waits briefly for the background MQTT loop to connect.
    /// This is intentionally asynchronous: Start() never blocks the UI thread.
    /// </summary>
    public async Task<IntegrationTestResult> TestMqttAsync(AppSettings s, CancellationToken ct = default)
    {
        if (!s.MqttEnabled)
            return new(false, "MQTT is disabled");
        if (string.IsNullOrWhiteSpace(s.MqttHost))
            return new(false, "Broker address is empty");

        Apply(s, _api);
        MqttLite? mqtt;
        lock (_gate) mqtt = _mqtt;
        if (mqtt is null) return new(false, "MQTT client was not created");

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        while (DateTime.UtcNow < deadline)
        {
            if (mqtt.IsConnected)
                return new(true, $"Connected to {s.MqttHost.Trim()}:{Math.Clamp(s.MqttPort, 1, 65535)}");
            if (!string.IsNullOrWhiteSpace(mqtt.LastError))
                return new(false, mqtt.LastError);
            try { await Task.Delay(120, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return new(false, "Cancelled"); }
        }
        return new(false, string.IsNullOrWhiteSpace(mqtt.LastError)
            ? "Connection timed out"
            : mqtt.LastError);
    }

    private async Task<IntegrationTestResult> SendWebhookCoreAsync(string evt, object payload,
        string url, string secret, CancellationToken ct, bool logFailure)
    {
        if (!IsHttpUrl(url))
            return new(false, "Webhook URL is empty or invalid");
        try
        {
            var json = JsonSerializer.Serialize(new { @event = evt, at = DateTimeOffset.Now, data = payload });
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation("X-WinIslands-Event", evt);
            if (!string.IsNullOrEmpty(secret))
                req.Headers.TryAddWithoutValidation("X-WinIslands-Signature", ComputeWebhookSignature(secret, json));
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode && logFailure)
                AppLogger.Warn($"Webhook returned {(int)res.StatusCode} for {evt}");
            return new(res.IsSuccessStatusCode,
                $"HTTP {(int)res.StatusCode} {res.ReasonPhrase}".Trim());
        }
        catch (OperationCanceledException) { return new(false, "Cancelled"); }
        catch (Exception ex)
        {
            if (logFailure) AppLogger.Warn($"Webhook failed for {evt}: {ex.Message}");
            return new(false, ex.Message);
        }
    }

    private static bool IsHttpUrl(string? url)
        => !string.IsNullOrWhiteSpace(url)
           && Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    private void OnMqttCommand(string message)
    {
        var action = message.Trim().Trim('"');
        if (action.StartsWith("action:", StringComparison.OrdinalIgnoreCase))
            action = action[7..].Trim();
        if (action.Length == 0 || action.Length > 40) return;
        ActionRequested?.Invoke(action);
    }

    private void PublishHomeAssistantDiscovery(MqttLite mqtt, AppSettings s)
    {
        foreach (var (topic, payload) in BuildHomeAssistantDiscovery(_baseTopic))
            mqtt.Publish(topic, payload, retain: true);
    }

    /// <summary>HMAC-SHA256 of the exact request body, formatted for X-WinIslands-Signature.</summary>
    internal static string ComputeWebhookSignature(string secret, string json)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret ?? ""));
        return "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(json ?? ""))).ToLowerInvariant();
    }

    /// <summary>
    /// Home Assistant MQTT discovery descriptors. Pure data so the entity set can be
    /// verified in tests without a broker.
    /// </summary>
    internal static IReadOnlyList<(string Topic, string Payload)> BuildHomeAssistantDiscovery(string baseTopic)
    {
        var topic = NormalizeTopic(baseTopic);
        var device = new
        {
            identifiers = new[] { "winislands" },
            name = "WinIslands",
            manufacturer = "JudeKwong",
            model = "WinIslands Dynamic Island",
        };
        var availability = new
        {
            availability_topic = topic + "/availability",
            payload_available = "online",
            payload_not_available = "offline",
        };
        var list = new List<(string, string)>();

        void Sensor(string key, string name, string stateTopic, string icon, string valueTemplate)
        {
            list.Add(($"homeassistant/sensor/winislands_{key}/config", JsonSerializer.Serialize(new
            {
                name,
                unique_id = "winislands_" + key,
                state_topic = stateTopic,
                value_template = valueTemplate,
                icon,
                @availability,
                device,
            })));
        }

        Sensor("title", "Media title", topic + "/media", "mdi:music", "{{ value_json.title }}");
        Sensor("artist", "Media artist", topic + "/media", "mdi:account-music", "{{ value_json.artist }}");
        Sensor("page", "Visible page", topic + "/status", "mdi:view-dashboard", "{{ value_json.page }}");
        Sensor("active_pushes", "Active notifications", topic + "/status", "mdi:bell-ring", "{{ value_json.active_pushes }}");

        list.Add(("homeassistant/binary_sensor/winislands_playing/config", JsonSerializer.Serialize(new
        {
            name = "Media playing",
            unique_id = "winislands_playing",
            state_topic = topic + "/media",
            value_template = "{{ 'ON' if value_json.playing else 'OFF' }}",
            icon = "mdi:play-pause",
            @availability,
            device,
        })));

        void Button(string key, string name, string command, string icon)
        {
            list.Add(($"homeassistant/button/winislands_{key}/config", JsonSerializer.Serialize(new
            {
                name,
                unique_id = "winislands_" + key,
                command_topic = topic + "/command",
                payload_press = command,
                icon,
                @availability,
                device,
            })));
        }

        Button("dnd", "Toggle Do Not Disturb", "toggle-dnd", "mdi:bell-off");
        Button("visible", "Toggle island visibility", "toggle-visible", "mdi:eye");
        Button("next", "Next page", "next-page", "mdi:chevron-right");
        Button("prev", "Previous page", "prev-page", "mdi:chevron-left");
        return list;
    }

    private static string SafeTopicPart(string? value)
    {
        var raw = value ?? "";
        var sb = new StringBuilder(raw.Length);
        foreach (var c in raw)
            sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
        return sb.Length == 0 ? "unknown" : sb.ToString();
    }

    private static string NormalizeTopic(string? topic)
    {
        var t = (topic ?? "").Trim().Trim('/');
        return string.IsNullOrWhiteSpace(t) || t.Contains('#') || t.Contains('+') ? "winislands" : t;
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _mqtt?.Dispose();
            _mqtt = null;
        }
        _http.Dispose();
    }
}

/// <summary>Small dependency-free MQTT 3.1.1 client for retained state and command subscriptions (QoS 0).</summary>

internal sealed class MqttLite : IDisposable
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _user;
    private readonly string _password;
    private readonly string _baseTopic;
    private readonly string _commandTopic;
    private readonly string _availabilityTopic;
    private readonly Action<string> _onMessage;
    private readonly object _writeGate = new();
    private readonly ConcurrentDictionary<string, string> _retained = new();
    private TcpClient? _client;
    private NetworkStream? _stream;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private ushort _packetId = 1;
    private volatile bool _connected;

    public MqttLite(string host, int port, string user, string password, string baseTopic,
        string commandTopic, Action<string> onMessage)
    {
        _host = host; _port = port; _user = user ?? ""; _password = password ?? "";
        _baseTopic = baseTopic; _commandTopic = commandTopic; _onMessage = onMessage;
        _availabilityTopic = baseTopic + "/availability";
    }

    public bool IsConnected => _connected;

    /// <summary>Last connection error, for diagnostics and the settings UI.</summary>
    public string LastError { get; private set; } = "";

    /// <summary>Starts the background connect/reconnect loop. Never blocks the caller.</summary>
    public void Start()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _loop = Task.Run(() => RunAsync(ct), ct);
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                ConnectOnce(ct);
                attempt = 0;
                await ReadLoopAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                AppLogger.Warn($"MQTT connection lost ({_host}:{_port}): {ex.Message}");
                LastError = ex.Message;
            }
            finally
            {
                _connected = false;
                DisposeClient();
            }
            if (ct.IsCancellationRequested) break;
            var delay = TimeSpan.FromSeconds(Math.Min(30, 3 + attempt * 3));
            attempt++;
            try { await Task.Delay(delay, ct).ConfigureAwait(false); } catch { break; }
        }
    }

    private void ConnectOnce(CancellationToken ct)
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            // Runs on the background connection loop, so a blocking connect never touches the UI thread.
            client.Connect(_host, _port);
            var stream = client.GetStream();
            var keepAlive = (ushort)30;
            var flags = (byte)(0x02 | 0x04 | 0x08); // clean session + will + will retain
            if (!string.IsNullOrEmpty(_user)) { flags |= 0x80; if (!string.IsNullOrEmpty(_password)) flags |= 0x40; }

            using var body = new MemoryStream();
            WriteString(body, "MQTT");
            body.WriteByte(4);                 // protocol level 3.1.1
            body.WriteByte(flags);
            body.WriteByte((byte)(keepAlive >> 8)); body.WriteByte((byte)keepAlive);
            WriteString(body, "winislands-" + Guid.NewGuid().ToString("N")[..8]);
            WriteString(body, _availabilityTopic);   // will topic
            WriteString(body, "offline");            // will payload
            if (!string.IsNullOrEmpty(_user)) WriteString(body, _user);
            if (!string.IsNullOrEmpty(_password)) WriteString(body, _password);

            stream.Write(Wrap(0x10, body.ToArray()));
            stream.Flush();

            var ack = ReadPacket(stream) ?? throw new IOException("no CONNACK");
            if ((ack[0] >> 4) != 2 || ack.Length < 3 || ack[2] != 0)
                throw new IOException($"MQTT CONNACK rejected (len {ack.Length}, code {(ack.Length >= 3 ? ack[2] : 255)}, bytes {Convert.ToHexString(ack)})");

            _client = client;
            _stream = stream;
            _connected = true;

            WritePacket(BuildSubscribe(_commandTopic));
            WritePacket(BuildPublish(_availabilityTopic, "online", retain: true));
            foreach (var kv in _retained)
                WritePacket(BuildPublish(kv.Key, kv.Value, retain: true));
            AppLogger.Info($"MQTT connected to {_host}:{_port}");
            LastError = "";

            StartKeepAlive(keepAlive, ct);
        }
        catch
        {
            try { client.Dispose(); } catch { }
            throw;
        }
    }

    private void StartKeepAlive(ushort keepAliveSeconds, CancellationToken ct)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(5, keepAliveSeconds / 2.0));
        _ = Task.Run(async () =>
        {
            var ping = new byte[] { 0xC0, 0x00 };
            while (!ct.IsCancellationRequested && _connected)
            {
                try { await Task.Delay(interval, ct).ConfigureAwait(false); } catch { break; }
                if (!_connected) break;
                try
                {
                    lock (_writeGate)
                    {
                        var s = _stream;
                        if (s is null) break;
                        s.Write(ping, 0, ping.Length);
                        s.Flush();
                    }
                }
                catch { break; }
            }
        }, ct);
    }

    public void Publish(string topic, string payload, bool retain = false)
    {
        if (retain) _retained[topic] = payload;
        if (!IsConnected) return;
        try { WritePacket(BuildPublish(topic, payload, retain)); }
        catch (Exception ex) { AppLogger.Warn($"MQTT publish failed: {ex.Message}"); }
    }

    private byte[] BuildPublish(string topic, string payload, bool retain)
    {
        using var body = new MemoryStream();
        WriteString(body, topic);
        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        body.Write(payloadBytes);
        var header = (byte)(0x30 | (retain ? 1 : 0));
        return Wrap(header, body.ToArray());
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        await Task.Yield();
        var stream = _stream ?? throw new IOException("no stream");
        while (!ct.IsCancellationRequested && _connected)
        {
            var packet = ReadPacket(stream);
            if (packet is null) throw new IOException("broker closed the connection");
            var type = packet[0] >> 4;
            if (type == 3) ParsePublish(packet);
        }
    }

    private void ParsePublish(byte[] packet)
    {
        // ReadPacket stores [header, body...]; the remaining-length bytes are already consumed.
        var offset = 1;
        if (offset + 2 > packet.Length) return;
        var topicLen = (packet[offset] << 8) | packet[offset + 1];
        offset += 2;
        if (offset + topicLen > packet.Length) return;
        var topic = Encoding.UTF8.GetString(packet, offset, topicLen);
        offset += topicLen;
        if (((packet[0] >> 1) & 3) > 0) offset += 2;
        if (offset > packet.Length) return;
        var payload = Encoding.UTF8.GetString(packet, offset, packet.Length - offset);
        if (string.Equals(topic, _commandTopic, StringComparison.Ordinal))
            _ = Task.Run(() => _onMessage(payload));
    }

    private byte[] BuildSubscribe(string topic)
    {
        using var body = new MemoryStream();
        var id = _packetId++;
        body.WriteByte((byte)(id >> 8)); body.WriteByte((byte)id);
        WriteString(body, topic);
        body.WriteByte(0);
        return Wrap(0x82, body.ToArray());
    }

    private void WritePacket(byte[] packet)
    {
        lock (_writeGate)
        {
            var s = _stream ?? throw new IOException("not connected");
            s.Write(packet, 0, packet.Length);
            s.Flush();
        }
    }

    private static byte[] Wrap(byte header, byte[] body)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(header);
        WriteRemainingLength(ms, body.Length);
        ms.Write(body);
        return ms.ToArray();
    }

    private static void WriteRemainingLength(Stream s, int length)
    {
        do
        {
            var b = (byte)(length % 128);
            length /= 128;
            if (length > 0) b |= 0x80;
            s.WriteByte(b);
        } while (length > 0);
    }

    private static int ReadRemainingLength(Stream s)
    {
        var multiplier = 1; var value = 0; byte b;
        do
        {
            var raw = s.ReadByte();
            if (raw < 0) throw new EndOfStreamException();
            b = (byte)raw;
            value += (b & 127) * multiplier;
            multiplier *= 128;
            if (multiplier > 128 * 128 * 128) throw new IOException("invalid MQTT length");
        } while ((b & 128) != 0);
        return value;
    }

    private static byte[]? ReadPacket(NetworkStream stream)
    {
        var first = stream.ReadByte();
        if (first < 0) return null;
        var len = ReadRemainingLength(stream);
        var packet = new byte[1 + len];
        packet[0] = (byte)first;
        var read = 0;
        while (read < len)
        {
            var n = stream.Read(packet, 1 + read, len - read);
            if (n <= 0) throw new EndOfStreamException();
            read += n;
        }
        return packet;
    }

    private static void WriteString(Stream s, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        s.WriteByte((byte)(bytes.Length >> 8));
        s.WriteByte((byte)bytes.Length);
        s.Write(bytes);
    }

    private void DisposeClient()
    {
        try { _stream?.Dispose(); } catch { }
        try { _client?.Dispose(); } catch { }
        _stream = null; _client = null;
    }

    public void Dispose()
    {
        _connected = false;
        try { _cts?.Cancel(); } catch { }
        DisposeClient();
        _cts?.Dispose();
        _cts = null;
    }
}
