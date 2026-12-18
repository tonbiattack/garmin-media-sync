using System.Text.Json;
using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Core.Devices;

public sealed class DeviceCacheEntry
{
    public string DeviceId { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public long Size { get; set; }
    public DateTime? LastWriteTime { get; set; }
    public bool MetadataLoaded { get; set; }
    public AudioMetadata Metadata { get; set; } = new();
}

public sealed class DeviceCacheDocument
{
    public int Version { get; set; } = 1;
    public List<DeviceCacheEntry> Entries { get; set; } = new();
}

/// <summary>JSON cache of device file metadata so re-scans avoid re-downloading files.</summary>
public sealed class DeviceCacheStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public DeviceCacheStore(string filePath)
    {
        FilePath = filePath;
    }

    public string FilePath { get; }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GarminMediaSync", "device-cache.json");

    public DeviceCacheDocument Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new DeviceCacheDocument();
            var doc = JsonSerializer.Deserialize<DeviceCacheDocument>(File.ReadAllText(FilePath), JsonOptions);
            if (doc is null) return new DeviceCacheDocument();
            doc.Entries = (doc.Entries ?? new List<DeviceCacheEntry>())
                .Where(e => e is not null && !string.IsNullOrWhiteSpace(e.Path))
                .ToList();
            foreach (var entry in doc.Entries) entry.Metadata ??= new AudioMetadata();
            return doc;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new DeviceCacheDocument();
        }
    }

    public void Save(DeviceCacheDocument document)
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
        }
    }
}
