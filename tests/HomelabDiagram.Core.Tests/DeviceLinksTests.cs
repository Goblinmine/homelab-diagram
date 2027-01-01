using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Tests;

public class DeviceLinksTests
{
    [Theory]
    [InlineData("host", "ssh://host")]
    [InlineData("192.0.2.7", "ssh://192.0.2.7")]
    [InlineData("2001:db8::1", "ssh://[2001:db8::1]")]
    public void Builds_ssh_links(string target, string expected) =>
        Assert.Equal(expected, new DeviceConnection { Protocol = AccessProtocol.SSH }.Destination(target));

    [Theory]
    [InlineData("demo:password@host")]
    [InlineData("ssh://host")]
    [InlineData("[::1]:22")]
    [InlineData("host:0")]
    [InlineData("host:65536")]
    [InlineData("host?command=whoami")]
    [InlineData("host/path")]
    [InlineData("host%0a")]
    [InlineData("-option")]
    [InlineData("host;cmd")]
    [InlineData("bad host")]
    [InlineData("user@@host")]
    public void Rejects_invalid_targets_at_edit_and_render_time(string value)
    {
        var c = new DeviceConnection { Protocol = AccessProtocol.SSH, Host = value };
        AssertRejected(c);
        Assert.Null(c.Destination("fallback"));
    }

    private static void AssertRejected(DeviceConnection entry)
    {
        var project = TestData.Small();
        var d = (DeviceNode)project.Find("pc")!;
        var edit = Edits.Node(d, d with { Connections = [entry] })!;
        Assert.False(edit.Apply(project).Ok);
    }

    [Fact]
    public void Custom_destination_survives_save_and_keeps_web_links_independent()
    {
        var project = TestData.Small();
        var d = (DeviceNode)project.Find("pc")!;
        var p = project.Run(Edits.Node(d, d with
        {
            Ip = "192.0.2.1",
            Url = "https://example.org:8080/ui",
            Connections = [
                new() { Protocol = AccessProtocol.SSH, Username = "user", Host = "jump", Port = 2222 },
                new() { Protocol = AccessProtocol.HTTPS }
            ]
        })!);
        var device = Assert.IsType<DeviceNode>(ProjectJson.Deserialize(ProjectJson.Serialize(p)).Find("pc"));
        var links = DeviceLinks.For(device, new());
        Assert.Equal("ssh://user@jump:2222", links.Entries[0].Destination(links.Address));
        Assert.Equal("https://example.org:8080/ui", links.Web);
        Assert.Equal("https://192.0.2.1/", links.Entries[1].Destination(links.Address));
    }

    [Fact]
    public void Only_use_explicit_device_addresses()
    {
        var d = new DeviceNode { Id = "device", Name = "server", Url = "javascript:alert(1)" };
        Assert.False(DeviceLinks.For(d, new()).Any);
        Assert.Null(DeviceLinks.For(d with { Url = "https://user:password@example.org/" }, new()).Web);
        Assert.Equal("server.internal", DeviceLinks.For(d with { Internal = "server" }, new()).Address);
        Assert.Equal("server.example.org", DeviceLinks.For(d with { Host = "server" }, new() { Domain = "example.org" }).Address);
        Assert.Equal("[2001:db8::1]", DeviceLinks.For(d with { Ip = "2001:db8::1" }, new()).Address);
    }

    [Fact]
    public void Custom_ports_work_with_ipv6()
    {
        var d = new DeviceNode
        {
            Id = "device",
            Ip = "2001:db8::2",
            Connections = [
                new() { Protocol = AccessProtocol.VNC, Port = 5901 },
                new() { Protocol = AccessProtocol.Telnet, Port = 2323 },
                new() { Protocol = AccessProtocol.RDP, Port = 3390 }
            ]
        };
        var links = DeviceLinks.For(d, new());
        var urls = links.Entries.Select(c => c.Destination(links.Address)).ToList();
        Assert.Contains("vnc://[2001:db8::2]:5901", urls);
        Assert.Contains("telnet://[2001:db8::2]:2323", urls);
        Assert.StartsWith("full address:s:[2001:db8::2]:3390\r\n", DeviceLinks.RdpFile(urls.Last()));
    }

    [Fact]
    public void Preserve_list_order_repeated_protocols_and_an_explicit_empty_list()
    {
        var p = TestData.Small();
        var d = (DeviceNode)p.Find("pc")!;
        Assert.Empty(DeviceLinks.For(d with { Template = "patch-panel" }, new()).Entries);
        Assert.Empty(DeviceLinks.For(d with { Ip = "192.0.2.1" }, new()).Entries);
        var custom = d with
        {
            Connections = [
                new() { Protocol = AccessProtocol.HTTP, Name = "Charts", Port = 3000, Path = "/ui" },
                new() { Protocol = AccessProtocol.HTTP, Host = "media.example", Port = 9090 }
            ]
        };
        var edited = p.Run(Edits.Node(d, custom)!);
        var saved = ProjectJson.Deserialize(ProjectJson.Serialize(edited));
        var loaded = (DeviceNode)saved.Find("pc")!;
        Assert.Equal("Charts", loaded.Connections![0].Name);
        Assert.Equal("http://192.0.2.5:3000/ui", loaded.Connections[0].Destination("192.0.2.5"));
        Assert.Equal("http://media.example:9090/", loaded.Connections[1].Destination("192.0.2.5"));
        var empty = saved.Run(Edits.Node(loaded, loaded with { Connections = [] })!);
        Assert.Empty(DeviceLinks.For((DeviceNode)ProjectJson.Deserialize(ProjectJson.Serialize(empty)).Find("pc")!, new()).Entries);
    }

    [Theory]
    [InlineData(AccessProtocol.HTTP, 80)]
    [InlineData(AccessProtocol.HTTPS, 443)]
    [InlineData(AccessProtocol.SSH, 22)]
    [InlineData(AccessProtocol.Telnet, 23)]
    [InlineData(AccessProtocol.RDP, 3389)]
    [InlineData(AccessProtocol.VNC, 5900)]
    public void Selecting_type_resets_only_the_relevant_settings(AccessProtocol type, int port)
    {
        var c = new DeviceConnection { Protocol = type == AccessProtocol.SSH ? AccessProtocol.HTTP : AccessProtocol.SSH, Port = 1234 };
        Assert.Equal(port, c.ChangeType(type).EffectivePort);
        Assert.Equal(8080, (c.ChangeType(type) with { Port = 8080 }).EffectivePort);
    }

    [Fact]
    public void Reject_invalid_connection_data()
    {
        var c = new DeviceConnection { Protocol = AccessProtocol.HTTP };
        Assert.False((c with { Path = "//untrusted.example" }).Valid());
        Assert.False((c with { Port = 0 }).Valid());
        Assert.False((c with { Port = 65536 }).Valid());
        Assert.False((c with { Protocol = AccessProtocol.SSH, Username = "user:password" }).Valid());
        var edit = new SetNodeProps { Id = "pc", Props = JsonNode.Parse("""{"connections":[{"protocol":"HTTP","port":-1}]}""")!.AsObject() };
        Assert.False(edit.Apply(TestData.Small()).Ok);
    }

    [Theory]
    [InlineData("host\r\nredirectclipboard:i:1")]
    [InlineData("name@server")]
    [InlineData("example.org/file")]
    [InlineData("host%0d%0a")]
    public void Invalid_destinations_never_generate_files_or_links(string host)
    {
        var links = DeviceLinks.For(new DeviceNode { Id = "dev", Ip = host, Connections = [new() { Protocol = AccessProtocol.SSH }] }, new());
        Assert.False(links.Any);
        Assert.Null(DeviceLinks.RdpFile(host + ":3389"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65536)]
    public void Rejects_out_of_range_ports(int port) =>
        AssertRejected(new() { Protocol = AccessProtocol.RDP, Port = port });

    [Fact]
    public void Rejects_credentials_and_paths_that_change_the_host()
    {
        AssertRejected(new() { Protocol = AccessProtocol.SSH, Username = "user:password" });
        AssertRejected(new() { Protocol = AccessProtocol.HTTP, Path = "//other.example" });
        AssertRejected(new() { Protocol = AccessProtocol.HTTPS, Path = @"/\other.example" });
    }

    [Theory]
    [InlineData("10.0.0.5/24", "10.0.0.5")]
    [InlineData("10.0.0.5:8123", "10.0.0.5")]
    [InlineData("[fd00::5]:80", "[fd00::5]")]
    [InlineData("DHCP", null)]
    public void Parses_ip_fields_without_guessing_services(string ip, string? expected)
    {
        var links = DeviceLinks.For(new DeviceNode { Id = "dev", Ip = ip }, new());
        Assert.Equal(expected, links.Address);
        Assert.False(links.Any);
        Assert.Empty(links.Entries);
    }

    [Fact]
    public void Falls_back_to_local_then_public_names()
    {
        var meta = new Meta { LocalDomain = "lan", Domain = "example.org" };
        var d = new DeviceNode { Id = "dev", Ip = "DHCP", Internal = "pc", Host = "remote" };
        Assert.Equal("pc.lan", DeviceLinks.For(d, meta).Address);
        Assert.Equal("remote.example.org", DeviceLinks.For(d with { Internal = null }, meta).Address);
        Assert.Equal("remote.example.net", DeviceLinks.For(d with { Internal = null, Host = "remote.example.net." }, meta).Address);
    }

    [Fact]
    public void Copy_uses_validated_destinations()
    {
        var ssh = new DeviceConnection { Protocol = AccessProtocol.SSH, Username = "demo", Port = 2222 };
        Assert.Equal("ssh -p 2222 demo@2001:db8::1", ssh.CopyText("2001:db8::1"));
        Assert.Null(ssh.CopyText("-option"));
        Assert.Equal("https://host/", ssh.ChangeType(AccessProtocol.HTTPS).CopyText("host"));
    }

    [Theory]
    [InlineData("SSH")]
    [InlineData("HTTP")]
    [InlineData("HTTPS")]
    [InlineData("VNC")]
    [InlineData("RDP")]
    [InlineData("Telnet")]
    public void Protocols_round_trip_as_lowercase(string name)
    {
        var project = TestData.Small();
        var d = (DeviceNode)project.Find("pc")!;
        var c = new DeviceConnection { Protocol = Enum.Parse<AccessProtocol>(name) };
        var edited = project.Run(Edits.Node(d, d with { Connections = [c] })!);
        var json = ProjectJson.Serialize(edited);
        var lower = name.ToLowerInvariant();
        Assert.Contains($"\"{lower}\"", json);
        var saved = ProjectJson.Deserialize(json);
        Assert.Equal(c, ((DeviceNode)saved.Find("pc")!).Connections!.Single());
    }
}
