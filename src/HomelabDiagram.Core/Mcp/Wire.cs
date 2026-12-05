using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Mcp;

/// <summary>
/// The messages on the WebSocket <see cref="SocketPath"/> between the server and an editor tab. The server answers MCP at
/// <see cref="McpPath"/> and relays each <c>tools/call</c> to one tab as a <see cref="WireCall"/>; the tab runs the tool
/// (<see cref="McpTools.Run"/>) on its project, applies the change through the editor (undo, autosave) and answers with a
/// <see cref="WireResult"/> or a <see cref="WireError"/>.
/// <para>
/// Each message is one JSON text frame: an object with <c>v</c> (<see cref="Version"/>), <c>type</c> and the fields of its
/// record, camelCase. Within one version, fields may be added (optional; readers skip fields they don't know) and a reader
/// ignores a <c>type</c> it doesn't know (<see cref="Read"/> gives null). Anything else (a field renamed, removed or made
/// required, a meaning changed) raises <see cref="Version"/>; a peer that gets another version answers
/// <see cref="WireError"/> with code <see cref="WireError.VersionMismatch"/> and closes the socket.
/// </para>
/// <code>
/// tab → server     hello (on connect), state (on change), result, error
/// server → tab     welcome (answer to hello), call, cancel, error
/// </code>
/// </summary>
public static class Wire
{
    /// <summary>The wire version; raise it on an incompatible change.</summary>
    public const int Version = 1;

    /// <summary>Where the server answers MCP (Streamable HTTP).</summary>
    public const string McpPath = "/mcp";

    /// <summary>Where an editor tab connects to receive tool calls.</summary>
    public const string SocketPath = "/ws/mcp";

    private static readonly HashSet<string> Types = ["hello", "state", "welcome", "call", "cancel", "result", "error"];

    public static string Write(WireMessage m) => JsonSerializer.Serialize(m, McpJsonContext.Default.WireMessage);

    /// <summary>
    /// A message from its JSON text; null for a message of a type this version doesn't know (skip it). Throws
    /// <see cref="JsonException"/> for text that isn't a message and <see cref="WireVersionException"/> for another version.
    /// </summary>
    public static WireMessage? Read(string json)
    {
        var o = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("a wire message is a JSON object");
        var v = o["v"] is JsonValue jv && jv.TryGetValue<int>(out var n) ? n : throw new JsonException("a wire message needs its version (v)");
        if (v != Version) throw new WireVersionException(v);
        if (o["type"] is not JsonValue jt || !jt.TryGetValue<string>(out var type)) throw new JsonException("a wire message needs a type");
        if (!Types.Contains(type)) return null;
        return o.Deserialize(McpJsonContext.Default.WireMessage) ?? throw new JsonException("empty wire message");
    }

    /// <summary>The tab's answer to a call that ran: the tool's text (and image) as MCP content.</summary>
    /// <param name="callId">The call's id.</param>
    /// <param name="text">The answer, a change's <see cref="ChangeResult.ToJson"/>, or an error message.</param>
    /// <param name="isError">The tool failed (the model sees it and can retry).</param>
    /// <param name="png">render: the image as base64 PNG.</param>
    public static WireResult Result(string callId, string text, bool isError = false, string? png = null) => new()
    {
        CallId = callId,
        IsError = isError,
        Content = png is null ? [WireContent.OfText(text)] : [WireContent.OfText(text), WireContent.OfImage(png, "image/png")],
    };
}

/// <summary>A message from a peer that speaks another wire version.</summary>
public sealed class WireVersionException(int version)
    : JsonException($"wire version {version}, this side speaks {Wire.Version}")
{
    public int PeerVersion { get; } = version;
}

/// <summary>A message on <see cref="Wire.SocketPath"/>: <c>v</c> and, from the record type, <c>type</c>.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(WireHello), "hello")]
[JsonDerivedType(typeof(WireState), "state")]
[JsonDerivedType(typeof(WireWelcome), "welcome")]
[JsonDerivedType(typeof(WireCall), "call")]
[JsonDerivedType(typeof(WireCancel), "cancel")]
[JsonDerivedType(typeof(WireResult), "result")]
[JsonDerivedType(typeof(WireError), "error")]
public abstract record WireMessage
{
    [JsonPropertyOrder(-2)] public int V { get; init; } = Wire.Version;
}

/// <summary>
/// What a tab tells the server about itself, so the server can pick the tab a call goes to: one where the user clicked
/// Allow, the most recently focused of them; else the most recently focused tab, which then asks the user.
/// </summary>
public abstract record WireTabState : WireMessage
{
    /// <summary>The diagram's title (<c>meta.title</c>), for results that name the diagram.</summary>
    public string? Title { get; init; }
    /// <summary>The file the tab opened or saved last, null for an unsaved diagram.</summary>
    public string? File { get; init; }
    /// <summary>The tab has the focus (<c>document.hasFocus()</c>).</summary>
    public bool Focused { get; init; }
    /// <summary>The tab is shown (<c>document.visibilityState == "visible"</c>); a hidden tab may be frozen by the browser.</summary>
    public bool Visible { get; init; }
    /// <summary>The user clicked Allow in this tab, and hasn't disconnected since (it lasts for the tab session).</summary>
    public bool Allowed { get; init; }
}

/// <summary>Tab → server, first message after connecting.</summary>
public sealed record WireHello : WireTabState
{
    /// <summary>Random per page load, so a reconnect of the socket is known as the same tab (the server sends its open calls
    /// again). Kept in memory like the consent and the call ids the tab remembers: a reload is a new tab.</summary>
    public required string TabId { get; init; }
    /// <summary>The editor's version.</summary>
    public string? App { get; init; }
    /// <summary>Hosted mode: the server's MCP token, which the user entered in this browser. In the message, not the URL or
    /// a header, so no proxy or access log records it. A wrong or missing one gets <see cref="WireError.Unauthorized"/> and
    /// the socket closes; local mode has none.</summary>
    public string? Token { get; init; }
}

/// <summary>Tab → server, whenever the title, file, focus, visibility or consent changes: the whole state again.</summary>
public sealed record WireState : WireTabState;

/// <summary>Server → tab, the answer to <see cref="WireHello"/>.</summary>
public sealed record WireWelcome : WireMessage
{
    /// <summary>The server's version.</summary>
    public string? Server { get; init; }
    /// <summary>The server runs in hosted mode (MCP needs the token there).</summary>
    public bool Hosted { get; init; }
    /// <summary>Local mode: how a stdio-only client (Claude Desktop) starts this server's executable, before
    /// <c>--mcp-stdio</c>: its absolute path, or dotnet and the dll. Null when hosted (the user's own download runs it).</summary>
    public ImmutableList<string>? StdioCommand { get; init; }
}

/// <summary>Server → tab: run a tool. The tab answers with a <see cref="WireResult"/> or a <see cref="WireError"/> with the same
/// <see cref="CallId"/>, and applies a call id only once (a retried call gets the first answer again).</summary>
public sealed record WireCall : WireMessage
{
    public required string CallId { get; init; }
    /// <summary>The tool's name (<see cref="McpTool.Name"/>); the server only relays tools of <see cref="McpTools.All"/>.</summary>
    public required string Tool { get; init; }
    /// <summary>The arguments as the client sent them (checked by the tool, not the server).</summary>
    public JsonObject Args { get; init; } = [];
    /// <summary>The MCP client's name and version when it said so ("claude-code 2.1.0"), for the consent dialog.</summary>
    public string? Client { get; init; }
    /// <summary>How long the server waits for the answer, in milliseconds (longer while the tab still has to ask the user).</summary>
    public int TimeoutMs { get; init; }
}

/// <summary>Server → tab: the client cancelled the call or the server stopped waiting; drop it unless it has been applied.</summary>
public sealed record WireCancel : WireMessage
{
    public required string CallId { get; init; }
    public string? Reason { get; init; }
}

/// <summary>Tab → server: the tool ran. <see cref="IsError"/>: it refused (bad arguments, a command's error); nothing changed.</summary>
public sealed record WireResult : WireMessage
{
    public required string CallId { get; init; }
    public ImmutableList<WireContent> Content { get; init; } = [];
    public bool IsError { get; init; }
}

/// <summary>
/// One piece of a result, as MCP content: <c>{"type":"text","text":…}</c> or
/// <c>{"type":"image","data":base64,"mimeType":"image/png"}</c>.
/// </summary>
public sealed record WireContent
{
    /// <summary>"text" or "image".</summary>
    public required string Type { get; init; }
    public string? Text { get; init; }
    /// <summary>The image, base64.</summary>
    public string? Data { get; init; }
    public string? MimeType { get; init; }

    public static WireContent OfText(string text) => new() { Type = "text", Text = text };
    public static WireContent OfImage(string base64, string mimeType) => new() { Type = "image", Data = base64, MimeType = mimeType };
}

/// <summary>
/// Either way: something other than the tool went wrong. With a <see cref="CallId"/> it ends that call (the server turns it
/// into an error result whose text is <see cref="Message"/>); without one it is about the connection.
/// </summary>
public sealed record WireError : WireMessage
{
    public string? CallId { get; init; }
    /// <summary>One of the codes below.</summary>
    public required string Code { get; init; }
    /// <summary>English, for the model ("The user declined access to the diagram.").</summary>
    public required string Message { get; init; }

    /// <summary>The user clicked Not now (or closed the dialog).</summary>
    public const string Declined = "declined";
    /// <summary>The user didn't answer the consent dialog in time.</summary>
    public const string ConsentTimeout = "consent_timeout";
    /// <summary>The user is in the middle of a drag; retry in a moment.</summary>
    public const string Busy = "busy";
    /// <summary>The peer speaks another wire version (<see cref="Wire.Version"/>).</summary>
    public const string VersionMismatch = "version";
    /// <summary>A message that can't be read.</summary>
    public const string BadMessage = "bad_message";
    /// <summary>An exception in the bridge, not a tool's refusal.</summary>
    public const string Internal = "internal";
    /// <summary>Server → tab: the hello had no token or a wrong one (hosted mode); the server closes the socket.</summary>
    public const string Unauthorized = "unauthorized";
}

/// <summary>JSON of the MCP contract: the wire messages and the results of changing tools. Trim-safe (the editor runs trimmed).</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    AllowOutOfOrderMetadataProperties = true)]
[JsonSerializable(typeof(WireMessage))]
[JsonSerializable(typeof(ChangeResult))]
[JsonSerializable(typeof(LinkKind))]
internal partial class McpJsonContext : JsonSerializerContext
{
    /// <summary>For text the model reads (results of tools): "→", "ü" and quotes as they are, not as \u escapes. Not for HTML.</summary>
    public static McpJsonContext ForModel => _forModel ??= new(new JsonSerializerOptions(Default.Options)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    private static McpJsonContext? _forModel;   // not a static initialiser: it needs Default, which the generated part sets up
}
