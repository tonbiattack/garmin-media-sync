using GarminMediaSync.Core.Devices;
using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Core.Transfers;

public sealed record DeletionOutcome(DeviceMediaItem Item, bool Success, string? Error);

public sealed record DeletionProgress(int Processed, int Total, string? CurrentFile, DeletionOutcome? LastOutcome);

/// <summary>Deletes only audio files inside the allowed media folders. Never touches PC files or system folders.</summary>
public sealed class DeviceDeletionService
{
    public async Task<IReadOnlyList<DeletionOutcome>> DeleteAsync(
        IMediaDevice device,
        IReadOnlyList<DeviceMediaItem> items,
        IProgress<DeletionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var outcomes = new List<DeletionOutcome>();
        var processed = 0;
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DeletionOutcome outcome;
            if (!DevicePath.CanDeleteFile(item.DevicePath))
            {
                outcome = new DeletionOutcome(item, false, "削除が許可されていないファイルです（音楽フォルダ外または非音声ファイル）");
            }
            else
            {
                try
                {
                    await device.DeleteFileAsync(item.DevicePath, cancellationToken).ConfigureAwait(false);
                    outcome = new DeletionOutcome(item, true, null);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    outcome = new DeletionOutcome(item, false, ex.Message);
                }
            }
            outcomes.Add(outcome);
            processed++;
            progress?.Report(new DeletionProgress(processed, items.Count, item.FileName, outcome));
        }
        return outcomes;
    }
}
