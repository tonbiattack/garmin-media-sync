namespace GarminMediaSync.Core.Selection;

/// <summary>Applies Shift-click range selection over an ordered, possibly filtered list.</summary>
public static class RangeSelection
{
    public static void Apply<T>(
        IReadOnlyList<T> rows,
        int anchorIndex,
        int currentIndex,
        bool selected,
        Action<T, bool> setSelected)
    {
        if (rows.Count == 0) return;
        if (anchorIndex < 0 || anchorIndex >= rows.Count) anchorIndex = currentIndex;
        if (currentIndex < 0 || currentIndex >= rows.Count) return;
        var start = Math.Min(anchorIndex, currentIndex);
        var end = Math.Max(anchorIndex, currentIndex);
        for (var i = start; i <= end; i++)
        {
            setSelected(rows[i], selected);
        }
    }
}
