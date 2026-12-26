using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

/// <summary>The project's SSIDs in the file: older files move into the list, and nothing drifts apart or gets lost.</summary>
public class ProjectSsidTests
{
    /// <summary>Written before the project had a list: every device has its own.</summary>
    private const string Old = """
        { "schemaVersion": 3,
          "vlans": [ { "id": "lan", "name": "LAN" }, { "id": "guest", "name": "Guest" } ],
          "nodes": [
            { "kind": "device", "id": "ap1", "role": "ap", "name": "ap1", "ssids": [ { "name": "Smith", "vlan": "lan" }, { "name": "Visitors", "vlan": "guest" } ] },
            { "kind": "device", "id": "ap2", "role": "ap", "name": "ap2", "ssids": [ { "name": "Smith", "redactedName": "Home", "vlan": "lan" } ] },
            { "kind": "device", "id": "ap3", "role": "ap", "name": "ap3", "ssids": [ { "name": "Smith", "vlan": "guest" } ] },
            { "kind": "device", "id": "phone", "role": "other", "name": "phone" } ],
          "links": [ { "id": "w", "kind": "wireless", "a": { "node": "ap1" }, "b": { "node": "phone" }, "label": "Smith", "vlan": "lan" } ] }
        """;

    private static Project Run(Project p, Command c)
    {
        var r = c.Apply(p);
        Assert.True(r.Ok, r.Error);
        return r.Project!;
    }

    private static string[] On(Project p, string device) => [.. p.Find<DeviceNode>(device)!.Ssids.Select(s => $"{s.Id}:{s.Name}:{s.RedactedName}:{s.Vlan}")];

    [Fact]
    public void An_older_files_SSIDs_move_into_the_project_once_per_name_and_network()
    {
        var p = ProjectJson.Deserialize(Old);
        Assert.Equal(["smith:Smith:lan", "visitors:Visitors:guest", "smith-2:Smith:guest"], p.Ssids.Select(s => $"{s.Id}:{s.Name}:{s.Vlan}"));
        Assert.Equal(["smith:Smith:Home:lan", "visitors:Visitors::guest"], On(p, "ap1"));
        Assert.Equal(["smith:Smith:Home:lan"], On(p, "ap2"));
        Assert.Equal(["smith-2:Smith::guest"], On(p, "ap3"));
        var json = ProjectJson.Serialize(p);
        Assert.Equal(json, ProjectJson.Serialize(ProjectJson.Deserialize(json)));
    }

    [Fact]
    public void An_edit_reaches_every_device_and_its_links()
    {
        var p = Run(ProjectJson.Deserialize(Old), new SetSsid { Id = "smith", Props = new JsonObject { ["name"] = "New", ["vlan"] = "guest" } });
        Assert.Equal(["smith:New:Home:guest", "visitors:Visitors::guest"], On(p, "ap1"));
        Assert.Equal(["smith:New:Home:guest"], On(p, "ap2"));
        Assert.Equal(("New", "guest"), (p.FindLink("w")!.Label, p.FindLink("w")!.Vlan));

        p = Run(p, new RemoveVlan { Id = "guest" });
        Assert.All(p.Ssids, s => Assert.Null(s.Vlan));
        Assert.Equal(["smith:New:Home:"], On(p, "ap2"));

        p = Run(p, new RemoveSsid { Id = "smith" });
        Assert.Equal(["visitors:Visitors::"], On(p, "ap1"));
        Assert.Empty(On(p, "ap2"));
    }

    [Fact]
    public void A_device_can_name_an_SSID_by_its_key_alone()
    {
        var p = ProjectJson.Deserialize("""
            { "schemaVersion": 3, "ssids": [ { "id": "home", "name": "Smith" } ],
              "nodes": [ { "kind": "device", "id": "ap", "role": "ap", "name": "ap", "ssids": [ { "id": "home" }, { "id": "gone" } ] } ] }
            """);
        Assert.Equal(["home:Smith::", "gone:::"], On(p, "ap"));
        Assert.Single(p.Ssids);
    }

    [Fact]
    public void A_paste_into_another_project_brings_the_SSID_and_never_takes_another_for_it()
    {
        var clip = ClipboardOps.Copy(ProjectJson.Deserialize(Old), ["ap2"]);
        var nets = ProjectJson.Deserialize("""{ "schemaVersion": 3, "vlans": [ { "id": "lan", "name": "LAN" } ] }""");
        Assert.Equal("Smith", Assert.Single(Run(nets, ClipboardOps.Paste(nets, clip).Command).Ssids).Name);

        var other = Run(nets, new AddSsid { Ssid = new ProjectSsid { Id = "smith", Name = "Office" } });
        var p = Run(other, ClipboardOps.Paste(other, clip).Command);
        Assert.Equal(["Office", "Smith"], p.Ssids.Select(s => s.Name));
        Assert.Equal(["smith-2:Smith:Home:lan"], On(p, "ap2"));
    }
}
