using System.Globalization;
using Microsoft.JSInterop;

namespace HomelabDiagram.App.Services;

/// <summary>UI languages. Add a Strings.&lt;code&gt;.resx and an entry here to add one.</summary>
public static class Languages
{
    /// <summary>The preview of the next version keeps its own (see <see cref="BuildInfo"/>).</summary>
    public static string StorageKey => BuildInfo.IsPreview ? "homelab-diagram-next.lang" : "homelab-diagram.lang";

    public static readonly IReadOnlyList<(string Code, string Name)> Available =
    [
        ("en", "English"),
        ("vi", "Tiếng Việt"),
        ("zh", "简体中文"),
        ("zh-Hant", "繁體中文"),
    ];

    /// <summary>The first of the browser's languages (navigator.languages, e.g. "zh-TW", "de-DE") the editor has, else
    /// English. Chinese goes by script: Traditional for zh-Hant, Taiwan, Hong Kong and Macau, Simplified otherwise.</summary>
    public static string FromBrowser(IEnumerable<string?> tags)
    {
        foreach (var tag in tags)
        {
            if (string.IsNullOrWhiteSpace(tag)) continue;
            var parts = tag.Trim().Split('-', '_');
            var lang = parts[0].ToLowerInvariant();
            var rest = parts.Skip(1).Select(p => p.ToLowerInvariant()).ToArray();
            string[] candidates = lang == "zh"
                ? rest.Contains("hant") || (!rest.Contains("hans") && rest.Any(p => p is "tw" or "hk" or "mo")) ? ["zh-Hant", "zh"] : ["zh"]
                : [tag.Trim(), lang];
            foreach (var c in candidates)
                if (Available.FirstOrDefault(l => string.Equals(l.Code, c, StringComparison.OrdinalIgnoreCase)) is { Code: { } code })
                    return code;
        }
        return "en";
    }

    /// <summary>Apply the stored language before the app starts (satellite resources load for it). Without one, the
    /// browser's languages pick it (not stored, so it follows the browser until the user picks one).</summary>
    public static async Task ApplyStoredAsync(IJSRuntime js)
    {
        string? code = null;
        try { code = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey); }
        catch (JSException) { }
        if (code is null || Available.All(l => l.Code != code))
        {
            string?[] browser = [];
            try { browser = await js.InvokeAsync<string?[]>("navigator.languages.slice") ?? []; }
            catch (JSException) { }
            code = FromBrowser(browser);
        }
        var culture = CultureInfo.GetCultureInfo(code);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    /// <summary>The code in <see cref="Available"/> of the UI culture: its full name first, so zh-Hant isn't taken for zh.</summary>
    public static string Current
    {
        get
        {
            var name = CultureInfo.CurrentUICulture.Name;
            return Available.Any(l => l.Code == name) ? name : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        }
    }
}
