using System.Text.Json;
using System.Text.Json.Serialization;
using GarminMediaSync.Core.Models;
using GarminMediaSync.Core.Sorting;

namespace GarminMediaSync.Core.Settings;

/// <summary>User settings persisted as JSON in %LOCALAPPDATA%\GarminMediaSync\settings.json.</summary>
public sealed class AppSettings
{
    public const long DefaultReserveBytes = 64L * 1024 * 1024;

    public List<string> LibraryFolders { get; set; } = new();
    public MediaSortField LocalSortField { get; set; } = MediaSortField.Title;
    public SortDirection LocalSortDirection { get; set; } = SortDirection.Ascending;
    public MediaSortField DeviceSortField { get; set; } = MediaSortField.Title;
    public SortDirection DeviceSortDirection { get; set; } = SortDirection.Ascending;
    public long ReserveBytes { get; set; } = DefaultReserveBytes;
    public string MusicFolder { get; set; } = "/Music";
    public string PodcastFolder { get; set; } = "/Podcasts";
    public string AudiobookFolder { get; set; } = "/Audiobooks";
    public string OtherFolder { get; set; } = "/Music";
    public string PlaylistFileName { get; set; } = "GarminMediaSync.m3u8";

    public string GetDestinationFolder(MediaKind kind) => kind switch
    {
        MediaKind.Podcast => PodcastFolder,
        MediaKind.Audiobook => AudiobookFolder,
        MediaKind.Music => MusicFolder,
        _ => OtherFolder,
    };

    public void SetDestinationFolder(MediaKind kind, string folder)
    {
        switch (kind)
        {
            case MediaKind.Podcast: PodcastFolder = folder; break;
            case MediaKind.Audiobook: AudiobookFolder = folder; break;
            case MediaKind.Music: MusicFolder = folder; break;
            default: OtherFolder = folder; break;
        }
    }

    public void Normalize()
    {
        LibraryFolders = (LibraryFolders ?? new List<string>())
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => f.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (ReserveBytes < 0) ReserveBytes = DefaultReserveBytes;
        MusicFolder = NormalizeFolder(MusicFolder, "/Music");
        PodcastFolder = NormalizeFolder(PodcastFolder, "/Podcasts");
        AudiobookFolder = NormalizeFolder(AudiobookFolder, "/Audiobooks");
        OtherFolder = NormalizeFolder(OtherFolder, "/Music");
        if (string.IsNullOrWhiteSpace(PlaylistFileName)) PlaylistFileName = "GarminMediaSync.m3u8";
        PlaylistFileName = Path.GetFileName(PlaylistFileName.Trim());
        if (!PlaylistFileName.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
        {
            PlaylistFileName += ".m3u8";
        }
    }

    public static string NormalizeFolder(string? folder, string fallback)
    {
        if (string.IsNullOrWhiteSpace(folder)) return fallback;
        var value = folder.Trim().Replace('\\', '/');
        if (!value.StartsWith('/')) value = "/" + value;
        while (value.Length > 1 && value.EndsWith('/')) value = value[..^1];
        return value;
    }
}

/// <summary>Loads and saves <see cref="AppSettings"/>.</summary>
public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public AppSettingsStore(string filePath)
    {
        FilePath = filePath;
    }

    public string FilePath { get; }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GarminMediaSync", "settings.json");

    public AppSettings Load()
    {
        AppSettings settings;
        try
        {
            if (!File.Exists(FilePath))
            {
                return new AppSettings();
            }
            var json = File.ReadAllText(FilePath);
            settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            settings = new AppSettings();
        }
        settings.Normalize();
        return settings;
    }

    public void Save(AppSettings settings)
    {
        settings.Normalize();
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, FilePath, true);
    }
}
