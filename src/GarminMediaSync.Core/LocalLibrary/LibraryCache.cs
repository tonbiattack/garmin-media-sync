using System.Text.Json;
using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Core.LocalLibrary;

/// <summary>Cached metadata for one local audio file.</summary>
public sealed class LibraryCacheEntry
{
    public string FilePath { get; set; } = string.Empty;
    public long Size { get; set; }
    public DateTime LastWriteUtc { get; set; }
    public bool MetadataLoaded { get; set; }
    public AudioMetadata Metadata { get; set; } = new();
}

public sealed class LibraryCacheDocument
{
    public int Version { get; set; } = 1;
    public List<LibraryCacheEntry> Entries { get; set; } = new();
}

/// <summary>Persists the local library metadata cache as JSON. Corrupt files load as empty.</summary>
public sealed class LibraryCacheStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public LibraryCacheStore(string filePath)
    {
        FilePath = filePath;
    }

    public string FilePath { get; }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GarminMediaSync", "library-cache.json");

    public LibraryCacheDocument Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new LibraryCacheDocument();
            var json = File.ReadAllText(FilePath);
            var doc = JsonSerializer.Deserialize<LibraryCacheDocument>(json, JsonOptions);
            if (doc is null) return new LibraryCacheDocument();
            doc.Entries = (doc.Entries ?? new List<LibraryCacheEntry>())
                .Where(e => e is not null && !string.IsNullOrWhiteSpace(e.FilePath))
                .ToList();
            foreach (var entry in doc.Entries)
            {
                entry.Metadata ??= new AudioMetadata();
            }
            return doc;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new LibraryCacheDocument();
        }
    }

    public void Save(LibraryCacheDocument document)
    {
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(document, JsonOptions));
            File.Move(temp, FilePath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Cache is an optimization; failing to save must not break the app.
        }
    }
}
