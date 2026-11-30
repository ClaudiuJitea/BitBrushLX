using System.Net.Sockets;
using System.Text;
using Avalonia.Threading;

namespace BitBrush.App.Services;

/// <summary>
/// Unix-domain single-instance channel: the first process listens, later invocations forward their file
/// arguments and exit. The socket lives under the XDG runtime dir (or /tmp). ADR-0007.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly string _socketPath;
    private Socket? _listener;
    private CancellationTokenSource? _cts;

    public SingleInstance()
    {
        string runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? Path.GetTempPath();
        _socketPath = Path.Combine(runtime, $"bitbrushlx-{Environment.UserName}.sock");
    }

    public event Action<IReadOnlyList<string>>? FilesReceived;

    /// <summary>Returns true when this process owns the instance (or when a stale socket was replaced).</summary>
    public bool TryAcquire(IReadOnlyList<string> files)
    {
        if (TrySend(files)) return false;
        try { if (File.Exists(_socketPath)) File.Delete(_socketPath); } catch (IOException) { }
        try
        {
            _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _listener.Bind(new UnixDomainSocketEndPoint(_socketPath));
            _listener.Listen(4);
        }
        catch (SocketException)
        {
            return true;
        }
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
        return true;
    }

    private bool TrySend(IReadOnlyList<string> files)
    {
        if (!File.Exists(_socketPath)) return false;
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.Connect(new UnixDomainSocketEndPoint(_socketPath));
            string payload = string.Join('\n', files);
            socket.Send(Encoding.UTF8.GetBytes(payload));
            return true;
        }
        catch (SocketException) { return false; }
        catch (IOException) { return false; }
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listener is not null)
        {
            Socket client;
            try { client = await _listener.AcceptAsync(token); }
            catch (OperationCanceledException) { return; }
            catch (SocketException) { return; }
            _ = Task.Run(async () =>
            {
                using (client)
                {
                    var buffer = new byte[64 * 1024];
                    int read = await client.ReceiveAsync(buffer, token);
                    if (read <= 0) return;
                    var text = Encoding.UTF8.GetString(buffer, 0, read);
                    var files = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    Dispatcher.UIThread.Post(() => FilesReceived?.Invoke(files));
                }
            }, token);
        }
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
        _cts?.Dispose();
        _cts = null;
        _listener?.Dispose();
        _listener = null;
        try { if (File.Exists(_socketPath)) File.Delete(_socketPath); } catch (IOException) { }
    }
}
