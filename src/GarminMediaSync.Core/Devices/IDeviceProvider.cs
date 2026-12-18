using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Core.Devices;

/// <summary>Abstraction over a connected portable media device (USB MTP).</summary>
public interface IMediaDevice : IAsyncDisposable, IDisposable
{
    DeviceDescriptor Descriptor { get; }

    Task<IReadOnlyList<DeviceStorage>> GetStorageAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DeviceFileEntry>> EnumerateFilesAsync(string folder, bool recursive, CancellationToken cancellationToken = default);
    Task<DeviceFileEntry?> GetFileInfoAsync(string devicePath, CancellationToken cancellationToken = default);
    Task<bool> FileExistsAsync(string devicePath, CancellationToken cancellationToken = default);
    Task<bool> DirectoryExistsAsync(string devicePath, CancellationToken cancellationToken = default);
    Task CreateDirectoryAsync(string devicePath, CancellationToken cancellationToken = default);
    Task DeleteFileAsync(string devicePath, CancellationToken cancellationToken = default);
    Task DownloadToFileAsync(string devicePath, string localPath, CancellationToken cancellationToken = default);
    Task UploadFileAsync(string localPath, string devicePath, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
    Task RenameAsync(string devicePath, string newName, CancellationToken cancellationToken = default);
}

/// <summary>Finds connected media devices. WPD implementation lives in the Wpd project.</summary>
public interface IDeviceProvider
{
    Task<IReadOnlyList<IMediaDevice>> DiscoverDevicesAsync(CancellationToken cancellationToken = default);
}

