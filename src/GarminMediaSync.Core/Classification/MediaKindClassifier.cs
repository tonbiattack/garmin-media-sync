using GarminMediaSync.Core.Models;
using GarminMediaSync.Core.Sorting;

namespace GarminMediaSync.Core.Classification;

/// <summary>
/// Classifies audio files into music / podcast / audiobook.
/// Folder, extension and genre evidence is used first, then episode markers in the file name.
/// </summary>
public static class MediaKindClassifier
{
    public static MediaKind Classify(string? folderPath, string? genre, string? fileName)
    {
        if (string.Equals(Path.GetExtension(fileName ?? string.Empty), ".m4b", StringComparison.OrdinalIgnoreCase))
            return MediaKind.Audiobook;

        var folder = folderPath ?? string.Empty;
        if (ContainsAny(folder, "podcast", "ポッドキャスト", "ポドキャスト")) return MediaKind.Podcast;
        if (ContainsAny(folder, "audiobook", "audiobooks", "オーディオブック", "audio books", "audible")) return MediaKind.Audiobook;
        if (ContainsAny(folder, "music", "音楽")) return MediaKind.Music;

        if (genre is not null)
        {
            if (ContainsAny(genre, "podcast", "ポッドキャスト")) return MediaKind.Podcast;
            if (ContainsAny(genre, "audiobook", "オーディオブック")) return MediaKind.Audiobook;
            if (ContainsAny(genre, "speech", "talk", "トーク")) return MediaKind.Podcast;
        }

        if (EpisodeNumberParser.HasEpisodeMarker(fileName)) return MediaKind.Podcast;
        return MediaKind.Music;
    }

    private static bool ContainsAny(string value, params string[] needles)
    {
        foreach (var needle in needles)
        {
            if (value.Contains(needle, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
