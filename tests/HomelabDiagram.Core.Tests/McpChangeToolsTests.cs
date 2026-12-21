using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Mcp;
using HomelabDiagram.Core.Model;
using Xunit.Abstractions;

namespace HomelabDiagram.Core.Tests;

/// <summary>
/// The changing MCP tools keep the diagram safe: each call is one undo step that undo takes back exactly, a refused call
/// changes nothing, and a lab built only through the tools has no broken references.
/// </summary>
public class McpChangeToolsTests(ITestOutputHelper output)
{
    /// <summary>What the editor tab does with a call: run the tool, dispatch its command as every edit is dispatched
    /// (MakeRoom, one undo step) and answer the change result; undo_last undoes.</summary>
    private sealed class Tab(Project start)
    {
        public History History { get; } = new(start);
        public Project Project => History.Current;

        public ToolOutcome Run(string tool, string args) =>
            McpTools.Run(tool, JsonNode.Parse(args)!.AsObject(), new ToolContext(Project) { UndoLabel = History.UndoLabel, UndoArgs = History.UndoArgs });

        /// <summary>A call that must work: its result, after checking that undo restores the project exactly and redo brings
        /// the change back.</summary>
        public JsonNode Call(string tool, string args)
        {
            var outcome = Run(tool, args);
            Assert.True(outcome.Error is null, $"{tool}: {outcome.Error}");
            if (outcome.Undo)
            {
                History.Undo();
                return JsonValue.Create(outcome.Text);
            }
            var command = Assert.IsType<Batch>(outcome.Command);
            Assert.True(McpTools.IsAssistantStep(command.Label), command.Label);
            var before = Project;
            var json = ProjectJson.Serialize(before);
            var r = History.Dispatch(MakeRoom.With(before, command));
            Assert.True(r.Ok, $"{tool}: {r.Error}");
            var after = ProjectJson.Serialize(Project);
            Assert.NotEqual(json, after);
            Assert.Equal(command.Label, History.UndoLabel);
            History.Undo();
            Assert.Equal(json, ProjectJson.Serialize(Project));
            History.Redo();
            Assert.Equal(after, ProjectJson.Serialize(Project));
            return JsonNode.Parse(ChangeResult.Of(outcome, before, Project, r.Created).ToJson())!;
        }

        /// <summary>A call that must be refused: its error, and no command.</summary>
        public string Refused(string tool, string args)
        {
            var json = ProjectJson.Serialize(Project);
            var outcome = Run(tool, args);
            Assert.Null(outcome.Command);
            Assert.False(outcome.Undo);
            Assert.Equal(json, ProjectJson.Serialize(Project));
            return Assert.IsType<string>(outcome.Error);
        }
    }

    private static Project NewDiagram() => new()
    {
        Nodes = [new TitleNode { Id = "title", X = 40, Y = 40 }, new VlanTableNode { Id = "networks", X = 40, Y = 168 }],
    };

    private static string Id(JsonNode result, string kind, int nth = 0) =>
        (string)result["created"]!.AsArray().Where(c => (string?)c!["kind"] == kind).ElementAt(nth)!["id"]!;

    [Fact]
    public void A_lab_built_with_the_tools_has_no_broken_references_and_every_step_undoes_exactly()
    {
        var tab = new Tab(NewDiagram());
        JsonNode Step(string tool, string args)
        {
            var r = tab.Call(tool, args);
            output.WriteLine($"{tool} {args}\n  → {r.ToJsonString()}");
            return r;
        }

        Assert.Equal("lan", Id(Step("set_network", """{"name":"LAN","subnet":"192.168.1.0/24"}"""), "network"));
        var internet = Id(Step("add_device", """{"name":"Internet","template":"internet","props":{"note":"VDSL","down":"100 Mbit/s"}}"""), "internet");
        var fritz = Step("add_device", $$$"""
            {"name":"fritz.box","template":"isp","ip":"192.168.1.1","network":"lan","connected_to":"{{{internet}}}",
             "props":{"model":"FRITZ!Box 7590","icons":["avm-fritzbox"],"ssids":[{"name":"Home","redactedName":"Home","vlan":"lan"}]}}
            """);
        var isp = Id(fritz, "device");
        Assert.Equal("tunnel", (string?)fritz["created"]!.AsArray().Single(c => (string?)c!["id"] != isp)!["kind"]);
        var sw = Id(Step("add_device", $$$"""{"name":"switch","template":"switch","ip":"192.168.1.2","network":"lan","connected_to":"{{{isp}}}"}"""), "device");
        var nas = Id(Step("add_device", $$$"""{"name":"vault","template":"nas","ip":"192.168.1.10","network":"lan","connected_to":"{{{sw}}}"}"""), "device");
        var pi = Id(Step("add_device", $$$"""
            {"name":"pi","template":"sbc","ip":"192.168.1.11","network":"lan","connected_to":"{{{sw}}}",
             "props":{"services":[{"icon":"pi-hole","name":"Pi-hole","note":"DNS for the LAN"}]}}
            """), "device");
        var docker = Id(Step("add_node", $$$"""{"kind":"zone","parent":"{{{nas}}}","props":{"name":"Docker","columns":2}}"""), "zone");
        var immich = Id(Step("add_node", $$$"""{"kind":"item","parent":"{{{docker}}}","template":"docker","props":{"name":"immich","host":"photos","exposure":"local"}}"""), "item");
        var jellyfin = Id(Step("add_node", $$$"""{"kind":"item","parent":"{{{docker}}}","props":{"name":"jellyfin","type":"DOCKER","icons":["jellyfin"]}}"""), "item");
        var ap = Id(Step("add_device", $$$"""{"name":"ap","template":"ap","connected_to":"{{{sw}}}","network":"lan"}"""), "device");
        var phone = Step("add_device", $$$"""{"name":"phone","template":"client","network":"lan","connected_to":"{{{ap}}}"}""");
        Assert.Equal("wireless", (string?)phone["created"]!.AsArray().Last()!["kind"]);
        var ups = Id(Step("add_device", """{"name":"ups","template":"ups"}"""), "device");
        var power = Step("connect", $$$"""{"from":"{{{nas}}}","to":"{{{ups}}}","label":"outlet 1"}""");
        Assert.Contains($": {ups} → {nas}", (string)power["summary"]!);   // the UPS feeds the NAS, whichever end was named first
        Step("connect", $$$"""{"from":"{{{ups}}}","to":"{{{pi}}}","kind":"console","label":"USB"}""");
        Step("update_node", $$$"""{"id":"{{{pi}}}","props":{"model":"Raspberry Pi 4 · 4 GB","os":"Raspberry Pi OS 12"}}""");
        Step("set_network", """{"id":"lan","note":"trusted"}""");
        Step("add_devices", $$$"""
            {"rows":[{"name":"laptop","kind":"laptop","parent":"{{{ap}}}","medium":"wifi","network":"lan","ip":"192.168.1.50"},
                     {"name":"printer-office","parent":"{{{sw}}}","medium":"ethernet","ip":"192.168.1.60"}]}
            """);
        var rack = Id(Step("add_node", """{"kind":"area","template":"rack","props":{"name":"Rack"}}"""), "area");
        Step("move_node", $$$"""{"id":"{{{sw}}}","into":"{{{rack}}}"}""");
        Step("move_node", $$$"""{"id":"{{{jellyfin}}}","into":"{{{nas}}}"}""");
        Assert.Contains("is in no area now", (string)Step("place_cards", $$$"""{"cards":[{"id":"{{{sw}}}","x":-3000,"y":40}]}""")["summary"]!);
        Step("move_node", $$$"""{"id":"{{{sw}}}","into":"{{{rack}}}"}""");
        Step("apply_commands", $$$"""
            {"commands":[{"op":"setMeta","props":{"title":"Home lab"}},{"op":"addPort","node":"{{{sw}}}","port":{"id":"p9","label":"9","type":"sfp"}}],
             "label":"title and a spare port"}
            """);
        Step("remove", """{"ids":["printer-office"]}""");
        Assert.Contains("Undid “Assistant: delete printer-office”", Step("undo_last", "{}").ToString());
        Assert.NotNull(tab.Project.Find("printer-office"));

        var p = tab.Project;
        output.WriteLine(ProjectJson.Serialize(p));
        Assert.Empty(ProjectValidator.Problems(p));
        Assert.Empty(Problems.Check(p));
        Assert.All(p.TopLevel, n => Assert.True(n.X is not null && n.Y is not null, $"{n.Id} has no position"));
        Assert.Equal(ProjectJson.Serialize(p), ProjectJson.Serialize(ProjectJson.Deserialize(ProjectJson.Serialize(p))));
        Assert.Equal("rack", Areas.Of(p).AreaOf(sw));
        Assert.Equal(nas, p.Find(jellyfin)!.Parent);
        Assert.Equal(docker, p.Find(immich)!.Parent);
        Assert.Equal("lan", p.Find<DeviceNode>(pi)!.Ports[0].Untagged);
    }

    [Fact]
    public void A_refused_call_names_the_cards_and_returns_no_command()
    {
        var tab = new Tab(TestData.Small());
        Assert.Contains("There is no node with id 'nope' (connected_to)", tab.Refused("add_device", """{"name":"nas","connected_to":"nope"}"""));
        Assert.Contains("“Switch” is the name of sw", tab.Refused("connect", """{"from":"Switch","to":"pc"}"""));
        Assert.Contains("port 2 on Switch is taken by the cable to PC", tab.Refused("connect", """{"from":"sw","to":"srv","from_port":"p2"}"""));
        Assert.Contains("Command 2 (setPort): 'sw' has no port 'nope'", tab.Refused("apply_commands", """
            {"commands":[{"op":"setMeta","props":{"title":"Changed"}},{"op":"setPort","node":"sw","port":"nope","props":{}},{"op":"removeNode","id":"pc"}]}
            """));
        Assert.Contains("no property ipaddress (did you mean ip?)", tab.Refused("update_node", """{"id":"pc","props":{"ipaddress":"10.0.0.5"}}"""));
        Assert.Contains("props.x", tab.Refused("update_node", """{"id":"pc","props":{"x":100}}"""));
        Assert.Contains("is not an icon name", tab.Refused("add_node", """{"kind":"item","parent":"srv","props":{"name":"x","icons":["../../evil"]}}"""));
        Assert.Contains("no VLAN 'nope'", tab.Refused("add_node", """{"kind":"zone","parent":"srv","props":{"name":"Z","vlan":"nope"}}"""));
        Assert.Contains("Nothing was deleted", tab.Refused("remove", """{"ids":["pc","nope"]}"""));
        Assert.Contains("there is no argument 'xy'", tab.Refused("move_node", """{"id":"ct1","into":"srv","xy":1}"""));
    }

    [Fact]
    public void Apply_commands_runs_only_the_allowed_ops_and_a_dry_run_changes_nothing()
    {
        var tab = new Tab(TestData.Small());
        foreach (var op in new[]
                 {
                     """{"op":"moveNode","id":"pc","x":0,"y":0}""",
                     """{"op":"addIcon","name":"x","svg":"<svg/>"}""",
                     """{"op":"batch","commands":[]}""",
                     """{"op":"setLinkRoute","id":"c1"}""",
                 })
            Assert.Contains("isn't allowed here", tab.Refused("apply_commands", $$$"""{"commands":[{{{op}}}]}"""));

        var dry = tab.Run("add_devices", """{"rows":[{"name":"nas","ip":"10.0.0.9","parent":"sw","medium":"ethernet"}],"dry_run":true}""");
        Assert.Null(dry.Error);
        Assert.Null(dry.Command);
        Assert.Contains("row 1 (nas): added", dry.Text);
        Assert.NotNull(tab.Run("add_devices", """{"rows":[{"name":"nas","ip":"10.0.0.9","parent":"sw","medium":"ethernet"}]}""").Command);
    }

    [Fact]
    public void Undo_last_takes_back_only_an_assistant_step()
    {
        var tab = new Tab(TestData.Small());
        Assert.Contains("nothing to undo", tab.Refused("undo_last", "{}"));
        tab.History.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Mine" } });
        Assert.Contains("the user's own change", tab.Refused("undo_last", "{}"));
        tab.Call("set_network", """{"name":"IoT","vlan":30}""");
        Assert.True(tab.Run("undo_last", "{}").Undo);
    }
}
