using System.Text.Json;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Server.Tests;

public sealed class SharedProjectStoreTests
{
    [Fact]
    public async Task Reading_an_existing_project_migrates_and_persists_canonical_json()
    {
        using var temp = new TempProject();
        await File.WriteAllTextAsync(temp.Path, "{\"schemaVersion\":2,\"cables\":[],\"meta\":{\"title\":\"Old\"}}");
        var store = new SharedProjectStore(temp.Path);

        var snapshot = await store.ReadAsync();

        Assert.Equal(ProjectJson.Serialize(ProjectJson.Deserialize(snapshot.Json)), snapshot.Json);
        Assert.Equal(snapshot.Json, await File.ReadAllTextAsync(temp.Path));
    }

    [Fact]
    public async Task Saved_project_persists_across_store_recreation()
    {
        using var temp = new TempProject();
        var first = new SharedProjectStore(temp.Path);
        var initial = await first.ReadAsync();
        var submitted = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Persisted" } });

        var save = await first.SaveAsync(submitted, initial.ETag);
        var reloaded = await new SharedProjectStore(temp.Path).ReadAsync();

        Assert.True(save.Saved);
        Assert.Equal("Persisted", ProjectJson.Deserialize(reloaded.Json).Meta.Title);
        Assert.Equal(save.Snapshot.ETag, reloaded.ETag);
    }

    [Fact]
    public async Task Two_concurrent_saves_from_one_revision_have_exactly_one_winner()
    {
        using var temp = new TempProject();
        var store = new SharedProjectStore(temp.Path);
        var initial = await store.ReadAsync();
        var one = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "One" } });
        var two = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Two" } });

        var results = await Task.WhenAll(
            store.SaveAsync(one, initial.ETag),
            store.SaveAsync(two, initial.ETag));

        Assert.Single(results, r => r.Saved);
        Assert.Single(results, r => !r.Saved);
        var persisted = ProjectJson.Deserialize((await store.ReadAsync()).Json).Meta.Title;
        Assert.Contains(persisted, new[] { "One", "Two" });
    }

    [Fact]
    public async Task A_cooperating_lock_file_excludes_save_until_its_owner_releases_it()
    {
        using var temp = new TempProject();
        var original = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Before" } });
        await File.WriteAllTextAsync(temp.Path, original);
        var store = new SharedProjectStore(temp.Path);
        var current = await store.ReadAsync();
        var replacement = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "After" } });
        var lockPath = System.IO.Path.Combine(temp.Directory.FullName, $".{System.IO.Path.GetFileName(temp.Path)}.lock");
        await using (var held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(replacement, current.ETag, timeout.Token));

            Assert.Equal(original, await File.ReadAllTextAsync(temp.Path));
        }

        var save = await store.SaveAsync(replacement, current.ETag);

        Assert.True(save.Saved);
        Assert.Equal(replacement, await File.ReadAllTextAsync(temp.Path));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"schemaVersion\":999,\"nodes\":[]}")]
    [InlineData("{\"schemaVersion\":3,\"nodes\":[{\"kind\":\"future\",\"id\":\"x\"}]}")]
    public async Task Invalid_or_future_content_does_not_change_the_file(string submitted)
    {
        using var temp = new TempProject();
        var original = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Keep" } });
        await File.WriteAllTextAsync(temp.Path, original);
        var store = new SharedProjectStore(temp.Path);
        var current = await store.ReadAsync();

        var error = await Record.ExceptionAsync(() => store.SaveAsync(submitted, current.ETag));

        Assert.True(error is JsonException or NotSupportedException, error?.ToString());
        Assert.Equal(original, await File.ReadAllTextAsync(temp.Path));
    }

    [Fact]
    public async Task Canonically_equivalent_content_keeps_the_same_revision()
    {
        using var temp = new TempProject();
        var canonical = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Same" } });
        await File.WriteAllTextAsync(temp.Path, canonical);
        var store = new SharedProjectStore(temp.Path);
        var current = await store.ReadAsync();
        const string equivalent = "{\"meta\":{\"title\":\"Same\"},\"schemaVersion\":3}";

        var saved = await store.SaveAsync(equivalent, current.ETag);

        Assert.True(saved.Saved);
        Assert.Equal(current.ETag, saved.Snapshot.ETag);
        Assert.Equal(canonical, await File.ReadAllTextAsync(temp.Path));
    }

    [Fact]
    public async Task Saving_an_existing_project_preserves_its_unix_mode()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var temp = new TempProject();
        var original = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Before" } });
        await File.WriteAllTextAsync(temp.Path, original);
        const UnixFileMode privateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(temp.Path, privateMode);
        var store = new SharedProjectStore(temp.Path);
        var current = await store.ReadAsync();

        var save = await store.SaveAsync(ProjectJson.Serialize(new Project { Meta = new Meta { Title = "After" } }), current.ETag);

        Assert.True(save.Saved);
        Assert.Equal(privateMode, File.GetUnixFileMode(temp.Path));
    }

    [Fact]
    public async Task Failed_commit_leaves_the_previous_file_and_cleans_the_temporary_file()
    {
        using var temp = new TempProject();
        var original = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Before" } });
        await File.WriteAllTextAsync(temp.Path, original);
        var store = new SharedProjectStore(temp.Path, (_, _) => throw new IOException("commit failed"));
        var current = await store.ReadAsync();
        var replacement = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "After" } });

        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(replacement, current.ETag));

        Assert.Equal(original, await File.ReadAllTextAsync(temp.Path));
        Assert.Empty(Directory.GetFiles(temp.Directory.FullName, "*.tmp"));
    }

    [Fact]
    public async Task An_external_edit_is_rehashed_before_saving()
    {
        using var temp = new TempProject();
        var store = new SharedProjectStore(temp.Path);
        var initial = await store.ReadAsync();
        const string external = "{\"meta\":{\"title\":\"External\"},\"schemaVersion\":3}";
        await File.WriteAllTextAsync(temp.Path, external);

        var save = await store.SaveAsync(ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Stale" } }), initial.ETag);

        Assert.False(save.Saved);
        Assert.Equal(external, await File.ReadAllTextAsync(temp.Path));
        Assert.Equal("External", ProjectJson.Deserialize(save.Snapshot.Json).Meta.Title);
    }

    [Fact]
    public void Parent_directory_must_exist()
    {
        using var temp = new TempProject();
        var missing = Path.Combine(temp.Directory.FullName, "missing", "shared.homelab.json");

        var error = Assert.Throws<DirectoryNotFoundException>(() => new SharedProjectStore(missing));

        Assert.Contains("does not exist", error.Message);
        Assert.False(File.Exists(missing));
    }

    private sealed class TempProject : IDisposable
    {
        public DirectoryInfo Directory { get; } = DirectoryInfoFactory();
        public string Path => System.IO.Path.Combine(Directory.FullName, "shared.homelab.json");

        public void Dispose() => Directory.Delete(recursive: true);

        private static DirectoryInfo DirectoryInfoFactory() => System.IO.Directory.CreateTempSubdirectory("homelab-shared-store-");
    }
}
