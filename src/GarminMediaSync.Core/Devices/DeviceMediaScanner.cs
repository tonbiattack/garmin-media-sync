using System.Security.Cryptography;
using System.Text;
using GarminMediaSync.Core.LocalLibrary;
using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Core.Devices;

public sealed record DeviceScanProgress(int Processed, int Total, string? CurrentFile);

public sealed record DeviceScanError(string Path, string Message);

public sealed class DeviceScanResult
{
    public IReadOnlyList<DeviceMediaItem> Items { get; init; } = Array.Empty<DeviceMediaItem>();
    public IReadOnlyList<DeviceScanError> Errors { get; init; } = Array.Empty<DeviceScanError>();
    public int Added { get; init; }
    public int Updated { get; init; }
    public int Unchanged { get; init; }
    public int Removed { get; init; }
}

/// <summary>
/// Enumerates audio files on a device and loads their tags by downloading each
/// uncached file to a temporary folder (MTP devices do not expose tags directly).
/// </summary>
public sealed class DeviceMediaScanner
{
    public static readonly string[] AudioFolders = { "/Music", "/Podcasts", "/Audiobooks", "/Audio" };

    private readonly IMetadataReader metadataReader;
    private readonly string tempDirectory;

    public DeviceMediaScanner(IMetadataReader metadataReader, string tempDirectory)
    {
        this.metadataReader = metadataReader;
        this.tempDirectory = tempDirectory;
    }

    public async Task<DeviceScanResult> ScanAsync(
        IMediaDevice device,
        DeviceCacheDocument cache,
        IProgress<DeviceScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var deviceId = device.Descriptor.Id;
        var oldEntries = new Dictionary<string, DeviceCacheEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in cache.Entries)
        {
            if (entry.DeviceId == deviceId && !string.IsNullOrWhiteSpace(entry.Path))
            {
                oldEntries[entry.Path] = entry;
            }
        }

        var errors = new List<DeviceScanError>();
        var entries = new List<DeviceFileEntry>();
        foreach (var folder in AudioFolders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!await device.DirectoryExistsAsync(folder, cancellationToken).ConfigureAwait(false)) continue;
                var found = await device.EnumerateFilesAsync(folder, true, cancellationToken).ConfigureAwait(false);
                entries.AddRange(found.Where(f => MediaFileTypes.IsAudioFile(f.FileName)));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                errors.Add(new DeviceScanError(folder, ex.Message));
            }
        }

        entries = entries
            .GroupBy(e => e.FullPath, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        var items = new List<DeviceMediaItem>(entries.Count);
        int added = 0, updated = 0, unchanged = 0, processed = 0;
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AudioMetadata metadata;
            bool loaded;
            // MTP timestamps are unreliable across sessions/transfers (some devices
            // rewrite them, some report different zones). Size + loaded metadata is
            // enough to reuse the cached tags and avoids downloading every track again.
            if (oldEntries.TryGetValue(entry.FullPath, out var old) &&
                old.Size == entry.Size && old.MetadataLoaded)
            {
                metadata = old.Metadata ?? new AudioMetadata();
                loaded = true;
                unchanged++;
            }
            else
            {
                try
                {
                    metadata = await ReadMetadataAsync(device, entry, cancellationToken).ConfigureAwait(false);
                    loaded = true;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    metadata = new AudioMetadata();
                    loaded = false;
                    errors.Add(new DeviceScanError(entry.FullPath, ex.Message));
                }
                if (oldEntries.ContainsKey(entry.FullPath)) updated++;
                else added++;
            }

            items.Add(DeviceMediaItem.Create(entry.FullPath, entry.FileName, entry.Folder, entry.Size, entry.LastWriteTime, metadata, loaded));
            processed++;
            progress?.Report(new DeviceScanProgress(processed, entries.Count, entry.FileName));
        }

        var currentPaths = new HashSet<string>(items.Select(i => i.DevicePath), StringComparer.OrdinalIgnoreCase);
        var removed = oldEntries.Keys.Count(k => !currentPaths.Contains(k));
        progress?.Report(new DeviceScanProgress(entries.Count, entries.Count, null));
        return new DeviceScanResult
        {
            Items = items,
            Errors = errors,
            Added = added,
            Updated = updated,
            Unchanged = unchanged,
            Removed = removed,
        };
    }

    private async Task<AudioMetadata> ReadMetadataAsync(IMediaDevice device, DeviceFileEntry entry, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(tempDirectory);
        var extension = Path.GetExtension(entry.FileName);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(device.Descriptor.Id + "|" + entry.FullPath)))[..16];
        var tempPath = Path.Combine(tempDirectory, hash + extension);
        try
        {
            await device.DownloadToFileAsync(entry.FullPath, tempPath, cancellationToken).ConfigureAwait(false);
            return await metadataReader.ReadAsync(tempPath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public DeviceCacheDocument MergeCacheDocument(DeviceCacheDocument cache, string deviceId, IReadOnlyList<DeviceMediaItem> items)
    {
        var entries = cache.Entries
            .Where(e => e.DeviceId != deviceId)
            .ToList();
        entries.AddRange(items.Where(i => i.MetadataLoaded).Select(i => new DeviceCacheEntry
        {
            DeviceId = deviceId,
            Path = i.DevicePath,
            Size = i.Size,
            LastWriteTime = i.LastWriteTime,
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
        }));
        return new DeviceCacheDocument { Version = 1, Entries = entries };
    }
}
