using GarminMediaSync.Core.Devices;
using GarminMediaSync.Core.LocalLibrary;
using GarminMediaSync.Core.Models;
using GarminMediaSync.Core.Playlists;
using GarminMediaSync.Core.Settings;
using GarminMediaSync.Core.Transfers;
using Xunit;

namespace GarminMediaSync.Tests;

public class SettingsTests
{
    [Fact]
    public void Save_and_load_roundtrip_normalizes_folders()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gms-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new AppSettingsStore(Path.Combine(dir, "settings.json"));
            var settings = new AppSettings
            {
                LibraryFolders = new List<string> { " C:\\Music ", "C:\\Music", "" },
                MusicFolder = "Music/",
                ReserveBytes = -5,
            };
            store.Save(settings);
            var loaded = store.Load();
            Assert.Single(loaded.LibraryFolders);
            Assert.Equal("/Music", loaded.MusicFolder);
            Assert.Equal(AppSettings.DefaultReserveBytes, loaded.ReserveBytes);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Corrupt_file_loads_defaults()
    {
        var path = Path.Combine(Path.GetTempPath(), "gms-tests-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, "{ broken");
        try
        {
            var loaded = new AppSettingsStore(path).Load();
            Assert.Equal("/Music", loaded.MusicFolder);
            Assert.Empty(loaded.LibraryFolders);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class LocalLibraryScannerTests
{
    private static LocalMediaItem Create(string path, string title, TimeSpan? duration, long size = 100) =>
        LocalMediaItem.Create(path, Path.GetFileName(path), size, DateTime.UnixEpoch,
            new AudioMetadata { Title = title, Duration = duration }, true);

    [Fact]
    public async Task Scan_reports_new_items_and_detects_duplicates()
    {
        var music = Path.Combine(Path.GetTempPath(), "gms-scan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(music, "podcasts"));
        try
        {
            var a = Path.Combine(music, "a.mp3");
            var b = Path.Combine(music, "podcasts", "b.mp3");
            var ignored = Path.Combine(music, "note.txt");
            File.WriteAllText(a, new string('a', 100));
            File.WriteAllText(b, new string('b', 100));
            File.WriteAllText(ignored, "x");
            var reader = new FakeMetadataReader();
            reader.ByFileName["a.mp3"] = new AudioMetadata { Title = "Same", Artist = "X", Duration = TimeSpan.FromMinutes(1) };
            reader.ByFileName["b.mp3"] = new AudioMetadata { Title = "Same", Artist = "X", Genre = "Podcast", Duration = TimeSpan.FromMinutes(1) };
            var scanner = new LocalLibraryScanner(reader, 2);
            var result = await scanner.ScanAsync(new[] { music }, new LibraryCacheDocument());
            Assert.Equal(2, result.Items.Count);
            Assert.Equal(2, result.Added);
            Assert.All(result.Items, item => Assert.NotNull(item.DuplicateGroupKey));
            Assert.Equal(MediaKind.Podcast, result.Items.Single(i => i.FileName == "b.mp3").Kind);
        }
        finally
        {
            Directory.Delete(music, true);
        }
    }

    [Fact]
    public async Task Cache_reuses_unchanged_metadata()
    {
        var music = Path.Combine(Path.GetTempPath(), "gms-scan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(music);
        try
        {
            var file = Path.Combine(music, "a.mp3");
            File.WriteAllText(file, new string('a', 100));
            var reader = new FakeMetadataReader();
            var scanner = new LocalLibraryScanner(reader, 1);
            var first = await scanner.ScanAsync(new[] { music }, new LibraryCacheDocument());
            Assert.Equal(1, reader.Calls);
            var cache = scanner.BuildCacheDocument(first.Items);
            var second = await scanner.ScanAsync(new[] { music }, cache);
            Assert.Equal(1, reader.Calls);
            Assert.Equal(1, second.Unchanged);

            File.WriteAllText(file, new string('a', 120));
            var third = await scanner.ScanAsync(new[] { music }, cache);
            Assert.Equal(2, reader.Calls);
            Assert.Equal(1, third.Updated);
        }
        finally
        {
            Directory.Delete(music, true);
        }
    }

    [Fact]
    public async Task Reports_missing_folder_without_failing()
    {
        var scanner = new LocalLibraryScanner(new FakeMetadataReader(), 1);
        var result = await scanner.ScanAsync(new[] { Path.Combine(Path.GetTempPath(), "gms-not-exist-" + Guid.NewGuid().ToString("N")) }, new LibraryCacheDocument());
        Assert.Empty(result.Items);
        Assert.Single(result.Errors);
    }
}

public class PlaylistServiceTests
{
    [Fact]
    public void Build_and_parse_playlist_as_garmin_canonical_paths()
    {
        var tracks = new[]
        {
            new PlaylistTrack(@"\Music\a.mp3", "A", "Artist", TimeSpan.FromSeconds(125)),
            new PlaylistTrack(@"\Podcasts\b.m4a", "B", null, null),
        };
        var text = PlaylistService.BuildPlaylistText(tracks, "/Music/GarminMediaSync.m3u8");
        Assert.Equal("Music/a.mp3\r\nPodcasts/b.m4a\r\n", text);
        var entries = PlaylistService.Parse(text, "/Music/GarminMediaSync.m3u8");
        Assert.Equal(new[] { @"\Music\a.mp3", @"\Podcasts\b.m4a" }, entries.Select(e => e.ResolvedDevicePath));
    }

    [Fact]
    public void RemoveEntries_drops_extinf_and_keeps_others()
    {
        var text = "#EXTM3U\r\n#EXTINF:10,A\r\nMusic/a.mp3\r\n#EXTINF:20,B\r\nMusic/b.mp3\r\n";
        var cleaned = PlaylistService.RemoveEntries(text, "/GarminMediaSync.m3u8", new[] { "/Music/a.mp3" });
        Assert.DoesNotContain("a.mp3", cleaned);
        Assert.Contains("b.mp3", cleaned);
        Assert.Contains("#EXTINF:20,B", cleaned);
        Assert.Single(PlaylistService.Parse(cleaned, "/GarminMediaSync.m3u8"));
    }

    [Fact]
    public void FindDangling_reports_missing_references()
    {
        var text = "#EXTM3U\nMusic/a.mp3\nMusic/gone.mp3\n";
        var playlists = new[]
        {
            new DevicePlaylist { PlaylistPath = @"\GarminMediaSync.m3u8", Text = text, Entries = PlaylistService.Parse(text, "/GarminMediaSync.m3u8") },
        };
        var dangling = PlaylistService.FindDangling(playlists, new[] { "/Music/a.mp3" });
        var d = Assert.Single(dangling);
        Assert.Equal(@"\Music\gone.mp3", Assert.Single(d.Entries).ResolvedDevicePath);
    }
}

public class TransferAndDeletionTests
{
    private static LocalMediaItem CreateLocal(string file, string content) =>
        LocalMediaItem.Create(file, Path.GetFileName(file), content.Length, DateTime.UnixEpoch,
            new AudioMetadata { Title = Path.GetFileNameWithoutExtension(file) }, true);

    [Fact]
    public void Destination_uses_garmin_express_layout()
    {
        var settings = new AppSettings();
        var music = LocalMediaItem.Create(@"C:\lib\ep.mp3", "ep.mp3", 10, DateTime.UnixEpoch,
            new AudioMetadata { Title = "Song", Artist = "Artist", Album = "Album", Genre = "Rock" }, true);
        Assert.Equal(@"\Music\Artist\Album\ep.mp3", MediaTransferService.BuildDestinationPath(settings, music));

        var missing = LocalMediaItem.Create(@"C:\lib\a.mp3", "a.mp3", 10, DateTime.UnixEpoch,
            new AudioMetadata { Title = "T" }, true);
        Assert.Equal(@"\Music\Unknown\Unknown\a.mp3", MediaTransferService.BuildDestinationPath(settings, missing));

        var podcast = LocalMediaItem.Create(@"C:\lib\ep.mp3", "ep.mp3", 10, DateTime.UnixEpoch,
            new AudioMetadata { Title = "Episode", Album = "Show", Genre = "Podcast" }, true);
        Assert.Equal(@"\Podcasts\Show\Episode\ep.mp3", MediaTransferService.BuildDestinationPath(settings, podcast));

        var invalid = LocalMediaItem.Create(@"C:\lib\x.mp3", "x.mp3", 10, DateTime.UnixEpoch,
            new AudioMetadata { Title = "T", Artist = "AC/DC", Album = "a:b", Genre = "Rock" }, true);
        Assert.Equal(@"\Music\AC_DC\a_b\x.mp3", MediaTransferService.BuildDestinationPath(settings, invalid));
    }

    [Fact]
    public async Task Transfer_uploads_new_file_and_skips_same_size()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gms-tx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var local = Path.Combine(dir, "song.mp3");
            File.WriteAllText(local, "hello");
            var item = CreateLocal(local, "hello");
            var device = new FakeMediaDevice();
            var settings = new AppSettings();
            var destination = MediaTransferService.BuildDestinationPath(settings, item);
            var service = new MediaTransferService();

            var queue = new List<TransferItem> { new(item, destination) };
            var first = await service.TransferAsync(device, queue);
            Assert.Equal(1, first.Completed);
            Assert.True(device.HasFile(destination));
            Assert.Equal("hello", System.Text.Encoding.UTF8.GetString(device.GetContent(destination)!));

            var skippedQueue = new List<TransferItem> { new(item, destination) };
            var second = await service.TransferAsync(device, skippedQueue);
            Assert.Equal(1, second.Skipped);
            Assert.Equal(0, second.Failed);
            Assert.Equal(1, skippedQueue[0].Progress);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Completed_transfer_merges_into_device_items_without_rescan()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gms-tx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var local = Path.Combine(dir, "song.mp3");
            File.WriteAllText(local, "hello");
            var item = CreateLocal(local, "hello");
            var device = new FakeMediaDevice();
            var settings = new AppSettings();
            var destination = MediaTransferService.BuildDestinationPath(settings, item);
            var queue = new List<TransferItem> { new(item, destination) };
            var result = await new MediaTransferService().TransferAsync(device, queue);
            Assert.Equal(1, result.Completed);

            var merged = MediaTransferService.MergeTransferredItems(Array.Empty<DeviceMediaItem>(), queue);
            var added = Assert.Single(merged);
            Assert.Equal(destination, added.DevicePath);
            Assert.Equal(item.Title, added.Title);
            Assert.Equal(item.Size, added.Size);
            Assert.True(added.MetadataLoaded);
            Assert.True(MediaTransferService.IsTransferred(item, settings, merged));

            var existing = DeviceMediaItem.Create(destination, "song.mp3", @"\Music", 5,
                new DateTime(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc), new AudioMetadata { Title = "old" }, true);
            var replaced = Assert.Single(MediaTransferService.MergeTransferredItems(new[] { existing }, queue));
            Assert.Equal(item.Title, replaced.Title);
            Assert.Equal(existing.LastWriteTime, replaced.LastWriteTime);

            var failed = new TransferItem(item, destination) { State = TransferItemState.Failed };
            Assert.Empty(MediaTransferService.MergeTransferredItems(Array.Empty<DeviceMediaItem>(), new[] { failed }));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Transfer_refuses_to_overwrite_different_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gms-tx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var local = Path.Combine(dir, "song.mp3");
            File.WriteAllText(local, "hello");
            var item = CreateLocal(local, "hello");
            var device = new FakeMediaDevice();
            var settings = new AppSettings();
            var destination = MediaTransferService.BuildDestinationPath(settings, item);
            device.AddFile(destination, System.Text.Encoding.UTF8.GetBytes("different"));
            var result = await new MediaTransferService().TransferAsync(device, new List<TransferItem> { new(item, destination) });
            Assert.Equal(1, result.Failed);
            Assert.Equal("different", System.Text.Encoding.UTF8.GetString(device.GetContent(destination)!));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void IsTransferred_matches_path_and_size()
    {
        var item = CreateLocal(@"C:\m\a.mp3", "hello");
        var settings = new AppSettings { MusicFolder = "/Music" };
        var deviceItem = DeviceMediaItem.Create(@"\Music\Unknown\Unknown\a.mp3", "a.mp3", @"\Music\Unknown\Unknown", 5, null, new AudioMetadata(), true);
        Assert.True(MediaTransferService.IsTransferred(item, settings, new[] { deviceItem }));
        var otherSize = DeviceMediaItem.Create(@"\Music\Unknown\Unknown\a.mp3", "a.mp3", @"\Music\Unknown\Unknown", 6, null, new AudioMetadata(), true);
        Assert.False(MediaTransferService.IsTransferred(item, settings, new[] { otherSize }));
    }

    [Fact]
    public async Task Deletion_allows_media_audio_and_rejects_system_or_root()
    {
        var device = new FakeMediaDevice();
        device.AddFile("/Music/a.mp3", new byte[] { 1 });
        device.AddFile("/.System/x.mp3", new byte[] { 1 });
        device.AddFile("/GARMIN/Activity/a.mp3", new byte[] { 1 });
        var items = new[]
        {
            DeviceMediaItem.Create(@"\Music\a.mp3", "a.mp3", @"\Music", 1, null, new AudioMetadata(), true),
            DeviceMediaItem.Create(@"\.System\x.mp3", "x.mp3", @"\.System", 1, null, new AudioMetadata(), true),
            DeviceMediaItem.Create(@"\GARMIN\Activity\a.mp3", "a.mp3", @"\GARMIN\Activity", 1, null, new AudioMetadata(), true),
        };
        var outcomes = await new DeviceDeletionService().DeleteAsync(device, items);
        Assert.True(outcomes.Single(o => o.Item.DevicePath == @"\Music\a.mp3").Success);
        Assert.False(device.HasFile("/Music/a.mp3"));
        Assert.All(outcomes.Where(o => o.Item.DevicePath != @"\Music\a.mp3"), o => Assert.False(o.Success));
        Assert.True(device.HasFile("/.System/x.mp3"));
        Assert.True(device.HasFile("/GARMIN/Activity/a.mp3"));
        Assert.Single(device.DeletedPaths);
    }
}

public class DeviceMediaScannerTests
{
    [Fact]
    public async Task Scans_audio_folders_using_temp_download_and_cache()
    {
        var temp = Path.Combine(Path.GetTempPath(), "gms-dev-" + Guid.NewGuid().ToString("N"));
        try
        {
            var device = new FakeMediaDevice();
            device.AddFile("/Music/a.mp3", new byte[] { 1, 2, 3 });
            device.AddFile("/Podcasts/ep1.m4a", new byte[] { 1, 2 });
            device.AddFile("/Other/b.mp3", new byte[] { 1 });
            device.AddFile("/Music/readme.txt", new byte[] { 1 });
            var reader = new FakeMetadataReader();
            reader.ByExtension[".m4a"] = new AudioMetadata { Title = "Episode #12", Genre = "Podcast", Duration = TimeSpan.FromMinutes(5) };
            var scanner = new DeviceMediaScanner(reader, temp);
            var cache = new DeviceCacheDocument();
            var first = await scanner.ScanAsync(device, cache);
            Assert.Equal(2, first.Items.Count);
            Assert.Equal(2, reader.Calls);
            var pod = first.Items.Single(i => i.FileName == "ep1.m4a");
            Assert.Equal(MediaKind.Podcast, pod.Kind);
            Assert.Equal(12, pod.EpisodeNumber);
            var updatedCache = scanner.MergeCacheDocument(cache, device.Descriptor.Id, first.Items);
            var second = await scanner.ScanAsync(device, updatedCache);
            Assert.Equal(2, reader.Calls);
            Assert.Equal(2, second.Unchanged);
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
    }

    [Fact]
    public async Task Cache_reuses_metadata_when_mtp_last_write_changes()
    {
        var temp = Path.Combine(Path.GetTempPath(), "gms-dev-" + Guid.NewGuid().ToString("N"));
        try
        {
            var device = new FakeMediaDevice();
            device.AddFile("/Music/a.mp3", new byte[] { 1, 2, 3 }, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var reader = new FakeMetadataReader();
            var scanner = new DeviceMediaScanner(reader, temp);
            var first = await scanner.ScanAsync(device, new DeviceCacheDocument());
            Assert.Equal(1, reader.Calls);
            var cache = scanner.MergeCacheDocument(new DeviceCacheDocument(), device.Descriptor.Id, first.Items);

            // MTP devices often report a different timestamp after reconnecting.
            device.AddFile("/Music/a.mp3", new byte[] { 1, 2, 3 }, new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc));
            var second = await scanner.ScanAsync(device, cache);
            Assert.Equal(1, reader.Calls);
            Assert.Equal(1, second.Unchanged);
            Assert.Equal(0, second.Updated);
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
    }

    [Fact]
    public async Task Playlist_roundtrip_on_fake_device()
    {
        var device = new FakeMediaDevice();
        var temp = Path.Combine(Path.GetTempPath(), "gms-pl-" + Guid.NewGuid().ToString("N"));
        try
        {
            var service = new PlaylistService();
            await service.WritePlaylistAsync(device, "/Music/GarminMediaSync.m3u8",
                new[] { new PlaylistTrack(@"\Music\a.mp3", "A", "X", null) }, temp);
            Assert.True(device.HasFile("/Music/GarminMediaSync.m3u8"));
            Assert.Equal("Music/a.mp3\r\n", System.Text.Encoding.UTF8.GetString(device.GetContent("/Music/GarminMediaSync.m3u8")!));
            var playlists = await service.ReadPlaylistsAsync(device, temp);
            var playlist = Assert.Single(playlists);
            Assert.Equal(@"\Music\a.mp3", Assert.Single(playlist.Entries).ResolvedDevicePath);
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
    }
}

