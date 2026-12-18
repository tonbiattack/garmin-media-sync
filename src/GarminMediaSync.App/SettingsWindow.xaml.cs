using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using GarminMediaSync.Core.Settings;
using Microsoft.Win32;

namespace GarminMediaSync.App;

public partial class SettingsWindow : Window
{
    private readonly AppSettings original;
    private readonly ObservableCollection<string> folders;

    public SettingsWindow(AppSettings current)
    {
        InitializeComponent();
        original = current;
        folders = new ObservableCollection<string>(current.LibraryFolders);
        FolderList.ItemsSource = folders;
        MusicFolderBox.Text = current.MusicFolder;
        PodcastFolderBox.Text = current.PodcastFolder;
        AudiobookFolderBox.Text = current.AudiobookFolder;
        OtherFolderBox.Text = current.OtherFolder;
        ReserveMbBox.Text = (current.ReserveBytes / 1048576.0).ToString("0.##", CultureInfo.InvariantCulture);
        PlaylistNameBox.Text = current.PlaylistFileName;
    }

    public AppSettings? Result { get; private set; }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "ライブラリに追加するフォルダを選択" };
        if (dialog.ShowDialog(this) != true) return;
        var folder = dialog.FolderName;
        if (!folders.Any(f => f.Equals(folder, StringComparison.OrdinalIgnoreCase)))
        {
            folders.Add(folder);
        }
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (FolderList.SelectedItem is string selected)
        {
            folders.Remove(selected);
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(ReserveMbBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var reserveMb) ||
            reserveMb < 0 || double.IsNaN(reserveMb) || double.IsInfinity(reserveMb))
        {
            MessageBox.Show(this, "空き容量は 0 以上の数値（MB）で入力してください。", "設定", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var reserveBytes = (long)Math.Round(reserveMb * 1048576.0);
        var updated = new AppSettings
        {
            LibraryFolders = folders.ToList(),
            LocalSortField = original.LocalSortField,
            LocalSortDirection = original.LocalSortDirection,
            DeviceSortField = original.DeviceSortField,
            DeviceSortDirection = original.DeviceSortDirection,
            ReserveBytes = reserveBytes,
            MusicFolder = AppSettings.NormalizeFolder(MusicFolderBox.Text, "/Music"),
            PodcastFolder = AppSettings.NormalizeFolder(PodcastFolderBox.Text, "/Podcasts"),
            AudiobookFolder = AppSettings.NormalizeFolder(AudiobookFolderBox.Text, "/Audiobooks"),
            OtherFolder = AppSettings.NormalizeFolder(OtherFolderBox.Text, "/Music"),
            PlaylistFileName = PlaylistNameBox.Text,
        };
        updated.Normalize();
        Result = updated;
        DialogResult = true;
    }
}
