using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Core.Selection;

/// <summary>Totals of the currently selected items.</summary>
public sealed record SelectionSummary(int Count, TimeSpan TotalDuration, long TotalSize, int UnknownDurationCount);

/// <summary>
/// Chooses items from an ordered list without reordering them. When an item does not
/// fit the remaining limit it is skipped and later smaller items are still considered.
/// </summary>
public static class SelectionPolicy
{
    public static List<T> First<T>(IEnumerable<T> ordered, int count) where T : IMediaItem
    {
        if (count <= 0) return new List<T>();
        return ordered.Take(count).ToList();
    }

    public static List<T> TakeByDuration<T>(IEnumerable<T> ordered, TimeSpan limit) where T : IMediaItem
    {
        var result = new List<T>();
        if (limit <= TimeSpan.Zero) return result;
        long total = 0;
        foreach (var item in ordered)
        {
            if (item.Duration is not { } duration || duration <= TimeSpan.Zero) continue;
            if (total + duration.Ticks <= limit.Ticks)
            {
                result.Add(item);
                total += duration.Ticks;
            }
        }
        return result;
    }

    public static List<T> TakeBySize<T>(IEnumerable<T> ordered, long limitBytes) where T : IMediaItem
    {
        if (limitBytes < 0) throw new ArgumentOutOfRangeException(nameof(limitBytes));
        var result = new List<T>();
        long total = 0;
        foreach (var item in ordered)
        {
            if (item.Size < 0) continue;
            if (total + item.Size <= limitBytes)
            {
                result.Add(item);
                total += item.Size;
            }
        }
        return result;
    }

    public static SelectionSummary Summarize<T>(IEnumerable<T> items) where T : IMediaItem
    {
        int count = 0, unknown = 0;
        long ticks = 0, bytes = 0;
        foreach (var item in items)
        {
            count++;
            bytes += item.Size;
            if (item.Duration is { } duration) ticks += duration.Ticks;
            else unknown++;
        }
        return new SelectionSummary(count, TimeSpan.FromTicks(ticks), bytes, unknown);
    }
}
