using System.ComponentModel;
using System.Runtime.CompilerServices;
using GarminMediaSync.Core.Devices;
using GarminMediaSync.Core.Formatting;
using GarminMediaSync.Core.Models;
using GarminMediaSync.Core.Playlists;
using GarminMediaSync.Core.Transfers;

namespace GarminMediaSync.App;

public abstract class BindableBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

/// <summary>View row for a local library item.</summary>
public sealed class LocalRow : BindableBase
{
    private bool isSelected;
    private bool isTransferred;

    public LocalRow(LocalMediaItem item)
    {
        Item = item;
    }

    public LocalMediaItem Item { get; }

    public bool IsSelected
    {
        get => isSelected;
        set
        {
            var normalized = value && !IsTransferred;
            if (SetField(ref isSelected, normalized))
            {
                OnPropertyChanged(nameof(IsCheckBoxChecked));
                OnPropertyChanged(nameof(StateDisplay));
            }
        }
    }

    public bool IsTransferred
    {
        get => isTransferred;
        set
        {
            if (SetField(ref isTransferred, value))
            {
                if (value && isSelected) SetField(ref isSelected, false, nameof(IsSelected));
                OnPropertyChanged(nameof(IsCheckBoxChecked));
                OnPropertyChanged(nameof(IsCheckBoxEnabled));
                OnPropertyChanged(nameof(StateDisplay));
            }
        }
    }

    public bool IsCheckBoxChecked
    {
        get => IsTransferred || IsSelected;
        set
        {
            if (IsTransferred) return;
            IsSelected = value;
        }
    }

    public bool IsCheckBoxEnabled => !IsTransferred;

    public string Title => Item.Title;
    public string ArtistDisplay => string.IsNullOrWhiteSpace(Item.Artist) ? "不明" : Item.Artist!;
    public string KindLabel => Item.Kind.ToDisplayString();
    public string EpisodeDisplay => Item.EpisodeNumber?.ToString() ?? "—";
    public string DurationDisplay => DisplayFormat.Duration(Item.Duration);
    public string SizeDisplay => DisplayFormat.Bytes(Item.Size);
    public string DateDisplay => DisplayFormat.Date(Item.PublishDate ?? Item.LastWriteUtc.ToLocalTime());
    public string FileName => Item.FileName;
    public string FullPath => Item.FullPath;
    public bool IsDuplicate => Item.DuplicateGroupKey is not null;

    public string StateDisplay
    {
        get
        {
            var parts = new List<string>();
            if (IsTransferred) parts.Add("転送済み");
            else if (IsSelected) parts.Add("選択済み");
            if (Item.DuplicateGroupKey is not null) parts.Add("重複");
            if (!Item.MetadataLoaded) parts.Add("タグ取得失敗");
            return parts.Count == 0 ? "未転送" : string.Join(" / ", parts);
        }
    }
}

/// <summary>View row for an audio file on the device.</summary>
public sealed class DeviceRow : BindableBase
{
    private bool isSelected;

    public DeviceRow(DeviceMediaItem item)
    {
        Item = item;
    }

    public DeviceMediaItem Item { get; }

    public bool IsSelected
    {
        get => isSelected;
        set => SetField(ref isSelected, value);
    }

    public string Title => Item.Title;
    public string ArtistDisplay => string.IsNullOrWhiteSpace(Item.Artist) ? "不明" : Item.Artist!;
    public string KindLabel => Item.Kind.ToDisplayString();
    public string EpisodeDisplay => Item.EpisodeNumber?.ToString() ?? "—";
    public string DurationDisplay => DisplayFormat.Duration(Item.Duration);
    public string SizeDisplay => DisplayFormat.Bytes(Item.Size);
    public string DateDisplay => DisplayFormat.Date(Item.PublishDate ?? Item.LastWriteTime?.ToLocalTime());
    public string DevicePathDisplay => DevicePath.ToDisplayPath(Item.DevicePath);
    public string FileName => Item.FileName;
    public string StateDisplay => Item.MetadataLoaded ? "—" : "タグ取得失敗";
}

/// <summary>View row for one item of the transfer queue.</summary>
public sealed class TransferRow : BindableBase
{
    private int order;
    private double progressPercent;

    public TransferRow(TransferItem item)
    {
        Item = item;
    }

    public TransferItem Item { get; }

    public int Order
    {
        get => order;
        set => SetField(ref order, value);
    }

    public double ProgressPercent
    {
        get => progressPercent;
        private set => SetField(ref progressPercent, value);
    }

    public string FileName => Item.Item.FileName;
    public string Title => Item.Item.Title;
    public string DestinationDisplay => DevicePath.ToDisplayPath(Item.DestinationPath);
    public string SizeDisplay => DisplayFormat.Bytes(Item.Item.Size);
    public string Message => Item.ErrorMessage ?? string.Empty;

    public string StateLabel => Item.State switch
    {
        TransferItemState.Pending => "待機中",
        TransferItemState.Running => "転送中",
        TransferItemState.Completed => "完了",
        TransferItemState.Failed => "失敗",
        TransferItemState.Skipped => "スキップ",
        TransferItemState.Cancelled => "キャンセル",
        _ => "不明",
    };

    public void UpdateProgress(double fraction)
    {
        if (double.IsNaN(fraction) || fraction < 0) fraction = 0;
        if (fraction > 1) fraction = 1;
        Item.Progress = fraction;
        ProgressPercent = fraction * 100;
        OnPropertyChanged(nameof(StateLabel));
    }

    public void SyncFromItem()
    {
        var value = double.IsNaN(Item.Progress) ? 0 : Math.Clamp(Item.Progress, 0, 1);
        progressPercent = value * 100;
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(StateLabel));
        OnPropertyChanged(nameof(Message));
    }
}

/// <summary>View row for a playlist on the device.</summary>
public sealed class PlaylistRow
{
    public PlaylistRow(DevicePlaylist playlist, int missingCount)
    {
        Playlist = playlist;
        MissingCount = missingCount;
    }

    public DevicePlaylist Playlist { get; }

    public int MissingCount { get; }

    public string FileName => DevicePath.GetFileName(Playlist.PlaylistPath);

    public string PlaylistPathDisplay => DevicePath.ToDisplayPath(Playlist.PlaylistPath);

    public string TrackCountDisplay => $"{Playlist.Entries.Count}曲";

    public string StatusDisplay => MissingCount == 0 ? "すべて存在" : $"欠落 {MissingCount}件";
}

/// <summary>View row for one track referenced by a device playlist.</summary>
public sealed class PlaylistEntryRow
{
    public PlaylistEntryRow(int order, PlaylistEntry entry, DeviceMediaItem? item)
    {
        Order = order;
        Entry = entry;
        Item = item;
    }

    public int Order { get; }

    public PlaylistEntry Entry { get; }

    public DeviceMediaItem? Item { get; }

    public bool Exists => Item is not null;

    public string Title => Item is not null && !string.IsNullOrWhiteSpace(Item.Title)
        ? Item.Title
        : DevicePath.GetFileName(Entry.ResolvedDevicePath);

    public string ArtistDisplay => Item is null ? "—" : string.IsNullOrWhiteSpace(Item.Artist) ? "不明" : Item.Artist!;

    public string DurationDisplay => Item is null ? "—" : DisplayFormat.Duration(Item.Duration);

    public string SizeDisplay => Item is null ? "—" : DisplayFormat.Bytes(Item.Size);

    public string PathDisplay => DevicePath.ToDisplayPath(Entry.ResolvedDevicePath);

    public string StatusDisplay => Exists ? "存在" : "欠落";
}
