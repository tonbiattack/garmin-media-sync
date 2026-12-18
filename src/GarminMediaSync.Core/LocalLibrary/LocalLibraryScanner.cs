using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Core.LocalLibrary;

public sealed record LibraryScanProgress(int Processed, int Total, string? CurrentFile);

public sealed record LibraryScanError(string FilePath, string Message);

public sealed class LibraryScanResult
{
    public IReadOnlyList<LocalMediaItem> Items { get; init; } = Array.Empty<LocalMediaItem>();
    public int Added { get; init; }
    public int Updated { get; init; }
    public int Removed { get; init; }
    public int Unchanged { get; init; }
    public IReadOnlyList<LibraryScanError> Errors { get; init; } = Array.Empty<LibraryScanError>();
}

/// <summary>
/// Scans registered local folders for supported audio files. Files whose size and
/// last-write time match the cache reuse cached tags; others are re-read.
/// </summary>
public sealed class LocalLibraryScanner
{
    private readonly IMetadataReader metadataReader;
    private readonly int maxDegreeOfParallelism;

    public LocalLibraryScanner(IMetadataReader metadataReader, int maxDegreeOfParallelism = 4)
    {
        this.metadataReader = metadataReader;
        this.maxDegreeOfParallelism = Math.Max(1, maxDegreeOfParallelism);
    }

    public async Task<LibraryScanResult> ScanAsync(
        IReadOnlyCollection<string> folders,
        LibraryCacheDocument cache,
        IProgress<LibraryScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var oldEntries = new Dictionary<string, LibraryCacheEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in cache.Entries)
        {
            if (!string.IsNullOrWhiteSpace(entry.FilePath)) oldEntries[entry.FilePath] = entry;
        }

        var errors = new List<LibraryScanError>();
        var files = new List<FileEntry>();
        var normalizedFolders = folders
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => f.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var folder in normalizedFolders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(folder))
            {
                errors.Add(new LibraryScanError(folder, "フォルダが見つかりません"));
                continue;
            }
            try
            {
                foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    if (!MediaFileTypes.IsAudioFile(path)) continue;
                    try
                    {
                        var info = new FileInfo(path);
                        if (!info.Exists) continue;
                        files.Add(new FileEntry(info.FullName, info.Name, info.Length, info.LastWriteTimeUtc));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                    {
                        errors.Add(new LibraryScanError(path, ex.Message));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
            {
                errors.Add(new LibraryScanError(folder, ex.Message));
            }
        }

        var deduped = files
            .GroupBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        int total = deduped.Count;
        var results = new LocalMediaItem?[total];
        int processed = 0, added = 0, updated = 0, unchanged = 0;

        await Parallel.ForEachAsync(
            Enumerable.Range(0, total),
            new ParallelOptions { MaxDegreeOfParallelism = maxDegreeOfParallelism, CancellationToken = cancellationToken },
            async (index, ct) =>
            {
                var file = deduped[index];
                AudioMetadata metadata;
                bool loaded;
                if (oldEntries.TryGetValue(file.FullPath, out var old) &&
                    old.Size == file.Size && old.LastWriteUtc == file.LastWriteUtc && old.MetadataLoaded)
                {
                    metadata = old.Metadata ?? new AudioMetadata();
                    loaded = true;
                    Interlocked.Increment(ref unchanged);
                }
                else
                {
                    try
                    {
                        metadata = await metadataReader.ReadAsync(file.FullPath, ct).ConfigureAwait(false);
                        loaded = true;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        metadata = new AudioMetadata();
                        loaded = false;
                        lock (errors) errors.Add(new LibraryScanError(file.FullPath, ex.Message));
                    }
                    if (oldEntries.ContainsKey(file.FullPath)) Interlocked.Increment(ref updated);
                    else Interlocked.Increment(ref added);
                }

                results[index] = LocalMediaItem.Create(file.FullPath, file.FileName, file.Size, file.LastWriteUtc, metadata, loaded);
                var done = Interlocked.Increment(ref processed);
                progress?.Report(new LibraryScanProgress(done, total, file.FileName));
            });

        var items = results.Where(i => i is not null).Select(i => i!).ToList();
        AssignDuplicateKeys(items);

        var currentPaths = new HashSet<string>(items.Select(i => i.FullPath), StringComparer.OrdinalIgnoreCase);
        var removed = oldEntries.Keys.Count(k => !currentPaths.Contains(k));

        progress?.Report(new LibraryScanProgress(total, total, null));
        return new LibraryScanResult
        {
            Items = items,
            Added = added,
            Updated = updated,
            Removed = removed,
            Unchanged = unchanged,
            Errors = errors,
        };
    }

    public LibraryCacheDocument BuildCacheDocument(IReadOnlyList<LocalMediaItem> items)
    {
        return new LibraryCacheDocument
        {
            Version = 1,
            Entries = items
                .Where(i => i.MetadataLoaded)
                .Select(i => new LibraryCacheEntry
                {
                    FilePath = i.FullPath,
                    Size = i.Size,
                    LastWriteUtc = i.LastWriteUtc,
                    MetadataLoaded = true,
                    Metadata = new AudioMetadata
                    {
                        Title = i.Title,
                        Artist = i.Artist,
                        Album = i.Album,
                        AlbumArtist = i.AlbumArtist,
                        Genre = i.Genre,
                        TrackNumber = i.TrackNumber,
                        Year = i.PublishDate?.Year,
                        Duration = i.Duration,
                        EpisodeNumber = i.EpisodeNumber,
                    },
                })
                .ToList(),
        };
    }

    public static void AssignDuplicateKeys(IReadOnlyList<LocalMediaItem> items)
    {
        var groups = items.GroupBy(i => i.DuplicateIdentity).ToList();
        var duplicateIds = new HashSet<string>(groups.Where(g => g.Count() > 1).Select(g => g.Key));
        foreach (var item in items)
        {
            item.DuplicateGroupKey = duplicateIds.Contains(item.DuplicateIdentity) ? item.DuplicateIdentity : null;
        }
    }

    private sealed record FileEntry(string FullPath, string FileName, long Size, DateTime LastWriteUtc);
}
