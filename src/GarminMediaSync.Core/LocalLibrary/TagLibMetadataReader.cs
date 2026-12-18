using GarminMediaSync.Core.Models;
using GarminMediaSync.Core.Sorting;

namespace GarminMediaSync.Core.LocalLibrary;

/// <summary>Reads tags using TagLibSharp. Runs on a background thread.</summary>
public sealed class TagLibMetadataReader : IMetadataReader
{
    public Task<AudioMetadata> ReadAsync(string filePath, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Read(filePath), cancellationToken);
    }

    private static AudioMetadata Read(string filePath)
    {
        cancellationTokenCheck();
        using var file = TagLib.File.Create(filePath);
        var tag = file.Tag;
        var metadata = new AudioMetadata
        {
            Title = Clean(tag.Title),
            Artist = Clean(tag.FirstPerformer),
            Album = Clean(tag.Album),
            AlbumArtist = Clean(tag.FirstAlbumArtist),
            Genre = Clean(tag.FirstGenre),
            TrackNumber = tag.Track > 0 ? (int)tag.Track : null,
            Year = tag.Year > 0 && tag.Year <= 9999 ? (int)tag.Year : null,
            Duration = file.Properties?.Duration,
        };
        metadata.EpisodeNumber = EpisodeNumberParser.Parse(metadata.Title, Path.GetFileName(filePath));
        return metadata;
    }

    private static void cancellationTokenCheck()
    {
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
