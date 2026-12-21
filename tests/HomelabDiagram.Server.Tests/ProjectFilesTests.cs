using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HomelabDiagram.App.Resources;
using HomelabDiagram.App.Services;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Mcp;
using HomelabDiagram.Core.Model;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;

namespace HomelabDiagram.Server.Tests;

public class ProjectFilesTests
{
    [Fact]
    public async Task Browser_mode_restores_and_autosaves_the_existing_key()
    {
        var saved = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Browser copy" } });
        var browser = new FakeJs();
        browser.Values["autosave"] = JsonSerializer.Serialize(new { Project = saved, FileName = "browser.homelab.json", Dirty = true });
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":false}");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);

        await files.InitializeAsync();

        Assert.False(files.Shared);
        Assert.Equal("Browser copy", state.Project.Meta.Title);
        Assert.Equal("browser.homelab.json", state.FileName);
        Assert.True(files.Dirty);

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Changed" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => browser.Sets.Count > 0);

        Assert.Equal("autosave", browser.Sets[^1].Key);
        Assert.Contains("Changed", browser.Sets[^1].Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Config_404_is_explicit_browser_mode()
    {
        var saved = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Browser copy" } });
        var browser = new FakeJs();
        browser.Values["autosave"] = JsonSerializer.Serialize(new { Project = saved, FileName = "browser.homelab.json", Dirty = true });
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.NotFound);
        var (files, state) = Make(browser, http, new FakeTimeProvider());

        await files.InitializeAsync();

        Assert.False(files.Shared);
        Assert.False(files.Offline);
        Assert.Equal("Browser copy", state.Project.Meta.Title);
    }

    [Theory]
    [InlineData("network")]
    [InlineData("server")]
    [InlineData("malformed")]
    [InlineData("unknown-status")]
    public async Task Unknown_config_state_fails_closed_to_shared_recovery(string failure)
    {
        var recovery = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Shared recovery" } });
        var browser = new FakeJs();
        browser.Values["shared-project-recovery"] = JsonSerializer.Serialize(new { Project = recovery, FileName = (string?)null, Dirty = true });
        var http = new FakeHttp();
        switch (failure)
        {
            case "network": http.EnqueueException(new HttpRequestException("offline")); break;
            case "server": http.Enqueue(HttpStatusCode.ServiceUnavailable); break;
            case "malformed": http.Enqueue(HttpStatusCode.OK, "not-json"); break;
            default: http.Enqueue(HttpStatusCode.Forbidden); break;
        }
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);

        await files.InitializeAsync();

        Assert.True(files.Shared);
        Assert.True(files.Offline);
        Assert.True(files.Dirty);
        Assert.Equal("Shared recovery", state.Project.Meta.Title);
        Assert.DoesNotContain(http.Requests, request => request.RequestUri!.AbsolutePath == "/api/project");

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Recovery edit" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => browser.Values["shared-project-recovery"].Contains("Recovery edit", StringComparison.Ordinal));
        Assert.DoesNotContain(browser.Sets, write => write.Key == "autosave");
    }

    [Fact]
    public async Task Unknown_config_without_recovery_reconnects_to_server_without_putting_fallback()
    {
        var server = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Server baseline" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.EnqueueException(new HttpRequestException("config offline"));
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, server, "\"v1\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);

        await files.InitializeAsync();

        Assert.False(files.Dirty);
        time.Advance(TimeSpan.FromSeconds(15));
        await EventuallyAsync(() => state.Project.Meta.Title == "Server baseline");

        Assert.Equal("\"v1\"", files.ETag);
        Assert.False(files.Offline);
        Assert.False(files.Dirty);
        Assert.False(files.Conflict);
        Assert.Empty(http.Bodies);
        Assert.DoesNotContain(http.Requests, request => request.Method == HttpMethod.Put);
    }

    [Fact]
    public async Task Unknown_config_with_edit_before_reconnect_preserves_local_as_conflict_without_putting()
    {
        var server = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Server baseline" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.EnqueueException(new HttpRequestException("config offline"));
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, server, "\"v1\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Offline edit" } });
        await EventuallyAsync(() => browser.Values.TryGetValue("shared-project-recovery", out var recovery) &&
            recovery.Contains("Offline edit", StringComparison.Ordinal));
        time.Advance(TimeSpan.FromSeconds(15));
        await EventuallyAsync(() => files.Conflict);

        Assert.Equal("Offline edit", state.Project.Meta.Title);
        Assert.Contains("Offline edit", browser.Values["shared-project-recovery"], StringComparison.Ordinal);
        Assert.Null(files.ETag);
        Assert.Equal("\"v1\"", files.RemoteETag);
        Assert.False(files.Offline);
        Assert.True(files.Dirty);
        Assert.Empty(http.Bodies);
        Assert.DoesNotContain(http.Requests, request => request.Method == HttpMethod.Put);
    }

    [Fact]
    public async Task Unknown_config_with_identical_recovery_adopts_etag_and_persists_clean_without_putting()
    {
        var project = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Same project" } });
        var browser = new FakeJs();
        browser.Values["shared-project-recovery"] = JsonSerializer.Serialize(new { Project = project, FileName = "same.homelab.json", Dirty = true });
        var http = new FakeHttp();
        http.EnqueueException(new HttpRequestException("config offline"));
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, project, "\"v1\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        time.Advance(TimeSpan.FromSeconds(15));
        await EventuallyAsync(() => files.ETag == "\"v1\"" && !files.Dirty &&
            !JsonDocument.Parse(browser.Values["shared-project-recovery"]).RootElement.GetProperty("Dirty").GetBoolean());

        var recovery = JsonDocument.Parse(browser.Values["shared-project-recovery"]).RootElement;
        Assert.Equal("Same project", state.Project.Meta.Title);
        Assert.Equal("same.homelab.json", state.FileName);
        Assert.Equal("Same project", ProjectJson.Deserialize(recovery.GetProperty("Project").GetString()!).Meta.Title);
        Assert.False(recovery.GetProperty("Dirty").GetBoolean());
        Assert.Null(files.RemoteETag);
        Assert.False(files.Offline);
        Assert.False(files.Conflict);
        Assert.Empty(http.Bodies);
        Assert.DoesNotContain(http.Requests, request => request.Method == HttpMethod.Put);
    }

    [Fact]
    public async Task Unknown_config_with_different_recovery_reconnects_as_conflict_without_putting_or_adopting_etag()
    {
        var recovery = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Recovered local" } });
        var server = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Server baseline" } });
        var browser = new FakeJs();
        browser.Values["shared-project-recovery"] = JsonSerializer.Serialize(new { Project = recovery, FileName = (string?)null, Dirty = true });
        var recoveryBefore = browser.Values["shared-project-recovery"];
        var http = new FakeHttp();
        http.EnqueueException(new HttpRequestException("config offline"));
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, server, "\"v1\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        time.Advance(TimeSpan.FromSeconds(15));
        await EventuallyAsync(() => http.Requests.Count >= 3 && !files.Saving);

        Assert.Equal("Recovered local", state.Project.Meta.Title);
        Assert.Equal(recoveryBefore, browser.Values["shared-project-recovery"]);
        Assert.Null(files.ETag);
        Assert.Equal("\"v1\"", files.RemoteETag);
        Assert.False(files.Offline);
        Assert.True(files.Dirty);
        Assert.True(files.Conflict);
        Assert.Empty(http.Bodies);
        Assert.DoesNotContain(http.Requests, request => request.Method == HttpMethod.Put);
    }

    [Fact]
    public async Task Shared_startup_loads_server_instead_of_browser_autosave_without_echoing()
    {
        var browserCopy = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Browser copy" } });
        var serverCopy = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Server copy" } });
        var browser = new FakeJs();
        browser.Values["autosave"] = JsonSerializer.Serialize(new { Project = browserCopy, FileName = "browser.homelab.json", Dirty = true });
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, serverCopy, "\"server-1\"");
        var (files, state) = Make(browser, http, new FakeTimeProvider());

        await files.InitializeAsync();

        Assert.True(files.Shared);
        Assert.Equal("Server copy", state.Project.Meta.Title);
        Assert.False(files.Dirty);
        Assert.Equal("\"server-1\"", files.ETag);
        Assert.Contains(browser.Sets, x => x.Key == "shared-project-recovery" && x.Value.Contains("Server copy", StringComparison.Ordinal));
        Assert.DoesNotContain(http.Requests, r => r.Method == HttpMethod.Put);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Successful_shared_get_remains_authoritative_when_best_effort_startup_work_fails(bool iconFailure, bool recoveryFailure)
    {
        var project = new Project
        {
            Meta = new Meta { Title = "Authoritative server" },
            Nodes = iconFailure ? [new ItemNode { Id = "uses-icon", Icons = ["missing-icon"] }] : [],
        };
        var browser = new FakeJs { ThrowSets = recoveryFailure ? 1 : 0 };
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, ProjectJson.Serialize(project), "\"v1\"");
        if (iconFailure) http.EnqueueException(new InvalidOperationException("icon failure"));
        var (files, state) = Make(browser, http, new FakeTimeProvider());

        await files.InitializeAsync();

        Assert.Equal("Authoritative server", state.Project.Meta.Title);
        Assert.False(files.Offline);
        Assert.False(files.Dirty);
        Assert.Equal("\"v1\"", files.ETag);
    }

    [Fact]
    public async Task Shared_startup_failure_restores_recovery_and_reports_offline()
    {
        var recovery = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Recovered" } });
        var browser = new FakeJs();
        browser.Values["shared-project-recovery"] = JsonSerializer.Serialize(new { Project = recovery, FileName = (string?)null, Dirty = true });
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.EnqueueException(new HttpRequestException("offline"));
        var (files, state) = Make(browser, http, new FakeTimeProvider());

        await files.InitializeAsync();

        Assert.True(files.Shared);
        Assert.True(files.Offline);
        Assert.True(files.Dirty);
        Assert.Equal("Recovered", state.Project.Meta.Title);
        Assert.Null(files.ETag);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("W/\"weak\"")]
    [InlineData("malformed")]
    public async Task Shared_startup_rejects_success_without_a_valid_strong_etag(string? etag)
    {
        var recovery = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Recovered" } });
        var server = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Untrusted server" } });
        var browser = new FakeJs();
        browser.Values["shared-project-recovery"] = JsonSerializer.Serialize(new { Project = recovery, FileName = (string?)null, Dirty = true });
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.EnqueueRawEtag(HttpStatusCode.OK, server, etag);
        var (files, state) = Make(browser, http, new FakeTimeProvider());

        await files.InitializeAsync();

        Assert.Equal("Recovered", state.Project.Meta.Title);
        Assert.True(files.Offline);
        Assert.True(files.Dirty);
        Assert.Null(files.ETag);
    }

    [Fact]
    public async Task Shared_edits_debounce_to_latest_canonical_save()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.Enqueue(HttpStatusCode.NoContent, etag: "\"v2\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "First" } });
        time.Advance(TimeSpan.FromMilliseconds(400));
        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Latest" } });
        time.Advance(TimeSpan.FromMilliseconds(799));
        Assert.DoesNotContain(http.Requests, r => r.Method == HttpMethod.Put);
        time.Advance(TimeSpan.FromMilliseconds(1));
        await EventuallyAsync(() => http.Requests.Any(r => r.Method == HttpMethod.Put) && !files.Saving);

        Assert.Single(http.Bodies);
        Assert.Equal("Latest", ProjectJson.Deserialize(http.Bodies[0]).Meta.Title);
        Assert.Equal("\"v1\"", http.IfMatches[0]);
        Assert.Equal("\"v2\"", files.ETag);
        Assert.False(files.Dirty);
        Assert.NotNull(files.LastServerSave);
    }

    [Fact]
    public async Task Edit_during_in_flight_save_is_saved_with_acknowledged_etag()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        var firstSave = http.EnqueueDeferred();
        http.Enqueue(HttpStatusCode.NoContent, etag: "\"v3\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "A" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => http.Bodies.Count == 1);
        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "B" } });
        FakeHttp.Complete(firstSave, HttpStatusCode.NoContent, "\"v2\"");
        await EventuallyAsync(() => http.Bodies.Count == 2 && !files.Saving);

        Assert.Equal(new[] { "A", "B" }, http.Bodies.Select(x => ProjectJson.Deserialize(x).Meta.Title));
        Assert.Equal(new[] { "\"v1\"", "\"v2\"" }, http.IfMatches);
        Assert.Equal("\"v3\"", files.ETag);
        Assert.False(files.Dirty);
    }

    [Fact]
    public async Task Poll_does_not_conflict_with_the_save_that_owns_the_observed_etag()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        var firstSave = http.EnqueueDeferred();
        http.Enqueue(HttpStatusCode.OK, etag: "\"v2\"");
        http.Enqueue(HttpStatusCode.NoContent, etag: "\"v3\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "First save" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => files.Saving && http.Bodies.Count == 1);
        time.Advance(TimeSpan.FromMilliseconds(14200));
        await EventuallyAsync(() => http.Requests.Any(request => request.Method == HttpMethod.Head));

        Assert.False(files.Conflict);
        FakeHttp.Complete(firstSave, HttpStatusCode.NoContent, "\"v2\"");
        await EventuallyAsync(() => !files.Saving);
        Assert.False(files.Conflict);
        Assert.False(files.Dirty);
        Assert.Equal("\"v2\"", files.ETag);

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Future save" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => http.Bodies.Count == 2 && !files.Saving);

        Assert.False(files.Conflict);
        Assert.False(files.Dirty);
        Assert.Equal("\"v3\"", files.ETag);
        Assert.Equal("Future save", ProjectJson.Deserialize(http.Bodies[^1]).Meta.Title);
    }

    [Fact]
    public async Task Precondition_failure_preserves_local_project_and_stops_automatic_writes()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.Enqueue(HttpStatusCode.PreconditionFailed, etag: "\"remote\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Local" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => files.Conflict);

        Assert.Equal("Local", state.Project.Meta.Title);
        Assert.True(state.History.CanUndo);
        Assert.True(files.Dirty);
        Assert.Equal("\"remote\"", files.RemoteETag);
        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Still local" } });
        time.Advance(TimeSpan.FromSeconds(5));
        await Task.Yield();
        Assert.Single(http.Bodies);
    }

    [Fact]
    public async Task Clean_shared_project_loads_remote_change_without_echo_save()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var remote = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Remote" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.Enqueue(HttpStatusCode.OK, etag: "\"v2\"");
        http.Enqueue(HttpStatusCode.OK, remote, "\"v2\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        time.Advance(TimeSpan.FromSeconds(15));
        await EventuallyAsync(() => state.Project.Meta.Title == "Remote");

        Assert.False(files.Dirty);
        Assert.False(files.Conflict);
        Assert.Equal("\"v2\"", files.ETag);
        Assert.DoesNotContain(http.Requests, r => r.Method == HttpMethod.Put);
    }

    [Fact]
    public async Task Dirty_shared_project_reports_remote_change_without_overwriting_local_state()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.Enqueue(HttpStatusCode.OK, etag: "\"v2\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        time.Advance(TimeSpan.FromSeconds(14.5));
        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Local" } });
        time.Advance(TimeSpan.FromSeconds(0.5));
        await EventuallyAsync(() => files.Conflict);

        Assert.Equal("Local", state.Project.Meta.Title);
        Assert.True(state.History.CanUndo);
        Assert.True(files.Dirty);
        Assert.Equal("\"v2\"", files.RemoteETag);
        Assert.DoesNotContain(http.Requests, r => r.Method == HttpMethod.Get && r.RequestUri!.AbsolutePath == "/api/project" && http.Requests.IndexOf(r) > 1);
    }

    [Fact]
    public async Task Reload_server_version_discards_conflict_and_resumes_sync()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var remote = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Remote" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.Enqueue(HttpStatusCode.PreconditionFailed, etag: "\"v2\"");
        http.Enqueue(HttpStatusCode.OK, remote, "\"v2\"");
        http.Enqueue(HttpStatusCode.NoContent, etag: "\"v3\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();
        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Local" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => files.Conflict);

        await files.ReloadServerVersionAsync();

        Assert.Equal("Remote", state.Project.Meta.Title);
        Assert.False(state.History.CanUndo);
        Assert.False(files.Conflict);
        Assert.False(files.Dirty);
        Assert.Equal("\"v2\"", files.ETag);

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "After reload" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => files.ETag == "\"v3\"" && !files.Saving);
        Assert.False(files.Dirty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shared_replacement_stays_dirty_through_slow_failed_enrichment_and_saves_afterward(bool releaseCopy)
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var replacement = new Project
        {
            Meta = new Meta { Title = releaseCopy ? "Release replacement" : "File replacement" },
            Nodes = [new ItemNode { Id = "uses-icon", Icons = ["missing-icon"] }],
        };
        var browser = new FakeJs
        {
            OpenName = "replacement.homelab.json",
            OpenText = ProjectJson.Serialize(replacement),
        };
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        var iconResponse = http.EnqueueDeferred();
        http.Enqueue(HttpStatusCode.NotFound);
        http.Enqueue(HttpStatusCode.NoContent, etag: "\"v2\"");
        var time = new FakeTimeProvider();
        var (files, _) = Make(browser, http, time);
        await files.InitializeAsync();

        var replacementTask = releaseCopy
            ? files.OpenReleaseCopyAsync(new ProjectFiles.ReleaseCopy(replacement, browser.OpenName, false))
            : files.OpenAsync();
        await EventuallyAsync(() => http.Requests.Count == 3);
        time.Advance(TimeSpan.FromMilliseconds(800));
        for (var i = 0; i < 20; i++) await Task.Yield();

        Assert.True(files.Dirty);
        Assert.DoesNotContain(http.Requests, request => request.Method == HttpMethod.Put);

        FakeHttp.Complete(iconResponse, HttpStatusCode.NotFound);
        await replacementTask;
        Assert.True(files.Dirty);
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => http.Bodies.Count == 1 && !files.Saving);

        Assert.Equal(replacement.Meta.Title, ProjectJson.Deserialize(http.Bodies[0]).Meta.Title);
        Assert.False(files.Dirty);
        Assert.Equal("\"v2\"", files.ETag);
    }

    [Fact]
    public async Task Shared_replacement_and_file_backup_remain_unsynced_until_server_acknowledges()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        files.New();
        Assert.True(files.Dirty);
        browser.SaveName = "backup.homelab.json";
        await files.SaveAsync();

        Assert.True(files.Dirty);
        Assert.Equal("backup.homelab.json", state.FileName);
    }

    [Fact]
    public async Task Mcp_dispatched_change_uses_the_same_shared_save_path()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.Enqueue(HttpStatusCode.NoContent, etag: "\"v2\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();
        var l = new Echo();
        var client = new HttpClient(http) { BaseAddress = new Uri("http://localhost/") };
        var js = new JsBridge(browser);
        var mcp = new McpBridge(state, js, new ExportService(client, state, js, l), new IconService(client, state, js), l)
        {
            AskConsent = (_, _) => Task.FromResult(true),
            RunTool = (_, _, _) => ToolOutcome.Change(
                new Batch { Commands = [new SetMeta { Props = new JsonObject { ["title"] = "From MCP" } }], Name = "Assistant: title" },
                "changed"),
        };

        await mcp.HandleCallAsync(new WireCall { CallId = "shared", Tool = "apply_commands", TimeoutMs = 30000 });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => http.Bodies.Count == 1 && !files.Saving);

        Assert.Equal("From MCP", ProjectJson.Deserialize(http.Bodies[0]).Meta.Title);
        Assert.False(files.Dirty);
    }

    [Fact]
    public async Task Server_failure_keeps_shared_changes_dirty_and_in_recovery()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.Enqueue(HttpStatusCode.ServiceUnavailable);
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Offline edit" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => files.Offline && !files.Saving);

        Assert.True(files.Dirty);
        Assert.Equal("Offline edit", state.Project.Meta.Title);
        Assert.Contains("Offline edit", browser.Values["shared-project-recovery"], StringComparison.Ordinal);
        Assert.Equal("\"v1\"", files.ETag);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("W/\"weak\"")]
    [InlineData("malformed")]
    public async Task Shared_put_success_without_a_valid_strong_etag_stays_dirty(string? etag)
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.EnqueueRawEtag(HttpStatusCode.NoContent, null, etag);
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Not acknowledged" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => files.Offline && !files.Saving);

        Assert.True(files.Dirty);
        Assert.Equal("\"v1\"", files.ETag);
        Assert.Contains("Not acknowledged", browser.Values["shared-project-recovery"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Successful_same_etag_poll_retries_an_offline_dirty_save()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.Enqueue(HttpStatusCode.ServiceUnavailable);
        http.Enqueue(HttpStatusCode.OK, etag: "\"v1\"");
        http.Enqueue(HttpStatusCode.NoContent, etag: "\"v2\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Retry me" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => files.Offline && !files.Saving);
        time.Advance(TimeSpan.FromMilliseconds(14200));
        await EventuallyAsync(() => http.Bodies.Count == 2 && !files.Saving);

        Assert.False(files.Offline);
        Assert.False(files.Dirty);
        Assert.Equal("\"v2\"", files.ETag);
        Assert.All(http.Bodies, json => Assert.Equal("Retry me", ProjectJson.Deserialize(json).Meta.Title));
    }

    [Fact]
    public async Task Edit_arriving_during_remote_reload_is_not_overwritten()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var remote = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Remote" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.Enqueue(HttpStatusCode.OK, etag: "\"v2\"");
        var remoteGet = http.EnqueueDeferred();
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        time.Advance(TimeSpan.FromSeconds(15));
        await EventuallyAsync(() => http.Requests.Count == 4);
        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Local during GET" } });
        FakeHttp.Complete(remoteGet, HttpStatusCode.OK, "\"v2\"", remote);
        await EventuallyAsync(() => files.Conflict);

        Assert.Equal("Local during GET", state.Project.Meta.Title);
        Assert.True(files.Dirty);
        Assert.Equal("\"v2\"", files.RemoteETag);
    }

    [Fact]
    public async Task Stale_poll_get_cannot_overwrite_a_newer_acknowledged_local_save()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var staleRemote = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Stale remote" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.Enqueue(HttpStatusCode.OK, etag: "\"remote\"");
        var staleGet = http.EnqueueDeferred();
        http.Enqueue(HttpStatusCode.NoContent, etag: "\"v2\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        time.Advance(TimeSpan.FromSeconds(15));
        await EventuallyAsync(() => http.Requests.Count == 4);
        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Locally saved" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => files.ETag == "\"v2\"" && !files.Saving);
        FakeHttp.Complete(staleGet, HttpStatusCode.OK, "\"remote\"", staleRemote);
        await EventuallyAsync(() => http.Requests.Count == 5);
        for (var i = 0; i < 20; i++) await Task.Yield();

        Assert.Equal("Locally saved", state.Project.Meta.Title);
        Assert.Equal("\"v2\"", files.ETag);
        Assert.False(files.Dirty);
    }

    [Fact]
    public async Task Polling_continues_after_a_temporary_network_failure()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.EnqueueException(new HttpRequestException("temporary"));
        http.Enqueue(HttpStatusCode.OK, etag: "\"v1\"");
        var time = new FakeTimeProvider();
        var (files, _) = Make(browser, http, time);
        await files.InitializeAsync();

        time.Advance(TimeSpan.FromSeconds(15));
        await EventuallyAsync(() => files.Offline);
        time.Advance(TimeSpan.FromSeconds(15));
        await EventuallyAsync(() => http.Requests.Count(r => r.Method == HttpMethod.Head) == 2);

        Assert.False(files.Offline);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("W/\"weak\"")]
    [InlineData("malformed")]
    public async Task Polling_rejects_success_without_a_valid_strong_etag(string? etag)
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.EnqueueRawEtag(HttpStatusCode.OK, null, etag);
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();

        time.Advance(TimeSpan.FromSeconds(15));
        await EventuallyAsync(() => files.Offline);

        Assert.Equal("Initial", state.Project.Meta.Title);
        Assert.Equal("\"v1\"", files.ETag);
        Assert.DoesNotContain(http.Requests.Skip(3), request => request.Method == HttpMethod.Get);
    }

#pragma warning disable BL0016 // Deliberately controls the fake JS runtime's delayed IndexedDB calls.
    [Fact]
    public async Task Recovery_writes_are_serialized_and_latest_acknowledgement_wins()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.Enqueue(HttpStatusCode.NoContent, etag: "\"v2\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();
        browser.DelaySets = true;

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "A" } });
        await EventuallyAsync(() => browser.PendingSets.Count == 1);
        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "B" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => files.ETag == "\"v2\"");

        Assert.Single(browser.PendingSets);
        browser.ReleaseNextSet();
        await EventuallyAsync(() => browser.PendingSets.Count == 1);
        Assert.Contains("B", browser.PendingSets.Peek().Value, StringComparison.Ordinal);
        browser.ReleaseNextSet();
        await EventuallyAsync(() => browser.PendingSets.Count == 1);
        browser.ReleaseNextSet();
        await EventuallyAsync(() => !files.Saving &&
            JsonDocument.Parse(browser.Values["shared-project-recovery"]).RootElement.GetProperty("Dirty").GetBoolean() == false);

        var recovery = JsonDocument.Parse(browser.Values["shared-project-recovery"]).RootElement;
        Assert.Equal("B", ProjectJson.Deserialize(recovery.GetProperty("Project").GetString()!).Meta.Title);
        Assert.False(recovery.GetProperty("Dirty").GetBoolean());
    }
#pragma warning restore BL0016

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_owns_deferred_config_initialization_without_late_mutations(bool ignoresCancellation)
    {
        var browser = new FakeJs();
        var http = new FakeHttp();
        var configResponse = ignoresCancellation ? http.EnqueueDeferred() : http.EnqueueCancellationAwareDeferred();
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        var statusEvents = 0;
        files.StatusChanged += () => statusEvents++;
        var projectBefore = ProjectJson.Serialize(state.Project);

        var initialization = files.InitializeAsync();
        await EventuallyAsync(() => http.Requests.Count == 1);
        var disposal = files.DisposeAsync().AsTask();
        for (var i = 0; i < 20; i++) await Task.Yield();

        if (ignoresCancellation)
        {
            Assert.False(disposal.IsCompleted);
            FakeHttp.Complete(configResponse, HttpStatusCode.OK, content: "{\"sharedProject\":true}");
        }
        await disposal;
        await initialization;

        Assert.Equal(projectBefore, ProjectJson.Serialize(state.Project));
        Assert.False(files.Shared);
        Assert.False(files.Offline);
        Assert.False(files.Dirty);
        Assert.Empty(browser.Sets);
        Assert.Equal(0, statusEvents);

        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "After disposal" } });
        time.Advance(TimeSpan.FromMinutes(1));
        for (var i = 0; i < 20; i++) await Task.Yield();
        Assert.False(files.Dirty);
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task Dispose_cancels_and_awaits_an_in_flight_shared_save()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        var deferred = http.EnqueueCancellationAwareDeferred();
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();
        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Pending" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => files.Saving && http.Bodies.Count == 1);

        await files.DisposeAsync();

        Assert.True(deferred.Task.IsCanceled);
        Assert.False(files.Saving);
        Assert.True(files.Dirty);
        Assert.Equal("\"v1\"", files.ETag);
    }

    [Fact]
    public async Task Dispose_cancels_pending_debounce_and_polling()
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();
        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Never sent" } });

        await files.DisposeAsync();
        time.Advance(TimeSpan.FromMinutes(1));
        for (var i = 0; i < 20; i++) await Task.Yield();

        Assert.DoesNotContain(http.Requests, request => request.Method is { } method && (method == HttpMethod.Put || method == HttpMethod.Head));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_awaits_reload_that_ignores_cancellation_without_applying_its_completion(bool handlerFails)
    {
        var initial = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Initial" } });
        var remote = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Remote after disposal" } });
        var browser = new FakeJs();
        var http = new FakeHttp();
        http.Enqueue(HttpStatusCode.OK, "{\"sharedProject\":true}");
        http.Enqueue(HttpStatusCode.OK, initial, "\"v1\"");
        http.Enqueue(HttpStatusCode.PreconditionFailed, etag: "\"v2\"");
        var reloadResponse = http.EnqueueDeferred(); // Deliberately ignores cancellation.
        var time = new FakeTimeProvider();
        var (files, state) = Make(browser, http, time);
        await files.InitializeAsync();
        state.Dispatch(new SetMeta { Props = new JsonObject { ["title"] = "Local conflict" } });
        time.Advance(TimeSpan.FromMilliseconds(800));
        await EventuallyAsync(() => files.Conflict && !files.Saving && browser.Sets.Count >= 3 &&
            browser.Values.TryGetValue("shared-project-recovery", out var recovery) &&
            recovery.Contains("Local conflict", StringComparison.Ordinal));

        var projectBefore = ProjectJson.Serialize(state.Project);
        var etagBefore = files.ETag;
        var remoteETagBefore = files.RemoteETag;
        var dirtyBefore = files.Dirty;
        var offlineBefore = files.Offline;
        var conflictBefore = files.Conflict;
        var recoveryBefore = browser.Values["shared-project-recovery"];
        var recoveryWritesBefore = browser.Sets.Count;
        var statusEvents = 0;
        files.StatusChanged += () => statusEvents++;

        var reload = files.ReloadServerVersionAsync();
        await EventuallyAsync(() => http.Requests.Count == 4);
        var disposal = files.DisposeAsync().AsTask();
        for (var i = 0; i < 20; i++) await Task.Yield();
        var disposalWaitedForReload = !disposal.IsCompleted;

        if (handlerFails) reloadResponse.SetException(new HttpRequestException("late failure"));
        else FakeHttp.Complete(reloadResponse, HttpStatusCode.OK, "\"v3\"", remote);
        await disposal;
        await reload;
        for (var i = 0; i < 20; i++) await Task.Yield();

        Assert.True(disposalWaitedForReload);
        Assert.Equal(projectBefore, ProjectJson.Serialize(state.Project));
        Assert.Equal(etagBefore, files.ETag);
        Assert.Equal(remoteETagBefore, files.RemoteETag);
        Assert.Equal(dirtyBefore, files.Dirty);
        Assert.Equal(offlineBefore, files.Offline);
        Assert.Equal(conflictBefore, files.Conflict);
        Assert.Equal(recoveryBefore, browser.Values["shared-project-recovery"]);
        Assert.Equal(recoveryWritesBefore, browser.Sets.Count);
        Assert.Equal(0, statusEvents);
    }

    private static (ProjectFiles Files, EditorState State) Make(FakeJs browser, FakeHttp http, TimeProvider time)
    {
        var l = new Echo();
        var state = new EditorState(l);
        var client = new HttpClient(http) { BaseAddress = new Uri("http://localhost/") };
        var bridge = new JsBridge(browser);
        var icons = new IconService(client, state, bridge);
        return (new ProjectFiles(state, bridge, icons, l, client, time), state);
    }

    private static async Task EventuallyAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition() && !timeout.IsCancellationRequested) await Task.Delay(1, timeout.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Assert.True(condition());
    }

    private sealed class FakeHttp : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _responses = new();
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> Bodies { get; } = [];
        public List<string?> IfMatches { get; } = [];

        public void Enqueue(HttpStatusCode status, string? content = null, string? etag = null) =>
            _responses.Enqueue((_, _) => Task.FromResult(Response(status, content, etag)));

        public void EnqueueRawEtag(HttpStatusCode status, string? content, string? etag) =>
            _responses.Enqueue((_, _) => Task.FromResult(ResponseWithRawEtag(status, content, etag)));

        public void EnqueueException(Exception exception) => _responses.Enqueue((_, _) => Task.FromException<HttpResponseMessage>(exception));

        public TaskCompletionSource<HttpResponseMessage> EnqueueDeferred()
        {
            var deferred = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            _responses.Enqueue((_, _) => deferred.Task);
            return deferred;
        }

        public TaskCompletionSource<HttpResponseMessage> EnqueueCancellationAwareDeferred()
        {
            var deferred = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            _responses.Enqueue(async (_, cancellationToken) =>
            {
                using var registration = cancellationToken.Register(() => deferred.TrySetCanceled(cancellationToken));
                return await deferred.Task;
            });
            return deferred;
        }

        public static void Complete(TaskCompletionSource<HttpResponseMessage> deferred, HttpStatusCode status, string? etag = null, string? content = null) =>
            deferred.SetResult(Response(status, content, etag));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (request.Method == HttpMethod.Put)
            {
                Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
                IfMatches.Add(request.Headers.IfMatch.SingleOrDefault()?.Tag);
            }
            return await _responses.Dequeue()(request, cancellationToken);
        }

        private static HttpResponseMessage Response(HttpStatusCode status, string? content, string? etag)
        {
            var response = new HttpResponseMessage(status);
            if (content is not null) response.Content = new StringContent(content, Encoding.UTF8, "application/json");
            if (etag is not null) response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(etag);
            return response;
        }

        private static HttpResponseMessage ResponseWithRawEtag(HttpStatusCode status, string? content, string? etag)
        {
            var response = Response(status, content, null);
            if (etag is not null) response.Headers.TryAddWithoutValidation("ETag", etag);
            return response;
        }
    }

    private sealed class FakeJs : IJSRuntime, IJSObjectReference
    {
        public sealed record PendingSet(string Key, string Value, TaskCompletionSource Completion);
        public Dictionary<string, string> Values { get; } = [];
        public List<(string Key, string Value)> Sets { get; } = [];
        public Queue<PendingSet> PendingSets { get; } = [];
        public bool DelaySets { get; set; }
        public int ThrowSets { get; set; }
        public string? SaveName { get; set; }
        public string? OpenName { get; set; }
        public string? OpenText { get; set; }

        public void ReleaseNextSet() => PendingSets.Dequeue().Completion.SetResult();

#pragma warning disable BL0016 // This is the fake JS runtime itself, not a JS interop caller.
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "import") return ValueTask.FromResult((TValue)(object)this);
            if (identifier == "idbGet")
            {
                Values.TryGetValue((string)args![0]!, out var value);
                return ValueTask.FromResult((TValue)(object?)value!);
            }
            if (identifier == "idbSet")
            {
                if (ThrowSets-- > 0) throw new InvalidOperationException("IndexedDB unavailable");
                var key = (string)args![0]!;
                var value = (string)args[1]!;
                if (DelaySets)
                {
                    var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    PendingSets.Enqueue(new PendingSet(key, value, completion));
                    return new ValueTask<TValue>(CompleteSetAsync<TValue>(key, value, completion.Task));
                }
                Values[key] = value;
                Sets.Add((key, value));
            }
            if (identifier == "saveText") return ValueTask.FromResult((TValue)(object?)SaveName!);
            if (identifier == "openText")
            {
                if (OpenName is null || OpenText is null) return ValueTask.FromResult(default(TValue)!);
                var opened = Activator.CreateInstance(
                    typeof(TValue),
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                    binder: null,
                    args: [OpenName, OpenText],
                    culture: CultureInfo.InvariantCulture);
                return ValueTask.FromResult((TValue)opened!);
            }
            return ValueTask.FromResult(default(TValue)!);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private async Task<TValue> CompleteSetAsync<TValue>(string key, string value, Task completion)
        {
            await completion;
            Values[key] = value;
            Sets.Add((key, value));
            return default!;
        }
#pragma warning restore BL0016
    }

    private sealed class Echo : IStringLocalizer<Strings>
    {
        public LocalizedString this[string name] => new(name, name);
        public LocalizedString this[string name, params object[] arguments] => new(name, string.Format(CultureInfo.InvariantCulture, name, arguments));
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}
