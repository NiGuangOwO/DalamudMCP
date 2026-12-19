using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DalamudMCP.Mcp;

/// <summary>
/// A parsed HTTP/1.1 request plus the connection it arrived on.
/// The handler owning this context must either call <see cref="WriteResponseAsync"/>
/// / <see cref="WriteJsonAsync"/>, or <see cref="BeginEventStreamAsync"/> for SSE.
/// </summary>
public sealed class HttpContext
{
    public required string Method { get; init; }
    public required string Path { get; init; }
    public required string RawQuery { get; init; }
    public required Dictionary<string, string> Headers { get; init; }
    public required byte[] Body { get; init; }
    public required NetworkStream Stream { get; init; }
    public required string RemoteEndPoint { get; init; }
    public bool KeepAlive { get; set; } = true;

    /// <summary>Set once any response bytes have been written for this request.</summary>
    public bool ResponseStarted { get; private set; }

    /// <summary>
    /// Set by a handler that will close the socket after this response even though the
    /// request allowed keep-alive. The response head must then advertise the close:
    /// a client told "keep-alive" that later finds the socket gone sends its next
    /// request into a dead pooled connection and fails with WSAECONNABORTED (10053).
    /// </summary>
    public bool CloseAfterResponse { get; set; }

    private readonly SemaphoreSlim writeLock = new(1, 1);

    public string BodyText => Body.Length == 0 ? string.Empty : Encoding.UTF8.GetString(Body);

    public string Header(string name) => Headers.TryGetValue(name, out var v) ? v : string.Empty;

    public string? QueryParam(string name)
    {
        if (string.IsNullOrEmpty(RawQuery)) return null;
        foreach (var pair in RawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq < 0)
            {
                if (string.Equals(Uri.UnescapeDataString(pair), name, StringComparison.OrdinalIgnoreCase)) return string.Empty;
                continue;
            }

            if (string.Equals(Uri.UnescapeDataString(pair[..eq]), name, StringComparison.OrdinalIgnoreCase))
                return Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
        }

        return null;
    }

    public async Task WriteResponseAsync(
        int status,
        string reason,
        string contentType,
        byte[] payload,
        IEnumerable<KeyValuePair<string, string>>? extraHeaders = null,
        CancellationToken ct = default)
    {
        await writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var head = new StringBuilder();
            head.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
            head.Append("Content-Type: ").Append(contentType).Append("\r\n");
            head.Append("Content-Length: ").Append(payload.Length).Append("\r\n");
            if (extraHeaders is not null)
                foreach (var h in extraHeaders) head.Append(h.Key).Append(": ").Append(h.Value).Append("\r\n");
            head.Append("Connection: ").Append(KeepAlive && !CloseAfterResponse ? "keep-alive" : "close").Append("\r\n");
            head.Append("\r\n");

            var headBytes = Encoding.ASCII.GetBytes(head.ToString());
            await Stream.WriteAsync(headBytes, ct).ConfigureAwait(false);
            if (payload.Length > 0) await Stream.WriteAsync(payload, ct).ConfigureAwait(false);
            await Stream.FlushAsync(ct).ConfigureAwait(false);
            ResponseStarted = true;
        }
        finally
        {
            writeLock.Release();
        }
    }

    public Task WriteJsonAsync(string json, int status = 200, string reason = "OK", CancellationToken ct = default) =>
        WriteResponseAsync(status, reason, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), null, ct);

    public Task WriteTextAsync(string text, int status = 200, string reason = "OK", CancellationToken ct = default) =>
        WriteResponseAsync(status, reason, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text), null, ct);

    public Task WriteEmptyAsync(int status, string reason, CancellationToken ct = default) =>
        WriteResponseAsync(status, reason, "text/plain; charset=utf-8", Array.Empty<byte>(), null, ct);

    /// <summary>
    /// Opens a <c>text/event-stream</c> response. After this returns, call
    /// <see cref="SendEventAsync"/> to push messages. The connection must stay open
    /// until the returned token source is cancelled.
    /// </summary>
    public async Task SendEventAsync(string? eventName, string data, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(eventName)) sb.Append("event: ").Append(eventName).Append('\n');
        foreach (var line in data.Split('\n')) sb.Append("data: ").Append(line).Append('\n');
        sb.Append('\n');

        // An event stream is framed with chunked transfer-encoding, so every SSE
        // payload must be wrapped in a chunk or the client sees framing garbage.
        await WriteChunkAsync(Encoding.UTF8.GetBytes(sb.ToString()), ct).ConfigureAwait(false);
    }

    /// <summary>Writes the terminating zero-length chunk of a chunked response.</summary>
    public async Task EndChunkedResponseAsync(CancellationToken ct = default)
    {
        await writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await Stream.WriteAsync(Encoding.ASCII.GetBytes("0\r\n\r\n"), ct).ConfigureAwait(false);
            await Stream.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (IOException) { /* client already gone */ }
        catch (ObjectDisposedException) { /* client already gone */ }
        finally
        {
            writeLock.Release();
        }
    }

    public async Task BeginEventStreamAsync(
        int status = 200,
        IEnumerable<KeyValuePair<string, string>>? extraHeaders = null,
        CancellationToken ct = default)
    {
        await writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var head = new StringBuilder();
            head.Append("HTTP/1.1 ").Append(status).Append(" OK\r\n");
            head.Append("Content-Type: text/event-stream; charset=utf-8\r\n");
            head.Append("Cache-Control: no-cache, no-store\r\n");
            head.Append("X-Accel-Buffering: no\r\n");
            if (extraHeaders is not null)
                foreach (var h in extraHeaders) head.Append(h.Key).Append(": ").Append(h.Value).Append("\r\n");
            head.Append("Connection: ").Append(CloseAfterResponse || !KeepAlive ? "close" : "keep-alive").Append("\r\n");
            head.Append("Transfer-Encoding: chunked\r\n");
            head.Append("\r\n");
            await Stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), ct).ConfigureAwait(false);
            await Stream.FlushAsync(ct).ConfigureAwait(false);
            ResponseStarted = true;
            EventStreamOpen = true;
        }
        finally
        {
            writeLock.Release();
        }
    }

    /// <summary>True once <see cref="BeginEventStreamAsync"/> succeeded.</summary>
    public bool EventStreamOpen { get; private set; }

    /// <summary>Writes one chunked transfer-encoding frame (used for SSE bodies).</summary>
    public async Task WriteChunkAsync(byte[] data, CancellationToken ct = default)
    {
        await writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var header = Encoding.ASCII.GetBytes(data.Length.ToString("x") + "\r\n");
            await Stream.WriteAsync(header, ct).ConfigureAwait(false);
            await Stream.WriteAsync(data, ct).ConfigureAwait(false);
            await Stream.WriteAsync(new byte[] { 13, 10 }, ct).ConfigureAwait(false);
            await Stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            writeLock.Release();
        }
    }
}

/// <summary>
/// Minimal, dependency-free HTTP/1.1 server built directly on <see cref="TcpListener"/>.
///
/// This deliberately avoids <c>HttpListener</c> (HTTP.SYS): binding a raw socket to
/// 127.0.0.1 requires no URL ACL / elevation, works identically inside the game
/// process, and keeps the listener off every non-loopback interface.
/// </summary>
public sealed class MiniHttpServer : IDisposable
{
    private const int MaxHeaderBytes = 64 * 1024;
    private const int MaxBodyBytes = 8 * 1024 * 1024;
    private const int MaxConnections = 64;
    private static readonly TimeSpan HeaderReadTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan BodyReadTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan IdleReadTimeout = TimeSpan.FromSeconds(60);

    private readonly Func<HttpContext, Task<bool>> handler;
    private readonly Action<string> log;
    private int activeConnectionCount;
    private int disposed;
    private readonly object clientsLock = new();
    private readonly HashSet<TcpClient> activeClients = new();
    private readonly HashSet<Task> activeTasks = new();
    private CancellationTokenSource runCts = new();
    private TcpListener? listener;
    private Task? acceptLoop;

    internal Task DrainTask { get; private set; } = Task.CompletedTask;

    public MiniHttpServer(Func<HttpContext, Task<bool>> handler, Action<string> log)
    {
        this.handler = handler;
        this.log = log;
    }

    public int Port { get; private set; }

    public bool IsRunning => listener is not null;

    private bool TryAcquireConnectionSlot()
    {
        while (true)
        {
            var current = Volatile.Read(ref activeConnectionCount);
            if (current >= MaxConnections) return false;
            if (Interlocked.CompareExchange(ref activeConnectionCount, current + 1, current) == current) return true;
        }
    }

    private static Task WhenIdle(Task? loop, Task[] tasks)
    {
        if (loop is null && tasks.Length == 0) return Task.CompletedTask;
        if (loop is null) return Task.WhenAll(tasks);
        if (tasks.Length == 0) return loop;
        var all = new Task[tasks.Length + 1];
        all[0] = loop;
        Array.Copy(tasks, 0, all, 1, tasks.Length);
        return Task.WhenAll(all);
    }

    private static void DisposeWhenIdle(CancellationTokenSource ctsToDispose, Task idle)
    {
        if (idle.IsCompleted)
        {
            try { ctsToDispose.Dispose(); } catch (ObjectDisposedException) { }
            return;
        }
        _ = idle.ContinueWith(
            static (_, state) =>
            {
                try { ((CancellationTokenSource)state!).Dispose(); } catch (ObjectDisposedException) { }
            },
            ctsToDispose,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    public void Start(int port)
    {
        if (Volatile.Read(ref disposed) != 0) throw new ObjectDisposedException(nameof(MiniHttpServer));
        CancellationTokenSource? oldCts;
        Task idle;
        TcpListener l;
        CancellationToken token;
        lock (clientsLock)
        {
            if (listener is not null) return;
            oldCts = runCts;
            idle = DrainTask;
            runCts = new CancellationTokenSource();

            l = new TcpListener(IPAddress.Loopback, port);
            l.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);
            try { l.Start(64); }
            catch
            {
                l.Stop();
                runCts.Dispose();
                runCts = oldCts;
                throw;
            }
            listener = l;
            Port = ((IPEndPoint)l.LocalEndpoint).Port;
            token = runCts.Token;
            var owner = l;
            acceptLoop = Task.Run(() => AcceptLoopAsync(owner, token));
        }
        DisposeWhenIdle(oldCts, idle);
        log($"listening on http://127.0.0.1:{Port}/");
    }

    public void Stop()
    {
        TcpListener? l;
        CancellationTokenSource ctsToCancel;
        TcpClient[] snapshot;
        Task? loop;
        Task[] taskSnapshot;
        Task idle;
        lock (clientsLock)
        {
            l = listener;
            listener = null;
            ctsToCancel = runCts;
            loop = acceptLoop;
            acceptLoop = null;
            snapshot = new TcpClient[activeClients.Count];
            activeClients.CopyTo(snapshot);
            activeClients.Clear();
            taskSnapshot = new Task[activeTasks.Count];
            activeTasks.CopyTo(taskSnapshot);
            idle = WhenIdle(loop, taskSnapshot);
            DrainTask = idle;
        }
        try { ctsToCancel.Cancel(); } catch { /* shutdown race */ }
        // TcpListener.Stop() closes the listening socket; the blocked accept in
        // AcceptLoopAsync then faults out (ObjectDisposedException / SocketException)
        // and the loop observes that its listener is no longer the current one.
        try { l?.Stop(); } catch { /* shutdown race */ }
        foreach (var client in snapshot)
        {
            try { client.Dispose(); } catch { /* already gone */ }
        }
    }

    private async Task AcceptLoopAsync(TcpListener owner, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                // Bound to the listener this loop was started for, not the mutable
                // field: Stop() nulls the field, and a restart installs a different
                // listener, so re-reading it would either null-deref or steal accepts
                // from the new listener (leaking the old socket's binds).
                client = await owner.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (InvalidOperationException) { break; } // listener stopped
            catch (SocketException ex)
            {
                if (ct.IsCancellationRequested) break;
                if (!ReferenceEquals(listener, owner)) break; // this loop's listener is gone
                log($"accept failed: {ex.Message}");
                continue;
            }

            if (!TryAcquireConnectionSlot())
            {
                try { client.Dispose(); } catch { }
                continue;
            }
            Task clientTask;
            lock (clientsLock)
            {
                if (Volatile.Read(ref disposed) != 0 || ct.IsCancellationRequested || !ReferenceEquals(listener, owner))
                {
                    Interlocked.Decrement(ref activeConnectionCount);
                    try { client.Dispose(); } catch { }
                    break;
                }
                activeClients.Add(client);
                clientTask = Task.Run(() => ServeClientAsync(client, ct), CancellationToken.None);
                activeTasks.Add(clientTask);
            }
            _ = clientTask.ContinueWith(
                t => { lock (clientsLock) activeTasks.Remove(t); },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private sealed class ConnectionReader
    {
        private readonly NetworkStream stream;
        private readonly byte[] scratch = new byte[8192];
        private byte[] buf = Array.Empty<byte>();
        private int start;
        private int end;

        public ConnectionReader(NetworkStream stream) => this.stream = stream;

        public int Available => end - start;

        public ReadOnlySpan<byte> Span => buf.AsSpan(start, end - start);

        public void Consume(int count)
        {
            start += count;
            if (start >= end)
            {
                start = 0;
                end = 0;
            }
        }

        public async Task<int> FillAsync(CancellationToken ct)
        {
            if (start > 0 && end > start)
            {
                var remaining = end - start;
                Buffer.BlockCopy(buf, start, buf, 0, remaining);
                start = 0;
                end = remaining;
            }
            else if (start >= end)
            {
                start = 0;
                end = 0;
            }

            var read = await stream.ReadAsync(scratch, ct).ConfigureAwait(false);
            if (read <= 0) return 0;

            var needed = end + read;
            if (buf.Length < needed)
            {
                var nextSize = Math.Max(needed, Math.Max(8192, buf.Length * 2));
                var next = new byte[nextSize];
                if (end > 0) Buffer.BlockCopy(buf, 0, next, 0, end);
                buf = next;
            }

            Buffer.BlockCopy(scratch, 0, buf, end, read);
            end += read;
            return read;
        }
    }

    private async Task ServeClientAsync(TcpClient client, CancellationToken ct)
    {
        var remote = "unknown";
        try
        {
            remote = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
            client.NoDelay = true;
            using var stream = client.GetStream();
            var reader = new ConnectionReader(stream);
            var firstRequest = true;

            while (!ct.IsCancellationRequested)
            {
                var ctx = await ReadRequestAsync(reader, stream, remote, firstRequest, ct).ConfigureAwait(false);
                if (ctx is null) break; // clean EOF or unparseable request
                firstRequest = false;

                bool keepAlive;
                try
                {
                    keepAlive = await handler(ctx).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    log($"handler error: {ex.GetType().Name}: {ex.Message}");
                    ctx.CloseAfterResponse = true;
                    if (!ctx.ResponseStarted)
                    {
                        try
                        {
                            await ctx.WriteJsonAsync(
                                $"{{\"error\":\"internal\",\"message\":{JsonString(ex.Message)}}}",
                                500, "Internal Server Error", ct).ConfigureAwait(false);
                        }
                        catch { /* client gone */ }
                    }

                    keepAlive = false;
                }

                if (!keepAlive || !ctx.KeepAlive || ctx.CloseAfterResponse) break;
            }
        }
        catch (OperationCanceledException) { /* idle/read timeout or shutdown */ }
        catch (IOException) { /* client disconnected mid-request */ }
        catch (SocketException) { /* client disconnected */ }
        catch (ObjectDisposedException) { /* server shutting down */ }
        catch (Exception ex)
        {
            log($"connection {remote} failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            lock (clientsLock) activeClients.Remove(client);
            try { client.Dispose(); } catch { /* already gone */ }
            Interlocked.Decrement(ref activeConnectionCount);
        }
    }

    private static string JsonString(string s) =>
        "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n") + "\"";

    private static async Task<HttpContext?> ReadRequestAsync(
        ConnectionReader reader, NetworkStream stream, string remote, bool firstRequest, CancellationToken ct)
    {
        // ---- request line + headers (terminated by CRLFCRLF) ----
        using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        headerCts.CancelAfter(firstRequest ? HeaderReadTimeout : IdleReadTimeout);

        int headerEnd = FindHeaderEnd(reader.Span);
        while (headerEnd < 0)
        {
            if (reader.Available > MaxHeaderBytes)
            {
                await WriteBadRequestAsync(stream, "header too large", ct).ConfigureAwait(false);
                return null;
            }
            var read = await reader.FillAsync(headerCts.Token).ConfigureAwait(false);
            if (read <= 0) return null; // connection closed
            if (!firstRequest)
            {
                // Once bytes arrive on an idle keep-alive socket, enforce header timeout.
                headerCts.CancelAfter(HeaderReadTimeout);
                firstRequest = true;
            }
            headerEnd = FindHeaderEnd(reader.Span);
        }

        if (headerEnd > MaxHeaderBytes)
        {
            await WriteBadRequestAsync(stream, "header too large", ct).ConfigureAwait(false);
            return null;
        }

        var headText = Encoding.ASCII.GetString(reader.Span[..headerEnd]);
        reader.Consume(headerEnd + 4);

        var lines = headText.Split("\r\n", StringSplitOptions.None);
        if (lines.Length == 0) return null;

        var parts = lines[0].Split(' ', 3);
        if (parts.Length < 2)
        {
            await WriteBadRequestAsync(stream, "invalid request line", ct).ConfigureAwait(false);
            return null;
        }
        var method = parts[0];
        var target = parts[1];

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length == 0) continue;
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (headers.TryGetValue(name, out var existing))
            {
                if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.Equals(existing, value, StringComparison.Ordinal))
                    {
                        await WriteBadRequestAsync(stream, "conflicting Content-Length headers", ct).ConfigureAwait(false);
                        return null;
                    }
                    continue;
                }
                headers[name] = existing + ", " + value;
            }
            else
            {
                headers[name] = value;
            }
        }

        var path = target;
        var rawQuery = string.Empty;
        var q = target.IndexOf('?');
        if (q >= 0)
        {
            path = target[..q];
            rawQuery = target[(q + 1)..];
        }

        // ---- optional body ----
        var body = Array.Empty<byte>();
        var contentLength = 0;
        if (headers.TryGetValue("Content-Length", out var clStr))
        {
            if (!int.TryParse(clStr, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out contentLength) ||
                contentLength < 0)
            {
                await WriteBadRequestAsync(stream, "invalid Content-Length header", ct).ConfigureAwait(false);
                return null;
            }
            if (contentLength > MaxBodyBytes)
            {
                await WriteBadRequestAsync(stream, "request body too large", ct).ConfigureAwait(false);
                return null;
            }
        }

        var chunked = headers.TryGetValue("Transfer-Encoding", out var te)
                      && te.Contains("chunked", StringComparison.OrdinalIgnoreCase);

        if (chunked && headers.ContainsKey("Content-Length"))
        {
            await WriteBadRequestAsync(stream, "conflicting Transfer-Encoding and Content-Length headers", ct).ConfigureAwait(false);
            return null;
        }

        if (chunked)
        {
            using var bodyCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            bodyCts.CancelAfter(BodyReadTimeout);
            var chunkedBody = await ReadChunkedBodyAsync(reader, bodyCts.Token).ConfigureAwait(false);
            if (chunkedBody is null)
            {
                await WriteBadRequestAsync(stream, "invalid or truncated chunked body", ct).ConfigureAwait(false);
                return null;
            }
            body = chunkedBody;
        }
        else if (contentLength > 0)
        {
            using var bodyCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            bodyCts.CancelAfter(BodyReadTimeout);
            body = new byte[contentLength];
            var offset = 0;
            while (offset < contentLength)
            {
                if (reader.Available == 0)
                {
                    var read = await reader.FillAsync(bodyCts.Token).ConfigureAwait(false);
                    if (read <= 0) return null; // truncated body on EOF
                }
                var take = Math.Min(reader.Available, contentLength - offset);
                reader.Span[..take].CopyTo(body.AsSpan(offset, take));
                reader.Consume(take);
                offset += take;
            }
        }

        var keepAlive = true;
        if (headers.TryGetValue("Connection", out var conn))
        {
            if (conn.Contains("close", StringComparison.OrdinalIgnoreCase)) keepAlive = false;
        }
        else if (!string.Equals(parts.Length > 2 ? parts[2] : "HTTP/1.1", "HTTP/1.1", StringComparison.OrdinalIgnoreCase))
        {
            keepAlive = false; // HTTP/1.0 defaults to close
        }

        return new HttpContext
        {
            Method = method,
            Path = path,
            RawQuery = rawQuery,
            Headers = headers,
            Body = body,
            Stream = stream,
            RemoteEndPoint = remote,
            KeepAlive = keepAlive,
        };
    }

    private static async Task WriteBadRequestAsync(NetworkStream stream, string message, CancellationToken ct)
    {
        try
        {
            var payload = Encoding.UTF8.GetBytes($"{{\"error\":\"bad_request\",\"message\":{JsonString(message)}}}");
            var head = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 400 Bad Request\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(head, ct).ConfigureAwait(false);
            await stream.WriteAsync(payload, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        catch { /* best effort */ }
    }

    private static async Task<byte[]?> ReadChunkedBodyAsync(ConnectionReader reader, CancellationToken ct)
    {
        var sink = new MemoryStream();

        async Task<string?> ReadLineAsync()
        {
            while (true)
            {
                var span = reader.Span;
                var lf = span.IndexOf((byte)'\n');
                if (lf >= 0)
                {
                    var lineLen = lf > 0 && span[lf - 1] == '\r' ? lf - 1 : lf;
                    var line = Encoding.ASCII.GetString(span[..lineLen]);
                    reader.Consume(lf + 1);
                    return line;
                }
                if (span.Length > MaxHeaderBytes) return null;
                if (await reader.FillAsync(ct).ConfigureAwait(false) <= 0) return null;
            }
        }

        while (true)
        {
            var sizeLine = await ReadLineAsync().ConfigureAwait(false);
            if (sizeLine is null) return null;
            var semi = sizeLine.IndexOf(';');
            if (semi >= 0) sizeLine = sizeLine[..semi];
            sizeLine = sizeLine.Trim();
            if (sizeLine.Length == 0 || sizeLine.Length > 8) return null;
            if (!long.TryParse(sizeLine, System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out var size))
                return null;
            if (size < 0 || size > MaxBodyBytes || sink.Length + size > MaxBodyBytes)
                return null;

            if (size == 0)
            {
                // Consume optional trailer lines until the terminating empty line.
                while (true)
                {
                    var trailer = await ReadLineAsync().ConfigureAwait(false);
                    if (trailer is null) return null;
                    if (trailer.Length == 0) break;
                }
                break;
            }

            var remaining = (int)size;
            while (remaining > 0)
            {
                if (reader.Available == 0)
                {
                    if (await reader.FillAsync(ct).ConfigureAwait(false) <= 0) return null;
                }
                var take = Math.Min(reader.Available, remaining);
                sink.Write(reader.Span[..take]);
                reader.Consume(take);
                remaining -= take;
            }

            var crlf = await ReadLineAsync().ConfigureAwait(false);
            if (crlf is null || crlf.Length != 0) return null;
        }

        return sink.ToArray();
    }

    private static int FindHeaderEnd(ReadOnlySpan<byte> buf)
    {
        for (var i = 0; i + 3 < buf.Length; i++)
        {
            if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10)
                return i;
        }

        return -1;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        Stop();
        var drain = DrainTask;
        CancellationTokenSource ctsToDispose;
        lock (clientsLock) ctsToDispose = runCts;
        try { drain.Wait(150); } catch { /* shutting down; remaining tasks finish on cancellation */ }
        DisposeWhenIdle(ctsToDispose, drain);
    }
}
