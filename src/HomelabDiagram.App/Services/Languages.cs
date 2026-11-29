using System.Globalization;
using Microsoft.JSInterop;

namespace HomelabDiagram.App.Services;

/// <summary>UI languages. Add a Strings.&lt;code&gt;.resx and an entry here to add one.</summary>
public static class Languages
{
    public const string StorageKey = "homelab-diagram.lang";

    public static readonly IReadOnlyList<(string Code, string Name)> Available =
    [
        ("en", "English"),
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

    public static string Current => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
}
