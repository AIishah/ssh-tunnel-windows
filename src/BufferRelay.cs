using System.Net;
using System.Net.Sockets;

namespace SshTunnel;

/// <summary>
/// sing-box has no socket buffer options, so when custom buffers are enabled it connects
/// to this loopback relay, which opens the real socket with the requested sizes.
/// SSH is still end-to-end between sing-box and the server.
/// </summary>
sealed class BufferRelay : IDisposable
{
    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _cts = new();
    readonly IPEndPoint _server;
    readonly int _send, _receive;

    public int Port { get; }

    public BufferRelay(IPEndPoint server, int send, int receive)
    {
        (_server, _send, _receive) = (server, send, receive);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptAsync();
    }

    async Task AcceptAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
                _ = PipeAsync(await _listener.AcceptSocketAsync(_cts.Token));
        }
        catch (Exception) when (_cts.IsCancellationRequested) { }
    }

    async Task PipeAsync(Socket local)
    {
        using var _ = local;
        using var remote = new Socket(_server.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
        { SendBufferSize = _send, ReceiveBufferSize = _receive };
        try
        {
            await remote.ConnectAsync(_server, _cts.Token);
            await Task.WhenAny(CopyAsync(local, remote), CopyAsync(remote, local));
        }
        catch (Exception e) when (e is SocketException or IOException or OperationCanceledException) { }
    }

    async Task CopyAsync(Socket from, Socket to)
    {
        await using var input = new NetworkStream(from);
        await using var output = new NetworkStream(to);
        await input.CopyToAsync(output, _cts.Token);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
    }
}
