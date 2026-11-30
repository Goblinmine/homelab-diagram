using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Rendering;

/// <summary>What a legend can explain, and which of it the diagram actually uses.</summary>
public sealed record LegendInfo(IReadOnlyList<string> Used, IReadOnlyList<string> Speeds)
{
    public static readonly IReadOnlyList<string> AllKeys = ["trunk", "access", "console", "logical", "speed", "public", "internal", "lan", "ticks"];

    /// <summary>English default text of a row (translate with RenderContext.L).</summary>
    public static string DefaultText(string key) => key switch
    {
        "trunk" => "802.1Q trunk (tagged VLANs)",
        "access" => "access link, coloured by network",
        "console" => "console (HDMI + USB)",
        "logical" => "over the internet (not a cable)",
        "speed" => "line width = speed",
        "public" => "public via reverse proxy",
        "internal" => "local DNS only",
        "lan" => "only from LAN / VPN",
        "ticks" => "port networks (tall = untagged)",
        _ => key,
    };

    /// <summary>Rows for everything the project uses, in the standard order; speeds fastest first.</summary>
    public static LegendInfo Of(Project p)
    {
        var ctx = new RenderContext(p);
        var used = new HashSet<string>();
        var speeds = new HashSet<string>();
        foreach (var c in p.Cables)
        {
            switch (c.Style)
            {
                case CableStyle.Console: used.Add("console"); break;
                case CableStyle.Logical: used.Add("logical"); break;
                default:
                    used.Add(CableRenderer.LookOf(ctx, c).Trunk ? "trunk" : "access");
                    if (string.IsNullOrEmpty(c.Speed)) break; // not known yet (imported files): nothing to explain
                    used.Add("speed");
                    speeds.Add(c.Speed);
                    break;
            }
        }
        foreach (var n in p.Nodes)
        {
            switch (n)
            {
                case DeviceNode d:
                    if (d.Host is not null) used.Add("public");
                    if (d.Internal is not null) used.Add("internal");
                    if (d.ShowPortRow && d.Ports.Any(x => x.Untagged is not null || x.Tagged.Count > 0)) used.Add("ticks");
                    break;
                case GuestNode g:
                    if (g.Host is not null || g.Apps.Any(a => a.Host is not null)) used.Add("public");
                    if (g.Internal is not null) used.Add("internal");
                    if (g.Exposure == "local") used.Add("lan");
                    break;
            }
        }
        var theme = ctx.Theme;
        return new LegendInfo(
            AllKeys.Where(used.Contains).ToList(),
            speeds.OrderByDescending(theme.SpeedWidth).ThenBy(s => s).ToList());
    }
}
