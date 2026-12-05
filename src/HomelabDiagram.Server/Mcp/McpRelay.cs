using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HomelabDiagram.Core.Mcp;

namespace HomelabDiagram.Server.Mcp;

/// <summary>
/// The editor tabs connected at <see cref="Wire.SocketPath"/>, and the tool calls relayed to them. The server holds no diagram:
/// each <c>tools/call</c> goes to one tab (<see cref="Pick"/>), which runs it on its project and answers.
/// <para>
/// A call goes to the most recently focused tab where the user clicked Allow; when no tab has, to the most recently focused
/// tab, which asks the user first (so the call waits longer: <see cref="ConsentWait"/> on top of <see cref="CallWait"/>).
/// A tab whose socket drops keeps its calls for <see cref="ReconnectGrace"/>: when it comes back (same tab id) they are sent
/// again, and the tab answers a call it already ran with its first answer instead of running it twice.
/// </para>
/// </summary>
public sealed class McpRelay(string version, bool hosted, ILogger<McpRelay> log)
{
    /// <summary>How long a call to a tab that has allowed it may take.</summary>
    public TimeSpan CallWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long the tab gives the user to answer the consent dialog (the tab closes it then).</summary>
    public TimeSpan ConsentWait { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>How long the calls of a tab whose socket closed wait for it to reconnect.</summary>
    public TimeSpan ReconnectGrace { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Local mode: how a stdio-only client starts this executable (<see cref="StdioBridge.LaunchCommand"/>), for the
    /// tab's Connect dialog; null when hosted.</summary>
    public IReadOnlyList<string>? StdioCommand { get; init; }

    /// <summary>
    /// Hosted mode: the token a tab must put in its hello (<see cref="WireHello.Token"/>). Anything on the network can send our
    /// own Origin header, so without it a program could pose as an editor tab and receive the assistant's calls. A tab
    /// without it, or with a wrong one, gets <see cref="WireError.Unauthorized"/> and is closed; a socket that says nothing is
    /// closed after <see cref="HelloWait"/>. Null: no token (local mode).
    /// </summary>
    public string? TabToken { get; init; }

    /// <summary>How long a socket may take to say hello while <see cref="TabToken"/> is set.</summary>
    public TimeSpan HelloWait { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The longest message a tab may send (a render's PNG as base64 is the big one).</summary>
    private const int MaxMessage = 32 * 1024 * 1024;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Tab> _tabs = [];
    private readonly ConcurrentDictionary<string, Pending> _pending = new();
    private long _clock;

    private sealed class Tab(string id, WebSocket socket, long connectedAt)
    {
        public string Id { get; } = id;
        public WebSocket Socket { get; } = socket;
        public SemaphoreSlim SendLock { get; } = new(1, 1);
        public long ConnectedAt { get; } = connectedAt;
        public long FocusedAt { get; set; }
        public WireTabState State { get; set; } = new WireState();
    }

    private sealed record Pending(WireCall Call, string TabId)
    {
        public TaskCompletionSource<WireMessage> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Tabs connected now (for tests and the log).</summary>
    public int TabCount
    {
        get { lock (_lock) return _tabs.Count; }
    }

    /// <summary>One tab's socket, from its hello until it closes.</summary>
    public async Task RunSocketAsync(WebSocket socket, CancellationToken ct)
    {
        Tab? tab = null;
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                string? text;
                if (tab is null && TabToken is not null)
                {
                    // not yet proven: a socket that doesn't say hello in time is dropped (the cancel aborts it)
                    using var hello = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    hello.CancelAfter(HelloWait);
                    text = await ReceiveAsync(socket, hello.Token);
                }
                else text = await ReceiveAsync(socket, ct);
                if (text is null) break;
                WireMessage? m;
                try { m = Wire.Read(text); }
                catch (WireVersionException e)
                {
                    await SendAsync(socket, tab?.SendLock, new WireError { Code = WireError.VersionMismatch, Message = e.Message }, ct);
                    await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "wire version", ct);
                    break;
                }
                catch (JsonException e)
                {
                    await SendAsync(socket, tab?.SendLock, new WireError { Code = WireError.BadMessage, Message = e.Message }, ct);
                    continue;
                }
                switch (m)
                {
                    case WireHello hello when TabToken is not null && !McpSettings.TokenMatches(hello.Token, TabToken):
                        await SendAsync(socket, tab?.SendLock, new WireError
                        {
                            Code = WireError.Unauthorized,
                            Message = hello.Token is null ? "This server needs its MCP token." : "The server didn't accept the token.",
                        }, ct);
                        await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "token", ct);
                        return;
                    case WireHello hello:
                        tab = Register(socket, hello);
                        await SendAsync(socket, tab.SendLock, new WireWelcome
                        {
                            Server = version,
                            Hosted = hosted,
                            StdioCommand = StdioCommand is null ? null : [.. StdioCommand],
                        }, ct);
                        // calls sent before the socket dropped: again (the tab answers one it already ran from its memory)
                        foreach (var p in _pending.Values.Where(p => p.TabId == tab.Id))
                            await SendAsync(socket, tab.SendLock, p.Call, ct);
                        break;
                    case WireState s when tab is not null:
                        Update(tab, s);
                        break;
                    // answers only from a tab that said hello, and only to calls sent to it
                    case WireResult r when tab is not null:
                        Answer(tab, r.CallId, r);
                        break;
                    case WireError { CallId: { } id } e when tab is not null:
                        Answer(tab, id, e);
                        break;
                    case WireError e when tab is not null:
                        log.LogWarning("Editor tab reports: {Code} {Message}", e.Code, e.Message);
                        break;
                }
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException) { /* tab closed or network dropped */ }
        finally
        {
            if (tab is not null) Unregister(tab);
        }
    }

    private Tab Register(WebSocket socket, WireHello hello)
    {
        lock (_lock)
        {
            var tab = new Tab(hello.TabId, socket, ++_clock) { State = hello };
            if (hello.Focused) tab.FocusedAt = ++_clock;
            // the same tab again (its socket dropped and came back): the new socket replaces the old one
            _tabs[hello.TabId] = tab;
            return tab;
        }
    }

    private void Update(Tab tab, WireTabState state)
    {
        lock (_lock)
        {
            tab.State = state;
            if (state.Focused) tab.FocusedAt = ++_clock;
        }
    }

    private void Unregister(Tab tab)
    {
        lock (_lock)
        {
            if (_tabs.TryGetValue(tab.Id, out var now) && ReferenceEquals(now, tab)) _tabs.Remove(tab.Id);
        }
        if (!_pending.Values.Any(p => p.TabId == tab.Id)) return;
        // its calls wait a moment for the tab to reconnect; a closed or reloaded tab answers them with an error
        _ = Task.Delay(ReconnectGrace).ContinueWith(_ =>
        {
            lock (_lock)
            {
                if (_tabs.ContainsKey(tab.Id)) return;
            }
            foreach (var p in _pending.Values.Where(p => p.TabId == tab.Id))
                p.Answer.TrySetResult(new WireError
                {
                    CallId = p.Call.CallId,
                    Code = WireError.Internal,
                    Message = "The editor tab closed or reloaded before it answered, so the change may or may not have been made. Call get_overview to see the diagram before you try again.",
                });
        }, TaskScheduler.Default);
    }

    /// <summary>
    /// The tab a call goes to: the most recently focused one where the user clicked Allow; when none has, the most recently
    /// focused one (it asks the user). Null when no tab is open.
    /// </summary>
    private Tab? Pick()
    {
        lock (_lock)
        {
            var open = _tabs.Values.Where(t => t.Socket.State == WebSocketState.Open).ToList();
            return open.Where(t => t.State.Allowed).OrderByDescending(t => t.FocusedAt).ThenByDescending(t => t.ConnectedAt).FirstOrDefault()
                ?? open.OrderByDescending(t => t.FocusedAt).ThenByDescending(t => t.ConnectedAt).FirstOrDefault();
        }
    }

    private void Answer(Tab from, string callId, WireMessage answer)
    {
        if (_pending.TryGetValue(callId, out var p) && p.TabId == from.Id) p.Answer.TrySetResult(answer);
    }

    /// <summary>
    /// Relays one tool call to a tab and waits for its answer. <paramref name="ct"/> is the MCP request's: when the client
    /// cancels or gives up, the tab is told to drop the call. No tab: an error result that says where to open the editor.
    /// </summary>
    /// <param name="editorUrl">Where the user opens the editor ("http://127.0.0.1:4780/"), for the no-tab message.</param>
    public async Task<WireMessage> CallAsync(string tool, JsonObject args, string? client, string editorUrl, CancellationToken ct)
    {
        if (Pick() is not { } tab)
            return Wire.Result("", TabToken is null
                ? $"No editor tab is open. Open {editorUrl} and try again."
                : $"No editor tab is connected. Ask the user to open {editorUrl}, enter this server's MCP token under Connect an assistant in the editor's status bar (once per browser), and try again.", isError: true);

        var wait = tab.State.Allowed ? CallWait : ConsentWait + CallWait;
        var call = new WireCall
        {
            CallId = "c" + Guid.NewGuid().ToString("N")[..12],
            Tool = tool,
            Args = args,
            Client = client,
            TimeoutMs = (int)wait.TotalMilliseconds,
        };
        var pending = new Pending(call, tab.Id);
        _pending[call.CallId] = pending;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(wait);
            try { await SendAsync(tab.Socket, tab.SendLock, call, timeout.Token); }
            catch (Exception e) when (e is WebSocketException or ObjectDisposedException or InvalidOperationException)
            {
                // the socket broke: the tab gets the call again when it reconnects within the grace, else the wait ends
            }
            return await pending.Answer.Task.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await CancelAsync(call.CallId, "timeout");
            return Wire.Result(call.CallId, tab.State.Allowed
                ? $"The editor tab didn't answer within {wait.TotalSeconds:0} s (the browser may pause a hidden tab). Ask the user to bring the editor tab to the front, then try again."
                : "The editor tab didn't answer: the user hasn't clicked Allow there. Ask them to look at the editor tab, then try again.", isError: true);
        }
        catch (OperationCanceledException)
        {
            // the client gave up or cancelled: nobody reads this answer (an exception would only put a stack trace in the log)
            await CancelAsync(call.CallId, "cancelled");
            return Wire.Result(call.CallId, "Cancelled.", isError: true);
        }
        finally
        {
            _pending.TryRemove(call.CallId, out _);
        }
    }

    /// <summary>Tells the tab that has the call to drop it (it does unless it already ran it).</summary>
    private async Task CancelAsync(string callId, string reason)
    {
        if (!_pending.TryGetValue(callId, out var p)) return;
        Tab? tab;
        lock (_lock) _tabs.TryGetValue(p.TabId, out tab);
        if (tab is null) return;
        try { await SendAsync(tab.Socket, tab.SendLock, new WireCancel { CallId = callId, Reason = reason }, CancellationToken.None); }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException or InvalidOperationException) { }
    }

    private static async Task SendAsync(WebSocket socket, SemaphoreSlim? sendLock, WireMessage m, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(Wire.Write(m));
        if (sendLock is not null) await sendLock.WaitAsync(ct);
        try { await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct); }
        finally { sendLock?.Release(); }
    }

    /// <summary>The next text message; null when the socket closed. Binary frames are skipped.</summary>
    private static async Task<string?> ReceiveAsync(WebSocket socket, CancellationToken ct)
    {
        var buf = new byte[16 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var r = await socket.ReceiveAsync(buf, ct);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buf, 0, r.Count);
            if (ms.Length > MaxMessage)
            {
                await socket.CloseAsync(WebSocketCloseStatus.MessageTooBig, "message too big", ct);
                return null;
            }
            if (!r.EndOfMessage) continue;
            if (r.MessageType == WebSocketMessageType.Text) return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            ms.SetLength(0);
        }
    }
}
