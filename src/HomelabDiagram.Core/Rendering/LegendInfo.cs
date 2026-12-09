using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Rendering;

/// <summary>What a legend can explain, and which of it the diagram actually uses.</summary>
public sealed record LegendInfo(IReadOnlyList<string> Used, IReadOnlyList<string> Speeds)
{
    /// <summary>Every row, in the standard order. "logical" is the tunnel row (its key from before links had kinds).</summary>
    public static readonly IReadOnlyList<string> AllKeys =
        ["trunk", "access", "bond", "console", "logical", "wireless", "powerline", "power", "flow", "speed", "public", "internal", "lan", "ticks", "overlay"];

    /// <summary>English default text of a row (translate with RenderContext.L).</summary>
    public static string DefaultText(string key) => key switch
    {
        "trunk" => "802.1Q trunk (tagged VLANs)",
        "access" => "access link, coloured by network",
        "bond" => "link aggregation (LACP): cables bonded into one link",
        "console" => "console (HDMI + USB)",
        "logical" => "over the internet (not a cable)",
        "wireless" => "Wi-Fi",
        "powerline" => "powerline (network over the mains wiring)",
        "power" => "power (plug at the powered device)",
        "flow" => "data flow or dependency",
        "speed" => "line width = speed",
        "public" => "public via reverse proxy",
        "internal" => "local DNS only",
        "lan" => "only from LAN / VPN",
        "ticks" => "port networks (tall = untagged)",
        "overlay" => "member of an overlay network (Tailscale…)",
        _ => key,
    };

    /// <summary>Rows for everything the project uses, in the standard order; speeds fastest first.</summary>
    public static LegendInfo Of(Project p)
    {
        var ctx = new RenderContext(p);
        var used = new HashSet<string>();
        var speeds = new HashSet<string>();
        foreach (var c in p.Links.Where(l => p.Shows(l.Kind)))
        {
            switch (c.Kind)
            {
                case LinkKind.Console: used.Add("console"); break;
                case LinkKind.Tunnel: used.Add("logical"); break;
                case LinkKind.Wireless: used.Add("wireless"); break;
                case LinkKind.Power: used.Add("power"); break;
                case LinkKind.Powerline: used.Add("powerline"); break;
                case LinkKind.Flow: used.Add("flow"); break;
                default:
                    used.Add(LinkRenderer.LookOf(ctx, c).Trunk ? "trunk" : "access");
                    if (string.IsNullOrEmpty(c.Speed)) break; // not known yet (imported files): nothing to explain
                    used.Add("speed");
                    speeds.Add(c.Speed);
                    break;
            }
        }
        if (p.Shows(LinkKind.Cable) && Bonds.Of(p).Count > 0) used.Add("bond");
        if (p.Nodes.Any(n => n.OverlayIds.Any(o => p.FindVlan(o) is not null))) used.Add("overlay");
        foreach (var n in p.Nodes)
        {
            switch (n)
            {
                case DeviceNode d:
                    if (d.Host is not null) used.Add("public");
                    if (d.Internal is not null) used.Add("internal");
                    if (d.ShowPortRow && d.Ports.Any(x => x.Untagged is not null || x.Tagged.Count > 0)) used.Add("ticks");
                    break;
                case ItemNode i:
                    if (i.Host is not null || i.Rows.Any(r => r.Host is not null)) used.Add("public");
                    if (i.Internal is not null) used.Add("internal");
                    if (i.Exposure == "local") used.Add("lan");
                    break;
            }
        }
        var theme = ctx.Theme;
        return new LegendInfo(
            AllKeys.Where(used.Contains).ToList(),
            speeds.OrderByDescending(theme.SpeedWidth).ThenBy(s => s).ToList());
    }
}
