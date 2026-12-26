using System.Collections.Immutable;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class InventoryTests
{
    private static Project Example() => ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")));

    private static InventoryRow Row(IReadOnlyList<InventoryRow> rows, string id) => rows.Single(r => r.Id == id);

    [Fact]
    public void The_example_lists_every_device_the_internet_and_every_item()
    {
        var p = Example();
        var rows = Inventory.Rows(p);
        Assert.Equal(p.Nodes.Count(n => n is DeviceNode or InternetNode or ItemNode), rows.Count);
        Assert.Equal(29, rows.Count);
        // top of the diagram first: the internet, then the ONT, the firewall, the switch…
        Assert.Equal(["internet", "ont", "pfsense", "switch"], rows.Take(4).Select(r => r.Id));
        // each host is followed by its items
        var hydra = rows.ToList().FindIndex(r => r.Id == "hydra");
        Assert.Equal("vm-100", rows[hydra + 1].Id);
        Assert.Equal(1, rows[hydra + 1].Depth);
    }

    [Fact]
    public void Rows_work_out_runs_on_network_and_full_ip()
    {
        var p = Example();
        var rows = Inventory.Rows(p);
        // a chip in the SERVERS zone: ".200" with the zone's subnet, the zone's network, on hydra
        var edge = Row(rows, "ct-200");
        Assert.Equal("10.20.30.200", edge.Ip);
        Assert.True(edge.IpFromSubnet);
        Assert.Equal("30", edge.Network);
        Assert.Equal("SERVERS", edge.NetworkName);
        Assert.True(edge.NetworkInherited);
        Assert.Equal("hydra", edge.RunsOn);
        Assert.Equal("hydra", edge.RunsOnName);
        Assert.Equal("Container", edge.Type);
        Assert.Equal("200", edge.Ref);
        // no IP of its own: the ref is the last part of the address, as on the chip
        Assert.Equal("10.20.30.201", Row(rows, "ct-201").Ip);
        Assert.Equal("status.example.com", Row(rows, "ct-201").Hostname);
        // an item with its own network and address
        var ha = Row(rows, "vm-100");
        Assert.Equal(("10.20.40.2", "IoT", false), (ha.Ip, ha.NetworkName, ha.NetworkInherited));
        // a device: own network, cable peers, nothing to run on
        var nas = Row(rows, "nas");
        Assert.Equal(("10.20.30.5", "SERVERS", "NAS"), (nas.Ip, nas.NetworkName, nas.Type));
        Assert.Null(nas.RunsOn);
        Assert.Equal(["core-sw"], nas.ConnectedTo);
        Assert.Contains("PiKVM", Row(rows, "hydra").ConnectedTo);
        // overlay memberships are part of the network column
        var ts = p.Run(
            new AddVlan { Vlan = new Vlan { Id = "ts", Name = "Tailscale", Overlay = true } },
            new SetNodeProps { Id = "nas", Props = new() { ["overlays"] = new System.Text.Json.Nodes.JsonArray("ts") } });
        Assert.Equal("SERVERS + Tailscale", Inventory.Text(Row(Inventory.Rows(ts), "nas"), "network"));
    }

    [Fact]
    public void Power_links_give_powered_by_and_links_give_connected_to()
    {
        var p = TestData.Small().Run(
            new AddNode { Node = new DeviceNode { Id = "ups", Role = "ups", Name = "UPS", X = 0, Y = 600 } },
            new Connect { Link = new Link { Id = "pw", Kind = LinkKind.Power, A = new("ups"), B = new("srv"), Label = "outlet 2" } },
            new Connect { Link = new Link { Id = "fl", Kind = LinkKind.Flow, A = new("ct1"), B = new("pc") } });
        var rows = Inventory.Rows(p);
        Assert.Equal(["UPS (outlet 2)"], Row(rows, "srv").PoweredBy);
        Assert.Empty(Row(rows, "ups").PoweredBy);
        Assert.DoesNotContain("UPS", Row(rows, "srv").ConnectedTo);
        Assert.Equal(["Switch", "Traefik"], Row(rows, "pc").ConnectedTo);
        Assert.Equal("Server", Row(rows, "ct1").RunsOnName);
    }

    [Fact]
    public void Columns_include_every_field_name_in_use_once()
    {
        var p = TestData.Small().Run(
            new SetNodeProps { Id = "pc", Props = new() { ["fields"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["name"] = "Serial", ["value"] = "A1" }) } },
            new SetNodeProps { Id = "srv", Props = new() { ["fields"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["name"] = "serial", ["value"] = "B2" }, new System.Text.Json.Nodes.JsonObject { ["name"] = "Rack position", ["value"] = "U12" }) } });
        var cols = Inventory.Columns(p);
        Assert.Equal(["field:Serial", "field:Rack position"], cols.Where(c => c.IsField).Select(c => c.Key));
        var rows = Inventory.Rows(p);
        Assert.Equal("B2", Inventory.Text(Row(rows, "srv"), "field:Serial"));
        Assert.Equal("", Inventory.Text(Row(rows, "sw"), "field:Serial"));
    }

    [Fact]
    public void Sorting_by_ip_goes_by_number_and_names_in_natural_order()
    {
        var p = Example();
        var rows = Inventory.Rows(p).ToList();
        rows.Sort((a, b) => Inventory.Compare(a, b, "ip"));
        var ips = rows.Select(r => r.Ip).Where(ip => ip is not null).ToList();
        Assert.Equal("10.20.10.1", ips[0]);
        Assert.True(ips.IndexOf("10.20.10.5") < ips.IndexOf("10.20.10.20"), "10.20.10.5 sorts before 10.20.10.20");
        // rows without an address go last, after those that only say DHCP
        Assert.Null(rows[^1].Ip);
        Assert.True(rows.Last(r => Inventory.Text(r, "ip").Length > 0) is { Ip: null, Dhcp: true });
        Assert.True(Inventory.Natural("ct-2", "ct-10") < 0);
        Assert.True(Inventory.Natural("Plex", "audiobookshelf") > 0);
    }

    [Fact]
    public void Csv_quotes_commas_quotes_and_line_breaks()
    {
        var p = TestData.Small().Run(new SetNodeProps
        {
            Id = "pc",
            Props = new() { ["name"] = "PC, \"main\"", ["notes"] = "line one\nline two", ["tags"] = new System.Text.Json.Nodes.JsonArray("a", "b") },
        });
        var cols = new[] { "name", "ip", "tags", "notes" }.Select(k => Inventory.Builtin.Single(c => c.Key == k)).ToList();
        var csv = Inventory.ToCsv(p, Inventory.Rows(p).Where(r => r.Id == "pc"), cols, new InventoryExport { Redacted = false });
        Assert.Equal("Name,IP,Tags,Notes\r\n\"PC, \"\"main\"\"\",,\"a, b\",\"line one\nline two\"\r\n", csv);
    }

    [Fact]
    public void Redacted_markdown_has_no_real_domain_no_fields_no_notes_and_no_public_ip()
    {
        var p = TestData.Small().Run(
            new SetNodeProps
            {
                Id = "pc",
                Props = new()
                {
                    ["ip"] = "85.12.33.4",
                    ["host"] = "pc",
                    ["notes"] = "secret",
                    ["fields"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["name"] = "Serial", ["value"] = "SN-123" }),
                },
            });
        var cols = Inventory.Columns(p);
        var rows = Inventory.Rows(p);
        var md = Inventory.ToMarkdown(p, rows, cols, new InventoryExport { Redacted = true });
        Assert.DoesNotContain("example.com", md);
        Assert.Contains("pc.redacted.com", md);
        Assert.DoesNotContain("SN-123", md);
        Assert.DoesNotContain("Serial", md);
        Assert.DoesNotContain("secret", md);
        Assert.DoesNotContain("85.12.33.4", md);
        Assert.Contains("x.x.x.x", md);
        // unredacted: everything is there
        var full = Inventory.ToMarkdown(p, rows, cols, new InventoryExport { Redacted = false });
        Assert.Contains("pc.example.com", full);
        Assert.Contains("SN-123", full);
        Assert.Contains("85.12.33.4", full);
        // a pipe table: header, separator, one line per row
        var lines = md.TrimEnd('\n').Split('\n');
        Assert.Equal(rows.Count + 2, lines.Length);
        Assert.StartsWith("| Name | Type |", lines[0]);
        Assert.StartsWith("| --- | --- |", lines[1]);
    }

    [Fact]
    public void Markdown_escapes_pipes_and_emphasis()
    {
        var p = TestData.Small().Run(new SetNodeProps { Id = "pc", Props = new() { ["name"] = "*arr | stack" } });
        var md = Inventory.ToMarkdown(p, Inventory.Rows(p).Where(r => r.Id == "pc"), [Inventory.Builtin[0]], new InventoryExport { Redacted = false });
        Assert.Contains(@"| \*arr \| stack |", md);
    }

    [Fact]
    public void Editing_a_short_ip_keeps_the_short_form_in_the_same_subnet()
    {
        var p = Example();
        var edge = p.Find<ItemNode>("ct-200")!;
        Assert.Equal(".50", Inventory.IpToStore(p, edge, "10.20.30.50"));
        Assert.Equal("10.20.40.50", Inventory.IpToStore(p, edge, "10.20.40.50"));
        Assert.Equal(".7", Inventory.IpToStore(p, edge, ".7"));
        Assert.Null(Inventory.IpToStore(p, edge, " "));
        // an item with a full address keeps full addresses
        Assert.Equal("10.20.40.3", Inventory.IpToStore(p, p.Find<ItemNode>("vm-100")!, "10.20.40.3"));
    }

    [Fact]
    public void Type_is_the_template_name_or_the_cards_own_tab_text()
    {
        var p = Example().Run(
            new AddNode { Node = (DeviceNode)Templates.TemplateSet.BuiltIn.Find("cloud")!.Create() with { Id = "tailscale", Name = "Tailscale", X = 0, Y = 0 } },
            new AddNode { Node = new DeviceNode { Id = "b2", Role = "cloud", Name = "B2", Type = "off-site backup", X = 0, Y = 200 } });
        var rows = Inventory.Rows(p);
        Assert.Equal("Cloud host / service", Templates.TemplateSet.BuiltIn.Find("cloud")!.Name);
        Assert.Equal(("Cloud host / service", false), (Row(rows, "tailscale").Type, Row(rows, "tailscale").TypeIsOwn));
        Assert.Equal(("Off-site backup", true), (Row(rows, "b2").Type, Row(rows, "b2").TypeIsOwn));
        // made from a template (same role and tab text): the template's name; another tab text with a capital first letter
        Assert.Equal(("NAS", "Firewall", "Switch"), (Row(rows, "nas").Type, Row(rows, "pfsense").Type, Row(rows, "switch").Type));
        Assert.Equal(("Fibre modem", "IP-KVM", "Dock"), (Row(rows, "ont").Type, Row(rows, "pikvm").Type, Row(rows, "laptop-dock").Type));
        Assert.Equal("Container", Row(rows, "ct-200").Type);
        // only for the table and its exports: the file and the card's tab keep the text as typed
        Assert.Equal(("fibre modem", "off-site backup"), (p.Find<DeviceNode>("ont")!.Type, p.Find<DeviceNode>("b2")!.Type));
        Assert.Equal("Fibre modem", Inventory.Text(Row(rows, "ont"), "type"));
        // a first word with capitals of its own stays as it is
        Assert.Equal(("iPhone dock", "IP-KVM", "Ups"), (Inventory.AsTypeName("iPhone dock"), Inventory.AsTypeName("IP-KVM"), Inventory.AsTypeName("ups")));
        Assert.Equal(("", "2.5G switch"), (Inventory.AsTypeName(""), Inventory.AsTypeName("2.5G switch")));
        // a translation applies to the editor's names only
        string Upper(string s) => s.ToUpperInvariant();
        Assert.Equal(("CLOUD HOST / SERVICE", "Off-site backup"), (Inventory.Text(Row(rows, "tailscale"), "type", Upper), Inventory.Text(Row(rows, "b2"), "type", Upper)));
    }

    [Fact]
    public void Exposure_is_a_column_that_sorts_translates_and_is_found_by_its_words()
    {
        var p = Example();
        var rows = Inventory.Rows(p);
        Assert.Contains(Inventory.Builtin, c => c.Key == "exposure" && !c.Default);
        Assert.Equal("Public", Inventory.Text(Row(rows, "ct-210"), "exposure"));
        Assert.Equal("LAN / VPN", Inventory.Text(Row(rows, "vm-100"), "exposure"));
        Assert.Equal("", Inventory.Text(Row(rows, "ct-200"), "exposure"));
        Assert.Equal("", Inventory.Text(Row(rows, "nas"), "exposure"));
        Assert.Equal("Öffentlich", Inventory.Text(Row(rows, "ct-210"), "exposure", s => s == "Public" ? "Öffentlich" : s));
        // sorted: LAN / VPN, then Public, then the rest
        var sorted = rows.ToList();
        sorted.Sort((a, b) => Inventory.Compare(a, b, "exposure"));
        Assert.Equal(["LAN / VPN", "Public"], sorted.Select(r => Inventory.Text(r, "exposure")).Where(t => t.Length > 0).Distinct());
        Assert.Equal("", Inventory.Text(sorted[^1], "exposure"));

        // the filter (and the outline) find them by public, local, LAN and VPN
        var exposed = p.Nodes.OfType<ItemNode>().Where(i => i.Exposure is not null).ToList();
        var pub = Search.Find(p, "public");
        Assert.All(exposed.Where(i => i.Exposure == "public"), i => Assert.Contains(i.Id, pub));
        Assert.DoesNotContain("ct-222", pub);
        foreach (var word in new[] { "local", "LAN", "vpn" })
            Assert.All(exposed.Where(i => i.Exposure == "local"), i => Assert.Contains(i.Id, Search.Find(p, word)));
        Assert.Equal("local · LAN / VPN", Search.Hits(p, "local").Single(h => h.Id == "ct-222").Matched);
        Assert.Equal("public", Search.Hits(p, "public").Single(h => h.Id == "ct-210").Matched);
    }

    [Fact]
    public void A_network_name_finds_its_devices_and_the_items_in_its_zones()
    {
        var p = Example();
        var found = Search.Find(p, "SERVERS");
        Assert.Contains("nas", found);
        Assert.Contains("ct-213", found);   // via the zone
        Assert.DoesNotContain("desktop", found);
    }
}

public class PublicIpRedactionTests
{
    [Theory]
    [InlineData("WAN 85.12.33.4/29", "WAN x.x.x.x/29")]
    [InlineData("192.168.1.1 · 10.0.0.1 · 172.20.0.1 · 100.101.102.103", "192.168.1.1 · 10.0.0.1 · 172.20.0.1 · 100.101.102.103")]
    [InlineData("doc 203.0.113.7 and 198.51.100.1", "doc 203.0.113.7 and 198.51.100.1")]
    [InlineData("v8.2.4.1 and 1.1.1.1:53", "v8.2.4.1 and x.x.x.x:53")]
    [InlineData("2a02:810d:4b3f::/48 and fd00::1 and 2001:db8::1", "x:x::x/48 and fd00::1 and 2001:db8::1")]
    [InlineData("at 12:30:45, mac 2c:54:91:88:c9:e3", "at 12:30:45, mac 2c:54:91:88:c9:e3")]
    [InlineData("netmask 255.255.255.0", "netmask 255.255.255.0")]
    public void Public_addresses_are_hidden(string text, string expected) =>
        Assert.Equal(expected, Redactor.HidePublicIps(text));

    [Fact]
    public void A_redacted_export_hides_a_public_ip_unless_switched_off()
    {
        var p = TestData.Small().Run(
            new SetNodeProps { Id = "pc", Props = new() { ["ip"] = "85.12.33.4" } },
            new SetVlan { Id = "20", Props = new() { ["subnet"] = "85.12.33.0/29" } });
        Assert.DoesNotContain("85.12.33", SvgExporter.Export(p, new ExportOptions { Redacted = true }));
        Assert.Contains("85.12.33.4", SvgExporter.Export(p, new ExportOptions { Redacted = false }));
        var off = p.Run(new SetRedaction { Props = new() { ["publicIps"] = false } });
        Assert.Contains("85.12.33.4", SvgExporter.Export(off, new ExportOptions { Redacted = true }));
        // old files without the setting hide them
        Assert.True(ProjectJson.Deserialize("""{"schemaVersion": 3, "redaction": {"domain": true}}""").Redaction.PublicIps);
    }

    [Theory]
    [InlineData("10.0.0.5", "10.0.0.5")]
    [InlineData("10.0.0.5/24", "10.0.0.5")]
    [InlineData("10.0.0.5:8123", "10.0.0.5")]
    [InlineData("[fd00::5]:80", "fd00::5")]
    [InlineData("DHCP", null)]
    [InlineData(".49", null)]
    [InlineData("1.2", null)]
    [InlineData("10.0.0.5, 10.0.0.6", null)]
    public void Ip_fields_are_read_leniently(string text, string? expected) =>
        Assert.Equal(expected, Redactor.ParseIp(text)?.ToString());
}
