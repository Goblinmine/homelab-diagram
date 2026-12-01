using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using static HomelabDiagram.Core.Tests.LinkRoutingTests;

namespace HomelabDiagram.Core.Tests;

/// <summary>Phase 3 review: a UPS feeds boxes, not containers, pools or the internet.</summary>
public class PowerLinkTests
{
    [Fact]
    public void Power_runs_between_devices_only()
    {
        var p = Lab();
        Assert.Contains("not to an item (immich)", p.Fails(Link(LinkKind.Power, "ups", "immich", "x")));
        Assert.Contains("not to a zone", p.Fails(Link(LinkKind.Power, "ups", "docker", "x")));
        p = p.Run(new AddNode { Node = new InternetNode { Id = "internet", X = 0, Y = 0 } });
        Assert.Contains("not to the internet", p.Fails(Link(LinkKind.Power, "ups", "internet", "x")));
        p = p.Run(Link(LinkKind.Flow, "ups", "immich", "f"));
        Assert.Contains("power runs between devices", p.Fails(new SetLink { Id = "f", Props = new System.Text.Json.Nodes.JsonObject { ["kind"] = "power" } }));
        // the kind a UPS link to a chip starts as: the next that fits, not power
        Assert.Equal(LinkKind.Flow, Templates.Template.DefaultLink(p, p.Find("ups")!, p.Find("immich")));
        Assert.Equal(LinkKind.Power, Templates.Template.DefaultLink(p, p.Find("ups")!, p.Find("nas")));
        Assert.False(Command.CanEnd(LinkKind.Power, p.Find("internet")!));
        Assert.True(Command.CanEnd(LinkKind.Flow, p.Find("immich")!));
        var broken = p with { Links = [new Link { Id = "bad", Kind = LinkKind.Power, A = new("ups"), B = new("immich") }] };
        Assert.Contains("Power from ups goes to immich; power runs between devices", ProjectValidator.Check(broken));
    }
}
