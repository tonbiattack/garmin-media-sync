using System.Globalization;
using System.Text;
using GarminMediaSync.Core.Devices;
using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Core.Playlists;

public sealed record PlaylistTrack(string DevicePath, string Title, string? Artist, TimeSpan? Duration);

public sealed class PlaylistEntry
{
    public required string RawPath { get; init; }
    public required string ResolvedDevicePath { get; init; }
    public string? ExtInf { get; init; }
}

public sealed class DevicePlaylist
{
    public required string PlaylistPath { get; init; }
    public required string Text { get; init; }
    public required IReadOnlyList<PlaylistEntry> Entries { get; init; }
}

public sealed class PlaylistDanglingReferences
{
    public required string PlaylistPath { get; init; }
    public required IReadOnlyList<PlaylistEntry> Entries { get; init; }
}

/// <summary>Creates/reads Garmin-compatible M3U8 playlists and cleans dangling references.</summary>
public sealed class PlaylistService
{
    public const string DefaultPlaylistPath = "/GarminMediaSync.m3u8";

    public static string BuildPlaylistText(IEnumerable<PlaylistTrack> tracks, string playlistPath)
    {
        var builder = new StringBuilder();
        builder.AppendLine("#EXTM3U");
        foreach (var track in tracks)
        {
            var seconds = track.Duration is { } d ? (long)Math.Floor(d.TotalSeconds) : -1;
            var artist = string.IsNullOrWhiteSpace(track.Artist) ? null : track.Artist!.Trim();
            var title = string.IsNullOrWhiteSpace(track.Title) ? DevicePath.GetFileName(track.DevicePath) : track.Title.Trim();
            var label = artist is null ? title : $"{artist} - {title}";
            builder.Append("#EXTINF:").Append(seconds.ToString(CultureInfo.InvariantCulture)).Append(',').AppendLine(SanitizeLine(label));
            builder.AppendLine(DevicePath.MakeRelativePath(playlistPath, track.DevicePath));
        }
        return builder.ToString();
    }

    public static IReadOnlyList<PlaylistEntry> Parse(string? text, string playlistPath)
    {
        var entries = new List<PlaylistEntry>();
        if (string.IsNullOrWhiteSpace(text)) return entries;
        string? pendingExtInf = null;
        foreach (var rawLine in (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = rawLine.Trim().TrimStart('\uFEFF');
            if (line.Length == 0) continue;
            if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
            {
                pendingExtInf = line;
                continue;
            }
            if (line.StartsWith('#')) continue;
            entries.Add(new PlaylistEntry
            {
                RawPath = line,
                ResolvedDevicePath = DevicePath.ResolvePath(playlistPath, line),
                ExtInf = pendingExtInf,
            });
            pendingExtInf = null;
        }
        return entries;
    }

    public static IReadOnlyList<PlaylistDanglingReferences> FindDangling(
        IReadOnlyList<DevicePlaylist> playlists, IEnumerable<string> existingDevicePaths)
    {
        var existing = new HashSet<string>(existingDevicePaths.Select(DevicePath.Normalize), StringComparer.OrdinalIgnoreCase);
        var result = new List<PlaylistDanglingReferences>();
        foreach (var playlist in playlists)
        {
            var dangling = playlist.Entries
                .Where(e => !existing.Contains(DevicePath.Normalize(e.ResolvedDevicePath)))
                .ToList();
            if (dangling.Count > 0)
            {
                result.Add(new PlaylistDanglingReferences { PlaylistPath = playlist.PlaylistPath, Entries = dangling });
            }
        }
        return result;
    }

    public static string RemoveEntries(string? text, string playlistPath, IEnumerable<string> devicePathsToRemove)
    {
        var remove = new HashSet<string>(devicePathsToRemove.Select(DevicePath.Normalize), StringComparer.OrdinalIgnoreCase);
        var output = new List<string>();
        var lines = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        string? pendingExtInf = null;
        var lastWasExtInf = false;
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                pendingExtInf = null;
                lastWasExtInf = false;
                continue;
            }
            if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
            {
                pendingExtInf = rawLine.TrimEnd();
                lastWasExtInf = true;
                continue;
            }
            if (line.StartsWith('#'))
            {
                output.Add(rawLine.TrimEnd());
                lastWasExtInf = false;
                pendingExtInf = null;
                continue;
            }
            var resolved = DevicePath.ResolvePath(playlistPath, line);
            if (remove.Contains(DevicePath.Normalize(resolved)))
            {
                pendingExtInf = null;
                lastWasExtInf = false;
                continue;
            }
            if (lastWasExtInf && pendingExtInf is not null)
            {
                output.Add(pendingExtInf);
            }
            output.Add(rawLine.TrimEnd());
            pendingExtInf = null;
            lastWasExtInf = false;
        }
        return string.Join("\r\n", output) + "\r\n";
    }

    public async Task<IReadOnlyList<DevicePlaylist>> ReadPlaylistsAsync(
        IMediaDevice device, string tempDirectory, CancellationToken cancellationToken = default)
    {
        var candidates = new List<DeviceFileEntry>();
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            candidates.AddRange((await device.EnumerateFilesAsync("/", false, cancellationToken).ConfigureAwait(false))
                .Where(f => MediaFileTypes.IsPlaylistFile(f.FileName)));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
        }
        foreach (var folder in DevicePath.MediaFolders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!await device.DirectoryExistsAsync(folder, cancellationToken).ConfigureAwait(false)) continue;
                candidates.AddRange((await device.EnumerateFilesAsync(folder, true, cancellationToken).ConfigureAwait(false))
                    .Where(f => MediaFileTypes.IsPlaylistFile(f.FileName)));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
            }
        }

        var playlists = new List<DevicePlaylist>();
        Directory.CreateDirectory(tempDirectory);
        foreach (var entry in candidates.GroupBy(c => DevicePath.Normalize(c.FullPath), StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tempPath = Path.Combine(tempDirectory, "playlist-" + Guid.NewGuid().ToString("N") + Path.GetExtension(entry.FileName));
            try
            {
                await device.DownloadToFileAsync(entry.FullPath, tempPath, cancellationToken).ConfigureAwait(false);
                var text = await File.ReadAllTextAsync(tempPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
                playlists.Add(new DevicePlaylist
                {
                    PlaylistPath = DevicePath.Normalize(entry.FullPath),
                    Text = text,
                    Entries = Parse(text, entry.FullPath),
                });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        return playlists;
    }

    public async Task WritePlaylistAsync(
        IMediaDevice device, string playlistPath, IReadOnlyList<PlaylistTrack> tracks, string tempDirectory, CancellationToken cancellationToken = default)
    {
        var normalized = DevicePath.Normalize(playlistPath);
        var text = BuildPlaylistText(tracks, normalized);
        await WriteTextAsync(device, normalized, text, tempDirectory, cancellationToken).ConfigureAwait(false);
    }

    public async Task WriteTextAsync(
        IMediaDevice device, string playlistPath, string text, string tempDirectory, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(tempDirectory);
        var tempPath = Path.Combine(tempDirectory, "playlist-" + Guid.NewGuid().ToString("N") + ".m3u8");
        try
        {
            await File.WriteAllTextAsync(tempPath, text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            var normalized = DevicePath.Normalize(playlistPath);
            await device.CreateDirectoryAsync(DevicePath.GetDirectory(normalized), cancellationToken).ConfigureAwait(false);
            await device.UploadFileAsync(tempPath, normalized, null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string SanitizeLine(string value) =>
        value.Replace("\r", " ").Replace("\n", " ").Trim();
}
