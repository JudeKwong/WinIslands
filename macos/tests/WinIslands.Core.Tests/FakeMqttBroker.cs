using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace WinIslands.Tests;

/// <summary>
/// Minimal in-process MQTT 3.1.1 broker for integration tests: accepts CONNECT,
/// SUBSCRIBE and PINGREQ, and records every PUBLISH (topic + payload).
/// </summary>
internal sealed class FakeMqttBroker : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly ConcurrentDictionary<string, string> _retained = new();
    private readonly ConcurrentQueue<(string Topic, string Payload, bool Retain)> _published = new();
    private int _connections;
    private int _disconnects;

    public FakeMqttBroker()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public int Port { get; }
    public int Connections => Volatile.Read(ref _connections);
    public int Disconnects => Volatile.Read(ref _disconnects);
    public IReadOnlyList<(string Topic, string Payload, bool Retain)> Published => _published.ToArray();

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { break; }
            Interlocked.Increment(ref _connections);
            _ = Task.Run(() => HandleClientAsync(client));
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        try
        {
            using (client)
            using (var stream = client.GetStream())
            {
                while (!_cts.IsCancellationRequested)
                {
                    var packet = await ReadPacketAsync(stream, _cts.Token);
                    if (packet is null) break;
                    switch (packet[0] >> 4)
                    {
                        case 1: // CONNECT
                            await stream.WriteAsync(new byte[] { 0x20, 0x02, 0x00, 0x00 }, _cts.Token);
                            break;
                        case 8: // SUBSCRIBE
                            var idHigh = packet.Length > 2 ? packet[1] : (byte)0;
                            var idLow = packet.Length > 2 ? packet[2] : (byte)0;
                            await stream.WriteAsync(new byte[] { 0x90, 0x03, idHigh, idLow, 0x00 }, _cts.Token);
                            break;
                        case 12: // PINGREQ
                            await stream.WriteAsync(new byte[] { 0xD0, 0x00 }, _cts.Token);
                            break;
                        case 3: // PUBLISH
                            RecordPublish(packet);
                            break;
                    }
                }
            }
        }
        catch { /* test broker: client went away */ }
        finally { Interlocked.Increment(ref _disconnects); }
    }

    private void RecordPublish(byte[] packet)
    {
        var offset = 1;
        if (offset + 2 > packet.Length) return;
        var topicLen = (packet[offset] << 8) | packet[offset + 1];
        offset += 2;
        if (offset + topicLen > packet.Length) return;
        var topic = Encoding.UTF8.GetString(packet, offset, topicLen);
        offset += topicLen;
        var qos = (packet[0] >> 1) & 3;
        if (qos > 0) offset += 2;
        if (offset > packet.Length) return;
        var payload = Encoding.UTF8.GetString(packet, offset, packet.Length - offset);
        var retain = (packet[0] & 1) != 0;
        _published.Enqueue((topic, payload, retain));
        if (retain) _retained[topic] = payload;
    }

    public async Task<bool> WaitForConnectionsAsync(int count, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (Connections >= count) return true;
            await Task.Delay(25);
        }
        return false;
    }

    public async Task<(string Topic, string Payload, bool Retain)?> WaitForTopicAsync(string topic, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            var match = _published.FirstOrDefault(p => p.Topic == topic);
            if (match.Topic is not null) return match;
            await Task.Delay(25);
        }
        return null;
    }

    public async Task<bool> WaitForDisconnectAsync(int count, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (Disconnects >= count) return true;
            await Task.Delay(25);
        }
        return false;
    }

    private static async Task<byte[]?> ReadPacketAsync(NetworkStream stream, CancellationToken ct)
    {
        var first = new byte[1];
        if (await stream.ReadAsync(first, ct) <= 0) return null;
        var multiplier = 1;
        var length = 0;
        while (true)
        {
            var one = new byte[1];
            if (await stream.ReadAsync(one, ct) <= 0) return null;
            length += (one[0] & 127) * multiplier;
            if ((one[0] & 128) == 0) break;
            multiplier *= 128;
            if (multiplier > 128 * 128 * 128) throw new InvalidDataException("bad MQTT length");
        }
        var body = new byte[length];
        var read = 0;
        while (read < length)
        {
            var n = await stream.ReadAsync(body.AsMemory(read, length - read), ct);
            if (n <= 0) return null;
            read += n;
        }
        var packet = new byte[length + 1];
        packet[0] = first[0];
        Array.Copy(body, 0, packet, 1, length);
        return packet;
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        try { _acceptLoop.Wait(1000); } catch { }
        _cts.Dispose();
    }
}
