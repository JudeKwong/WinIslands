using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WinIslands.Services;

namespace WinIslands.Tests;

/// <summary>#30 Webhook / MQTT / Home Assistant integration behaviour.</summary>
public class IntegrationsServiceTests
{
    private static AppSettings MqttSettings(int port, string baseTopic = "winislands", bool discovery = false) => new()
    {
        MqttEnabled = true,
        MqttHost = "127.0.0.1",
        MqttPort = port,
        MqttBaseTopic = baseTopic,
        HomeAssistantDiscoveryEnabled = discovery,
    };

    [Fact]
    public void Discovery_ListsSensorsAndButtons_WithConfiguredBaseTopic()
    {
        var entries = IntegrationsService.BuildHomeAssistantDiscovery(" /home/win/ ");

        Assert.Equal(9, entries.Count);
        Assert.Contains(entries, e => e.Topic == "homeassistant/sensor/winislands_title/config");
        Assert.Contains(entries, e => e.Topic == "homeassistant/sensor/winislands_active_pushes/config");
        Assert.Contains(entries, e => e.Topic == "homeassistant/binary_sensor/winislands_playing/config");
        Assert.Contains(entries, e => e.Topic == "homeassistant/button/winislands_dnd/config");

        var title = entries.Single(e => e.Topic == "homeassistant/sensor/winislands_title/config");
        using var doc = JsonDocument.Parse(title.Payload);
        var rootEl = doc.RootElement;
        Assert.Equal("winislands_title", rootEl.GetProperty("unique_id").GetString());
        Assert.Equal("home/win/media", rootEl.GetProperty("state_topic").GetString());
        Assert.Equal("{{ value_json.title }}", rootEl.GetProperty("value_template").GetString());
        Assert.Equal("home/win/availability", rootEl.GetProperty("availability").GetProperty("availability_topic").GetString());
        Assert.Equal("WinIslands", rootEl.GetProperty("device").GetProperty("name").GetString());

        var playing = entries.Single(e => e.Topic == "homeassistant/binary_sensor/winislands_playing/config");
        using var playingDoc = JsonDocument.Parse(playing.Payload);
        Assert.Equal("{{ 'ON' if value_json.playing else 'OFF' }}",
            playingDoc.RootElement.GetProperty("value_template").GetString());

        Assert.All(entries, e => Assert.DoesNotContain("//", e.Topic));
        Assert.All(entries, e =>
        {
            using var d = JsonDocument.Parse(e.Payload);
            Assert.True(d.RootElement.TryGetProperty("device", out _));
        });
    }

    [Theory]
    [InlineData("a/#", "winislands")]
    [InlineData("a/+", "winislands")]
    [InlineData("  ", "winislands")]
    [InlineData("home/win", "home/win")]
    public void Discovery_FallsBackForUnsafeOrEmptyTopic(string input, string expected)
    {
        var entries = IntegrationsService.BuildHomeAssistantDiscovery(input);
        Assert.Contains(entries, e => e.Payload.Contains($"\"{expected}/media\"", StringComparison.Ordinal));
    }

    [Fact]
    public void WebhookSignature_MatchesKnownHmacVector()
    {
        var signature = IntegrationsService.ComputeWebhookSignature("key",
            "The quick brown fox jumps over the lazy dog");

        Assert.Equal("sha256=f7bc83f430538424b13298e6aa6fb143ef4d59a14946175997479dbc2d1a3cd8", signature);
        Assert.NotEqual(signature, IntegrationsService.ComputeWebhookSignature("other",
            "The quick brown fox jumps over the lazy dog"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ftp://example.com/hook")]
    [InlineData("not a url")]
    public async Task WebhookTest_RejectsInvalidUrl_WithoutNetwork(string url)
    {
        using var service = new IntegrationsService();
        var result = await service.TestWebhookAsync(new AppSettings { WebhookUrl = url });
        Assert.False(result.Success);
    }

    [Fact]
    public async Task WebhookTest_PostsSignedJson_AndSucceeds()
    {
        var (port, received, server) = await StartOneShotHttpServerAsync("OK");
        try
        {
            using var service = new IntegrationsService();
            var settings = new AppSettings
            {
                WebhookEnabled = true,
                WebhookUrl = $"http://127.0.0.1:{port}/hook",
                WebhookSecret = "s3cret",
            };

            var result = await service.TestWebhookAsync(settings);
            Assert.True(result.Success, result.Message);

            var raw = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var split = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            Assert.True(split > 0);
            var headers = raw[..split];
            var body = raw[(split + 4)..];

            Assert.Contains("POST /hook HTTP/1.1", headers);
            Assert.Contains("X-WinIslands-Event: test", headers);
            var expected = IntegrationsService.ComputeWebhookSignature("s3cret", body);
            Assert.Contains("X-WinIslands-Signature: " + expected, headers);

            using var doc = JsonDocument.Parse(body);
            Assert.Equal("test", doc.RootElement.GetProperty("event").GetString());
        }
        finally
        {
            server.Stop();
        }
    }

    [Fact]
    public async Task Mqtt_ConnectsAndPublishesHomeAssistantDiscovery()
    {
        using var broker = new FakeMqttBroker();
        using var service = new IntegrationsService();

        service.Apply(MqttSettings(broker.Port, "winislands", discovery: true));

        Assert.True(await broker.WaitForConnectionsAsync(1), "MQTT client did not connect");
        var title = await broker.WaitForTopicAsync("homeassistant/sensor/winislands_title/config");
        Assert.NotNull(title);
        Assert.Contains("\"state_topic\":\"winislands/media\"", title!.Value.Payload, StringComparison.Ordinal);
        Assert.NotNull(await broker.WaitForTopicAsync("homeassistant/button/winislands_dnd/config"));
        Assert.True(service.MqttConnected);
        Assert.Equal("", service.MqttLastError);
    }

    [Fact]
    public async Task Mqtt_ReconnectsOnConfigChange_AndDisposesOldConnection()
    {
        using var broker = new FakeMqttBroker();
        using var service = new IntegrationsService();

        service.Apply(MqttSettings(broker.Port, "winislands"));
        Assert.True(await broker.WaitForConnectionsAsync(1));

        service.Apply(MqttSettings(broker.Port, "winislands-two"));
        Assert.True(await broker.WaitForConnectionsAsync(2), "expected a second connection after config change");
        Assert.True(await broker.WaitForDisconnectAsync(1), "old connection was not disposed");

        // Same fingerprint is a no-op: settings polling must not churn the socket.
        service.Apply(MqttSettings(broker.Port, "winislands-two"));
        await Task.Delay(400);
        Assert.Equal(2, broker.Connections);
    }

    [Fact]
    public async Task Mqtt_DisablingClosesConnection()
    {
        using var broker = new FakeMqttBroker();
        using var service = new IntegrationsService();

        service.Apply(MqttSettings(broker.Port));
        Assert.True(await broker.WaitForConnectionsAsync(1));

        service.Apply(new AppSettings { MqttEnabled = false });
        Assert.False(service.MqttConfigured);
        Assert.True(await broker.WaitForDisconnectAsync(1), "connection stayed open after disabling MQTT");
    }

    [Fact]
    public async Task Mqtt_TestConnection_ReportsSuccess()
    {
        using var broker = new FakeMqttBroker();
        using var service = new IntegrationsService();

        var result = await service.TestMqttAsync(MqttSettings(broker.Port));
        Assert.True(result.Success, result.Message);
    }

    [Fact]
    public async Task Mqtt_TestConnection_ReportsDisabled()
    {
        using var service = new IntegrationsService();
        var result = await service.TestMqttAsync(new AppSettings { MqttEnabled = false });
        Assert.False(result.Success);
        Assert.Contains("disabled", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static Task<(int Port, TaskCompletionSource<string> Received, TcpListener Server)> StartOneShotHttpServerAsync(string responseBody)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        _ = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                var buffer = new MemoryStream();
                var one = new byte[1];
                var headerEnd = -1;
                while (headerEnd < 0)
                {
                    if (await stream.ReadAsync(one) <= 0) break;
                    buffer.WriteByte(one[0]);
                    var bytes = buffer.GetBuffer();
                    if (buffer.Length >= 4 && bytes[buffer.Length - 4] == '\r' && bytes[buffer.Length - 3] == '\n'
                        && bytes[buffer.Length - 2] == '\r' && bytes[buffer.Length - 1] == '\n')
                        headerEnd = (int)buffer.Length - 4;
                }

                var headerText = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, headerEnd < 0 ? (int)buffer.Length : headerEnd);
                var length = 0;
                foreach (var line in headerText.Split("\r\n"))
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        int.TryParse(line["Content-Length:".Length..].Trim(), out length);

                var body = new byte[length];
                var read = 0;
                while (read < length)
                {
                    var n = await stream.ReadAsync(body.AsMemory(read, length - read));
                    if (n <= 0) break;
                    read += n;
                }

                var full = headerText + "\r\n\r\n" + Encoding.UTF8.GetString(body);
                received.TrySetResult(full);

                var response = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: {responseBody.Length}\r\nConnection: close\r\n\r\n{responseBody}");
                await stream.WriteAsync(response);
                await stream.FlushAsync();
            }
            catch (Exception ex)
            {
                received.TrySetException(ex);
            }
        });

        return Task.FromResult((port, received, listener));
    }
}
