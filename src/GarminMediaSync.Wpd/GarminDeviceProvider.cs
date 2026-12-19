using GarminMediaSync.Core.Devices;
using GarminMediaSync.Core.Logging;
using MediaDevices;

namespace GarminMediaSync.Wpd;

/// <summary>Discovers and connects Garmin (and other MTP) devices through MediaDevices.</summary>
public sealed class GarminDeviceProvider : IDeviceProvider
{
    private readonly AppLog? log;

    public GarminDeviceProvider(AppLog? log = null)
    {
        this.log = log;
    }

    public async Task<IReadOnlyList<IMediaDevice>> DiscoverDevicesAsync(CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = new List<IMediaDevice>();
            IEnumerable<MediaDevice>? devices;
            try
            {
                devices = MediaDeviceManager.Instance.GetDevices();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log?.Error("デバイスの列挙に失敗しました", ex);
                return result;
            }
            if (devices is null) return result;

            foreach (var device in devices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var candidate = new WpdMediaDevice(device, log);
                    if (!IsTargetDevice(candidate)) continue;
                    Connect(device);
                    result.Add(candidate);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    log?.Error("デバイスへの接続に失敗しました", ex);
                }
            }
            return result;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsTargetDevice(WpdMediaDevice candidate)
    {
        var descriptor = candidate.Descriptor;
        return descriptor.IsGarmin ||
               WpdMediaDevice.ContainsGarmin(descriptor.DisplayName) ||
               WpdMediaDevice.ContainsGarmin(descriptor.Model) ||
               WpdMediaDevice.ContainsGarmin(descriptor.Manufacturer);
    }

    private static void Connect(MediaDevice device)
    {
        try
        {
            device.Connect(MediaDeviceAccess.GenericAll, MediaDeviceShare.Read | MediaDeviceShare.Write, true);
        }
        catch (Exception) when (!device.IsConnected)
        {
            device.Connect();
        }
    }
}
