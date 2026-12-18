using GarminMediaSync.Core.Sorting;

namespace GarminMediaSync.Core.Models;

/// <summary>Computes display grouping (program / artist) and fallback display fields.</summary>
public static class MediaGrouping
{
    public static string GetGroupKey(MediaKind kind, string? artist, string? albumArtist, string? album)
    {
        string? candidate = kind switch
        {
            MediaKind.Podcast or MediaKind.Audiobook => FirstNonEmpty(album, albumArtist, artist),
            _ => FirstNonEmpty(albumArtist, artist, album),
        };
        return string.IsNullOrWhiteSpace(candidate) ? "不明" : candidate.Trim();
    }

    public static string FallbackTitle(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return string.Empty;
        var name = Path.GetFileNameWithoutExtension(fileName);
        return string.IsNullOrWhiteSpace(name) ? fileName.Trim() : name.Trim();
    }

    public static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v)) return v;
        }
        return null;
    }
}
