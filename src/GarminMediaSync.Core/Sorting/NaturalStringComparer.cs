using System.Globalization;

namespace GarminMediaSync.Core.Sorting;

/// <summary>
/// Compares strings with embedded numbers by numeric value ("#9" &lt; "#10" &lt; "#100"),
/// using Japanese culture rules for text and a deterministic ordinal fallback.
/// </summary>
public sealed class NaturalStringComparer : IComparer<string?>
{
    public static NaturalStringComparer Instance { get; } = new();

    private static readonly CompareInfo JaCompare = CultureInfo.GetCultureInfo("ja-JP").CompareInfo;
    private const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth;

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        if (x.Length == 0 || y.Length == 0) return x.Length == 0 ? (y.Length == 0 ? 0 : -1) : 1;

        var sx = NormalizeDigits(x);
        var sy = NormalizeDigits(y);
        int ix = 0, iy = 0;

        while (ix < sx.Length && iy < sy.Length)
        {
            if (IsAsciiDigit(sx[ix]) && IsAsciiDigit(sy[iy]))
            {
                int startX = ix, startY = iy;
                while (ix < sx.Length && IsAsciiDigit(sx[ix])) ix++;
                while (iy < sy.Length && IsAsciiDigit(sy[iy])) iy++;
                var numX = sx.Substring(startX, ix - startX);
                var numY = sy.Substring(startY, iy - startY);
                int c = CompareNumeric(numX, numY);
                if (c != 0) return c;
                continue;
            }

            int textStartX = ix, textStartY = iy;
            while (ix < sx.Length && !IsAsciiDigit(sx[ix])) ix++;
            while (iy < sy.Length && !IsAsciiDigit(sy[iy])) iy++;
            var textX = sx.Substring(textStartX, ix - textStartX);
            var textY = sy.Substring(textStartY, iy - textStartY);
            int tc = JaCompare.Compare(textX, textY, Options);
            if (tc != 0) return tc;
            if (!string.Equals(textX, textY, StringComparison.Ordinal))
                return string.CompareOrdinal(textX, textY);
        }

        if (ix < sx.Length) return 1;
        if (iy < sy.Length) return -1;
        return string.CompareOrdinal(sx, sy);
    }

    private static int CompareNumeric(string a, string b)
    {
        var sa = a.TrimStart('0');
        var sb = b.TrimStart('0');
        if (sa.Length == 0 && sb.Length == 0)
            return a.Length.CompareTo(b.Length);
        if (sa.Length == 0) return -1;
        if (sb.Length == 0) return 1;
        if (sa.Length != sb.Length) return sa.Length.CompareTo(sb.Length);
        int c = string.CompareOrdinal(sa, sb);
        if (c != 0) return c;
        return a.Length.CompareTo(b.Length);
    }

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';

    private static string NormalizeDigits(string input)
    {
        var needs = false;
        foreach (var c in input)
        {
            if (c is >= '\uFF10' and <= '\uFF19') { needs = true; break; }
        }
        if (!needs) return input;
        var chars = input.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (chars[i] is >= '\uFF10' and <= '\uFF19')
                chars[i] = (char)('0' + (chars[i] - '\uFF10'));
        }
        return new string(chars);
    }
}
