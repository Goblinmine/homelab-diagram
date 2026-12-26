using System.Text.Json;
using HomelabDiagram.App.Services;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Model;
using Microsoft.JSInterop;

namespace HomelabDiagram.Server.Tests;

/// <summary>The autosave (App/Services/ProjectFiles), with the browser's storage faked: here because this project references the
/// editor.</summary>
public class ProjectFilesTests
{
    private const string Broken = """{"schemaVersion":3,"nodes":[{"kind":"item","id":"a","name":"A","type":"VM","parent":"a"}]}""";

    private sealed class Browser : IJSRuntime, IJSObjectReference
    {
        public string? Stored { get; set; }
        public string? FileText { get; set; }
        public string? ReadError { get; set; }
        public int Writes { get; private set; }
        public bool CancelSave { get; set; }
        public (string Name, string Text)? Saved { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            object? result = null;
            switch (identifier)
            {
                case "import": result = this; break;
                case "openText" when FileText is not null:
                    result = JsonSerializer.Deserialize<TValue>(JsonSerializer.Serialize(new { Name = "nas.homelab.json", Text = FileText, Error = ReadError }));
                    break;
                case "idbGet": result = Stored; break;
                case "idbSet": (Stored, Writes) = ((string)args![1]!, Writes + 1); break;
                case "saveText" when !CancelSave:
                    Saved = ((string)args![0]!, (string)args[1]!);
                    result = args[0];
                    break;
            }
            return ValueTask.FromResult((TValue)result!);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static (ProjectFiles Files, EditorState State) Editor(Browser browser)
    {
        var l = new McpBridgeTests.Echo();
        var state = new EditorState(l);
        var js = new JsBridge(browser);
        var files = new ProjectFiles(state, js, new IconService(new HttpClient { BaseAddress = new Uri("http://localhost/") }, state, js), l);
        files.Start();
        return (files, state);
    }

    [Theory]
    [InlineData("{}", "not a homelab-diagram project file")]
    [InlineData("""{"schemaVersion":3,"schemaVersion":3}""", "schemaVersion")]
    [InlineData("""{"nodes":[{"kind":"device","id":"nas","name":"NAS","ports":null}]}""", "Could not open")]
    [InlineData(Broken, "cards can't be inside each other: a → a")]
    [InlineData("""{"nodes":[{"kind":"device","id":"nas","x":40,"y":40,"ports":null}]}""", "Could not open", "inventory")]
    [InlineData("""{"nodes":[{"kind":"device","id":"nas","x":40,"y":40,"ports":[{"id":"p1","tagged":null}]}]}""", "Could not open")]
    [InlineData("""{"nodes":[{"kind":"device","id":"nas","parent":"missing","icons":null}]}""", "Could not open")]
    [InlineData("""{"icons":null,"nodes":[{"kind":"device","id":"nas","parent":"missing","icons":["#"]}]}""", "Could not open")]
    [InlineData("""{"nodes":[{"kind":"device","id":"nas","parent":"missing","fields":[null]}]}""", "Could not open", "inventory")]
    [InlineData("""{"schemaVersion":3,"meta":{"labels":null}}""", "Could not open")]
    [InlineData("""{"schemaVersion":3,"redaction":null}""", "Could not open")]
    [InlineData("""{"nodes":[{"kind":"device","id":"nas","parent":"missing","type":null}]}""", "Could not open")]
    public async Task Failed_open_returns_the_file_and_reason_without_replacing_the_diagram(string text, string reason, string view = "diagram")
    {
        var browser = new Browser { FileText = text };
        var (files, state) = Editor(browser);
        state.Load(new Project(), "current.homelab.json");
        Assert.True(state.Dispatch(new AddNode { Node = new DeviceNode { Id = "pc", Name = "PC" } }).Ok);
        state.SetView(view);
        var current = state.Project;
        var saves = 0;
        state.ProjectChanged += () => saves++;

        var (opened, error) = await files.OpenAsync();
        Assert.False(opened);
        Assert.Contains("nas.homelab.json", error);
        Assert.Contains(reason, error);
        Assert.Same(current, state.Project);
        Assert.Equal("current.homelab.json", state.FileName);
        Assert.Null(state.LastError);
        Assert.Equal(0, saves);
        state.Undo();
        Assert.Empty(state.Project.Nodes);
    }

    [Fact]
    public async Task A_broken_reference_still_opens_and_is_listed_in_the_inventory()
    {
        var browser = new Browser { FileText = """{"nodes":[{"kind":"device","id":"nas","vlan":"missing","fields":null,"tags":null}]}""" };
        var (files, state) = Editor(browser);
        state.SetView("inventory");

        Assert.Equal((true, (string?)null), await files.OpenAsync());
        Assert.Contains(state.Problems, problem => problem.Node == "nas");
    }

    [Fact]
    public async Task An_unreadable_file_reports_the_browser_error_and_name()
    {
        var (files, _) = Editor(new Browser { FileText = "", ReadError = "Cannot read this file" });
        var (opened, error) = await files.OpenAsync();
        Assert.False(opened);
        Assert.Equal("Could not open nas.homelab.json: Cannot read this file", error);
    }

    [Fact]
    public async Task Cancelling_the_file_picker_is_distinct_from_opening_a_project()
    {
        var browser = new Browser();
        var (files, state) = Editor(browser);
        Assert.Equal((false, (string?)null), await files.OpenAsync());
        browser.FileText = ProjectJson.Serialize(new Project());
        Assert.Equal((true, (string?)null), await files.OpenAsync());
        Assert.Equal("nas.homelab.json", state.FileName);
    }

    private static string Autosaved(string project) => JsonSerializer.Serialize(new { Project = project, FileName = "lab.homelab.json", Dirty = true });

    private static async Task<(ProjectFiles, EditorState)> StartRefusedAsync(Browser browser)
    {
        var (files, state) = Editor(browser);
        Assert.False(await files.RestoreAsync());
        files.New();   // what the editor does when nothing was restored
        return (files, state);
    }

    [Fact]
    public async Task A_refused_autosave_is_not_overwritten_until_it_is_downloaded()
    {
        var browser = new Browser { Stored = Autosaved(Broken) };
        var before = browser.Stored;
        var (files, state) = await StartRefusedAsync(browser);
        Assert.Equal("cards can't be inside each other: a → a", files.Refused?.Why);

        Assert.True(state.Dispatch(new AddNode { Node = new DeviceNode { Id = "new", Name = "new" } }).Ok);
        await Task.Delay(1500);   // longer than the autosave waits after a change
        Assert.Equal((before, 0), (browser.Stored, browser.Writes));

        browser.CancelSave = true;
        Assert.False(await files.DownloadRefusedAsync());
        Assert.NotNull(files.Refused);
        Assert.Equal(before, browser.Stored);

        browser.CancelSave = false;
        Assert.True(await files.DownloadRefusedAsync());
        Assert.Equal(("lab.homelab.json", Broken), browser.Saved);   // as it was stored
        Assert.Null(files.Refused);

        // what was drawn meanwhile is autosaved now, and the next start restores it
        var (again, next) = Editor(browser);
        Assert.True(await again.RestoreAsync());
        Assert.NotNull(next.Project.Find("new"));
    }

    [Fact]
    public async Task Discarding_a_refused_autosave_replaces_it()
    {
        var browser = new Browser { Stored = Autosaved(Broken) };
        var (files, _) = await StartRefusedAsync(browser);
        await files.DiscardRefusedAsync();
        Assert.Null(files.Refused);
        Assert.Null(browser.Saved);
        Assert.True(await Editor(browser).Files.RestoreAsync());
    }

    [Fact]
    public async Task An_autosave_that_is_not_readable_at_all_is_kept_as_it_is()
    {
        var browser = new Browser { Stored = "{\"Project\": \"{" };
        var (files, _) = await StartRefusedAsync(browser);
        Assert.Equal("{\"Project\": \"{", files.Refused?.Json);
    }

    [Fact]
    public async Task Without_an_autosave_nothing_is_refused()
    {
        var (files, _) = await StartRefusedAsync(new Browser());
        Assert.Null(files.Refused);
    }
}
