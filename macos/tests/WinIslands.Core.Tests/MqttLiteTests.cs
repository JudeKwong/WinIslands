using System.Net;
using System.Net.Sockets;
using System.Text;
using WinIslands.Services;

namespace WinIslands.Tests;

/// <summary>MQTT 3.1.1 client against an in-process fake broker (Home Assistant integration baseline).</summary>
public class MqttLiteTests
{
    [Fact]
    public async Task Client_Connects_Subscribes_Publishes_And_Receives_Commands()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = new List<string>();
        var command = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var brokerLog = new List<string>();
        var brokerGate = new object();

        // 假 broker 不在后台任务里断言（断言异常会静默丢失并导致偶发失败），只记录日志，最后在主线程断言。
        var broker = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var subscribed = false;
                var sentCommand = false;

                while (true)
                {
                    var packet = await ReadPacketAsync(stream);
                    if (packet is null) break;
                    var type = packet[0] >> 4;
                    lock (brokerGate) brokerLog.Add("TYPE " + type);

                    switch (type)
                    {
                        case 1: // CONNECT -> CONNACK
                            if (!Encoding.UTF8.GetString(packet).Contains("winislands", StringComparison.Ordinal))
                                lock (brokerGate) brokerLog.Add("CONNECT without client id");
                            await stream.WriteAsync(new byte[] { 0x20, 0x02, 0x00, 0x00 });
                            break;

                        case 8: // SUBSCRIBE -> SUBACK（用包内报文标识符回执）
                            subscribed = true;
                            // ReadPacketAsync 已去掉剩余长度字节，包体从下标 1 开始：报文标识符在 [1],[2]。
                            var idHigh = packet.Length > 2 ? packet[1] : (byte)0;
                            var idLow = packet.Length > 2 ? packet[2] : (byte)0;
                            await stream.WriteAsync(new byte[] { 0x90, 0x03, idHigh, idLow, 0x00 });
                            break;

                        case 12: // PINGREQ -> PINGRESP
                            await stream.WriteAsync(new byte[] { 0xD0, 0x00 });
                            break;

                        case 3: // PUBLISH
                            string topic;
                            try { topic = ParseTopic(packet); }
                            catch (Exception ex)
                            {
                                lock (brokerGate) brokerLog.Add("PARSE " + Convert.ToHexString(packet) + " => " + ex.Message);
                                break;
                            }
                            lock (brokerGate) received.Add(topic);
                            // 收到客户端主动发布的 status（而不是连接时的 availability）后再下发命令，避免时序竞态。
                            if (sentCommand || !subscribed) break;
                            if (topic == "winislands/status" && ParsePayload(packet) is { Length: > 0 })
                            {
                                await stream.WriteAsync(BuildPublish("winislands/command", "toggle-dnd"));
                                sentCommand = true;
                            }
                            break;

                        case 14: // DISCONNECT
                            return;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException)
            {
                lock (brokerGate) brokerLog.Add("BROKER IO " + ex.GetType().Name + ": " + ex.Message);
            }
            catch (Exception ex)
            {
                lock (brokerGate) brokerLog.Add("BROKER ERR " + ex.GetType().Name + ": " + ex.Message);
            }
        });

        using var mqtt = new MqttLite("127.0.0.1", port, "", "", "winislands", "winislands/command",
            msg => command.TrySetResult(msg));
        mqtt.Start();

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && !mqtt.IsConnected) await Task.Delay(25);
        Assert.True(mqtt.IsConnected,
            "client should report connected; last error = " + mqtt.LastError + "; broker log = " + string.Join(" | ", brokerLog));

        mqtt.Publish("winislands/status", "{\"app\":\"WinIslands\"}", retain: true);
        var got = await Task.WhenAny(command.Task, Task.Delay(5000));
        Assert.True(ReferenceEquals(command.Task, got),
            "expected a command within 5s; broker log = " + string.Join(" | ", brokerLog));
        Assert.Equal("toggle-dnd", await command.Task);

        // broker 在另一个线程读包，稍等它把 status 记进 received 再断言。
        var statusDeadline = DateTime.UtcNow.AddSeconds(3);
        bool statusSeen;
        while (true)
        {
            lock (brokerGate) statusSeen = received.Contains("winislands/status");
            if (statusSeen || DateTime.UtcNow >= statusDeadline) break;
            await Task.Delay(20);
        }
        Assert.True(statusSeen,
            "broker should have received winislands/status; broker log = " + string.Join(" | ", brokerLog));

        mqtt.Dispose();
        listener.Stop();
        await Task.WhenAny(broker, Task.Delay(3000));
    }

    private static async Task<byte[]?> ReadPacketAsync(NetworkStream stream)
    {
        var header = new byte[1];
        if (await stream.ReadAsync(header) == 0) return null;
        var multiplier = 1;
        var length = 0;
        while (true)
        {
            var b = new byte[1];
            if (await stream.ReadAsync(b) == 0) return null;
            length += (b[0] & 127) * multiplier;
            if ((b[0] & 128) == 0) break;
            multiplier *= 128;
            if (multiplier > 128 * 128 * 128) throw new IOException("malformed remaining length");
        }
        var body = new byte[length];
        var read = 0;
        while (read < length)
        {
            var n = await stream.ReadAsync(body.AsMemory(read, length - read));
            if (n == 0) return null;
            read += n;
        }
        var packet = new byte[1 + length];
        packet[0] = header[0];
        Buffer.BlockCopy(body, 0, packet, 1, length);
        return packet;
    }

    private static readonly byte[] Empty = Array.Empty<byte>();

    private static byte[] BuildPublish(string topic, string payload)
    {
        var topicBytes = Encoding.UTF8.GetBytes(topic);
        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        var body = new List<byte>();
        body.Add((byte)(topicBytes.Length >> 8));
        body.Add((byte)topicBytes.Length);
        body.AddRange(topicBytes);
        body.AddRange(payloadBytes);
        var packet = new List<byte> { 0x30 };
        var len = body.Count;
        do
        {
            var b = (byte)(len % 128);
            len /= 128;
            if (len > 0) b |= 0x80;
            packet.Add(b);
        } while (len > 0);
        packet.AddRange(body);
        return packet.ToArray();
    }

    // ReadPacketAsync stores [header, body...]; the remaining-length bytes are already consumed.
    private static int BodyOffset(byte[] packet) => 1;

    private static string ParseTopic(byte[] packet)
    {
        var offset = BodyOffset(packet);
        var len = (packet[offset] << 8) | packet[offset + 1];
        return Encoding.UTF8.GetString(packet, offset + 2, len);
    }

    private static string ParsePayload(byte[] packet)
    {
        var offset = BodyOffset(packet);
        var len = (packet[offset] << 8) | packet[offset + 1];
        offset += 2 + len;
        return offset >= packet.Length ? "" : Encoding.UTF8.GetString(packet, offset, packet.Length - offset);
    }
}
