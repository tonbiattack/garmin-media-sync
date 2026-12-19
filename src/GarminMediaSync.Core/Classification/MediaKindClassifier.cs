using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Core.Classification;

/// <summary>
/// Classifies audio files into music / podcast / audiobook using the same
/// genre-only rules as Garmin Express. Garmin devices decide where a file
/// appears based on the tag genre, so folder names and episode markers are
/// deliberately ignored here.
/// </summary>
public static class MediaKindClassifier
{
    private static readonly HashSet<string> PodcastGenres = new(StringComparer.OrdinalIgnoreCase)
    {
        "وسائط بودكاست", "подкаст", "podcast", "netisaade", "פודקאסט", "ポッドキャスト",
        "팟캐스트", "tinklalaidė", "aplāde", "podkast", "podkasty", "podcasty",
        "poddaja", "พ็อดแคสต์", "播客",
    };

    private static readonly HashSet<string> AudiobookGenres = new(StringComparer.OrdinalIgnoreCase)
    {
        "كتاب مسموع", "аудиокнига", "audiokniha", "lydbog", "Hörbuch", "hörbuch",
        "βιβλίο ήχου", "audiolibro", "audioraamat", "äänikirja", "livre audio",
        "ספר קולי", "audioknjiga", "hangoskönyv", "audiobook", "オーディオブック",
        "오디오북", "garsaknygė", "audiogrāmata", "buku audio", "luisterboek",
        "audiobooki", "audiolivro", "livro áudio", "carte audio", "zvočna knjiga",
        "audio knjiga", "ljudbok", "หนังสือเสียง", "sesli kitap", "аудіокнижка",
        "有声读物", "有聲書", "spoken word", "audio book", "spokenword",
        "books & spoken", "speech",
    };

    public static MediaKind Classify(string? folderPath, string? genre, string? fileName)
    {
        var normalizedGenre = genre?.Trim();
        if (!string.IsNullOrEmpty(normalizedGenre))
        {
            if (PodcastGenres.Contains(normalizedGenre)) return MediaKind.Podcast;
            if (AudiobookGenres.Contains(normalizedGenre)) return MediaKind.Audiobook;
        }

        return MediaKind.Music;
    }
}
