using System.Reflection;
using Microsoft.JSInterop;

namespace HomelabDiagram.App.Services;

/// <summary>
/// Which build this is. The version is baked in when it is built (scripts/build-pages.sh: -p:InformationalVersion);
/// the channel comes from index.html (&lt;meta name="hd-channel"&gt;): "release", or "next" for the preview of main
/// under next/ on GitHub Pages, which keeps its own storage (see editor.js) and shows a Preview pill.
/// </summary>
public static class BuildInfo
{
    /// <summary>The preview of the next version on GitHub Pages (the release links to it).</summary>
    public const string PreviewUrl = "https://goblinmine.github.io/homelab-diagram/next/";

    /// <summary>The release next to the preview: the preview lives in next/ under it.</summary>
    public const string ReleaseUrl = "../";

    public static string Channel { get; private set; } = "release";

    public static bool IsPreview => Channel == "next";

    /// <summary>"0.2.1", "0.2.0-next" for the preview, "0.0.0-dev" for a build from source.</summary>
    public static string Version { get; }

    /// <summary>The commit it was built from, short ("abc1234"), when the version names it.</summary>
    public static string? Commit { get; }

    static BuildInfo()
    {
        var informational = typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        (Version, Commit) = Parse(informational);
    }

    /// <summary>"0.2.0-next+abc1234" → ("0.2.0-next", "abc1234"); a full commit hash is shortened, a leading "v" dropped.</summary>
    public static (string Version, string? Commit) Parse(string? informational)
    {
        if (string.IsNullOrWhiteSpace(informational)) return ("0.0.0-dev", null);
        var plus = informational.IndexOf('+');
        var version = (plus < 0 ? informational : informational[..plus]).TrimStart('v');
        var commit = plus < 0 ? null : informational[(plus + 1)..];
        if (commit is { Length: > 7 } && commit.All(Uri.IsHexDigit)) commit = commit[..7];
        return (version, string.IsNullOrEmpty(commit) ? null : commit);
    }

    /// <summary>Read the channel from index.html, before anything touches the browser's storage.</summary>
    public static async Task InitAsync(IJSRuntime js)
    {
        try
        {
            await using var module = await js.InvokeAsync<IJSObjectReference>("import", "./js/editor.js");
            Channel = await module.InvokeAsync<string>("buildChannel") is "next" ? "next" : "release";
        }
        catch (JSException) { /* stays "release" */ }
    }
}
