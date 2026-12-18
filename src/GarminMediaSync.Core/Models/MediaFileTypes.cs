namespace GarminMediaSync.Core.Models;

/// <summary>Audio and playlist file types the application handles.</summary>
public static class MediaFileTypes
{
    public static readonly IReadOnlySet<string> AudioExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".aac", ".wav", ".flac", ".ogg", ".wma", ".m4b", ".opus",
    };

    public static readonly IReadOnlySet<string> PlaylistExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".m3u", ".m3u8",
    };

    public static bool IsAudioFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        return AudioExtensions.Contains(Path.GetExtension(path));
    }

    public static bool IsPlaylistFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        return PlaylistExtensions.Contains(Path.GetExtension(path));
    }
}
