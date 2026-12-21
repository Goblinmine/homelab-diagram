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

    /// <summary>Apply the stored language before the app starts (satellite resources load for it).</summary>
    public static async Task ApplyStoredAsync(IJSRuntime js)
    {
        string? code = null;
        try { code = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey); }
        catch (JSException) { }
        if (code is null || Available.All(l => l.Code != code)) code = "en";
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
