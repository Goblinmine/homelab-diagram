using System.Globalization;
using System.Text.Json.Nodes;
using HomelabDiagram.App.Resources;
using HomelabDiagram.App.Services;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Mcp;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;

namespace HomelabDiagram.Server.Tests;

/// <summary>The tab's end of the wire (App/Services/McpBridge), with the browser faked: here because this project references the
/// editor.</summary>
public class McpBridgeTests
{
    private sealed class FakeJs : IJSRuntime, IJSObjectReference
    {
        public List<string> Sent { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "import") return ValueTask.FromResult((TValue)(object)this);
            if (identifier == "mcpSend") Sent.Add((string)args![0]!);
            return ValueTask.FromResult(typeof(TValue) == typeof(bool) ? (TValue)(object)true : default!);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    internal sealed class Echo : IStringLocalizer<Strings>
    {
        public LocalizedString this[string name] => new(name, name);
        public LocalizedString this[string name, params object[] arguments] => new(name, string.Format(CultureInfo.InvariantCulture, name, arguments));
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    [Fact]
    public async Task A_call_the_server_sends_again_applies_once_and_gets_its_first_answer()
    {
        var js = new FakeJs();
        var l = new Echo();
        var state = new EditorState(l);
        var bridge = new JsBridge(js);
        var http = new HttpClient { BaseAddress = new Uri("http://localhost/") };
        var runs = 0;
        // the user answers only after the same call has come again (held here, so no thread can finish the first one sooner)
        var answered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mcp = new McpBridge(state, bridge, new ExportService(http, state, bridge, l), new IconService(http, state, bridge), l)
        {
            AskConsent = (_, _) => answered.Task,
            RunTool = (_, _, ctx) =>
            {
                runs++;
                var title = ctx.Project.Meta.Title + " +";
                return ToolOutcome.Change(new Batch { Commands = [new SetMeta { Props = new JsonObject { ["title"] = title } }], Name = McpTools.UndoPrefix + "Set the title" }, $"Title: {title}");
            },
        };
        var start = state.Project.Meta.Title;
        var call = new WireCall { CallId = "c1", Tool = "apply_commands", TimeoutMs = 30000 };

        // twice at once (sent again while it runs) and once more later (after a reconnect)
        var first = mcp.HandleCallAsync(call);
        var again = mcp.HandleCallAsync(call);
        answered.SetResult(true);
        await Task.WhenAll(first, again);
        await mcp.HandleCallAsync(call);

        Assert.Equal(1, runs);
        Assert.Equal(start + " +", state.Project.Meta.Title);
        Assert.Equal(McpTools.UndoPrefix + "Set the title", state.History.UndoLabel);
        state.Undo();
        Assert.False(state.History.CanUndo);
        Assert.Equal(2, js.Sent.Count);
        Assert.Equal(js.Sent[0], js.Sent[1]);
        var answer = Assert.IsType<WireResult>(Wire.Read(js.Sent[0]));
        Assert.False(answer.IsError);
        Assert.Contains($"Title: {start} +", answer.Content[0].Text);

        // a new call id is a new call
        await mcp.HandleCallAsync(call with { CallId = "c2" });
        Assert.Equal(2, runs);
    }
}
