using System.IO.Pipes;
using System.Text;

namespace WinIslands.Services;

/// <summary>
/// Enforces a single running instance. The first instance owns a named mutex and serves
/// a small named pipe; later instances send "show" through the pipe (so clicking the exe
/// again reveals the island) and then exit.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    // 正常运行时固定名称；设置 WINISLANDS_TEST_INSTANCE 时使用独立命名，便于在不干扰
    // 用户正在运行的实例的情况下做 UI/冒烟测试。
    private static string InstanceSuffix
    {
        get
        {
            var v = Environment.GetEnvironmentVariable("WINISLANDS_TEST_INSTANCE");
            return string.IsNullOrWhiteSpace(v) ? string.Empty : "_test_" + v;
        }
    }
    private static string MutexName => @"Local\WinIslands_SingleInstance" + InstanceSuffix;
    private static string PipeName => "WinIslands" + InstanceSuffix;

    private Mutex? _mutex;
    private CancellationTokenSource _cts = new();

    /// <summary>True when this process is the first (owner) instance.</summary>
    public bool IsFirstInstance { get; private set; }

    /// <summary>Raised when another instance asked us to show the island.</summary>
    public event EventHandler? ShowRequested;

    /// <summary>Raised when another instance asked us to open the settings window.</summary>
    public event EventHandler? SettingsRequested;

    private string _request = "show";

    public bool TryAcquire()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        IsFirstInstance = createdNew;
        if (!createdNew)
        {
            NotifyFirstInstance(_request);
            _mutex.Dispose();
            _mutex = null;
            return false;
        }

        _ = ServePipeAsync();
        return true;
    }

    /// <summary>Command sent to a running instance on the next launch attempt.</summary>
    public string Request
    {
        get => _request;
        set => _request = string.IsNullOrWhiteSpace(value) ? "show" : value.Trim();
    }

    private static void NotifyFirstInstance(string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.Asynchronous);
            client.Connect(1000);
            var bytes = Encoding.UTF8.GetBytes(command);
            client.Write(bytes, 0, bytes.Length);
        }
        catch
        {
            // First instance may not be listening yet; nothing else to do.
        }
    }

    private async Task ServePipeAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(_cts.Token);
                var buffer = new byte[16];
                var read = await server.ReadAsync(buffer, 0, buffer.Length, _cts.Token);
                var command = read > 0 ? Encoding.UTF8.GetString(buffer, 0, read).Trim() : "show";
                if (command.Equals("settings", StringComparison.OrdinalIgnoreCase))
                    SettingsRequested?.Invoke(this, EventArgs.Empty);
                else
                    ShowRequested?.Invoke(this, EventArgs.Empty);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(200, CancellationToken.None);
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
        _mutex?.Dispose();
        _mutex = null;
    }
}
