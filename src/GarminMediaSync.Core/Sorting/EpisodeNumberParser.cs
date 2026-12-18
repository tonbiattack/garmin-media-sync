using System.Text.RegularExpressions;

namespace GarminMediaSync.Core.Sorting;

/// <summary>Extracts an episode number from a title or file name convention (#12, 第12回, EP12, 12話, leading "12 ").</summary>
public static class EpisodeNumberParser
{
    private static readonly Regex[] Patterns =
    {
        new(@"(?:#|＃)\s*(\d{1,6})", RegexOptions.Compiled),
        new(@"第\s*(\d{1,6})\s*(?:回|話|集|弾)?", RegexOptions.Compiled),
        new(@"(?i)(?:^|[^A-Za-z])(?:ep|episode|no|vol|part)\.?\s*[-_.]?\s*#?\s*(\d{1,6})", RegexOptions.Compiled),
        new(@"(\d{1,6})\s*(?:回|話|集)", RegexOptions.Compiled),
        new(@"^\s*(\d{1,3})(?:\s*[-_.、:：)）\]]|\s)", RegexOptions.Compiled),
    };

    public static int? Parse(string? title, string? fileName)
    {
        var byTitle = ParseSingle(title);
        if (byTitle is not null) return byTitle;
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var name = Path.GetFileNameWithoutExtension(fileName);
            if (!string.Equals(name, title, StringComparison.Ordinal))
                return ParseSingle(name);
        }
        return null;
    }

    public static bool HasEpisodeMarker(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var normalized = NormalizeDigits(text);
        return Regex.IsMatch(normalized, @"(?:#|＃)\s*\d+") ||
               Regex.IsMatch(normalized, @"第\s*\d+\s*(?:回|話|集|弾)") ||
               Regex.IsMatch(normalized, @"(?i)(?:^|[^A-Za-z])(?:ep|episode)\.?\s*\d+") ||
               Regex.IsMatch(normalized, @"\d+\s*(?:回|話|集)");
    }

    private static int? ParseSingle(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var normalized = NormalizeDigits(text);
        foreach (var pattern in Patterns)
        {
            var m = pattern.Match(normalized);
            if (!m.Success) continue;
            if (int.TryParse(m.Groups[1].Value, out var value) && value >= 0 && value <= 999999)
                return value;
        }
        return null;
    }

    private static string NormalizeDigits(string input)
    {
        if (input.IndexOfAny(new[] { '０', '１', '２', '３', '４', '５', '６', '７', '８', '９' }) < 0) return input;
        var chars = input.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (chars[i] is >= '０' and <= '９')
                chars[i] = (char)('0' + (chars[i] - '０'));
        }
        return new string(chars);
    }
}

