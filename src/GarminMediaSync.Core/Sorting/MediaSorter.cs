using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Core.Sorting;

public enum MediaSortField
{
    Title = 0,
    EpisodeNumber = 1,
    Date = 2,
    Duration = 3,
    Size = 4,
    FileName = 5,
}

public enum SortDirection
{
    Ascending = 0,
    Descending = 1,
}

/// <summary>
/// Sorts media items by a column. Unknown values (null) always sort last in both directions;
/// ties are resolved by natural file name order then by id so the order is deterministic.
/// </summary>
public static class MediaSorter
{
    public static List<T> Sort<T>(IEnumerable<T> items, MediaSortField field, SortDirection direction) where T : IMediaItem
    {
        var natural = NaturalStringComparer.Instance;
        Comparison<T> comparison = (a, b) =>
        {
            int c = CompareField(a, b, field, direction, natural);
            if (c != 0) return c;
            c = natural.Compare(a.FileName, b.FileName);
            if (c != 0) return c;
            return string.CompareOrdinal(a.Id, b.Id);
        };
        return items.OrderBy(i => i, Comparer<T>.Create(comparison)).ToList();
    }

    public static string GetFieldDisplayName(MediaSortField field) => field switch
    {
        MediaSortField.EpisodeNumber => "エピソード番号",
        MediaSortField.Date => "日付",
        MediaSortField.Duration => "再生時間",
        MediaSortField.Size => "容量",
        MediaSortField.FileName => "ファイル名",
        _ => "タイトル",
    };

    private static int CompareField<T>(T a, T b, MediaSortField field, SortDirection direction, NaturalStringComparer natural) where T : IMediaItem
    {
        switch (field)
        {
            case MediaSortField.Title:
                return Apply(natural.Compare(a.Title, b.Title), direction);
            case MediaSortField.FileName:
                return Apply(natural.Compare(a.FileName, b.FileName), direction);
            case MediaSortField.EpisodeNumber:
                return CompareNullable(a.EpisodeNumber, b.EpisodeNumber, direction);
            case MediaSortField.Date:
                return CompareNullable(a.PublishDate, b.PublishDate, direction);
            case MediaSortField.Duration:
                return CompareNullable(a.Duration, b.Duration, direction);
            case MediaSortField.Size:
                return Apply(a.Size.CompareTo(b.Size), direction);
            default:
                return 0;
        }
    }

    private static int Apply(int c, SortDirection direction) => direction == SortDirection.Descending ? -c : c;

    private static int CompareNullable<TValue>(TValue? a, TValue? b, SortDirection direction) where TValue : struct, IComparable<TValue>
    {
        if (a is null && b is null) return 0;
        if (a is null) return 1;
        if (b is null) return -1;
        return Apply(a.Value.CompareTo(b.Value), direction);
    }
}
