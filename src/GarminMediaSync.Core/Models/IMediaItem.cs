namespace GarminMediaSync.Core.Models;

/// <summary>Common view of a local or device-side audio file for sorting, selection and transfer.</summary>
public interface IMediaItem
{
    string Id { get; }
    string FileName { get; }
    string Title { get; }
    string? Artist { get; }
    string? Album { get; }
    string GroupKey { get; }
    int? EpisodeNumber { get; }
    DateTime? PublishDate { get; }
    TimeSpan? Duration { get; }
    long Size { get; }
    MediaKind Kind { get; }
}
