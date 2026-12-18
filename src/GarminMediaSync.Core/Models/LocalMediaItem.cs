using GarminMediaSync.Core.Classification;
using GarminMediaSync.Core.Sorting;

namespace GarminMediaSync.Core.Models;

/// <summary>Audio file stored on the local PC.</summary>
public sealed class LocalMediaItem : IMediaItem
{
    public LocalMediaItem(
        string fullPath,
        string fileName,
        string title,
        string? artist,
        string? album,
        string groupKey,
        int? episodeNumber,
        DateTime? publishDate,
        TimeSpan? duration,
        long size,
        MediaKind kind,
        DateTime lastWriteUtc,
        bool metadataLoaded,
        string? genre = null,
        string? albumArtist = null,
        int? trackNumber = null)
    {
        FullPath = fullPath;
        Id = fullPath;
        FileName = fileName;
        Title = title;
        Artist = artist;
        Album = album;
        GroupKey = groupKey;
        EpisodeNumber = episodeNumber;
        PublishDate = publishDate;
        Duration = duration;
        Size = size;
        Kind = kind;
        LastWriteUtc = lastWriteUtc;
        MetadataLoaded = metadataLoaded;
        Genre = genre;
        AlbumArtist = albumArtist;
        TrackNumber = trackNumber;
    }

    public string Id { get; }
    public string FullPath { get; }
    public string FileName { get; }
    public string Title { get; }
    public string? Artist { get; }
    public string? Album { get; }
    public string GroupKey { get; }
    public int? EpisodeNumber { get; }
    public DateTime? PublishDate { get; }
    public TimeSpan? Duration { get; }
    public long Size { get; }
    public MediaKind Kind { get; }
    public DateTime LastWriteUtc { get; }
    public bool MetadataLoaded { get; }
    public string? Genre { get; }
    public string? AlbumArtist { get; }
    public int? TrackNumber { get; }
    public string? DuplicateGroupKey { get; set; }

    public string? DuplicateKey => DuplicateGroupKey;

    public string DuplicateIdentity =>
        $"{Size}|{Title.Trim().ToUpperInvariant()}|{(Artist ?? string.Empty).Trim().ToUpperInvariant()}|{(Album ?? string.Empty).Trim().ToUpperInvariant()}|{Duration?.Ticks ?? -1}";

    public static LocalMediaItem Create(string fullPath, string fileName, long size, DateTime lastWriteUtc, AudioMetadata metadata, bool metadataLoaded)
    {
        var title = MediaGrouping.Clean(metadata.Title) ?? MediaGrouping.FallbackTitle(fileName);
        var artist = MediaGrouping.Clean(metadata.Artist);
        var album = MediaGrouping.Clean(metadata.Album);
        var folder = Path.GetDirectoryName(fullPath);
        var kind = MediaKindClassifier.Classify(folder, metadata.Genre, fileName);
        var groupKey = MediaGrouping.GetGroupKey(kind, artist, metadata.AlbumArtist, album);
        var episode = metadata.EpisodeNumber ?? EpisodeNumberParser.Parse(title, fileName);
        DateTime? date = metadata.Year is > 0 and <= 9999
            ? new DateTime(metadata.Year.Value, 1, 1, 0, 0, 0, DateTimeKind.Unspecified)
            : null;
        return new LocalMediaItem(fullPath, fileName, title, artist, album, groupKey, episode, date, metadata.Duration, size, kind, lastWriteUtc, metadataLoaded, metadata.Genre, metadata.AlbumArtist, metadata.TrackNumber);
    }
}

