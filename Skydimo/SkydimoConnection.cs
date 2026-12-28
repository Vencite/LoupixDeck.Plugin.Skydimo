using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;

namespace LoupixDeck.Plugin.Skydimo.Skydimo;

/// <summary>One JSON-RPC connection to skydimo-core.</summary>
internal sealed class SkydimoConnection : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private readonly ClientWebSocket _socket = new();
    private readonly CancellationTokenSource _closed = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly SemaphoreSlim _send = new(1, 1);
    private int _id;

    public static async Task<SkydimoConnection> OpenAsync(int port, CancellationToken token)
    {
        var connection = new SkydimoConnection();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(Timeout);
            await connection._socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), timeout.Token).ConfigureAwait(false);
            _ = connection.ReceiveAsync();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public async Task<JsonElement> CallAsync(string method, object? parameters = null)
    {
        int id = Interlocked.Increment(ref _id);
        var reply = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = reply;
        try
        {
            byte[] request = JsonSerializer.SerializeToUtf8Bytes(new { jsonrpc = "2.0", method, @params = parameters ?? new { }, id });
            await _send.WaitAsync(_closed.Token).ConfigureAwait(false);
            try { await _socket.SendAsync(request, WebSocketMessageType.Text, true, _closed.Token).ConfigureAwait(false); }
            finally { _send.Release(); }
            return await reply.Task.WaitAsync(Timeout, _closed.Token).ConfigureAwait(false);
        }
        finally { _pending.TryRemove(id, out _); }
    }

    private async Task ReceiveAsync()
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        try
        {
            while (true)
            {
                message.SetLength(0);
                ValueWebSocketReceiveResult part;
                do
                {
                    part = await _socket.ReceiveAsync(buffer.AsMemory(), _closed.Token).ConfigureAwait(false);
                    if (part.MessageType == WebSocketMessageType.Close) return;
                    message.Write(buffer, 0, part.Count);
                } while (!part.EndOfMessage);
                Complete(message.GetBuffer().AsMemory(0, (int)message.Length));
            }
        }
        catch (Exception) { /* A broken connection fails the pending calls below; the client reconnects. */ }
        finally { _closed.Cancel(); }
    }

    // Skydimo also pushes events here (LED frames, window titles). They are dropped unread: brightness changes
    // raise no event, so the client polls anyway.
    private void Complete(ReadOnlyMemory<byte> json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("id", out var id) || !id.TryGetInt32(out int key) || !_pending.TryRemove(key, out var reply)) return;
        if (root.TryGetProperty("error", out var error)) reply.TrySetException(new InvalidOperationException("Skydimo: " + error.GetRawText()));
        else reply.TrySetResult(root.TryGetProperty("result", out var result) ? result.Clone() : default);
    }

    public void Dispose()
    {
        _closed.Cancel();
        _socket.Dispose();
    }
}
