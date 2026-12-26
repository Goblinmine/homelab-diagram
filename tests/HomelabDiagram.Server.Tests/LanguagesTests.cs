using HomelabDiagram.App.Services;

namespace HomelabDiagram.Server.Tests;

/// <summary>The language a first visit gets from the browser (App/Services/Languages): here because this project references
/// the editor.</summary>
public class LanguagesTests
{
    private static bool Has(string code) => Languages.Available.Any(l => l.Code == code);

    [Theory]
    [InlineData(new[] { "vi-VN", "en-US" }, "vi")]
    [InlineData(new[] { "zh-CN" }, "zh")]
    [InlineData(new[] { "zh-Hans-TW" }, "zh")]
    [InlineData(new[] { "zh" }, "zh")]
    [InlineData(new[] { "en-GB" }, "en")]
    [InlineData(new[] { "de-DE", "vi" }, "vi")]
    [InlineData(new[] { "xx-YY" }, "en")]
    [InlineData(new string[0], "en")]
    public void Picks_the_first_browser_language_the_editor_has(string[] browser, string expected) =>
        Assert.Equal(expected, Languages.FromBrowser(browser));

    [Theory]
    [InlineData("zh-TW")]
    [InlineData("zh_hk")]
    [InlineData("zh-MO")]
    [InlineData("zh-Hant")]
    [InlineData("zh-Hant-SG")]
    public void Traditional_Chinese_for_Taiwan_Hong_Kong_Macau_and_Hant(string tag) =>
        Assert.Equal(Has("zh-Hant") ? "zh-Hant" : "zh", Languages.FromBrowser([tag]));

    [Fact]
    public void Skips_empty_entries() => Assert.Equal("vi", Languages.FromBrowser([null, " ", "vi"]));
}
