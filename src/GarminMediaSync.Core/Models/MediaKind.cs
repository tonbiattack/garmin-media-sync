namespace GarminMediaSync.Core.Models;

/// <summary>Kind of audio content handled by the application.</summary>
public enum MediaKind
{
    Unknown = 0,
    Music = 1,
    Podcast = 2,
    Audiobook = 3,
    Other = 4,
}

public static class MediaKindExtensions
{
    public static string ToDisplayString(this MediaKind kind) => kind switch
    {
        MediaKind.Music => "音楽",
        MediaKind.Podcast => "ポッドキャスト",
        MediaKind.Audiobook => "オーディオブック",
        MediaKind.Other => "その他",
        _ => "不明",
    };
}
