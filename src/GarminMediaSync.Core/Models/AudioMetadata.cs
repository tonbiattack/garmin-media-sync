namespace GarminMediaSync.Core.Models;

/// <summary>Tag metadata read from an audio file. All fields are optional.</summary>
public sealed class AudioMetadata
{
    public string? Title { get; set; }
    public string? Artist { get; set; }
    public string? Album { get; set; }
    public string? AlbumArtist { get; set; }
    public string? Genre { get; set; }
    public int? TrackNumber { get; set; }
    public int? Year { get; set; }
    public TimeSpan? Duration { get; set; }
    public int? EpisodeNumber { get; set; }

    public static AudioMetadata Empty => new();

    public bool HasTags =>
        !string.IsNullOrWhiteSpace(Title) ||
        !string.IsNullOrWhiteSpace(Artist) ||
        !string.IsNullOrWhiteSpace(Album) ||
        !string.IsNullOrWhiteSpace(Genre) ||
        Duration is not null ||
        Year is not null;
}
