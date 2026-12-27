using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
namespace Eychi.Services;

/// <summary>A Chrome DevTools command failed (the browser said no, the page went away, or it did not answer in time).</summary>
public class CdpException(string message, int code = 0) : ToolException(message)
{
    public int Code { get; } = code;
    /// <summary>The page navigated or closed while the command ran. Normal during a click that opens a new page: callers wait and look again.</summary>
    public bool ContextLost => Message.Contains("Execution context was destroyed", StringComparison.Ordinal)
        || Message.Contains("Cannot find context", StringComparison.Ordinal)
        || Message.Contains("Inspected target navigated", StringComparison.Ordinal)
        || Message.Contains("Target closed", StringComparison.Ordinal)
        || Message.Contains("No frame", StringComparison.Ordinal)
        || Message.Contains("Cannot find default execution context", StringComparison.Ordinal);
}

/// <summary>One live DevTools connection to one page. The real one is <see cref="CdpSocket"/>; tests plug in a fake.</summary>
public interface ICdp : IDisposable
{
    bool Connected { get; }
    /// <summary>Browser events (method name, params). Handlers run on the receive thread: they must be quick and must not wait for a command.</summary>
    event Action<string, JsonElement>? Event;
    /// <summary>Runs one command and returns its "result" object.</summary>
    Task<JsonElement> Call(string method, object? args = null, CancellationToken ct = default, int timeoutMs = 15000);
}

/// <summary>
/// DevTools over one WebSocket that stays open: commands are matched to answers by id, and events (dialogs, network) are delivered as they happen.
/// (The first version opened a new socket per command; that cannot see events, so it could not notice a dialog or know when a page was quiet.)
/// </summary>
public sealed class CdpSocket : ICdp
{
    private readonly ClientWebSocket _ws = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly SemaphoreSlim _send = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private int _id;
    private Task? _pump;

    public event Action<string, JsonElement>? Event;
    public bool Connected => _ws.State == WebSocketState.Open;

    public static async Task<CdpSocket> Connect(string url, CancellationToken ct)
    {
        var s = new CdpSocket();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await s._ws.ConnectAsync(new Uri(url), timeout.Token);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or HttpRequestException)
        {
            s.Dispose();
            ct.ThrowIfCancellationRequested();
            throw new CdpException("Could not connect to the browser page: " + e.Message);
        }
        s._pump = Task.Run(s.Pump);
        return s;
    }

    private async Task Pump()
    {
        var buf = new byte[64 * 1024];
        try
        {
            while (_ws.State == WebSocketState.Open && !_stop.IsCancellationRequested)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = await _ws.ReceiveAsync(buf, _stop.Token);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    ms.Write(buf, 0, r.Count);
                } while (!r.EndOfMessage);

                JsonDocument doc;
                try { doc = JsonDocument.Parse(ms.ToArray()); }
                catch (JsonException) { continue; } // one broken message must not end the connection
                using (doc)
                {
                    var root = doc.RootElement;
                    if (root.TryGetProperty("id", out var idEl) && idEl.TryGetInt32(out var id))
                    {
                        if (!_pending.TryRemove(id, out var tcs)) continue;
                        if (root.TryGetProperty("error", out var err))
                        {
                            int code = err.TryGetProperty("code", out var c) && c.TryGetInt32(out var ci) ? ci : 0;
                            var msg = err.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                            if (err.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String) msg += " (" + data.GetString() + ")";
                            tcs.TrySetException(new CdpException($"CDP {code}: {msg}", code));
                        }
                        else tcs.TrySetResult(root.TryGetProperty("result", out var res) ? res.Clone() : EmptyObject);
                    }
                    else if (root.TryGetProperty("method", out var method))
                    {
                        var p = root.TryGetProperty("params", out var pe) ? pe.Clone() : EmptyObject;
                        try { Event?.Invoke(method.GetString() ?? "", p); }
                        catch (Exception e) { Diagnostics.Swallowed("browser event " + method.GetString(), e); /* a handler must never end the receive loop */ }
                    }
                }
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            if (!_stop.IsCancellationRequested) Diagnostics.Swallowed("browser connection lost", e);
        }
        finally
        {
            var gone = new CdpException("Target closed: the browser page is gone.");
            foreach (var k in _pending.Keys.ToArray())
                if (_pending.TryRemove(k, out var t)) t.TrySetException(gone);
        }
    }

    private static readonly JsonElement EmptyObject = JsonDocument.Parse("{}").RootElement;

    public async Task<JsonElement> Call(string method, object? args = null, CancellationToken ct = default, int timeoutMs = 15000)
    {
        if (!Connected) throw new CdpException("Target closed: the browser page is gone.");
        int id = Interlocked.Increment(ref _id);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = args ?? new { } });
            await _send.WaitAsync(ct);
            try { await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct); }
            finally { _send.Release(); }
            return await tcs.Task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs), ct);
        }
        catch (TimeoutException) { throw new CdpException($"The page did not answer {method} within {timeoutMs / 1000} s (a dialog may be open, or the page is busy)."); }
        catch (WebSocketException e) { throw new CdpException("Target closed: " + e.Message); }
        finally { _pending.TryRemove(id, out _); }
    }

    public void Dispose()
    {
        try { _stop.Cancel(); } catch { }
        try { _ws.Dispose(); } catch { }
    }
}
