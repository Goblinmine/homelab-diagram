using System.Net;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class InterfaceTests
{
    private static Project Lab() => ProjectJson.Deserialize("""
        { "schemaVersion": 3, "meta": { "title": "T", "domain": "example.com" },
          "vlans": [ { "id": "a", "name": "A", "subnet": "10.0.1.0/24", "color": "#58a6ff" }, { "id": "b", "name": "B", "subnet": "10.0.2.0/24", "color": "#3fb950" } ],
          "nodes": [
            { "kind": "device", "id": "nas", "name": "nas", "role": "nas", "ip": "10.0.1.5", "vlan": "a", "x": 0, "y": 0,
              "interfaces": [ { "name": "eth1", "ip": "10.0.2.5", "vlan": "b", "internal": "nas.example.com" }, { "name": "wan", "ip": "8.8.4.4" }, { "name": "eth3", "ip": "dhcp" } ] },
            { "kind": "item", "id": "app", "parent": "nas", "name": "app", "type": "APP", "ip": "10.0.2.5" },
            { "kind": "item", "id": "vm", "parent": "nas", "name": "vm", "type": "VM", "ip": "10.0.1.9", "interfaces": [ { "name": "eth1", "ip": "10.0.1.7", "vlan": "b" } ] },
            { "kind": "device", "id": "pc", "name": "pc", "role": "workstation", "ip": "10.0.1.7", "vlan": "a", "x": 900, "y": 0 } ] }
        """);

    [Fact]
    public void Redacted_picture_hides_public_addresses_and_the_domain()
    {
        var p = Dhcp.Sync(Lab());
        var svg = SvgExporter.Export(p, new ExportOptions { Redacted = true });
        Assert.Contains("10.0.2.5", svg);
        Assert.DoesNotContain("8.8.4.4", svg);
        Assert.DoesNotContain("example.com", svg);
        var csv = Inventory.ToCsv(p, Inventory.Rows(p), Inventory.Builtin, new InventoryExport { Redacted = true });
        Assert.DoesNotContain("8.8.4.4", csv);
        Assert.DoesNotContain("example.com", csv);
        Assert.True(p.Find("nas")!.Nics[2] is { Dhcp: true, Ip: null });
    }

    [Fact]
    public void Interfaces_follow_their_network()
    {
        var p = Networks.Renumber(Lab(), "b", IPAddress.Parse("10.9.9.0"))!.Apply(Lab()).Project!;
        Assert.Equal("10.9.9.5", p.Find("nas")!.Nics[0].Ip);
        Assert.Equal("8.8.4.4", p.Find("nas")!.Nics[1].Ip);
        p = new RemoveVlan { Id = "b" }.Apply(p).Project!;
        Assert.Null(p.Find("nas")!.Nics[0].Vlan);
        Assert.Equal("10.9.9.5", p.Find("nas")!.Nics[0].Ip);
        Assert.Equal("10.0.2.5", Networks.Complete("10.0.2.0/24", "5"));
        Assert.Equal("fe80::1", Networks.Complete("10.0.2.0/24", "fe80::1"));
    }

    [Fact]
    public void Problems_check_interfaces_too()
    {
        // the app on its host's second address shares it; the VM's second address is the PC's, and outside its network
        var texts = Problems.Check(Lab()).Select(x => x.Message).ToList();
        Assert.Contains("vm and pc both use 10.0.1.7", texts);
        Assert.Contains("vm (eth1) has 10.0.1.7, outside B (10.0.2.0/24)", texts);
        Assert.Equal(2, texts.Count);
    }
}
