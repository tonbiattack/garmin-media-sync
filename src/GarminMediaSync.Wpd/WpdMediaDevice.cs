using System.Runtime.InteropServices;
using GarminMediaSync.Core.Devices;
using GarminMediaSync.Core.Logging;
using GarminMediaSync.Core.Models;
using MediaDevices;

namespace GarminMediaSync.Wpd;

/// <summary>Adapts MediaDevices' <see cref="MediaDevice"/> to <see cref="IMediaDevice"/>.</summary>
public sealed class WpdMediaDevice : IMediaDevice
{
    private readonly MediaDevice device;
    private readonly AppLog? log;
    private readonly SemaphoreSlim gate = new(1, 1);
    private string? deviceRoot;
    private bool deviceRootResolved;
    private bool disposed;
    private volatile bool reconnectRequired;

    public WpdMediaDevice(MediaDevice device, AppLog? log = null)
    {
        this.device = device;
        this.log = log;
        device.DeviceReset += OnDeviceReset;
        device.DeviceRemoved += OnDeviceRemoved;
        var friendlyName = SafeText(() => device.FriendlyName);
        var manufacturer = SafeText(() => device.Manufacturer);
        var model = SafeText(() => device.Model);
        var serial = SafeText(() => device.SerialNumber);
        var deviceId = SafeText(() => device.DeviceId) ?? Guid.NewGuid().ToString();
        var isGarmin = ContainsGarmin(friendlyName) || ContainsGarmin(manufacturer) || ContainsGarmin(model);
        Descriptor = new DeviceDescriptor
        {
            Id = deviceId,
            DisplayName = friendlyName ?? model ?? "ポータブルデバイス",
            Model = model,
            Manufacturer = manufacturer,
            SerialNumber = serial,
            IsGarmin = isGarmin,
        };
    }

    public DeviceDescriptor Descriptor { get; }

    internal MediaDevice Device => device;

    public static bool ContainsGarmin(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text.Contains("garmin", StringComparison.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<DeviceStorage>> GetStorageAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                return WithRetry(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var result = new List<DeviceStorage>();
                    var ids = device.FunctionalObjects(FunctionalCategory.Storage);
                    if (ids is null) return result;
                    foreach (var id in ids)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var info = device.GetStorageInfo(id);
                        if (info is null) continue;
                        result.Add(new DeviceStorage
                        {
                            CapacityBytes = ToInt64(info.Capacity),
                            FreeBytes = ToInt64(info.FreeSpaceInBytes),
                            Description = info.Description,
                            FileSystemType = info.FileSystemType,
                        });
                    }
                    return result;
                });
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<IReadOnlyList<DeviceFileEntry>> EnumerateFilesAsync(string folder, bool recursive, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                return WithRetry(() =>
                {
                    var result = new List<DeviceFileEntry>();
                    var root = ToPhysical(NormalizePath(folder));
                    var paths = device.EnumerateFiles(root, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
                    if (paths is null) return result;
                    foreach (var raw in paths)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var physicalFullPath = NormalizePath(raw);
                        var fullPath = ToLogical(physicalFullPath);
                        var fileName = GetFileName(fullPath);
                        if (string.IsNullOrEmpty(fileName)) continue;
                        long size = 0;
                        DateTime? lastWrite = null;
                        try
                        {
                            var info = device.GetFileInfo(physicalFullPath);
                            if (info is not null)
                            {
                                size = ToInt64(info.Length);
                                lastWrite = info.LastWriteTime;
                            }
                        }
                        catch (Exception ex) when (ex is not OutOfMemoryException && !IsConnectionShutdown(ex))
                        {
                        }
                        result.Add(new DeviceFileEntry
                        {
                            FullPath = fullPath,
                            FileName = fileName,
                            Folder = GetDirectoryName(fullPath),
                            Size = size,
                            LastWriteTime = lastWrite,
                        });
                    }
                    return result;
                });
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<DeviceFileEntry?> GetFileInfoAsync(string devicePath, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                return WithRetry(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var physicalPath = ToPhysical(NormalizePath(devicePath));
                    MediaFileInfo? info;
                    try { info = device.GetFileInfo(physicalPath); }
                    catch (Exception ex) when (ex is not OutOfMemoryException && !IsConnectionShutdown(ex)) { return null; }
                    if (info is null) return null;
                    var fullPath = ToLogical(NormalizePath(info.FullName ?? physicalPath));
                    return new DeviceFileEntry
                    {
                        FullPath = fullPath,
                        FileName = info.Name ?? GetFileName(fullPath),
                        Folder = GetDirectoryName(fullPath),
                        Size = ToInt64(info.Length),
                        LastWriteTime = info.LastWriteTime,
                    };
                });
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> FileExistsAsync(string devicePath, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => WithRetry(() => device.FileExists(ToPhysical(NormalizePath(devicePath)))), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> DirectoryExistsAsync(string devicePath, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => WithRetry(() => device.DirectoryExists(ToPhysical(NormalizePath(devicePath)))), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task CreateDirectoryAsync(string devicePath, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() => WithRetry(() => { EnsureDirectoryInternal(ToPhysical(NormalizePath(devicePath))); return true; }), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task DeleteFileAsync(string devicePath, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() => WithRetry(() => { device.DeleteFile(ToPhysical(NormalizePath(devicePath))); return true; }), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task DownloadToFileAsync(string devicePath, string localPath, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = ToPhysical(NormalizePath(devicePath));
            var localDir = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrEmpty(localDir)) Directory.CreateDirectory(localDir);
            await device.DownloadFileAsync(path, localPath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task UploadFileAsync(string localPath, string devicePath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                WithRetry(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var destination = ToPhysical(NormalizePath(devicePath));
                    var directory = GetDirectoryName(destination);
                    EnsureDirectoryInternal(directory);
                    if (device.FileExists(destination))
                    {
                        device.DeleteFile(destination);
                    }
                    var info = new FileInfo(localPath);
                    if (!info.Exists) throw new FileNotFoundException("アップロード元のファイルが見つかりません", localPath);
                    using var file = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var wrapper = new ProgressReadStream(file, file.Length, p => progress?.Report(p), cancellationToken);
                    device.UploadFile(wrapper, destination);
                    progress?.Report(1.0);
                    return true;
                });
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task RenameAsync(string devicePath, string newName, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() => WithRetry(() => { device.Rename(ToPhysical(NormalizePath(devicePath)), newName); return true; }), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private T WithRetry<T>(Func<T> operation)
    {
        EnsureConnected();
        try
        {
            return operation();
        }
        catch (Exception ex) when (!disposed && IsConnectionShutdown(ex))
        {
            log?.Warn("端末接続が切れていたため再接続して再試行します: " + ex.Message);
            reconnectRequired = true;
            EnsureConnected();
            return operation();
        }
    }

    private void EnsureConnected()
    {
        if (disposed) throw new ObjectDisposedException(nameof(WpdMediaDevice));
        if (!reconnectRequired)
        {
            try
            {
                if (device.IsConnected) return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log?.Warn("端末の接続状態を確認できませんでした: " + ex.Message);
            }
        }

        try { device.Disconnect(); } catch (Exception) { }
        deviceRootResolved = false;
        deviceRoot = null;
        reconnectRequired = false;
        try
        {
            device.Connect(MediaDeviceAccess.GenericAll, MediaDeviceShare.Read | MediaDeviceShare.Write, true);
        }
        catch (Exception) when (!IsConnectedSafe())
        {
            device.Connect();
        }
        log?.Info("端末に再接続しました: " + Descriptor.DisplayName);
    }

    private bool IsConnectedSafe()
    {
        try { return device.IsConnected; }
        catch (Exception) { return false; }
    }

    private void OnDeviceReset(object? sender, MediaDeviceEventArgs e)
    {
        reconnectRequired = true;
        log?.Warn("端末のUSBセッションがリセットされました。次の操作で再接続します。");
    }

    private void OnDeviceRemoved(object? sender, MediaDeviceEventArgs e)
    {
        reconnectRequired = true;
        log?.Warn("端末が切断されました。");
    }

    private static bool IsConnectionShutdown(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is COMException com && com.HResult == unchecked((int)0x802A0002)) return true;
            var message = current.Message;
            if (message.Contains("0x802a0002", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("shutdown", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("シャットダウン", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private void EnsureDirectoryInternal(string directory)
    {
        var path = NormalizePath(directory);
        if (path == "\\") return;
        var segments = path.TrimStart('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = string.Empty;
        foreach (var segment in segments)
        {
            current += "\\" + segment;
            if (!device.DirectoryExists(current))
            {
                device.CreateDirectory(current);
            }
        }
    }

    private string ToPhysical(string logicalPath)
    {
        var path = NormalizePath(logicalPath);
        var root = GetDeviceRoot();
        if (root.Length == 0) return path;
        if (path == "\\") return root;
        if (path.Equals(root, StringComparison.OrdinalIgnoreCase) || IsUnderRoot(path, root)) return path;
        return root + path;
    }

    private string ToLogical(string physicalPath)
    {
        var path = NormalizePath(physicalPath);
        var root = GetDeviceRoot();
        if (root.Length == 0) return path;
        if (path.Equals(root, StringComparison.OrdinalIgnoreCase)) return "\\";
        var prefix = root + "\\";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? "\\" + path[prefix.Length..]
            : path;
    }

    private string GetDeviceRoot()
    {
        if (deviceRootResolved) return deviceRoot ?? string.Empty;
        deviceRootResolved = true;
        try
        {
            var directories = device.GetDirectories("\\");
            if (directories is null) return deviceRoot = string.Empty;
            var normalized = directories
                .Select(NormalizePath)
                .Where(p => p != "\\")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (normalized.Count == 0) return deviceRoot = string.Empty;
            if (normalized.Any(IsMediaFolderName)) return deviceRoot = string.Empty;
            var internalRoot = normalized.FirstOrDefault(IsInternalStorageName);
            if (internalRoot is not null) return deviceRoot = internalRoot;
            return deviceRoot = normalized.Count == 1 ? normalized[0] : string.Empty;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            deviceRootResolved = false;
            if (IsConnectionShutdown(ex)) throw;
            return deviceRoot = string.Empty;
        }
    }

    private static bool IsUnderRoot(string path, string root) =>
        path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);

    private static bool IsMediaFolderName(string path)
    {
        var name = GetFileName(path);
        return DevicePath.MediaFolders.Any(f =>
            f.TrimStart('/').Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsInternalStorageName(string path)
    {
        var name = GetFileName(path);
        return name.Equals("Internal Storage", StringComparison.OrdinalIgnoreCase) ||
               (name.Contains("internal", StringComparison.OrdinalIgnoreCase) &&
                (name.Contains("storage", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains("memory", StringComparison.OrdinalIgnoreCase)));
    }

    public static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "\\";
        var value = path.Trim().Replace('/', '\\');
        if (!value.StartsWith('\\')) value = "\\" + value;
        while (value.Length > 1 && value.EndsWith('\\')) value = value[..^1];
        return value;
    }

    private static string GetFileName(string path)
    {
        var index = path.LastIndexOf('\\');
        return index >= 0 ? path[(index + 1)..] : path;
    }

    private static string GetDirectoryName(string path)
    {
        var index = path.LastIndexOf('\\');
        if (index < 0) return "\\";
        return index == 0 ? "\\" : path[..index];
    }

    private static long ToInt64(ulong value) => value > long.MaxValue ? long.MaxValue : (long)value;

    private static string? SafeText(Func<string?> getter)
    {
        try
        {
            var value = getter();
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try
        {
            device.DeviceReset -= OnDeviceReset;
            device.DeviceRemoved -= OnDeviceRemoved;
        }
        catch (Exception) { }
        try { device.Disconnect(); } catch (Exception) { }
        try { device.Dispose(); } catch (Exception) { }
        // Keep the semaphore alive: an in-flight operation may still be waiting on
        // or releasing it while the window is closing or the cable is pulled.
        // Disposing it here caused ObjectDisposedException from SemaphoreSlim.
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}

