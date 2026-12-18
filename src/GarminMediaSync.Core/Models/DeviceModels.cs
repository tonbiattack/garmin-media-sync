namespace GarminMediaSync.Core.Models;

/// <summary>Identity and connection facts about a device reported by a provider.</summary>
public sealed class DeviceDescriptor
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string? Model { get; init; }
    public string? Manufacturer { get; init; }
    public string? SerialNumber { get; init; }
    public bool IsGarmin { get; init; }

    public string ConnectionLabel => IsGarmin ? "Garmin端末" : "ポータブルデバイス";
}

/// <summary>Storage capacity of a device as reported by the device (bytes).</summary>
public sealed class DeviceStorage
{
    public long CapacityBytes { get; init; }
    public long FreeBytes { get; init; }
    public string? Description { get; init; }
    public string? FileSystemType { get; init; }

    public long UsedBytes => Math.Max(0, CapacityBytes - FreeBytes);
    public bool IsKnown => CapacityBytes > 0;
}

/// <summary>Raw file entry enumerated from a device.</summary>
public sealed class DeviceFileEntry
{
    public required string FullPath { get; init; }
    public required string FileName { get; init; }
    public required string Folder { get; init; }
    public long Size { get; init; }
    public DateTime? LastWriteTime { get; init; }
}

/// <summary>Outcome of a single upload attempt.</summary>
public sealed class DeviceUploadResult
{
    public bool Success { get; init; }
    public string? DestinationPath { get; init; }
    public string? ErrorMessage { get; init; }

    public static DeviceUploadResult Ok(string destinationPath) => new() { Success = true, DestinationPath = destinationPath };
    public static DeviceUploadResult Fail(string error) => new() { Success = false, ErrorMessage = error };
}
