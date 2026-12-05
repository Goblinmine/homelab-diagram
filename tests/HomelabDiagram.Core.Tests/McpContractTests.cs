using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Mcp;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

/// <summary>The MCP contract the server, the tab and the docs share: tool names and schemas, and the wire messages.</summary>
public class McpContractTests
{
    [Fact]
    public void Every_tool_has_a_unique_name_and_an_object_schema_whose_required_arguments_exist()
    {
        Assert.Equal(16, McpTools.All.Count);
        // Claude Code cuts server instructions and upfront tool descriptions at 4,096 characters
        Assert.InRange(McpTools.Instructions.Length, 500, 4000);
        Assert.Equal(McpTools.All.Count, McpTools.All.Select(t => t.Name).Distinct().Count());
        foreach (var t in McpTools.All)
        {
            Assert.Matches("^[a-z][a-z_]{2,40}$", t.Name);
            Assert.False(string.IsNullOrWhiteSpace(t.Title), t.Name);
            Assert.InRange(t.Description.Length, 80, 1600);
            var s = t.InputSchema;
            Assert.Equal("object", (string?)s["type"]);
            Assert.False((bool?)s["additionalProperties"] ?? true, $"{t.Name}: unknown arguments must be refused");
            var props = Assert.IsType<JsonObject>(s["properties"], exactMatch: false);
            foreach (var (name, p) in props)
            {
                Assert.Matches("^[a-z][a-z_]*$", name);
                Assert.True(p is JsonObject o && (o.ContainsKey("type") || o.ContainsKey("enum")), $"{t.Name}.{name} has no type");
            }
            foreach (var r in s["required"]?.AsArray() ?? [])
                Assert.True(props.ContainsKey((string)r!), $"{t.Name} requires {r}, which it doesn't have");
            Assert.Equal(t.ReadOnly, t.Name is "get_overview" or "find" or "get_node" or "list_templates" or "get_problems" or "render");
        }
    }

    [Fact]
    public void Apply_commands_offers_real_commands_and_its_examples_read_as_commands()
    {
        var ops = typeof(Command).GetCustomAttributes<JsonDerivedTypeAttribute>().Select(a => (string)a.TypeDiscriminator!).ToHashSet();
        Assert.All(McpTools.AllowedOps, op => Assert.Contains(op, ops));
        foreach (var json in McpTools.CommandExamples)
        {
            var op = (string)JsonNode.Parse(json)!["op"]!;
            Assert.Contains(op, McpTools.AllowedOps);
            Assert.NotNull(ProjectJson.DeserializeCommand(json));
        }
        Assert.Contains(McpTools.CommandExamples[0], McpTools.Find("apply_commands")!.Description);
    }

    [Fact]
    public void Run_answers_list_templates_and_refuses_unknown_or_unbuilt_tools_without_throwing()
    {
        var ctx = new ToolContext(TestData.Small());
        var templates = McpTools.Run("list_templates", null, ctx);
        Assert.Null(templates.Error);
        Assert.Contains("sbc: Single-board PC (device, role server", templates.Text);
        Assert.Contains("docker: Docker container (item, type DOCKER)", templates.Text);
        Assert.Contains("There is no tool 'nope'", McpTools.Run("nope", [], ctx).Error);
    }

    [Fact]
    public void Wire_messages_round_trip_and_unknown_types_or_versions_are_told_apart()
    {
        WireMessage[] messages =
        [
            new WireHello { TabId = "t1", App = "0.3.0", Title = "Lab", Focused = true, Visible = true },
            new WireState { Title = "Lab", File = "lab.homelab.json", Allowed = true },
            new WireWelcome { Server = "0.3.0" },
            new WireCall { CallId = "c1", Tool = "find", Args = new JsonObject { ["query"] = "nas" }, TimeoutMs = 30000 },
            new WireCancel { CallId = "c1", Reason = "cancelled" },
            Wire.Result("c1", "done", png: "iVBORw0KGgo="),
            new WireError { CallId = "c1", Code = WireError.Declined, Message = "The user declined." },
        ];
        foreach (var m in messages)
        {
            var json = Wire.Write(m);
            Assert.StartsWith("{\"type\":", json);
            Assert.Contains("\"v\":1", json);
            var back = Wire.Read(json)!;
            Assert.Equal(m.GetType(), back.GetType());
            Assert.Equal(json, Wire.Write(back));
        }
        var result = Assert.IsType<WireResult>(Wire.Read(Wire.Write(messages[5])));
        Assert.Equal(["text", "image"], result.Content.Select(c => c.Type));
        Assert.Contains("\"mimeType\":\"image/png\"", Wire.Write(result));

        // the version may come first, and a newer peer's new message type is skipped
        Assert.IsType<WireCancel>(Wire.Read("""{"v":1,"type":"cancel","callId":"c2","later":"ignored"}"""));
        Assert.Null(Wire.Read("""{"v":1,"type":"progress","callId":"c2"}"""));
        Assert.Equal(2, Assert.Throws<WireVersionException>(() => Wire.Read("""{"v":2,"type":"call"}""")).PeerVersion);
        Assert.Throws<JsonException>(() => Wire.Read("""{"type":"call"}"""));
    }

    [Fact]
    public void A_change_result_names_what_was_made_and_only_the_problems_it_brought_in()
    {
        var before = TestData.Small();
        var add = new Batch
        {
            Commands =
            [
                new AddNode { Node = new DeviceNode { Id = "nas", Name = "vault", Role = "nas", Ip = "10.0.0.9" } },
                new AddNode { Node = new DeviceNode { Id = "pi", Name = "pi", Role = "server", Ip = "10.0.0.9" } },
                new Connect { Link = new Link { Id = "", Kind = LinkKind.Wireless, A = new PortRef("sw"), B = new PortRef("pi") } },
            ],
            Name = McpTools.UndoPrefix + "Add device",
        };
        var r = add.Apply(before);
        Assert.True(r.Ok, r.Error);
        var json = ChangeResult.Of(ToolOutcome.Change(add, "Added vault."), before, r.Project!, r.Created).ToJson();
        var o = JsonNode.Parse(json)!;
        Assert.Equal("Added vault.", (string?)o["summary"]);
        Assert.Contains("""
            "created":[{"id":"nas","kind":"device","name":"vault"},{"id":"pi","kind":"device","name":"pi"},{"id":"sw-pi","kind":"wireless","name":"Switch → pi"}]
            """, json);
        Assert.Equal("vault and pi both use 10.0.0.9", (string?)Assert.Single(o["new_problems"]!.AsArray()));
        Assert.True(McpTools.IsAssistantStep(add.Label));
    }
}
