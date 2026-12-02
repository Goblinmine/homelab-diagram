using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Templates;

namespace HomelabDiagram.Core.Tests;

/// <summary>A cluster card: a device with role cluster whose members are its nodes (hosts or VMs).</summary>
public class ClusterTests
{
    /// <summary>Two hosts with a VM each, and a k3s cluster of the two VMs holding a namespace with a pod.</summary>
    private static Project Lab() => new Project { Vlans = [new Vlan { Id = "lan", Name = "LAN", Subnet = "10.9.0.0/24" }] }.Run(
        new AddNode { Node = new DeviceNode { Id = "pve1", Role = "server", Name = "pve1", Ip = "10.9.0.11", X = 0, Y = 0 } },
        new AddNode { Node = new DeviceNode { Id = "pve2", Role = "server", Name = "pve2", Ip = "10.9.0.12", X = 700, Y = 0 } },
        new AddNode { Node = new ItemNode { Id = "k3s-a", Parent = "pve1", Name = "k3s-a", Type = "VM", Ref = "201" } },
        new AddNode { Node = new ItemNode { Id = "k3s-b", Parent = "pve2", Name = "k3s-b", Type = "VM", Ref = "202" } },
        new AddNode { Node = (DeviceNode)TemplateSet.BuiltIn.Find("cluster")!.Create() with { Id = "k3s", Name = "k3s", Type = "cluster", X = 0, Y = 600, Members = ["k3s-a", "k3s-b"] } },
        new AddNode { Node = new ZoneNode { Id = "ns-default", Parent = "k3s", Name = "default", Columns = 3 } },
        new AddNode { Node = new ItemNode { Id = "web", Parent = "ns-default", Name = "web", Type = "POD" } });

    [Fact]
    public void Members_survive_a_save_and_the_file_stays_valid()
    {
        var p = Lab();
        var again = ProjectJson.Deserialize(ProjectJson.Serialize(p));
        Assert.Equal(["k3s-a", "k3s-b"], again.Find<DeviceNode>("k3s")!.Members);
        Assert.Equal("cluster", again.Find<DeviceNode>("k3s")!.Role);
        Assert.Empty(ProjectValidator.Check(again));
        Assert.Contains("\"members\": [", ProjectJson.Serialize(p));
        // a device without members writes none
        Assert.DoesNotContain("members", ProjectJson.Serialize(p with { Nodes = [.. p.Nodes.Where(n => n.Id != "k3s" && n.Parent is not "k3s" and not "ns-default")] }));
    }

    [Fact]
    public void Members_must_be_devices_or_items_in_the_diagram_and_messages_name_the_cards()
    {
        var p = Lab().Run(new AddNode { Node = new NoteNode { Id = "memo", Text = "Memo", X = 0, Y = 900 } });
        string Members(params string[] ids) =>
            p.Fails(new SetNodeProps { Id = "k3s", Props = new JsonObject { ["members"] = new JsonArray([.. ids.Select(i => (JsonNode?)i)]) } });
        Assert.Equal("a node of k3s (“gone”) isn't in the diagram", Members("k3s-a", "gone"));
        Assert.Equal("k3s can't be a node of itself", Members("k3s"));
        Assert.Equal("k3s-a is a node of k3s twice", Members("k3s-a", "k3s-a"));
        Assert.Equal("a cluster's nodes are devices or items, not a note (Memo)", Members("memo"));
        // hosts are fine, and so is a mix
        p.Run(new SetNodeProps { Id = "k3s", Props = new JsonObject { ["members"] = new JsonArray("pve1", "k3s-b") } });
    }

    [Fact]
    public void Deleting_a_node_drops_it_from_the_cluster_and_undo_brings_it_back()
    {
        var p = Lab();
        var q = p.Run(new RemoveNode { Id = "k3s-a" });
        Assert.Equal(["k3s-b"], q.Find<DeviceNode>("k3s")!.Members);
        // a host goes with its VM: the last member gone leaves no empty list behind
        var r = q.Run(new RemoveNode { Id = "pve2" });
        Assert.Null(r.Find<DeviceNode>("k3s")!.Members);
        Assert.Empty(ProjectValidator.Check(r));

        var h = new History(p);
        h.Dispatch(new RemoveNode { Id = "pve1" });
        h.Undo();
        Assert.Equal(["k3s-a", "k3s-b"], h.Current.Find<DeviceNode>("k3s")!.Members);
    }

    [Fact]
    public void A_missing_member_in_a_file_is_a_problem_naming_the_cluster()
    {
        var p = Lab();
        var broken = p with { Nodes = p.Nodes.Replace(p.Find("k3s")!, p.Find<DeviceNode>("k3s")! with { Members = ["k3s-a", "old-vm"] }) };
        var problem = Assert.Single(ProjectValidator.Problems(broken));
        Assert.Equal("k3s lists “old-vm” as a node, which isn't in the diagram", problem.Message);
        Assert.Equal("k3s", problem.Node);
    }

    [Fact]
    public void The_card_is_dashed_with_a_nodes_line_and_no_port_row()
    {
        var p = Lab();
        var ctx = new RenderContext(p, new RenderOptions { Editor = false });
        var card = NodeRenderer.Render(ctx, p.Find("k3s")!);
        var svg = card.Element.ToMarkup();
        Assert.Contains("stroke-dasharray=\"9 6\"", svg);
        Assert.Contains(">NODES<", svg);
        Assert.Contains(">k3s-a<", svg);
        Assert.Contains(">k3s-b<", svg);
        Assert.Contains(">web<", svg);   // the pod in its namespace
        Assert.Empty(card.Ports);
        Assert.DoesNotContain("HARDWARE", svg);
        // a server is not dashed
        Assert.DoesNotContain("stroke-dasharray=\"9 6\"", NodeRenderer.Render(ctx, p.Find("pve1")!).Element.ToMarkup());
        // renaming a node redraws the cluster's NODES line
        var cache = new Layout.LayoutCache();
        cache.Build(p, ctx.Options);
        var renamed = p.Run(new SetNodeProps { Id = "k3s-b", Props = new JsonObject { ["name"] = "worker-b" } });
        Assert.Contains(">worker-b<", cache.Build(renamed, ctx.Options).Nodes["k3s"].Element.ToMarkup());
    }

    [Fact]
    public void Search_finds_a_cluster_by_its_nodes_and_the_nodes_by_the_cluster()
    {
        var p = Lab();
        Assert.Contains("k3s", Search.Find(p, "k3s-b"));
        var hits = Search.Hits(p, "k3s").Select(h => h.Id).ToList();
        Assert.Contains("k3s-a", hits);
        Assert.Contains("k3s-b", hits);
        Assert.DoesNotContain("pve1", Search.Find(p, "k3s"));
    }

    [Fact]
    public void The_inventory_shows_the_nodes_of_a_cluster_and_the_cluster_of_a_node()
    {
        var p = Lab();
        var rows = Inventory.Rows(p);
        var k3s = rows.Single(r => r.Id == "k3s");
        Assert.Equal("Cluster", k3s.Type);
        Assert.Equal("k3s-a, k3s-b", Inventory.Text(k3s, "runsOn"));
        Assert.Equal("k3s", Inventory.Text(rows.Single(r => r.Id == "k3s-a"), "cluster"));
        Assert.Equal("", Inventory.Text(rows.Single(r => r.Id == "pve1"), "cluster"));
        // the pod runs on the cluster
        Assert.Equal("k3s", rows.Single(r => r.Id == "web").RunsOnName);
        Assert.Contains(Inventory.Builtin, c => c.Key == "cluster");
    }

    [Fact]
    public void Pasting_a_cluster_with_its_nodes_points_the_copy_at_the_copies()
    {
        var p = Lab();
        var clip = ClipboardOps.Copy(p, ["pve1", "pve2", "k3s"]);
        var (cmd, roots) = ClipboardOps.Paste(p, clip);
        var q = p.Run(cmd);
        var copy = q.Find<DeviceNode>(roots.Single(id => q.Find(id) is DeviceNode { IsCluster: true }))!;
        Assert.Equal(2, copy.Members!.Count);
        Assert.DoesNotContain("k3s-a", copy.Members);
        Assert.All(copy.Members, m => Assert.Equal("VM", q.Find<ItemNode>(m)!.Type));
        // a cluster copied alone keeps the same nodes
        var (alone, aloneRoots) = ClipboardOps.Paste(p, ClipboardOps.Copy(p, ["k3s"]));
        var r = p.Run(alone);
        Assert.Equal(["k3s-a", "k3s-b"], r.Find<DeviceNode>(aloneRoots[0])!.Members);
        Assert.Empty(ProjectValidator.Check(q));
    }

    [Fact]
    public void Templates_know_the_cluster()
    {
        var p = Lab();
        var k3s = p.Find("k3s")!;
        Assert.Equal("Cluster", TemplateSet.BuiltIn.KindName(k3s));
        Assert.Equal("cluster", TemplateSet.BuiltIn.Current(k3s)!.Id);
        Assert.Equal(LinkKind.Flow, Template.DefaultLink(p, p.Find("pve1")!, k3s));
        Assert.Equal("pod", TemplateSet.BuiltIn.ContainerFor(p, "ns-default").Id);
        var pve = p.Run(new SetNodeProps { Id = "k3s", Props = new JsonObject { ["os"] = "Proxmox VE 9" } });
        Assert.Equal("ct", TemplateSet.BuiltIn.ContainerFor(pve, "k3s").Id);
        // a server changed to a cluster keeps its name and items, and gets the dashed card
        var changed = p.Run(new ApplyTemplate { Id = "pve1", Template = "cluster" });
        Assert.True(changed.Find<DeviceNode>("pve1")!.IsCluster);
        Assert.Equal("pve1", changed.Find<DeviceNode>("pve1")!.Name);
        Assert.Single(changed.Children("pve1"));
    }

    [Fact]
    public void An_old_inventory_cluster_section_becomes_a_cluster_card_with_its_nodes()
    {
        var r = LegacyInventory.Import("""
            cluster:
              name: "Homelab"
              os: "Proxmox VE 9"
              note: "3 nodes · local ZFS"
              nodes:
                - {key: pve-a, name: "pve-a", ip: "10.9.0.11", guests: [{kind: CT, id: 101, name: dns, ip: "10.9.0.21"}]}
                - {name: "pve-b", ip: "10.9.0.12"}
                - {name: "pve-c", ip: "10.9.0.13"}
              apps:
                - {name: "Ceph", note: "shared storage"}
            """);
        var p = r.Project;
        Assert.Empty(ProjectValidator.Check(p));
        var cluster = Assert.Single(p.Nodes.OfType<DeviceNode>(), d => d.IsCluster);
        Assert.Equal(("Homelab", "Proxmox VE 9", "3 nodes · local ZFS"), (cluster.Name, cluster.Os, cluster.Config));
        Assert.Equal(["pve-a", "pve-b", "pve-c"], cluster.Members!.Select(m => p.Find(m)!.DisplayName));
        Assert.All(cluster.Members!, m => Assert.Equal("server", p.Find<DeviceNode>(m)!.Role));
        Assert.Equal(["glyph-cluster"], cluster.Icons);
        // what the group itself lists goes inside the cluster; the guests stay on their node
        Assert.Equal("Ceph", Assert.Single(p.Descendants(cluster.Id).OfType<ItemNode>()).Name);
        Assert.Equal("pve-a", p.Find(p.Nodes.OfType<ItemNode>().Single(i => i.Name == "dns").Parent!)!.DisplayName);
        Assert.Contains(r.Warnings, w => w.ToString() == "Read \"cluster\" as the cluster Homelab with 3 nodes: pve-a, pve-b, pve-c.");
        Assert.DoesNotContain(r.Warnings, w => w.ToString().Contains("no card yet", StringComparison.Ordinal));
    }
}
