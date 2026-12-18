using GarminMediaSync.Core.Devices;
using GarminMediaSync.Core.LocalLibrary;
using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Tests;

internal sealed class FakeMediaDevice : IMediaDevice
{
    private readonly Dictionary<string, FakeFile> files = new(StringComparer.OrdinalIgnoreCase);

    public DeviceDescriptor Descriptor { get; init; } = new() { Id = "fake", DisplayName = "Fake Garmin", IsGarmin = true };
    public List<string> DeletedPaths { get; } = new();

    public void AddFile(string path, byte[] content, DateTime? lastWrite = null)
    {
        var normalized = DevicePath.Normalize(path);
        files[normalized] = new FakeFile(normalized, content, lastWrite ?? new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    public byte[]? GetContent(string path) =>
        files.TryGetValue(DevicePath.Normalize(path), out var file) ? file.Content : null;

    public bool HasFile(string path) => files.ContainsKey(DevicePath.Normalize(path));

    public Task<IReadOnlyList<DeviceStorage>> GetStorageAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DeviceStorage>>(new[]
        {
            new DeviceStorage { CapacityBytes = 1000, FreeBytes = 400, Description = "Internal", FileSystemType = "FAT32" },
        });

    public Task<IReadOnlyList<DeviceFileEntry>> EnumerateFilesAsync(string folder, bool recursive, CancellationToken cancellationToken = default)
    {
        var normalizedFolder = DevicePath.Normalize(folder);
        var result = new List<DeviceFileEntry>();
        foreach (var file in files.Values)
        {
            var directory = DevicePath.GetDirectory(file.Path);
            var match = directory.Equals(normalizedFolder, StringComparison.OrdinalIgnoreCase) ||
                        (recursive && directory.StartsWith(normalizedFolder + "\\", StringComparison.OrdinalIgnoreCase)) ||
                        (recursive && normalizedFolder == "\\");
            if (!match) continue;
            result.Add(new DeviceFileEntry
            {
                FullPath = file.Path,
                FileName = DevicePath.GetFileName(file.Path),
                Folder = directory,
                Size = file.Content.Length,
                LastWriteTime = file.LastWrite,
            });
        }
        return Task.FromResult<IReadOnlyList<DeviceFileEntry>>(result);
    }

    public Task<DeviceFileEntry?> GetFileInfoAsync(string devicePath, CancellationToken cancellationToken = default)
    {
        if (!files.TryGetValue(DevicePath.Normalize(devicePath), out var file)) return Task.FromResult<DeviceFileEntry?>(null);
        return Task.FromResult<DeviceFileEntry?>(new DeviceFileEntry
        {
            FullPath = file.Path,
            FileName = DevicePath.GetFileName(file.Path),
            Folder = DevicePath.GetDirectory(file.Path),
            Size = file.Content.Length,
            LastWriteTime = file.LastWrite,
        });
    }

    public Task<bool> FileExistsAsync(string devicePath, CancellationToken cancellationToken = default) =>
        Task.FromResult(files.ContainsKey(DevicePath.Normalize(devicePath)));

    public Task<bool> DirectoryExistsAsync(string devicePath, CancellationToken cancellationToken = default)
    {
        var dir = DevicePath.Normalize(devicePath);
        return Task.FromResult(files.Keys.Any(f =>
            DevicePath.GetDirectory(f).Equals(dir, StringComparison.OrdinalIgnoreCase) ||
            DevicePath.GetDirectory(f).StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)));
    }

    public Task CreateDirectoryAsync(string devicePath, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task DeleteFileAsync(string devicePath, CancellationToken cancellationToken = default)
    {
        var normalized = DevicePath.Normalize(devicePath);
        DeletedPaths.Add(normalized);
        files.Remove(normalized);
        return Task.CompletedTask;
    }

    public async Task DownloadToFileAsync(string devicePath, string localPath, CancellationToken cancellationToken = default)
    {
        var content = GetContent(devicePath) ?? throw new FileNotFoundException(devicePath);
        var directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        await File.WriteAllBytesAsync(localPath, content, cancellationToken);
    }

    public async Task UploadFileAsync(string localPath, string devicePath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var content = await File.ReadAllBytesAsync(localPath, cancellationToken);
        var normalized = DevicePath.Normalize(devicePath);
        if (files.ContainsKey(normalized)) throw new IOException($"File {normalized} already exists");
        files[normalized] = new FakeFile(normalized, content, DateTime.UtcNow);
        progress?.Report(1);
    }

    public Task RenameAsync(string devicePath, string newName, CancellationToken cancellationToken = default)
    {
        var normalized = DevicePath.Normalize(devicePath);
        if (!files.Remove(normalized, out var file)) throw new FileNotFoundException(normalized);
        var renamed = DevicePath.Combine(DevicePath.GetDirectory(normalized), newName);
        files[renamed] = new FakeFile(renamed, file.Content, file.LastWrite);
        return Task.CompletedTask;
    }

    public void Dispose() { }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private sealed record FakeFile(string Path, byte[] Content, DateTime LastWrite);
}

internal sealed class FakeMetadataReader : IMetadataReader
{
    public int Calls { get; private set; }
    public Dictionary<string, AudioMetadata> ByFileName { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, AudioMetadata> ByExtension { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<AudioMetadata> ReadAsync(string filePath, CancellationToken cancellationToken = default)
    {
        Calls++;
        var name = Path.GetFileName(filePath);
        if (ByFileName.TryGetValue(name, out var metadata)) return Task.FromResult(metadata);
        if (ByExtension.TryGetValue(Path.GetExtension(name), out metadata)) return Task.FromResult(metadata);
        return Task.FromResult(new AudioMetadata { Title = Path.GetFileNameWithoutExtension(name) });
    }
}

