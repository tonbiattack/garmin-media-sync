using GarminMediaSync.Core.Classification;
using GarminMediaSync.Core.Sorting;
using DevicePaths = GarminMediaSync.Core.Devices.DevicePath;

namespace GarminMediaSync.Core.Models;

/// <summary>Audio file enumerated from a connected device.</summary>
public sealed class DeviceMediaItem : IMediaItem
{
    public DeviceMediaItem(
        string devicePath,
        string fileName,
        string folder,
        string title,
        string? artist,
        string? album,
        string groupKey,
        int? episodeNumber,
        DateTime? publishDate,
        TimeSpan? duration,
        long size,
        MediaKind kind,
        DateTime? lastWriteTime,
        bool metadataLoaded,
        string? genre = null,
        string? albumArtist = null,
        int? trackNumber = null)
    {
        DevicePath = devicePath;
        Id = devicePath;
        FileName = fileName;
        Folder = folder;
        Title = title;
        Artist = artist;
        Album = album;
        GroupKey = groupKey;
        EpisodeNumber = episodeNumber;
        PublishDate = publishDate;
        Duration = duration;
        Size = size;
        Kind = kind;
        LastWriteTime = lastWriteTime;
        MetadataLoaded = metadataLoaded;
        Genre = genre;
        AlbumArtist = albumArtist;
        TrackNumber = trackNumber;
    }

    public string Id { get; }
    public string DevicePath { get; }
    public string FileName { get; }
    public string Folder { get; }
    public string Title { get; }
    public string? Artist { get; }
    public string? Album { get; }
    public string GroupKey { get; }
    public int? EpisodeNumber { get; }
    public DateTime? PublishDate { get; }
    public TimeSpan? Duration { get; }
    public long Size { get; }
    public MediaKind Kind { get; }
    public DateTime? LastWriteTime { get; }
    public bool MetadataLoaded { get; }
    public string? Genre { get; }
    public string? AlbumArtist { get; }
    public int? TrackNumber { get; }

    /// <summary>Builds the device-side item for a file we just uploaded from the local library.</summary>
    public static DeviceMediaItem FromLocal(LocalMediaItem local, string devicePath, DateTime? lastWriteTime = null)
    {
        var normalized = DevicePaths.Normalize(devicePath);
        return new DeviceMediaItem(
            normalized,
            DevicePaths.GetFileName(normalized),
            DevicePaths.GetDirectory(normalized),
            local.Title,
            local.Artist,
            local.Album,
            local.GroupKey,
            local.EpisodeNumber,
            local.PublishDate,
            local.Duration,
            local.Size,
            local.Kind,
            lastWriteTime,
            local.MetadataLoaded,
            local.Genre,
            local.AlbumArtist,
            local.TrackNumber);
    }

    public static DeviceMediaItem Create(
        string devicePath, string fileName, string folder, long size, DateTime? lastWriteTime, AudioMetadata metadata, bool metadataLoaded)
    {
        var title = MediaGrouping.Clean(metadata.Title) ?? MediaGrouping.FallbackTitle(fileName);
        var artist = MediaGrouping.Clean(metadata.Artist);
        var album = MediaGrouping.Clean(metadata.Album);
        var kind = MediaKindClassifier.Classify(folder, metadata.Genre, fileName);
        var groupKey = MediaGrouping.GetGroupKey(kind, artist, metadata.AlbumArtist, album);
        var episode = metadata.EpisodeNumber ?? EpisodeNumberParser.Parse(title, fileName);
        DateTime? date = metadata.Year is > 0 and <= 9999
            ? new DateTime(metadata.Year.Value, 1, 1, 0, 0, 0, DateTimeKind.Unspecified)
            : null;
        return new DeviceMediaItem(devicePath, fileName, folder, title, artist, album, groupKey, episode, date, metadata.Duration, size, kind, lastWriteTime, metadataLoaded, metadata.Genre, metadata.AlbumArtist, metadata.TrackNumber);
    }
}

