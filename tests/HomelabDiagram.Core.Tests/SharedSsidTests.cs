using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

/// <summary>Shared SSIDs in the project file: what a device stores, and that nothing drifts apart or gets lost.</summary>
public class SharedSsidTests
{
    private const string File = """
        { "schemaVersion": 3,
          "vlans": [ { "id": "lan", "name": "LAN" }, { "id": "guest", "name": "Guest" } ],
          "ssids": [ { "id": "home", "name": "Smith", "redactedName": "Home", "vlan": "lan" } ],
          "nodes": [
            { "kind": "device", "id": "ap1", "role": "ap", "name": "ap1", "ssids": [ { "shared": "home" }, { "name": "Own", "vlan": "guest" } ] },
            { "kind": "device", "id": "ap2", "role": "ap", "name": "ap2", "ssids": [ { "shared": "home" } ] },
            { "kind": "device", "id": "phone", "role": "other", "name": "phone" } ],
          "links": [ { "id": "w", "kind": "wireless", "a": { "node": "ap1" }, "b": { "node": "phone" }, "label": "Smith", "vlan": "lan" } ] }
        """;

    private static Project Run(Project p, Command c)
    {
        var r = c.Apply(p);
        Assert.True(r.Ok, r.Error);
        return r.Project!;
    }

    [Fact]
    public void A_device_gets_the_definition_on_open_and_the_file_round_trips()
    {
        var p = ProjectJson.Deserialize(File);
        var s = p.Find<DeviceNode>("ap2")!.Ssids[0];
        Assert.Equal(("Smith", "Home", "lan"), (s.Name, s.RedactedName, s.Vlan));
        var json = ProjectJson.Serialize(p);
        Assert.Equal(json, ProjectJson.Serialize(ProjectJson.Deserialize(json)));
        Assert.Contains("\"shared\": \"home\"", json);
    }

    [Fact]
    public void An_edit_reaches_every_device_and_its_links()
    {
        var p = Run(ProjectJson.Deserialize(File), new SetSsid { Id = "home", Props = new JsonObject { ["name"] = "New", ["vlan"] = "guest" } });
        foreach (var id in new[] { "ap1", "ap2" })
            Assert.Equal(("New", "Home", "guest"), p.Find<DeviceNode>(id)!.Ssids[0] is var s ? (s.Name, s.RedactedName, s.Vlan) : default);
        Assert.Equal("Own", p.Find<DeviceNode>("ap1")!.Ssids[1].Name);
        Assert.Equal(("New", "guest"), (p.FindLink("w")!.Label, p.FindLink("w")!.Vlan));

        p = Run(p, new RemoveVlan { Id = "guest" });
        Assert.Null(p.Ssids[0].Vlan);
        Assert.Null(p.Find<DeviceNode>("ap2")!.Ssids[0].Vlan);

        p = Run(p, new RemoveSsid { Id = "home" });
        Assert.Equal("Own", Assert.Single(p.Find<DeviceNode>("ap1")!.Ssids).Name);
        Assert.Empty(p.Find<DeviceNode>("ap2")!.Ssids);
    }

    [Fact]
    public void Sharing_an_own_SSID_takes_the_same_one_on_other_devices_along()
    {
        var p = ProjectJson.Deserialize(File.Replace("{ \"shared\": \"home\" } ] },\n    { \"kind\": \"device\", \"id\": \"phone\"", "{ \"name\": \"Own\", \"vlan\": \"guest\" } ] },\n    { \"kind\": \"device\", \"id\": \"phone\""));
        Assert.Null(p.Find<DeviceNode>("ap2")!.Ssids[0].Shared);
        p = Run(p, SharedSsids.Share(p, "ap1", 1)!);
        Assert.Equal("own", p.Find<DeviceNode>("ap1")!.Ssids[1].Shared);
        Assert.Equal("own", p.Find<DeviceNode>("ap2")!.Ssids[0].Shared);
    }

    [Fact]
    public void A_paste_into_another_project_brings_the_SSID_or_keeps_its_own()
    {
        var clip = ClipboardOps.Copy(ProjectJson.Deserialize(File), ["ap2"]);
        var nets = ProjectJson.Deserialize("""{ "schemaVersion": 3, "vlans": [ { "id": "lan", "name": "LAN" } ] }""");
        var p = Run(nets, ClipboardOps.Paste(nets, clip).Command);
        Assert.Equal("Smith", Assert.Single(p.Ssids).Name);

        var other = Run(nets, new AddSsid { Ssid = new SharedSsid { Id = "home", Name = "Office" } });
        p = Run(other, ClipboardOps.Paste(other, clip).Command);
        var s = p.Find<DeviceNode>("ap2")!.Ssids[0];
        Assert.Equal(("Smith", null), (s.Name, s.Shared));
    }
}
