using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Mcp;

/// <summary>
/// One MCP tool as the server lists it (<c>tools/list</c>): its name, a title for people, a description written for the model
/// (in the project file's vocabulary, see CLAUDE.md) and the JSON Schema of its arguments. The hints become the tool's
/// annotations (<c>readOnlyHint</c>, <c>destructiveHint</c>, <c>idempotentHint</c>); none of the tools reaches outside the
/// diagram, so <c>openWorldHint</c> is always false.
/// </summary>
public sealed record McpTool(string Name, string Title, string Description, string Schema)
{
    /// <summary>Only reads the diagram.</summary>
    public bool ReadOnly { get; init; }

    /// <summary>May overwrite or delete what is there (not only add).</summary>
    public bool Destructive { get; init; }

    /// <summary>Calling it again with the same arguments changes nothing more.</summary>
    public bool Idempotent { get; init; }

    /// <summary>The JSON Schema of the arguments (an object schema), a new instance on every call.</summary>
    public JsonObject InputSchema => (JsonObject)JsonNode.Parse(Schema)!;
}

/// <summary>
/// What a tool works on: the project as the editor tab has it now, and what only the tab knows (where cards are drawn, which
/// area each is in, the file name, the top undo step). Built by the tab's bridge (WP4) for every call; tests build it from a
/// project alone.
/// </summary>
public sealed record ToolContext(Project Project)
{
    /// <summary>Which area (room, rack, site) each card is in; empty when the diagram has none or it isn't known.</summary>
    public AreaMap Areas { get; init; } = AreaMap.Empty;

    /// <summary>The top-level cards' rectangles as drawn (for placing new cards and filling areas); null = laid out by the tool.</summary>
    public IReadOnlyDictionary<string, Rect>? CardBounds { get; init; }

    /// <summary>The name of the file the tab opened or saved last ("lab.homelab.json"), null for an unsaved diagram.</summary>
    public string? FileName { get; init; }

    /// <summary>The label of the top undo step (<see cref="History.UndoLabel"/>), for <c>undo_last</c>; null when there is none.</summary>
    public string? UndoLabel { get; init; }

    /// <summary><c>render</c>: the fonts to embed in the SVG (the export's Fira files), so the PNG looks like the export; empty =
    /// none embedded (the rasteriser falls back to its own fonts, and text widths no longer match the layout).</summary>
    public IReadOnlyList<FontFile> Fonts { get; init; } = [];
}

/// <summary>
/// What running a tool gives (<see cref="McpTools.Run"/>). A read tool: <see cref="Text"/>. A changing tool: one
/// <see cref="Command"/> (a <see cref="Batch"/> named <see cref="McpTools.UndoPrefix"/>…, so it is one undo step) and a
/// <see cref="Text"/> summary; the bridge dispatches it and answers with <see cref="ChangeResult"/>. <c>render</c>:
/// <see cref="Svg"/>, which the tab turns into a PNG of at most <see cref="MaxPx"/> pixels. <c>undo_last</c>:
/// <see cref="Undo"/>. A failure: <see cref="Error"/> (the result's <c>isError</c>), and nothing changes.
/// </summary>
public sealed record ToolOutcome
{
    /// <summary>The answer of a read tool, or the summary of a change ("Added nas (NAS), cabled to switch port 3").</summary>
    public string Text { get; init; } = "";

    /// <summary>The change, as one step; null for read tools and failures.</summary>
    public Command? Command { get; init; }

    /// <summary>Things the model should know about a change that still went through ("network 30 was added").</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Why the tool did nothing, in English, naming the cards; null when it worked.</summary>
    public string? Error { get; init; }

    /// <summary><c>render</c>: the SVG to rasterise (the tab's <c>svgToPng</c>); null for every other tool.</summary>
    public string? Svg { get; init; }

    /// <summary><c>render</c>: the longest side of the PNG in pixels.</summary>
    public int MaxPx { get; init; } = McpTools.DefaultMaxPx;

    /// <summary><c>undo_last</c>: the bridge undoes the top step (the tool has checked that it is the assistant's).</summary>
    public bool Undo { get; init; }

    [JsonIgnore] public bool IsError => Error is not null;

    public static ToolOutcome Read(string text) => new() { Text = text };
    public static ToolOutcome Change(Command command, string summary, IReadOnlyList<string>? warnings = null) =>
        new() { Command = command, Text = summary, Warnings = warnings ?? [] };
    public static ToolOutcome Fail(string error) => new() { Error = error };
}

/// <summary>One node, link or network a change made, as the result of a changing tool lists it.</summary>
public sealed record CreatedRef(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("name")] string Name);

/// <summary>
/// The result of a changing tool, sent to the model as JSON text:
/// <c>{"summary": …, "created": [{"id","kind","name"}], "warnings": […], "new_problems": […]}</c>.
/// <c>new_problems</c> are the problems (<see cref="Problems.Check"/>) the change brought in: there after it, not before.
/// </summary>
public sealed record ChangeResult
{
    [JsonPropertyName("summary")] public required string Summary { get; init; }
    [JsonPropertyName("created")] public IReadOnlyList<CreatedRef> Created { get; init; } = [];
    [JsonPropertyName("warnings")] public IReadOnlyList<string> Warnings { get; init; } = [];
    [JsonPropertyName("new_problems")] public IReadOnlyList<string> NewProblems { get; init; } = [];

    /// <summary>
    /// The result of <paramref name="outcome"/> once its command went through: <paramref name="created"/> are the ids the
    /// command reports (<see cref="CommandResult.Created"/>), looked up in <paramref name="after"/> (nodes with their kind,
    /// links with theirs, networks as "network"; port ids are left out).
    /// </summary>
    public static ChangeResult Of(ToolOutcome outcome, Project before, Project after, IEnumerable<string> created)
    {
        var was = Problems.Check(before).Select(x => x.Message).ToHashSet();
        string Name(string id) => after.Find(id) is { } n && n.DisplayName.Length > 0 ? n.DisplayName : id;
        return new ChangeResult
        {
            Summary = outcome.Text,
            Created = [.. created.Distinct().Select(id => after.Find(id) is { } n ? new CreatedRef(id, n.Kind, Name(id))
                : after.FindLink(id) is { } l ? new CreatedRef(id, JsonSerializer.Serialize(l.Kind, McpJsonContext.Default.LinkKind).Trim('"'), $"{Name(l.A.Node)} → {Name(l.B.Node)}")
                : after.FindVlan(id) is { } v ? new CreatedRef(id, "network", v.Name)
                : null).OfType<CreatedRef>()],
            Warnings = outcome.Warnings,
            NewProblems = [.. Problems.Check(after).Select(x => x.Message).Where(m => !was.Contains(m))],
        };
    }

    public string ToJson() => JsonSerializer.Serialize(this, McpJsonContext.ForModel.ChangeResult);
}
