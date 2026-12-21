using HomelabDiagram.Core.Import;
using System.Text.Json;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.App.Services;

/// <summary>Open/save .homelab.json files, the bundled example, and autosave to IndexedDB.</summary>
public sealed class ProjectFiles(EditorState state, JsBridge js, IconService icons,
    Microsoft.Extensions.Localization.IStringLocalizer<Resources.Strings> l, HttpClient http, TimeProvider time) : IAsyncDisposable
{
    private const string AutosaveKey = "autosave";
    private const string RecoveryKey = "shared-project-recovery";
    private CancellationTokenSource? _pending;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly object _recoveryLock = new();
    private readonly object _tasksLock = new();
    private readonly HashSet<Task> _backgroundTasks = [];
    private readonly Queue<RecoveryWrite> _recoveryWrites = [];
    private Task? _pollTask;
    private Task? _recoveryWorker;
    private Task? _initializationTask;
    private long _recoveryVersion;
    private long _generation;
    private long _syncRevision;
    private bool _started, _suppressProjectChanged, _disposed, _capabilityUnknown;
    public bool Shared { get; private set; }
    public bool Offline { get; private set; }
    public bool Saving { get; private set; }
    public bool Conflict { get; private set; }
    public string? ETag { get; private set; }
    public string? RemoteETag { get; private set; }
    public DateTime? LastServerSave { get; private set; }
    public DateTime? LastAutosave { get; private set; }
    public bool Dirty { get; private set; }
    public event Action? StatusChanged;

    /// <summary>What the last inventory.yaml import could not carry over one to one (empty after a normal open).</summary>
    public IReadOnlyList<ImportWarning> ImportWarnings { get; private set; } = [];

    /// <summary>Name of the file the last import read ("inventory.yaml", "site.en.yaml"…).</summary>
    public string? ImportedFrom { get; private set; }

    public void Start()
    {
        lock (_tasksLock)
        {
            if (_started || _disposed) return;
            _started = true;
            state.ProjectChanged += OnProjectChanged;
        }
    }

    private enum StorageMode { Browser, Shared, Unknown }

    private async Task<StorageMode> DiscoverStorageModeAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync("api/config", cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return StorageMode.Browser;
            if (!response.IsSuccessStatusCode) return StorageMode.Unknown;
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            using var config = JsonDocument.Parse(json);
            if (config.RootElement.ValueKind != JsonValueKind.Object ||
                !config.RootElement.TryGetProperty("sharedProject", out var shared) ||
                shared.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return StorageMode.Unknown;
            return shared.GetBoolean() ? StorageMode.Shared : StorageMode.Browser;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return StorageMode.Unknown;
        }
    }

    /// <summary>Discover storage mode, restore the initial project, then begin observing edits.</summary>
    public Task InitializeAsync()
    {
        lock (_tasksLock)
        {
            if (_initializationTask is not null) return _initializationTask;
            if (_disposed) return Task.CompletedTask;
            _initializationTask = InitializeCoreAsync();
            TrackLocked(_initializationTask);
            return _initializationTask;
        }
    }

    private bool InitializationActive()
    {
        lock (_tasksLock) return !_disposed && !_lifetime.IsCancellationRequested;
    }

    private async Task InitializeCoreAsync()
    {
        try
        {
            var mode = await DiscoverStorageModeAsync(_lifetime.Token);
            if (!InitializationActive()) return;
            Shared = mode is not StorageMode.Browser;
            _capabilityUnknown = mode == StorageMode.Unknown;

            if (mode == StorageMode.Shared)
            {
                try
                {
                    var (project, etag) = await FetchSharedAsync(_lifetime.Token);
                    if (!InitializationActive()) return;
                    state.Load(project);
                    AdvanceSyncRevision();
                    ETag = etag;
                    Dirty = false;
                }
                catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception)
                {
                    if (!InitializationActive()) return;
                    Offline = true;
                    if (!await RestoreRecoveryAsync(_lifetime.Token))
                    {
                        if (!InitializationActive()) return;
                        New();
                        Dirty = true;
                    }
                    if (!InitializationActive()) return;
                }
                if (!Offline)
                {
                    try { await icons.FetchMissingAsync(); }
                    catch (Exception) { }
                    if (!InitializationActive()) return;
                    await SaveRecoveryIgnoringFailureAsync(false);
                    if (!InitializationActive()) return;
                }
            }
            else if (mode == StorageMode.Unknown)
            {
                Offline = true;
                if (!await RestoreRecoveryAsync(_lifetime.Token))
                {
                    if (!InitializationActive()) return;
                    New();
                    Dirty = false;
                }
                if (!InitializationActive()) return;
            }
            else
            {
                var restored = await RestoreAsync(_lifetime.Token);
                if (!InitializationActive()) return;
                if (!restored) New();
            }

            lock (_tasksLock)
            {
                if (_disposed || _lifetime.IsCancellationRequested) return;
                if (!_started)
                {
                    _started = true;
                    state.ProjectChanged += OnProjectChanged;
                }
                if (Shared && _pollTask is null)
                {
                    _pollTask = PollAsync(_lifetime.Token);
                    TrackLocked(_pollTask);
                }
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    }

    private async Task<bool> RestoreRecoveryAsync(CancellationToken cancellationToken)
    {
        try
        {
            var raw = await js.Invoke<string?>(cancellationToken, "idbGet", RecoveryKey);
            cancellationToken.ThrowIfCancellationRequested();
            if (raw is null || JsonSerializer.Deserialize<Autosave>(raw) is not { } recovery) return false;
            state.Load(ProjectJson.Deserialize(recovery.Project), recovery.FileName);
            AdvanceSyncRevision();
            Dirty = true;
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task<(Project Project, string ETag)> FetchSharedAsync(CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync("api/project", cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        response.EnsureSuccessStatusCode();
        var etag = GetStrongETag(response) ?? throw new InvalidDataException("The shared project response did not contain a strong ETag.");
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return (ProjectJson.Deserialize(json), etag);
    }

    private Task SaveRecoveryAsync(bool dirty)
    {
        var write = new RecoveryWrite(
            Interlocked.Increment(ref _recoveryVersion),
            JsonSerializer.Serialize(new Autosave(ProjectJson.Serialize(state.Project), state.FileName, dirty)),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (_recoveryLock)
        {
            _recoveryWrites.Enqueue(write);
            if (_recoveryWorker is null)
            {
                _recoveryWorker = RunRecoveryWritesAsync();
                Track(_recoveryWorker);
            }
        }
        return write.Completion.Task;
    }

    private async Task RunRecoveryWritesAsync()
    {
        await Task.Yield();
        while (true)
        {
            RecoveryWrite write;
            lock (_recoveryLock)
            {
                if (!_recoveryWrites.TryDequeue(out write!))
                {
                    _recoveryWorker = null;
                    return;
                }
            }
            try
            {
                await js.InvokeVoid(_lifetime.Token, "idbSet", RecoveryKey, write.Json);
                write.Completion.TrySetResult();
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
            {
                write.Completion.TrySetCanceled(_lifetime.Token);
            }
            catch (Exception e)
            {
                write.Completion.TrySetException(e);
            }
        }
    }

    private sealed record RecoveryWrite(long Version, string Json, TaskCompletionSource Completion);

    private void OnProjectChanged()
    {
        if (_suppressProjectChanged || _disposed) return;
        Dirty = true;
        _generation++;
        AdvanceSyncRevision();
        _pending?.Cancel();
        _pending?.Dispose();
        var cts = _pending = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        if (Shared) Track(SaveRecoveryIgnoringFailureAsync());
        if (Conflict)
        {
            NotifyStatusChanged();
            return;
        }
        Track(DebounceAsync(cts.Token));
        NotifyStatusChanged();
    }

    private async Task DebounceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(800), time, cancellationToken);
            if (Shared) await SaveSharedAsync(_lifetime.Token);
            else await AutosaveAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private Task SaveRecoveryIgnoringFailureAsync() => SaveRecoveryIgnoringFailureAsync(true);

    private async Task SaveRecoveryIgnoringFailureAsync(bool dirty)
    {
        try { await SaveRecoveryAsync(dirty); }
        catch (Exception) { }
    }

    private async Task SaveSharedAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var token = linked.Token;
        var entered = false;
        try
        {
            await _saveGate.WaitAsync(token);
            entered = true;
            while (Dirty && ETag is not null && !Conflict)
            {
                var generation = _generation;
                var json = ProjectJson.Serialize(state.Project);
                Saving = true;
                Offline = false;
                NotifyStatusChanged();
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Put, "api/project")
                    {
                        Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
                    };
                    request.Headers.IfMatch.ParseAdd(ETag);
                    using var response = await http.SendAsync(request, token);
                    if (response.StatusCode == System.Net.HttpStatusCode.PreconditionFailed)
                    {
                        Conflict = true;
                        RemoteETag = GetStrongETag(response);
                        Offline = false;
                        Dirty = true;
                        await SaveRecoveryIgnoringFailureAsync();
                        return;
                    }
                    if (!response.IsSuccessStatusCode)
                    {
                        Offline = true;
                        Dirty = true;
                        await SaveRecoveryIgnoringFailureAsync();
                        return;
                    }
                    var acknowledgedETag = GetStrongETag(response);
                    if (acknowledgedETag is null)
                    {
                        Offline = true;
                        Dirty = true;
                        await SaveRecoveryIgnoringFailureAsync();
                        return;
                    }
                    ETag = acknowledgedETag;
                    AdvanceSyncRevision();
                    LastServerSave = time.GetLocalNow().DateTime;
                    Offline = false;
                    Dirty = generation != _generation;
                    await SaveRecoveryAsync(Dirty);
                    NotifyStatusChanged();
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception)
                {
                    Offline = true;
                    Dirty = true;
                    await SaveRecoveryIgnoringFailureAsync();
                    return;
                }
                finally
                {
                    if (!_disposed)
                    {
                        Saving = false;
                        NotifyStatusChanged();
                    }
                }
            }
        }
        finally
        {
            if (entered) _saveGate.Release();
        }
    }

    public Task ReloadServerVersionAsync()
    {
        lock (_tasksLock)
        {
            if (_disposed) return Task.CompletedTask;
            var task = ReloadServerVersionCoreAsync(_syncRevision);
            TrackLocked(task);
            return task;
        }
    }

    private async Task ReloadServerVersionCoreAsync(long revision)
    {
        var entered = false;
        try
        {
            await _saveGate.WaitAsync(_lifetime.Token);
            entered = true;
            if (!CanApplyReload(revision)) return;
            using var response = await http.GetAsync("api/project", _lifetime.Token);
            if (!CanApplyReload(revision)) return;
            response.EnsureSuccessStatusCode();
            var etag = GetStrongETag(response) ?? throw new InvalidDataException("The shared project response did not contain a strong ETag.");
            var json = await response.Content.ReadAsStringAsync(_lifetime.Token);
            if (!CanApplyReload(revision)) return;
            var project = ProjectJson.Deserialize(json);
            if (!CanApplyReload(revision)) return;
            _pending?.Cancel();
            _suppressProjectChanged = true;
            try { state.Load(project); }
            finally { _suppressProjectChanged = false; }
            AdvanceSyncRevision();
            revision = _syncRevision;
            ETag = etag;
            RemoteETag = null;
            Conflict = false;
            Offline = false;
            Saving = false;
            Dirty = false;
            if (!CanApplyReload(revision)) return;
            await SaveRecoveryAsync(false);
            if (!CanApplyReload(revision)) return;
            NotifyStatusChanged();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!CanApplyReload(revision)) return;
            Offline = true;
            Dirty = true;
            NotifyStatusChanged();
        }
        finally
        {
            if (entered) _saveGate.Release();
        }
    }

    private bool CanApplyReload(long revision)
    {
        lock (_tasksLock) return !_disposed && !_lifetime.IsCancellationRequested && revision == _syncRevision;
    }

    private async Task ReconnectCapabilityAsync(CancellationToken cancellationToken)
    {
        var mode = await DiscoverStorageModeAsync(cancellationToken);
        if (mode == StorageMode.Unknown)
        {
            Offline = true;
            NotifyStatusChanged();
            return;
        }
        if (mode == StorageMode.Browser)
        {
            _capabilityUnknown = false;
            Shared = false;
            Offline = false;
            await AutosaveAsync();
            NotifyStatusChanged();
            return;
        }

        var (project, etag) = await FetchSharedAsync(cancellationToken);
        _capabilityUnknown = false;
        Offline = false;
        if (Dirty)
        {
            if (string.Equals(ProjectJson.Serialize(state.Project), ProjectJson.Serialize(project), StringComparison.Ordinal))
            {
                ETag = etag;
                RemoteETag = null;
                Conflict = false;
                Dirty = false;
                AdvanceSyncRevision();
                await SaveRecoveryAsync(false);
            }
            else
            {
                ETag = null;
                RemoteETag = etag;
                Conflict = true;
            }
            NotifyStatusChanged();
            return;
        }

        _suppressProjectChanged = true;
        try { state.Load(project); }
        finally { _suppressProjectChanged = false; }
        ETag = etag;
        RemoteETag = null;
        Conflict = false;
        Dirty = false;
        AdvanceSyncRevision();
        await SaveRecoveryAsync(false);
        NotifyStatusChanged();
    }

    private async Task PollAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(15), time, cancellationToken);
                try
                {
                    if (_capabilityUnknown)
                    {
                        await ReconnectCapabilityAsync(cancellationToken);
                        if (!Shared) return;
                        continue;
                    }
                    var revision = _syncRevision;
                    using var head = new HttpRequestMessage(HttpMethod.Head, "api/project");
                    using var response = await http.SendAsync(head, cancellationToken);
                    if (!response.IsSuccessStatusCode)
                    {
                        Offline = true;
                        NotifyStatusChanged();
                        continue;
                    }
                    var remote = GetStrongETag(response);
                    if (remote is null)
                    {
                        Offline = true;
                        NotifyStatusChanged();
                        continue;
                    }
                    Offline = false;
                    NotifyStatusChanged();
                    if (remote == ETag)
                    {
                        if (Dirty && !Conflict && !Saving) await SaveSharedAsync(cancellationToken);
                        continue;
                    }
                    if (Saving) continue;
                    if (revision != _syncRevision || Dirty)
                    {
                        if (Dirty)
                        {
                            Conflict = true;
                            RemoteETag = remote;
                            NotifyStatusChanged();
                        }
                        continue;
                    }
                    using var current = await http.GetAsync("api/project", cancellationToken);
                    if (!current.IsSuccessStatusCode) continue;
                    var currentETag = GetStrongETag(current);
                    if (currentETag is null)
                    {
                        Offline = true;
                        NotifyStatusChanged();
                        continue;
                    }
                    var json = await current.Content.ReadAsStringAsync(cancellationToken);
                    if (Saving) continue;
                    if (revision != _syncRevision || Dirty)
                    {
                        if (Dirty)
                        {
                            Conflict = true;
                            RemoteETag = currentETag;
                            NotifyStatusChanged();
                        }
                        continue;
                    }
                    _suppressProjectChanged = true;
                    try { state.Load(ProjectJson.Deserialize(json)); }
                    finally { _suppressProjectChanged = false; }
                    AdvanceSyncRevision();
                    ETag = currentETag;
                    RemoteETag = null;
                    Conflict = false;
                    Offline = false;
                    Dirty = false;
                    await SaveRecoveryAsync(false);
                    NotifyStatusChanged();
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception)
                {
                    Offline = true;
                    NotifyStatusChanged();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private void AdvanceSyncRevision() => _syncRevision++;

    private static string? GetStrongETag(HttpResponseMessage response)
    {
        try
        {
            var etag = response.Headers.ETag;
            return etag is { IsWeak: false } ? etag.Tag : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private async Task AutosaveAsync()
    {
        try
        {
            await js.InvokeVoid("idbSet", AutosaveKey, JsonSerializer.Serialize(new Autosave(ProjectJson.Serialize(state.Project), state.FileName, Dirty)));
            LastAutosave = DateTime.Now;
            NotifyStatusChanged();
        }
        catch (Exception) { /* storage full or blocked: the file save still works */ }
    }

    /// <summary>Dirty = changes not saved to a file yet (kept across reloads, so New/Open still warn).</summary>
    private sealed record Autosave(string Project, string? FileName, bool Dirty = false);

    /// <summary>Restore the last session. Returns false when there is nothing to restore.</summary>
    public Task<bool> RestoreAsync() => RestoreAsync(CancellationToken.None);

    private async Task<bool> RestoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            var raw = await js.Invoke<string?>(cancellationToken, "idbGet", AutosaveKey);
            cancellationToken.ThrowIfCancellationRequested();
            if (raw is null) return false;
            var a = JsonSerializer.Deserialize<Autosave>(raw);
            if (a is null) return false;
            state.Load(ProjectJson.Deserialize(a.Project), a.FileName);
            Dirty = a.Dirty;
            var wasDirty = Dirty;
            try { await icons.FetchMissingAsync(); }
            catch (Exception) { }
            cancellationToken.ThrowIfCancellationRequested();
            Dirty = wasDirty;
            NotifyStatusChanged();
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>A diagram autosaved by the release version, offered as a copy on the preview's first start.</summary>
    public sealed record ReleaseCopy(Project Project, string? FileName, bool Dirty)
    {
        /// <summary>What the release's top bar shows for it: the file name, else the title.</summary>
        public string Name => FileName ?? Project.Meta.Title;
    }

    /// <summary>The preview only: the release's autosave, read without changing it. Null when there is none, it is empty,
    /// or it can't be read. Older formats are converted like any opened file.</summary>
    public async Task<ReleaseCopy?> FindReleaseCopyAsync()
    {
        if (!BuildInfo.IsPreview) return null;
        try
        {
            var raw = await js.Invoke<string?>("idbGetRelease", AutosaveKey);
            if (raw is null || JsonSerializer.Deserialize<Autosave>(raw) is not { } a) return null;
            var project = ProjectJson.Deserialize(a.Project);
            var worthIt = project.Nodes.Any(n => n is not (TitleNode or VlanTableNode or LegendNode)) || project.Vlans.Count > 0;
            return worthIt ? new ReleaseCopy(project, a.FileName, a.Dirty) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task FinishReplacementAsync(Action replace, bool browserDirty)
    {
        if (!Shared)
        {
            replace();
            Dirty = false;
            await icons.FetchMissingAsync();
            Dirty = browserDirty;
            return;
        }

        _suppressProjectChanged = true;
        var replaced = false;
        try
        {
            replace();
            replaced = true;
            Dirty = true;
            NotifyStatusChanged();
            await SaveRecoveryIgnoringFailureAsync();
            await icons.FetchMissingAsync();
        }
        finally
        {
            _suppressProjectChanged = false;
            if (replaced && !_disposed) OnProjectChanged();
        }
    }

    /// <summary>Open the copy and autosave it here at once, so the preview has its own from now on.</summary>
    public async Task OpenReleaseCopyAsync(ReleaseCopy copy)
    {
        await FinishReplacementAsync(() => state.Load(copy.Project, copy.FileName), copy.Dirty);
        ImportWarnings = [];
        state.ClearError();
        if (!Shared) await AutosaveAsync();
    }

    public async Task<string?> OpenAsync()
    {
        var file = await js.Invoke<OpenedFile?>("openText", ".json,.homelab.json,application/json,.yaml,.yml");
        if (file is null) return null;
        var yaml = file.Name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || file.Name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase);
        // refuse files that are something else before they replace the open diagram
        if (yaml ? !LegacyInventory.Looks(file.Text) : !ProjectJson.LooksLikeProject(file.Text))
        {
            state.Fail(yaml
                ? l["{0} is not an inventory.yaml of the old tool, so nothing was opened. Open a .homelab.json project or an old inventory.yaml.", file.Name]
                : l["{0} is not a homelab-diagram project file, so nothing was opened.", file.Name]);
            return null;
        }
        Project project;
        string fileName;
        try
        {
            if (yaml)
            {
                var r = LegacyInventory.Import(file.Text);
                project = r.Project;
                fileName = Path.GetFileNameWithoutExtension(file.Name) + ".homelab.json";
                ImportWarnings = r.Warnings;
                ImportedFrom = file.Name;
            }
            else
            {
                project = ProjectJson.Deserialize(file.Text);
                fileName = file.Name;
                ImportWarnings = [];
            }
        }
        catch (Exception e)
        {
            state.Fail(l["Could not open {0}: {1}", file.Name, e.Message]);
            return null;
        }
        await FinishReplacementAsync(() => state.Load(project, fileName), yaml);
        state.ClearError(); // an earlier "could not open" no longer applies
        NotifyStatusChanged();
        return file.Name;
    }

    /// <summary>The bundled examples: a lab with VLANs and a Proxmox server, and a small lab on one network.</summary>
    public const string Example = "example.homelab.json", SmallLab = "small-lab.homelab.json";

    /// <summary>Load a bundled example (<see cref="Example"/> or <see cref="SmallLab"/>).</summary>
    public async Task LoadExampleAsync(string file = Example)
    {
        await using var stream = typeof(ProjectFiles).Assembly.GetManifestResourceStream(file)
                                 ?? throw new InvalidOperationException("example missing from the build");
        var json = await new StreamReader(stream).ReadToEndAsync();
        state.Load(ProjectJson.Deserialize(json), file);
        await icons.FetchMissingAsync();
        Dirty = Shared;
        NotifyStatusChanged();
    }

    public void New()
    {
        state.Load(new Project
        {
            Nodes = [new TitleNode { Id = "title", X = 40, Y = 40 }, new VlanTableNode { Id = "networks", X = 40, Y = 168 }],
        }, null);
        Dirty = Shared;
        NotifyStatusChanged();
    }

    /// <summary>The project has nodes worth keeping (more than the title and table of a new project).</summary>
    public bool HasContent => state.Project.Nodes.Any(n => n is not (TitleNode or VlanTableNode or LegendNode)) || state.Project.Vlans.Count > 0;

    public async Task<string?> SaveAsync()
    {
        var suggested = state.FileName ?? "homelab.homelab.json";
        var name = await js.Invoke<string?>("saveText", suggested, ProjectJson.Serialize(state.Project), "application/json");
        if (name is null) return null;
        state.FileName = name;
        if (!Shared) Dirty = false;
        NotifyStatusChanged();
        return name;
    }

    private sealed record OpenedFile(string Name, string Text);

    private void NotifyStatusChanged()
    {
        if (!_disposed) StatusChanged?.Invoke();
    }

    private void Track(Task task)
    {
        lock (_tasksLock) TrackLocked(task);
    }

    private void TrackLocked(Task task)
    {
        _backgroundTasks.Add(task);
        _ = task.ContinueWith(completed =>
        {
            lock (_tasksLock) _backgroundTasks.Remove(completed);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    public async ValueTask DisposeAsync()
    {
        lock (_tasksLock)
        {
            if (_disposed) return;
            _disposed = true;
        }
        Saving = false;
        if (_started) state.ProjectChanged -= OnProjectChanged;
        _pending?.Cancel();
        _lifetime.Cancel();

        while (true)
        {
            Task[] pending;
            lock (_tasksLock) pending = [.. _backgroundTasks.Where(task => !task.IsCompleted)];
            if (pending.Length == 0) break;
            try { await Task.WhenAll(pending); }
            catch (OperationCanceledException) { }
            catch (Exception) { }
        }

        _pending?.Dispose();
        _lifetime.Dispose();
    }
}
