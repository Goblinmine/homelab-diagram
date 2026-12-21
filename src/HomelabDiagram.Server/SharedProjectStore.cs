using System.Security.Cryptography;
using System.Text;
using HomelabDiagram.Core.Model;
using Microsoft.Net.Http.Headers;

namespace HomelabDiagram.Server;

internal sealed class SharedProjectStore
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly string _path;
    private readonly string _lockPath;
    private readonly Action<string, string>? _commit;

    public SharedProjectStore(string path, Action<string, string>? commit = null)
    {
        _path = Path.GetFullPath(path);
        _lockPath = Path.Combine(Path.GetDirectoryName(_path)!, $".{Path.GetFileName(_path)}.lock");
        _commit = commit;
        var directory = Path.GetDirectoryName(_path);
        if (directory is null || !Directory.Exists(directory))
            throw new DirectoryNotFoundException($"The shared project directory does not exist: {directory ?? path}");
    }

    public async Task<SharedProjectSnapshot> ReadAsync(CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            await using var fileLock = await AcquireLockAsync(cancellationToken);
            return await ReadUnlockedAsync(persistCanonical: true, cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    public async Task<SharedProjectSaveResult> SaveAsync(string submittedJson, string ifMatch, CancellationToken cancellationToken = default)
    {
        if (!EntityTagHeaderValue.TryParseStrictList([ifMatch], out var conditions))
            throw new FormatException("Invalid If-Match header.");
        var canonical = ProjectJson.Serialize(ProjectJson.Deserialize(submittedJson));
        await Gate.WaitAsync(cancellationToken);
        try
        {
            await using var fileLock = await AcquireLockAsync(cancellationToken);
            var current = await ReadUnlockedAsync(persistCanonical: false, cancellationToken);
            var currentTag = EntityTagHeaderValue.Parse(current.ETag);
            if (!conditions.Any(condition => condition.Equals(EntityTagHeaderValue.Any) || currentTag.Compare(condition, useStrongComparison: true)))
                return new SharedProjectSaveResult(false, current);

            await CommitUnlockedAsync(canonical, cancellationToken);

            return new SharedProjectSaveResult(true, new SharedProjectSnapshot(canonical, ETag(canonical)));
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<SharedProjectSnapshot> ReadUnlockedAsync(bool persistCanonical, CancellationToken cancellationToken)
    {
        string canonical;
        if (!File.Exists(_path))
        {
            canonical = ProjectJson.Serialize(new Project
            {
                Nodes = [new TitleNode { Id = "title", X = 40, Y = 40 }, new VlanTableNode { Id = "networks", X = 40, Y = 168 }],
            });
            await CommitUnlockedAsync(canonical, cancellationToken);
        }
        else
        {
            var raw = await File.ReadAllTextAsync(_path, cancellationToken);
            try
            {
                canonical = ProjectJson.Serialize(ProjectJson.Deserialize(raw));
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException or NotSupportedException)
            {
                throw new SharedProjectStorageException(exception);
            }
            if (persistCanonical && !string.Equals(raw, canonical, StringComparison.Ordinal))
                await CommitUnlockedAsync(canonical, cancellationToken);
        }
        return new SharedProjectSnapshot(canonical, ETag(canonical));
    }

    private async Task CommitUnlockedAsync(string canonical, CancellationToken cancellationToken)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(_path)!, $".{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");
        var destinationExists = File.Exists(_path);
        UnixFileMode? unixMode = null;
        if (destinationExists && !OperatingSystem.IsWindows()) unixMode = File.GetUnixFileMode(_path);
        try
        {
            var bytes = Encoding.UTF8.GetBytes(canonical);
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }
            if (!OperatingSystem.IsWindows() && unixMode is { } mode) File.SetUnixFileMode(temporary, mode);
            if (_commit is not null)
                _commit(temporary, _path);
            else if (destinationExists)
                File.Replace(temporary, _path, destinationBackupFileName: null);
            else
                File.Move(temporary, _path);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private async Task<FileStream> AcquireLockAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1,
                    FileOptions.Asynchronous);
            }
            catch (IOException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
            }
        }
    }

    private static string ETag(string canonical) =>
        $"\"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))}\"";
}

internal sealed record SharedProjectSnapshot(string Json, string ETag);
internal sealed record SharedProjectSaveResult(bool Saved, SharedProjectSnapshot Snapshot);
internal sealed class SharedProjectStorageException(Exception innerException)
    : Exception("The shared project file is invalid.", innerException);
