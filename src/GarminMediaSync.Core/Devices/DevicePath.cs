using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Core.Devices;

/// <summary>Helpers for device (WPD/MTP) paths. Internally backslash-rooted, e.g. \Music\a.mp3.</summary>
public static class DevicePath
{
    public static readonly string[] MediaFolders = { "/Music", "/Podcasts", "/Audiobooks", "/Audio" };

    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "\\";
        var value = path.Trim().Replace('/', '\\');
        if (!value.StartsWith('\\')) value = "\\" + value;
        while (value.Length > 1 && value.EndsWith('\\')) value = value[..^1];
        return value;
    }

    public static string Combine(string folder, string name)
    {
        var normalizedFolder = Normalize(folder);
        var leaf = name.TrimStart('\\', '/');
        return normalizedFolder == "\\" ? "\\" + leaf : normalizedFolder + "\\" + leaf;
    }

    public static string GetDirectory(string path)
    {
        var normalized = Normalize(path);
        var index = normalized.LastIndexOf('\\');
        if (index <= 0) return "\\";
        return normalized[..index];
    }

    public static string GetFileName(string path)
    {
        var normalized = Normalize(path);
        var index = normalized.LastIndexOf('\\');
        return index >= 0 ? normalized[(index + 1)..] : normalized;
    }

    public static string ToDisplayPath(string? path) => "/" + Normalize(path).TrimStart('\\');

    public static IReadOnlyList<string> GetSegments(string path) =>
        Normalize(path).TrimStart('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);

    public static bool IsUnderMediaFolder(string path)
    {
        var normalized = Normalize(path);
        var segments = GetSegments(normalized);
        if (segments.Count < 2) return false; // a file directly under root is not allowed
        var first = segments[0];
        if (!MediaFolders.Any(f => f.TrimStart('/').Equals(first, StringComparison.OrdinalIgnoreCase))) return false;
        return segments.All(s => !s.StartsWith('.'));
    }

    public static bool CanDeleteFile(string path) =>
        IsUnderMediaFolder(path) && MediaFileTypes.IsAudioFile(path) && !GetSegments(path).Any(s => s.StartsWith('.'));

    public static string MakeRelativePath(string playlistPath, string targetPath)
    {
        var from = GetDirectory(playlistPath);
        var fromSegments = GetSegments(from);
        var target = GetSegments(targetPath);
        var common = 0;
        while (common < fromSegments.Count && common < target.Count &&
               fromSegments[common].Equals(target[common], StringComparison.OrdinalIgnoreCase))
        {
            common++;
        }
        var parts = new List<string>();
        for (var i = common; i < fromSegments.Count; i++) parts.Add("..");
        parts.AddRange(target.Skip(common));
        return string.Join("/", parts);
    }

    public static string ResolvePath(string playlistPath, string rawEntryPath)
    {
        var raw = rawEntryPath.Trim();
        if (TryStripDrivePrefix(raw, out var stripped))
        {
            raw = stripped.Trim();
            if (raw.Length == 0) return "\\";
            if (!raw.StartsWith('\\') && !raw.StartsWith('/')) raw = "\\" + raw;
        }
        if (raw.StartsWith('\\') || raw.StartsWith('/'))
        {
            return Normalize(raw);
        }

        // Garmin Express writes entries such as "Music/Artist/Album/file.mp3"
        // without a leading slash, relative to the storage root rather than to
        // the playlist's own folder. Treat a known media folder name as root
        // absolute so "/Music/list.m3u8" + "Music/a.mp3" is not doubled.
        var firstSegment = raw.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (firstSegment is not null &&
            MediaFolders.Any(f => f.TrimStart('/').Equals(firstSegment, StringComparison.OrdinalIgnoreCase)))
        {
            return Normalize(raw);
        }

        var parts = new List<string>(GetSegments(GetDirectory(playlistPath)));
        foreach (var segment in raw.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".") continue;
            if (segment == "..")
            {
                if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(segment);
        }
        return "\\" + string.Join("\\", parts);
    }

    private static bool TryStripDrivePrefix(string raw, out string stripped)
    {
        var colon = raw.IndexOf(':');
        if (colon > 0 && colon <= 3 && raw[..colon].All(char.IsDigit))
        {
            stripped = raw[(colon + 1)..];
            return true;
        }
        stripped = raw;
        return false;
    }
}
