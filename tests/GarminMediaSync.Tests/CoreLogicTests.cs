using GarminMediaSync.Core.Classification;
using GarminMediaSync.Core.Devices;
using GarminMediaSync.Core.Formatting;
using GarminMediaSync.Core.Models;
using GarminMediaSync.Core.Selection;
using GarminMediaSync.Core.Sorting;
using Xunit;

namespace GarminMediaSync.Tests;

public class EpisodeNumberParserTests
{
    [Theory]
    [InlineData("ひまじん #497 タイトル", null, 497)]
    [InlineData("第12回 テスト", null, 12)]
    [InlineData("Ep. 7 something", null, 7)]
    [InlineData("EP7", null, 7)]
    [InlineData("＃１０ 全角", null, 10)]
    [InlineData("無題", "episode-100.mp3", 100)]
    [InlineData("10話 テスト", null, 10)]
    public void Parses_expected_episode_number(string title, string? fileName, int expected)
    {
        Assert.Equal(expected, EpisodeNumberParser.Parse(title, fileName));
    }

    [Theory]
    [InlineData("ただの音楽")]
    [InlineData("2024年の曲")]
    [InlineData("")]
    public void Returns_null_without_marker(string title)
    {
        Assert.Null(EpisodeNumberParser.Parse(title, null));
    }
}

public class MediaSorterTests
{
    private static LocalMediaItem Create(string name, string title, int? episode = null, long size = 100, TimeSpan? duration = null)
    {
        return LocalMediaItem.Create(
            @"C:\music\" + name, name, size, DateTime.UnixEpoch,
            new AudioMetadata { Title = title, EpisodeNumber = episode, Duration = duration }, true);
    }

    [Fact]
    public void Episode_sort_is_numeric()
    {
        var items = new[]
        {
            Create("a.mp3", "#100", 100),
            Create("b.mp3", "#9", 9),
            Create("c.mp3", "#10", 10),
        };
        var sorted = MediaSorter.Sort(items, MediaSortField.EpisodeNumber, SortDirection.Ascending);
        Assert.Equal(new[] { 9, 10, 100 }, sorted.Select(i => i.EpisodeNumber!.Value));
    }

    [Fact]
    public void Unknown_values_are_last_in_both_directions()
    {
        var items = new[]
        {
            Create("a.mp3", "A", null),
            Create("b.mp3", "B", 2),
            Create("c.mp3", "C", 1),
        };
        var asc = MediaSorter.Sort(items, MediaSortField.EpisodeNumber, SortDirection.Ascending);
        Assert.Null(asc[^1].EpisodeNumber);
        var desc = MediaSorter.Sort(items, MediaSortField.EpisodeNumber, SortDirection.Descending);
        Assert.Null(desc[^1].EpisodeNumber);
        Assert.Equal(2, desc[0].EpisodeNumber);
    }

    [Fact]
    public void Title_sort_is_natural_and_stable()
    {
        var items = new[]
        {
            Create("a.mp3", "第10話"),
            Create("b.mp3", "第2話"),
            Create("c.mp3", "第1話"),
        };
        var sorted = MediaSorter.Sort(items, MediaSortField.Title, SortDirection.Ascending);
        Assert.Equal(new[] { "第1話", "第2話", "第10話" }, sorted.Select(i => i.Title));
    }
}

public class SelectionTests
{
    private static LocalMediaItem Item(string name, TimeSpan? duration, long size) =>
        LocalMediaItem.Create(@"C:\m\" + name, name, size, DateTime.UnixEpoch,
            new AudioMetadata { Title = name, Duration = duration }, true);

    [Fact]
    public void TakeByDuration_skips_unknown_and_oversized()
    {
        var items = new[]
        {
            Item("a.mp3", TimeSpan.FromMinutes(30), 10),
            Item("unknown.mp3", null, 10),
            Item("big.mp3", TimeSpan.FromHours(2), 10),
            Item("b.mp3", TimeSpan.FromMinutes(20), 10),
            Item("c.mp3", TimeSpan.FromMinutes(5), 10),
        };
        var selected = SelectionPolicy.TakeByDuration(items, TimeSpan.FromMinutes(55));
        Assert.Equal(new[] { "a.mp3", "b.mp3", "c.mp3" }, selected.Select(i => i.FileName));
    }

    [Fact]
    public void TakeBySize_respects_limit()
    {
        var items = new[] { Item("a", TimeSpan.FromMinutes(1), 100), Item("b", TimeSpan.FromMinutes(1), 150), Item("c", TimeSpan.FromMinutes(1), 50) };
        var selected = SelectionPolicy.TakeBySize(items, 200);
        Assert.Equal(new[] { "a", "c" }, selected.Select(i => i.FileName));
    }

    [Fact]
    public void Summarize_aggregates_known_durations()
    {
        var items = new[] { Item("a", TimeSpan.FromMinutes(10), 100), Item("b", null, 50) };
        var summary = SelectionPolicy.Summarize(items);
        Assert.Equal(2, summary.Count);
        Assert.Equal(150, summary.TotalSize);
        Assert.Equal(TimeSpan.FromMinutes(10), summary.TotalDuration);
        Assert.Equal(1, summary.UnknownDurationCount);
    }

    [Fact]
    public void First_returns_at_most_count()
    {
        var items = Enumerable.Range(1, 10).Select(i => Item($"f{i}.mp3", TimeSpan.FromMinutes(1), 10)).ToList();
        Assert.Equal(3, SelectionPolicy.First(items, 3).Count);
        Assert.Empty(SelectionPolicy.First(items, 0));
    }

    [Fact]
    public void RangeSelection_applies_range_inclusive()
    {
        var rows = new[] { "a", "b", "c", "d", "e" };
        var selected = new HashSet<string>();
        RangeSelection.Apply(rows, 1, 3, true, (row, on) =>
        {
            if (on) selected.Add(row);
            else selected.Remove(row);
        });
        Assert.Equal(new[] { "b", "c", "d" }, selected.OrderBy(s => s));
    }
}

public class ClassificationAndFormattingTests
{
    [Theory]
    [InlineData(@"C:\a\podcasts\file.mp3", null, "file.mp3", MediaKind.Music)]
    [InlineData(@"C:\a\Music\file.mp3", "Podcast", "file.mp3", MediaKind.Podcast)]
    [InlineData(@"C:\a\file.m4b", null, "file.m4b", MediaKind.Music)]
    [InlineData(@"C:\a\file.mp3", "Podcast", "file.mp3", MediaKind.Podcast)]
    [InlineData(@"C:\a\file.mp3", "Technology", "file.mp3", MediaKind.Music)]
    [InlineData(@"C:\a\file.mp3", "ポッドキャスト", "file.mp3", MediaKind.Podcast)]
    [InlineData(@"C:\a\file.mp3", "Hörbuch", "file.mp3", MediaKind.Audiobook)]
    [InlineData(@"C:\a\file.mp3", "有声读物", "file.mp3", MediaKind.Audiobook)]
    [InlineData(@"C:\a\file.mp3", null, "file.mp3", MediaKind.Music)]
    public void Classify_uses_garmin_express_genre_rules(string folder, string? genre, string file, MediaKind expected)
    {
        Assert.Equal(expected, MediaKindClassifier.Classify(folder, genre, file));
    }

    [Fact]
    public void DisplayFormatting_handles_unknown()
    {
        Assert.Equal("不明", DisplayFormat.Duration(null));
        Assert.Equal("1:02:03", DisplayFormat.Duration(new TimeSpan(1, 2, 3)));
        Assert.Equal("2:03", DisplayFormat.Duration(new TimeSpan(0, 2, 3)));
        Assert.Equal("1.5 KB", DisplayFormat.Bytes(1536));
        Assert.Equal("不明", DisplayFormat.Date(null));
    }

    [Fact]
    public void DevicePath_deletion_policy_limits_to_media_folders()
    {
        Assert.True(DevicePath.CanDeleteFile(@"\Music\a.mp3"));
        Assert.True(DevicePath.CanDeleteFile("/Podcasts/sub/b.m4a"));
        Assert.False(DevicePath.CanDeleteFile(@"\.System\a.mp3"));
        Assert.False(DevicePath.CanDeleteFile(@"\Music\.hidden\a.mp3"));
        Assert.False(DevicePath.CanDeleteFile(@"\GARMIN\Activity\a.mp3"));
        Assert.False(DevicePath.CanDeleteFile(@"\Music\readme.txt"));
        Assert.False(DevicePath.CanDeleteFile(@"\a.mp3"));
    }

    [Fact]
    public void DevicePath_relative_and_resolve_roundtrip()
    {
        Assert.Equal("Music/a.mp3", DevicePath.MakeRelativePath("/GarminMediaSync.m3u8", "/Music/a.mp3"));
        Assert.Equal(@"\Music\a.mp3", DevicePath.ResolvePath("/GarminMediaSync.m3u8", "Music/a.mp3"));
        Assert.Equal(@"\Music\Artist\Album\a.mp3", DevicePath.ResolvePath("/Music/list.m3u8", "Music/Artist/Album/a.mp3"));
        Assert.Equal(@"\Podcasts\b.m4a", DevicePath.ResolvePath("/Music/list.m3u8", "Podcasts/b.m4a"));
        Assert.Equal(@"\Music\sub\b.mp3", DevicePath.ResolvePath("/Music/list.m3u8", "sub/b.mp3"));
        Assert.Equal(@"\Music\b.mp3", DevicePath.ResolvePath("/Music/list.m3u8", "../Music/b.mp3"));
        Assert.Equal(@"\Music\c.mp3", DevicePath.ResolvePath("/GarminMediaSync.m3u8", @"\Music\c.mp3"));
        Assert.Equal(@"\MUSIC\a.mp3", DevicePath.ResolvePath("/Music/list.m3u8", "0:/MUSIC/a.mp3"));
        Assert.Equal(@"\MUSIC\a.mp3", DevicePath.ResolvePath("/Music/list.m3u8", @"0:\MUSIC\a.mp3"));
    }
}
