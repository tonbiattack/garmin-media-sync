using GarminMediaSync.Core.Devices;
using GarminMediaSync.Core.Models;
using GarminMediaSync.Core.Settings;

namespace GarminMediaSync.Core.Transfers;

public enum TransferItemState
{
    Pending,
    Running,
    Completed,
    Failed,
    Skipped,
    Cancelled,
}

/// <summary>One item in the transfer queue. Mutable state is observed by the UI.</summary>
public sealed class TransferItem
{
    public TransferItem(LocalMediaItem item, string destinationPath)
    {
        Item = item;
        DestinationPath = destinationPath;
    }

    public LocalMediaItem Item { get; }
    public string DestinationPath { get; }
    public TransferItemState State { get; set; } = TransferItemState.Pending;
    public double Progress { get; set; }
    public string? ErrorMessage { get; set; }
}

public sealed record TransferProgress(string FileName, double FileProgress, int Index, int Total);

public sealed class TransferBatchResult
{
    public IReadOnlyList<TransferItem> Items { get; init; } = Array.Empty<TransferItem>();
    public int Completed { get; init; }
    public int Failed { get; init; }
    public int Skipped { get; init; }
    public bool Cancelled { get; init; }
}

/// <summary>Transfers local audio files to a device without overwriting existing files.</summary>
public sealed class MediaTransferService
{
    /// <summary>
    /// Builds the same folder layout that Garmin Express uses. Music is stored
    /// as Music/&lt;Artist&gt;/&lt;Album&gt;/&lt;File&gt;, while podcasts and
    /// audiobooks use &lt;Folder&gt;/&lt;Album&gt;/&lt;Title&gt;/&lt;File&gt;.
    /// Garmin devices rely on this layout (and the tags) to show artist/album
    /// names and playlist entries.
    /// </summary>
    public static string BuildDestinationPath(AppSettings settings, LocalMediaItem item)
    {
        var folder = AppSettings.NormalizeFolder(settings.GetDestinationFolder(item.Kind), "/Music");
        var fileName = SanitizeFileName(item.FileName);
        var path = item.Kind switch
        {
            MediaKind.Music => DevicePath.Combine(
                DevicePath.Combine(
                    DevicePath.Combine(folder, SanitizeSegment(item.Artist, "Unknown")),
                    SanitizeSegment(item.Album, "Unknown")),
                fileName),
            MediaKind.Podcast or MediaKind.Audiobook => DevicePath.Combine(
                DevicePath.Combine(
                    DevicePath.Combine(folder, SanitizeSegment(item.Album, "Unknown")),
                    SanitizeSegment(item.Title, "Unknown")),
                fileName),
            _ => DevicePath.Combine(folder, fileName),
        };
        return path;
    }

    private static string SanitizeSegment(string? value, string fallback) =>
        SanitizeFileName(string.IsNullOrWhiteSpace(value) ? fallback : value);

    public static string SanitizeFileName(string fileName)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }).ToHashSet();
        var chars = fileName.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var cleaned = new string(chars).Trim().TrimEnd('.', ' ');
        if (cleaned.Length == 0) cleaned = "track";
        if (cleaned.Length > 180)
        {
            var extension = System.IO.Path.GetExtension(cleaned);
            cleaned = cleaned[..(180 - extension.Length)] + extension;
        }
        return cleaned;
    }

    public async Task<TransferBatchResult> TransferAsync(
        IMediaDevice device,
        IReadOnlyList<TransferItem> queue,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var index = 0;
        var cancelled = false;
        foreach (var transfer in queue)
        {
            index++;
            if (transfer.State is TransferItemState.Completed or TransferItemState.Skipped) continue;
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }
            transfer.State = TransferItemState.Running;
            transfer.Progress = 0;
            transfer.ErrorMessage = null;
            progress?.Report(new TransferProgress(transfer.Item.FileName, 0, index, queue.Count));
            try
            {
                var existing = await device.GetFileInfoAsync(transfer.DestinationPath, cancellationToken).ConfigureAwait(false);
                if (existing is not null)
                {
                    if (existing.Size == transfer.Item.Size)
                    {
                        transfer.State = TransferItemState.Skipped;
                        transfer.Progress = 1;
                        transfer.ErrorMessage = "同じファイルが端末に存在するためスキップしました";
                    }
                    else
                    {
                        transfer.State = TransferItemState.Failed;
                        transfer.ErrorMessage = "同名の別ファイルが端末に存在します（上書きしません）";
                    }
                    progress?.Report(new TransferProgress(transfer.Item.FileName, 1, index, queue.Count));
                    continue;
                }

                await device.CreateDirectoryAsync(DevicePath.GetDirectory(transfer.DestinationPath), cancellationToken).ConfigureAwait(false);
                var itemProgress = new InlineProgress<double>(value =>
                {
                    transfer.Progress = value;
                    progress?.Report(new TransferProgress(transfer.Item.FileName, value, index, queue.Count));
                });
                await device.UploadFileAsync(transfer.Item.FullPath, transfer.DestinationPath, itemProgress, cancellationToken).ConfigureAwait(false);
                transfer.Progress = 1;
                transfer.State = TransferItemState.Completed;
            }
            catch (OperationCanceledException)
            {
                transfer.State = TransferItemState.Cancelled;
                transfer.ErrorMessage = "キャンセルしました";
                cancelled = true;
                break;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                transfer.State = TransferItemState.Failed;
                transfer.ErrorMessage = ex.Message;
            }
            progress?.Report(new TransferProgress(transfer.Item.FileName, transfer.Progress, index, queue.Count));
        }

        return new TransferBatchResult
        {
            Items = queue,
            Completed = queue.Count(t => t.State == TransferItemState.Completed),
            Failed = queue.Count(t => t.State == TransferItemState.Failed),
            Skipped = queue.Count(t => t.State == TransferItemState.Skipped),
            Cancelled = cancelled,
        };
    }

    /// <summary>
    /// Folds files that were just uploaded (or already present) into the device list
    /// without re-scanning the device. Re-scanning would download every file over MTP
    /// just to re-read its tags.
    /// </summary>
    public static List<DeviceMediaItem> MergeTransferredItems(
        IReadOnlyList<DeviceMediaItem> existing, IEnumerable<TransferItem> transfers)
    {
        var result = existing.ToList();
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < result.Count; i++)
        {
            index[DevicePath.Normalize(result[i].DevicePath)] = i;
        }

        foreach (var transfer in transfers)
        {
            if (transfer.State is not (TransferItemState.Completed or TransferItemState.Skipped)) continue;
            var path = DevicePath.Normalize(transfer.DestinationPath);
            if (index.TryGetValue(path, out var position))
            {
                var lastWrite = result[position].LastWriteTime;
                result[position] = DeviceMediaItem.FromLocal(transfer.Item, path, lastWrite);
            }
            else
            {
                index[path] = result.Count;
                result.Add(DeviceMediaItem.FromLocal(transfer.Item, path));
            }
        }
        return result;
    }

    public static bool IsTransferred(LocalMediaItem local, AppSettings settings, IReadOnlyList<DeviceMediaItem> deviceItems)
    {
        var destination = DevicePath.Normalize(BuildDestinationPath(settings, local));
        return deviceItems.Any(d =>
            DevicePath.Normalize(d.DevicePath).Equals(destination, StringComparison.OrdinalIgnoreCase) &&
            d.Size == local.Size);
    }

    private sealed class InlineProgress<T> : IProgress<T>
    {
        private readonly Action<T> handler;
        public InlineProgress(Action<T> handler) => this.handler = handler;
        public void Report(T value) => handler(value);
    }
}
