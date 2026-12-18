using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GarminMediaSync.Core.Devices;
using GarminMediaSync.Core.Formatting;
using GarminMediaSync.Core.LocalLibrary;
using GarminMediaSync.Core.Logging;
using GarminMediaSync.Core.Models;
using GarminMediaSync.Core.Playlists;
using GarminMediaSync.Core.Selection;
using GarminMediaSync.Core.Settings;
using GarminMediaSync.Core.Sorting;
using GarminMediaSync.Core.Transfers;
using GarminMediaSync.Wpd;
using Microsoft.Win32;
using SortDirection = GarminMediaSync.Core.Sorting.SortDirection;
using ListSortDirection = System.ComponentModel.ListSortDirection;

namespace GarminMediaSync.App;

public partial class MainWindow : Window
{
    private const string LocalRowsFormat = "GarminMediaSync.LocalRows";
    private const string AllGroupsLabel = "すべてのアーティスト / 番組";

    private static readonly Brush ConnectedBrush = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81));
    private static readonly Brush DisconnectedBrush = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));

    private readonly AppSettingsStore settingsStore = new(AppSettingsStore.DefaultPath);
    private readonly LibraryCacheStore libraryCacheStore = new(LibraryCacheStore.DefaultPath);
    private readonly DeviceCacheStore deviceCacheStore = new(DeviceCacheStore.DefaultPath);
    private readonly AppLog log = new();
    private readonly IMetadataReader metadataReader = new TagLibMetadataReader();
    private readonly LocalLibraryScanner localScanner;
    private readonly DeviceMediaScanner deviceScanner;
    private readonly IDeviceProvider deviceProvider;
    private readonly PlaylistService playlistService = new();
    private readonly MediaTransferService transferService = new();
    private readonly DeviceDeletionService deletionService = new();
    private readonly ObservableCollection<TransferRow> transferRows = new();
    private readonly string tempDirectory = Path.Combine(Path.GetTempPath(), "GarminMediaSync", "tmp");

    private AppSettings settings;
    private LibraryCacheDocument libraryCache;
    private DeviceCacheDocument deviceCache;
    private IMediaDevice? currentDevice;
    private List<DeviceMediaItem> deviceItems = new();
    private DeviceStorage? deviceStorage;
    private IReadOnlyList<DevicePlaylist> devicePlaylists = Array.Empty<DevicePlaylist>();
    private IReadOnlyList<PlaylistDanglingReferences> danglingReferences = Array.Empty<PlaylistDanglingReferences>();
    private List<DeviceMediaItem> lastFailedDeletion = new();

    private List<LocalRow> localRows = new();
    private List<LocalRow> localView = new();
    private List<DeviceRow> deviceRows = new();
    private List<DeviceRow> deviceView = new();

    private CancellationTokenSource? operationCts;
    private CancellationTokenSource? transferCts;
    private bool transferRunning;
    private bool localBusy;
    private bool deviceBusy;
    private bool discovering;
    private int busyDepth;
    private int localScanGeneration;
    private int deviceScanGeneration;
    private bool suppressSummary;
    private bool suppressAnchor;
    private bool deviceGroupSuppress;
    private bool playlistSelectionSuppress;
    private bool sortUiSuppress;
    private int localAnchor = -1;
    private int deviceAnchor = -1;
    private bool isLoaded;
    private Point dragStartPoint;
    private bool mouseDownForDrag;
    private bool dragStartOnCheckBox;
    private CheckDragState? localCheckDrag;
    private CheckDragState? deviceCheckDrag;

    private sealed class CheckDragState
    {
        public CheckDragState(int startIndex, bool desiredState, bool[] originalStates)
        {
            StartIndex = startIndex;
            DesiredState = desiredState;
            OriginalStates = originalStates;
            CurrentIndex = startIndex;
        }

        public int StartIndex { get; }
        public bool DesiredState { get; }
        public bool[] OriginalStates { get; }
        public int CurrentIndex { get; set; }
        public bool IsDragging { get; set; }
    }

    public MainWindow()
    {
        InitializeComponent();

        settings = settingsStore.Load();
        libraryCache = libraryCacheStore.Load();
        deviceCache = deviceCacheStore.Load();
        localScanner = new LocalLibraryScanner(metadataReader, Math.Max(2, Environment.ProcessorCount / 2));
        deviceScanner = new DeviceMediaScanner(metadataReader, tempDirectory);
        deviceProvider = new GarminDeviceProvider(log);
        operationCts = new CancellationTokenSource();

        TransferGrid.ItemsSource = transferRows;
        ApplySettingsToUi();
        BuildPlaylistRows();
    }

    private void ApplySettingsToUi()
    {
        UpdateSortIndicators(LocalGrid, settings.LocalSortField, settings.LocalSortDirection);
        UpdateSortIndicators(DeviceGrid, settings.DeviceSortField, settings.DeviceSortDirection);
        SyncSortControls();
    }

    private void SyncSortControls()
    {
        sortUiSuppress = true;
        try
        {
            SelectComboTag(LocalSortFieldBox, settings.LocalSortField.ToString());
            SelectComboTag(LocalSortDirectionBox, settings.LocalSortDirection.ToString());
            SelectComboTag(DeviceSortFieldBox, settings.DeviceSortField.ToString());
            SelectComboTag(DeviceSortDirectionBox, settings.DeviceSortDirection.ToString());
        }
        finally
        {
            sortUiSuppress = false;
        }
    }

    private static void SelectComboTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem comboItem &&
                string.Equals(comboItem.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = comboItem;
                return;
            }
        }
    }

    private static bool TryGetSortSelection(ComboBox fieldBox, ComboBox directionBox,
        out MediaSortField field, out SortDirection direction)
    {
        field = default;
        direction = default;
        var fieldTag = (fieldBox.SelectedItem as ComboBoxItem)?.Tag as string;
        var directionTag = (directionBox.SelectedItem as ComboBoxItem)?.Tag as string;
        return Enum.TryParse(fieldTag, true, out field) &&
               Enum.TryParse(directionTag, true, out direction);
    }

    private void LocalSortSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!isLoaded || sortUiSuppress) return;
        if (!TryGetSortSelection(LocalSortFieldBox, LocalSortDirectionBox, out var field, out var direction)) return;
        if (settings.LocalSortField == field && settings.LocalSortDirection == direction) return;
        settings.LocalSortField = field;
        settings.LocalSortDirection = direction;
        SaveSettings();
        ApplyLocalView();
    }

    private void DeviceSortSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!isLoaded || sortUiSuppress) return;
        if (!TryGetSortSelection(DeviceSortFieldBox, DeviceSortDirectionBox, out var field, out var direction)) return;
        if (settings.DeviceSortField == field && settings.DeviceSortDirection == direction) return;
        settings.DeviceSortField = field;
        settings.DeviceSortDirection = direction;
        SaveSettings();
        ApplyDeviceView();
    }

    private void SaveSettings()
    {
        try
        {
            settingsStore.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            log.Error("設定の保存に失敗しました", ex);
            StatusText.Text = "設定の保存に失敗しました: " + ex.Message;
        }
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (isLoaded) return;
        isLoaded = true;
        await InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            EnterBusy("起動中: ローカルライブラリと端末を確認しています...");
            await Task.WhenAll(ScanLocalAsync(), DiscoverDeviceAsync());
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            log.Error("初期化に失敗しました", ex);
            StatusText.Text = "初期化中にエラーが発生しました: " + ex.Message;
        }
        finally
        {
            ExitBusy();
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        try
        {
            operationCts?.Cancel();
            transferCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        try
        {
            currentDevice?.Dispose();
        }
        catch (Exception ex)
        {
            log.Warn("終了時の端末切断でエラー: " + ex.Message);
        }
        currentDevice = null;
    }

    // ---------------------------------------------------------------------
    // Busy / status helpers
    // ---------------------------------------------------------------------

    private void EnterBusy(string message)
    {
        busyDepth++;
        BusyProgress.Visibility = Visibility.Visible;
        StatusText.Text = message;
        UpdateTransferButtons();
    }

    private void ExitBusy()
    {
        if (busyDepth > 0) busyDepth--;
        if (busyDepth == 0) BusyProgress.Visibility = Visibility.Collapsed;
        UpdateTransferButtons();
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.F)
            {
                FocusSearchBox();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.O)
            {
                e.Handled = true;
                BrowseAddFolder();
                return;
            }
        }
        if (e.Key == Key.F5)
        {
            e.Handled = true;
            if (MainTabs.SelectedIndex == 0)
            {
                await ScanLocalAsync();
            }
            else if (MainTabs.SelectedIndex == 1)
            {
                await RefreshActiveDeviceAsync();
            }
            else if (MainTabs.SelectedIndex == 2)
            {
                await ReloadPlaylistsAsync();
            }
        }
    }

    private void FocusSearchBox()
    {
        TextBox? box = MainTabs.SelectedIndex switch
        {
            0 => LocalSearchBox,
            1 => DeviceSearchBox,
            _ => null,
        };
        if (box is null) return;
        box.Focus();
        box.SelectAll();
    }

    private void BrowseAddFolder()
    {
        var dialog = new OpenFolderDialog { Title = "ライブラリに追加するフォルダを選択" };
        if (dialog.ShowDialog(this) != true) return;
        _ = AddLibraryFoldersAsync(new[] { dialog.FolderName });
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "ライブラリに追加するフォルダを選択" };
        if (dialog.ShowDialog(this) != true) return;
        await AddLibraryFoldersAsync(new[] { dialog.FolderName });
    }

    private async Task AddLibraryFoldersAsync(IEnumerable<string> folders)
    {
        var added = new List<string>();
        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            var full = Path.GetFullPath(folder.Trim());
            if (!Directory.Exists(full)) continue;
            if (settings.LibraryFolders.Any(f => f.Equals(full, StringComparison.OrdinalIgnoreCase))) continue;
            settings.LibraryFolders.Add(full);
            added.Add(full);
        }
        if (added.Count == 0)
        {
            StatusText.Text = "新しいフォルダは追加されませんでした。";
            return;
        }
        settings.Normalize();
        SaveSettings();
        StatusText.Text = "ライブラリにフォルダを追加しました: " + string.Join(", ", added);
        log.Info("ライブラリにフォルダを追加: " + string.Join(", ", added));
        await ScanLocalAsync();
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var logPath = log.LogFilePath;
            var folder = Path.GetDirectoryName(logPath);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            if (File.Exists(logPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{logPath}\"") { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            log.Error("ログフォルダを開けませんでした", ex);
            StatusText.Text = "ログフォルダを開けませんでした: " + ex.Message;
        }
    }

    private async void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(settings) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        var oldFolders = settings.LibraryFolders.ToList();
        var oldDestinationsChanged = settings.MusicFolder != dialog.Result.MusicFolder ||
                                     settings.PodcastFolder != dialog.Result.PodcastFolder ||
                                     settings.AudiobookFolder != dialog.Result.AudiobookFolder ||
                                     settings.OtherFolder != dialog.Result.OtherFolder;
        settings = dialog.Result;
        SaveSettings();
        ApplySettingsToUi();
        UpdateLocalTransferredFlags();
        UpdateQueueUi();

        if (!oldFolders.SequenceEqual(settings.LibraryFolders, StringComparer.OrdinalIgnoreCase))
        {
            await ScanLocalAsync();
        }
        else
        {
            ApplyLocalView();
            StatusText.Text = "設定を保存しました。";
        }

        if (oldDestinationsChanged && transferRows.Any(r => r.Item.State is TransferItemState.Pending or TransferItemState.Cancelled or TransferItemState.Failed))
        {
            StatusText.Text = "設定を保存しました。転送キューに既にある項目の宛先は追加時のままです。";
        }
    }

    // ---------------------------------------------------------------------
    // Local library
    // ---------------------------------------------------------------------

    private async void LocalRescan_Click(object sender, RoutedEventArgs e)
    {
        await ScanLocalAsync();
    }

    private async Task ScanLocalAsync()
    {
        if (localBusy) return;
        localBusy = true;
        var scanId = ++localScanGeneration;
        EnterBusy("ローカルライブラリをスキャンしています...");
        try
        {
            if (settings.LibraryFolders.Count == 0)
            {
                ReplaceLocalRows(new List<LocalMediaItem>());
                StatusText.Text = "ライブラリフォルダが未設定です。「フォルダを追加」から音楽フォルダを登録してください。";
                return;
            }

            var progress = new Progress<LibraryScanProgress>(p =>
            {
                if (scanId != localScanGeneration) return;
                if (p.Total > 0)
                {
                    StatusText.Text = $"ローカルライブラリをスキャン中... {p.Processed}/{p.Total} {p.CurrentFile}";
                }
            });
            var result = await localScanner.ScanAsync(settings.LibraryFolders, libraryCache, progress, operationCts!.Token);
            libraryCache = localScanner.BuildCacheDocument(result.Items);
            libraryCacheStore.Save(libraryCache);
            ReplaceLocalRows(result.Items);

            var message = $"ライブラリ: {result.Items.Count}件（追加 {result.Added} / 更新 {result.Updated} / 変更なし {result.Unchanged} / 削除 {result.Removed}）" +
                          (result.Errors.Count > 0 ? $"  エラー {result.Errors.Count}件" : "");
            StatusText.Text = message;
            log.Info(message);
            if (result.Errors.Count > 0)
            {
                log.Warn("ライブラリのスキャンエラー: " + string.Join(" | ", result.Errors.Take(5).Select(err => $"{err.FilePath}: {err.Message}")));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            log.Error("ライブラリのスキャンに失敗しました", ex);
            StatusText.Text = "ライブラリのスキャンに失敗しました: " + ex.Message;
        }
        finally
        {
            localScanGeneration++;
            localBusy = false;
            ExitBusy();
        }
    }

    private void ReplaceLocalRows(IReadOnlyList<LocalMediaItem> items, HashSet<string>? selectionToRestore = null)
    {
        HashSet<string> selected = selectionToRestore ??
            localRows.Where(r => r.IsSelected).Select(r => r.Item.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = new List<LocalRow>(items.Count);
        foreach (var item in items)
        {
            var transferred = MediaTransferService.IsTransferred(item, settings, deviceItems);
            var row = new LocalRow(item)
            {
                IsTransferred = transferred,
                IsSelected = !transferred && selected.Contains(item.FullPath),
            };
            row.PropertyChanged += LocalRow_PropertyChanged;
            rows.Add(row);
        }
        localRows = rows;
        localAnchor = -1;
        ApplyLocalView();
    }

    private void UpdateLocalTransferredFlags()
    {
        var previous = suppressSummary;
        suppressSummary = true;
        try
        {
            foreach (var row in localRows)
            {
                row.IsTransferred = MediaTransferService.IsTransferred(row.Item, settings, deviceItems);
            }
        }
        finally
        {
            suppressSummary = previous;
        }
        RefreshSummaries();
    }

    private void LocalRow_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (suppressSummary) return;
        if (e.PropertyName == nameof(LocalRow.IsSelected) || e.PropertyName == nameof(LocalRow.IsTransferred))
        {
            RefreshSummaries();
        }
    }

    private static string[] ParseSearchTerms(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
        return text.Split(new[] { ' ', '\t', '\u3000' }, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool MatchesSearch(IMediaItem item, string[] terms)
    {
        foreach (var term in terms)
        {
            if (Contains(item.Title, term)) continue;
            if (Contains(item.Artist, term)) continue;
            if (Contains(item.Album, term)) continue;
            if (Contains(item.FileName, term)) continue;
            if (Contains(item.Id, term)) continue;
            if (Contains(item.GroupKey, term)) continue;
            if (item.EpisodeNumber is { } ep && ep.ToString(CultureInfo.InvariantCulture).Equals(term, StringComparison.OrdinalIgnoreCase)) continue;
            if (Contains(item.Kind.ToDisplayString(), term)) continue;
            return false;
        }
        return true;
    }

    private static bool Contains(string? value, string term) =>
        !string.IsNullOrEmpty(value) && value.Contains(term, StringComparison.OrdinalIgnoreCase);

    private MediaKind GetKindFilter(ComboBox combo)
    {
        var tag = (combo.SelectedItem as ComboBoxItem)?.Tag as string;
        if (string.IsNullOrEmpty(tag) || tag == "All") return MediaKind.Unknown;
        return Enum.TryParse<MediaKind>(tag, out var kind) ? kind : MediaKind.Unknown;
    }

    private void ApplyLocalView()
    {
        IEnumerable<LocalRow> query = localRows;
        if (LocalUnsentOnlyCheckBox.IsChecked == true)
        {
            query = query.Where(r => !r.IsTransferred);
        }
        var kind = GetKindFilter(LocalKindFilter);
        if (kind != MediaKind.Unknown)
        {
            query = query.Where(r => r.Item.Kind == kind);
        }
        var terms = ParseSearchTerms(LocalSearchBox.Text);
        if (terms.Length > 0)
        {
            query = query.Where(r => MatchesSearch(r.Item, terms));
        }

        var byItem = query.ToDictionary(r => r.Item);
        var sorted = MediaSorter.Sort(byItem.Keys, settings.LocalSortField, settings.LocalSortDirection);
        localView = sorted.Select(i => byItem[i]).ToList();
        LocalGrid.ItemsSource = localView;
        localAnchor = -1;
        UpdateSortIndicators(LocalGrid, settings.LocalSortField, settings.LocalSortDirection);
        RefreshSummaries();
    }

    private void LocalSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!isLoaded) return;
        ApplyLocalView();
    }

    private void LocalKindFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!isLoaded) return;
        ApplyLocalView();
    }

    private void LocalUnsentOnly_Changed(object sender, RoutedEventArgs e)
    {
        if (!isLoaded) return;
        ApplyLocalView();
    }

    private void LocalSelectAll_Click(object sender, RoutedEventArgs e)
    {
        RunBulk(() => { foreach (var row in localView.Where(r => !r.IsTransferred)) row.IsSelected = true; });
    }

    private void LocalClearSelection_Click(object sender, RoutedEventArgs e)
    {
        RunBulk(() => { foreach (var row in localRows) row.IsSelected = false; });
    }

    private void LocalSelectUnsent_Click(object sender, RoutedEventArgs e)
    {
        RunBulk(() =>
        {
            foreach (var row in localRows) row.IsSelected = false;
            foreach (var row in localView)
            {
                if (!row.IsTransferred) row.IsSelected = true;
            }
        });
    }

    private void LocalSelectFirst_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParsePositiveInt(LocalFirstNBox.Text, out var count))
        {
            StatusText.Text = "件数は 1 以上の整数で入力してください。";
            return;
        }
        var items = SelectionPolicy.First(localView.Where(r => !r.IsTransferred).Select(r => r.Item), count);
        SelectLocalItems(items);
        StatusText.Text = $"先頭 {items.Count}件を選択しました。";
    }

    private void SelectLocalItems(IReadOnlyCollection<LocalMediaItem> items)
    {
        var chosen = items.ToHashSet();
        RunBulk(() =>
        {
            foreach (var row in localRows) row.IsSelected = chosen.Contains(row.Item);
        });
    }

    private void AutoSelectMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!isLoaded) return;
        var tag = (AutoSelectModeBox.SelectedItem as ComboBoxItem)?.Tag as string;
        AutoSelectUnitText.Text = tag == "Size" ? "MB" : "分";
    }

    private void LocalAutoSelect_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParsePositiveDouble(AutoSelectValueBox.Text, out var value))
        {
            StatusText.Text = "選択条件は 0 より大きい数値で入力してください。";
            return;
        }
        var tag = (AutoSelectModeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Duration";
        List<LocalMediaItem> items;
        if (tag == "Size")
        {
            var bytes = value >= long.MaxValue / 1048576.0 ? long.MaxValue : (long)Math.Round(value * 1048576.0);
            items = SelectionPolicy.TakeBySize(localView.Where(r => !r.IsTransferred).Select(r => r.Item), bytes);
            StatusText.Text = $"{value:0.##} MB に収まる {items.Count}件を選択しました。";
        }
        else
        {
            var minutes = Math.Min(value, TimeSpan.MaxValue.TotalMinutes / 2);
            items = SelectionPolicy.TakeByDuration(localView.Where(r => !r.IsTransferred).Select(r => r.Item), TimeSpan.FromMinutes(minutes));
            StatusText.Text = $"{value:0.##} 分に収まる {items.Count}件を選択しました。";
        }
        SelectLocalItems(items);
    }

    private static bool TryParsePositiveInt(string? text, out int value)
    {
        if (int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > 0)
        {
            return true;
        }
        value = 0;
        return false;
    }

    private static bool TryParsePositiveDouble(string? text, out double value)
    {
        var raw = text?.Trim() ?? string.Empty;
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
            double.TryParse(raw, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
        {
            if (!double.IsNaN(value) && !double.IsInfinity(value) && value > 0) return true;
        }
        value = 0;
        return false;
    }

    private void LocalRowCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox checkBox && checkBox.DataContext is LocalRow row)
        {
            if (row.IsTransferred)
            {
                checkBox.GetBindingExpression(CheckBox.IsCheckedProperty)?.UpdateTarget();
                return;
            }
            row.IsSelected = checkBox.IsChecked == true;
            var index = localView.IndexOf(row);
            if (index >= 0) localAnchor = index;
        }
    }

    private void LocalGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!isLoaded || suppressAnchor) return;
        if (LocalGrid.SelectedItem is LocalRow row)
        {
            var index = localView.IndexOf(row);
            if (index >= 0) localAnchor = index;
        }
    }

    private void LocalGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        if (!Enum.TryParse<MediaSortField>(e.Column.SortMemberPath, true, out var field)) return;
        if (settings.LocalSortField == field)
        {
            settings.LocalSortDirection = settings.LocalSortDirection == SortDirection.Ascending ? SortDirection.Descending : SortDirection.Ascending;
        }
        else
        {
            settings.LocalSortField = field;
            settings.LocalSortDirection = SortDirection.Ascending;
        }
        SaveSettings();
        SyncSortControls();
        ApplyLocalView();
    }

    private void LocalGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        var checkBox = FindAncestor<CheckBox>(source);
        dragStartOnCheckBox = checkBox is not null;
        localCheckDrag = null;
        var row = FindRow<LocalRow>(source);
        if (row is null)
        {
            mouseDownForDrag = false;
            return;
        }
        var index = localView.IndexOf(row);
        if (index < 0)
        {
            mouseDownForDrag = false;
            return;
        }
        if (checkBox is not null)
        {
            localAnchor = index;
            mouseDownForDrag = false;
            if (row.IsTransferred) return;
            dragStartPoint = e.GetPosition(LocalGrid);
            localCheckDrag = new CheckDragState(
                index,
                !row.IsSelected,
                localView.Select(r => r.IsSelected).ToArray());
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Shift && localAnchor >= 0)
        {
            e.Handled = true;
            mouseDownForDrag = false;
            RunBulk(() => RangeSelection.Apply(localView, localAnchor, index, true, (r, v) => r.IsSelected = v));
            suppressAnchor = true;
            try
            {
                LocalGrid.SelectedItem = row;
            }
            finally
            {
                suppressAnchor = false;
            }
            return;
        }
        localAnchor = index;
        dragStartPoint = e.GetPosition(LocalGrid);
        mouseDownForDrag = true;
    }

    private void LocalGrid_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (localCheckDrag is { } checkDrag)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndLocalCheckDrag();
                return;
            }
            if (!checkDrag.IsDragging)
            {
                var startPosition = e.GetPosition(LocalGrid);
                if (Math.Abs(startPosition.X - dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(startPosition.Y - dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
                {
                    return;
                }
                checkDrag.IsDragging = true;
                LocalGrid.CaptureMouse();
                ApplyLocalCheckDrag(checkDrag);
            }
            if (LocalGrid.InputHitTest(e.GetPosition(LocalGrid)) is DependencyObject hit)
            {
                var hitRow = FindRow<LocalRow>(hit);
                if (hitRow is not null)
                {
                    var hitIndex = localView.IndexOf(hitRow);
                    if (hitIndex >= 0 && hitIndex != checkDrag.CurrentIndex)
                    {
                        checkDrag.CurrentIndex = hitIndex;
                        ApplyLocalCheckDrag(checkDrag);
                    }
                }
            }
            e.Handled = true;
            return;
        }
        if (!mouseDownForDrag || dragStartOnCheckBox || e.LeftButton != MouseButtonState.Pressed) return;
        var position = e.GetPosition(LocalGrid);
        if (Math.Abs(position.X - dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(position.Y - dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }
        mouseDownForDrag = false;
        var rows = localView.Where(r => r.IsSelected).ToList();
        if (rows.Count == 0)
        {
            var row = FindRow<LocalRow>(e.OriginalSource as DependencyObject);
            if (row is not null) rows.Add(row);
        }
        if (rows.Count == 0) return;
        try
        {
            DragDrop.DoDragDrop(LocalGrid, new DataObject(LocalRowsFormat, rows), DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            log.Warn("ドラッグ開始に失敗しました: " + ex.Message);
        }
    }

    private void LocalGrid_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (localCheckDrag is { IsDragging: true })
        {
            e.Handled = true;
        }
        EndLocalCheckDrag();
    }

    private void ApplyLocalCheckDrag(CheckDragState state)
    {
        if (localView.Count == 0) return;
        var start = Math.Clamp(state.StartIndex, 0, localView.Count - 1);
        var end = Math.Clamp(state.CurrentIndex, 0, localView.Count - 1);
        var low = Math.Min(start, end);
        var high = Math.Max(start, end);
        RunBulk(() =>
        {
            for (var i = 0; i < localView.Count; i++)
            {
                var row = localView[i];
                if (row.IsTransferred) continue;
                var original = i < state.OriginalStates.Length && state.OriginalStates[i];
                row.IsSelected = i >= low && i <= high ? state.DesiredState : original;
            }
        });
    }

    private void EndLocalCheckDrag()
    {
        if (localCheckDrag?.IsDragging == true && LocalGrid.IsMouseCaptured)
        {
            LocalGrid.ReleaseMouseCapture();
        }
        localCheckDrag = null;
        dragStartOnCheckBox = false;
    }

    private void LocalGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.A)
        {
            e.Handled = true;
            RunBulk(() =>
            {
                foreach (var row in localView.Where(r => !r.IsTransferred)) row.IsSelected = true;
            });
            return;
        }
        var current = LocalGrid.SelectedItem as LocalRow;
        var currentIndex = current is null ? -1 : localView.IndexOf(current);
        if (e.Key == Key.Space && current is not null && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            localAnchor = currentIndex;
            if (!current.IsTransferred) current.IsSelected = !current.IsSelected;
            return;
        }
        if (e.Key is Key.Up or Key.Down && localView.Count > 0)
        {
            var delta = e.Key == Key.Down ? 1 : -1;
            var nextIndex = currentIndex < 0 ? 0 : Math.Clamp(currentIndex + delta, 0, localView.Count - 1);
            if (Keyboard.Modifiers == ModifierKeys.Shift && localAnchor >= 0)
            {
                e.Handled = true;
                RunBulk(() => RangeSelection.Apply(localView, localAnchor, nextIndex, true, (r, v) => r.IsSelected = v));
                suppressAnchor = true;
                try
                {
                    LocalGrid.SelectedIndex = nextIndex;
                }
                finally
                {
                    suppressAnchor = false;
                }
                LocalGrid.ScrollIntoView(localView[nextIndex]);
                return;
            }
            if (Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                suppressAnchor = true;
                try
                {
                    LocalGrid.SelectedIndex = nextIndex;
                }
                finally
                {
                    suppressAnchor = false;
                }
                localAnchor = nextIndex;
                LocalGrid.ScrollIntoView(localView[nextIndex]);
            }
        }
    }

    private void AddToQueue_Click(object sender, RoutedEventArgs e)
    {
        var selected = localView.Where(r => r.IsSelected).Select(r => r.Item).ToList();
        if (selected.Count == 0)
        {
            StatusText.Text = "転送キューに追加する項目を選択してください。";
            return;
        }
        EnqueueLocalItems(selected);
    }

    // ---------------------------------------------------------------------
    // Transfer queue
    // ---------------------------------------------------------------------

    private void EnqueueLocalItems(IEnumerable<LocalMediaItem> items)
    {
        var added = 0;
        var duplicate = 0;
        foreach (var item in items)
        {
            if (transferRows.Any(r => r.Item.Item.FullPath.Equals(item.FullPath, StringComparison.OrdinalIgnoreCase)))
            {
                duplicate++;
                continue;
            }
            var destination = MediaTransferService.BuildDestinationPath(settings, item);
            var transferItem = new TransferItem(item, destination);
            transferRows.Add(new TransferRow(transferItem));
            added++;
        }
        RenumberQueue();
        UpdateQueueUi();
        StatusText.Text = $"転送キューに {added}件追加しました。" +
                          (duplicate > 0 ? $"（既にキューにある {duplicate}件はスキップ）" : "");
        PlaylistCheckBox.IsEnabled = true;
    }

    private void RenumberQueue()
    {
        for (var i = 0; i < transferRows.Count; i++)
        {
            transferRows[i].Order = i + 1;
        }
    }

    private void UpdateTransferButtons()
    {
        var deviceBusyOrScanning = deviceBusy || discovering || transferRunning;
        StartTransferButton.IsEnabled = !deviceBusyOrScanning && transferRows.Any(r => r.Item.State is TransferItemState.Pending or TransferItemState.Cancelled);
        CancelTransferButton.IsEnabled = transferRunning && transferCts is { IsCancellationRequested: false };
        QueueRetryFailedButton.IsEnabled = !deviceBusyOrScanning && transferRows.Any(r => r.Item.State == TransferItemState.Failed);
        RefreshDeviceButton.IsEnabled = !deviceBusyOrScanning;
        DeviceRefreshButton.IsEnabled = !deviceBusyOrScanning;
        DeleteSelectedButton.IsEnabled = !deviceBusyOrScanning;
        DeleteRetryButton.IsEnabled = !deviceBusyOrScanning;
        CleanupPlaylistButton.IsEnabled = !deviceBusyOrScanning;
        RefreshPlaylistsButton.IsEnabled = !deviceBusyOrScanning && currentDevice is not null;
    }

    private void UpdateQueueUi()
    {
        var pending = transferRows.Where(r => r.Item.State is TransferItemState.Pending or TransferItemState.Cancelled).ToList();
        var pendingSize = pending.Sum(r => r.Item.Item.Size);
        var running = transferRows.Count(r => r.Item.State == TransferItemState.Running);
        var completed = transferRows.Count(r => r.Item.State == TransferItemState.Completed);
        var skipped = transferRows.Count(r => r.Item.State == TransferItemState.Skipped);
        var failed = transferRows.Count(r => r.Item.State == TransferItemState.Failed);
        var cancelled = transferRows.Count(r => r.Item.State == TransferItemState.Cancelled);

        var storageText = currentDevice is null
            ? "端末未接続"
            : deviceStorage is { IsKnown: true } st
                ? $"空き {DisplayFormat.Bytes(st.FreeBytes)} / 全体 {DisplayFormat.Bytes(st.CapacityBytes)}"
                : "空き容量不明";
        var capacityText = $"端末: {storageText} / 確保する空き {DisplayFormat.Bytes(settings.ReserveBytes)} / 転送予定 {pending.Count}件 {DisplayFormat.Bytes(pendingSize)}";
        if (currentDevice is not null && deviceStorage is { IsKnown: true } storage && pending.Count > 0)
        {
            var required = pendingSize + settings.ReserveBytes;
            capacityText += required <= storage.FreeBytes ? "  ✓ 空き容量内です" : "  ⚠ 空き容量を超える可能性があります";
        }
        QueueCapacityText.Text = capacityText;
        QueueSummaryText.Text = $"キュー {transferRows.Count}件（待機 {pending.Count - cancelled} / 転送中 {running} / 完了 {completed} / スキップ {skipped} / 失敗 {failed} / キャンセル {cancelled}）";
        UpdateTransferButtons();
    }

    private void StartTransfer_Click(object sender, RoutedEventArgs e)
    {
        _ = StartTransferAsync();
    }

    private async Task StartTransferAsync()
    {
        if (transferRunning || discovering) return;
        if (currentDevice is not null && deviceBusy)
        {
            StatusText.Text = "端末を処理中です。完了してから転送してください。";
            return;
        }
        if (currentDevice is null)
        {
            MessageBox.Show(this, "Garmin端末が見つかりません。\nUSB接続と端末のロック解除を確認して「端末を再検索」を押してください。", "端末未接続", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var targets = transferRows.Where(r => r.Item.State is TransferItemState.Pending or TransferItemState.Cancelled).ToList();
        if (targets.Count == 0)
        {
            var failed = transferRows.Count(r => r.Item.State == TransferItemState.Failed);
            StatusText.Text = failed > 0
                ? "転送できる項目がありません。失敗した項目は「失敗のみ再試行」で再試行できます。"
                : "転送する項目がありません。ローカルライブラリから選択してキューへ追加してください。";
            return;
        }

        var pendingBytes = targets.Sum(r => r.Item.Item.Size);
        if (deviceStorage is { IsKnown: true } storage)
        {
            var required = pendingBytes + settings.ReserveBytes;
            if (required > storage.FreeBytes)
            {
                var answer = MessageBox.Show(this,
                    $"端末の空き容量が不足する可能性があります。\n\n転送予定: {DisplayFormat.Bytes(pendingBytes)}\n確保する空き: {DisplayFormat.Bytes(settings.ReserveBytes)}\n端末の空き: {DisplayFormat.Bytes(storage.FreeBytes)}\n\n続行しますか？",
                    "空き容量", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes) return;
            }
        }
        await RunTransferAsync(targets, "転送");
    }

    private void CancelTransfer_Click(object sender, RoutedEventArgs e)
    {
        if (transferCts is null || !transferRunning) return;
        transferCts.Cancel();
        StatusText.Text = "キャンセルしています...";
        UpdateTransferButtons();
    }

    private async Task RunTransferAsync(IReadOnlyList<TransferRow> rows, string actionLabel)
    {
        if (transferRunning || discovering || deviceBusy || currentDevice is null || rows.Count == 0) return;
        transferRunning = true;
        transferCts = new CancellationTokenSource();
        UpdateTransferButtons();
        EnterBusy($"{actionLabel}を開始しています...");
        var targets = rows.ToList();
        try
        {
            var device = currentDevice;
            foreach (var row in targets)
            {
                row.Item.State = TransferItemState.Pending;
                row.Item.ErrorMessage = null;
                row.Item.Progress = 0;
                row.SyncFromItem();
            }

            var items = targets.Select(r => r.Item).ToList();
            var progress = new Progress<TransferProgress>(p =>
            {
                if (p.Index < 1 || p.Index > targets.Count) return;
                var row = targets[p.Index - 1];
                // Progress<T> callbacks are posted asynchronously; ignore any that
                // arrive after the item has already settled so the bar never regresses.
                if (row.Item.State != TransferItemState.Running) return;
                row.UpdateProgress(p.FileProgress);
                StatusText.Text = $"{actionLabel}中... {p.Index}/{p.Total} {p.FileName} ({Math.Round(p.FileProgress * 100)}%)";
            });

            var result = await transferService.TransferAsync(device, items, progress, transferCts.Token);
            foreach (var row in targets) row.SyncFromItem();

            log.Info($"{actionLabel}結果: 完了 {result.Completed} / スキップ {result.Skipped} / 失敗 {result.Failed} / キャンセル {result.Cancelled}");
            if (result.Failed > 0)
            {
                log.Warn(string.Join(" | ", targets.Where(r => r.Item.State == TransferItemState.Failed).Take(5)
                    .Select(r => $"{r.FileName}: {r.Item.ErrorMessage}")));
            }

            if (result.Cancelled)
            {
                StatusText.Text = $"{actionLabel}をキャンセルしました（完了 {result.Completed} / スキップ {result.Skipped} / 失敗 {result.Failed}）";
            }
            else if (result.Failed > 0)
            {
                StatusText.Text = $"{actionLabel}完了: 成功 {result.Completed} / スキップ {result.Skipped} / 失敗 {result.Failed}";
            }
            else
            {
                StatusText.Text = $"{actionLabel}完了: 成功 {result.Completed}件 / スキップ {result.Skipped}件";
            }

            if (result.Failed > 0)
            {
                var preview = string.Join("\n", targets.Where(r => r.Item.State == TransferItemState.Failed).Take(5)
                    .Select(r => $"{r.FileName}: {r.Item.ErrorMessage}"));
                MessageBox.Show(this,
                    $"{result.Failed}件の転送に失敗しました。\n\n{preview}\n\n失敗した項目は「失敗のみ再試行」で再試行できます。",
                    "転送結果", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            if (result.Completed + result.Skipped > 0 && currentDevice is not null)
            {
                ApplyTransferredItemsToDevice(device, targets);
                try
                {
                    await RefreshStorageAsync(device);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    log.Warn("転送後の空き容量取得に失敗しました: " + ex.Message);
                }
            }

            if (PlaylistCheckBox.IsChecked == true && result.Completed + result.Skipped > 0 && currentDevice is not null)
            {
                try
                {
                    await WriteGeneratedPlaylistAsync(transferCts.Token);
                    await RefreshPlaylistsAsync(device);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    log.Error("プレイリストの作成に失敗しました", ex);
                    StatusText.Text = "プレイリストの作成に失敗しました: " + ex.Message;
                    MessageBox.Show(this, "プレイリストの作成に失敗しました。\n\n" + ex.Message, "プレイリスト", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = $"{actionLabel}をキャンセルしました。";
            log.Info($"{actionLabel}をキャンセルしました");
        }
        catch (Exception ex)
        {
            log.Error($"{actionLabel}中にエラーが発生しました", ex);
            StatusText.Text = $"{actionLabel}でエラーが発生しました: " + ex.Message;
            MessageBox.Show(this, $"{actionLabel}でエラーが発生しました。\n\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            foreach (var row in targets)
            {
                try { row.SyncFromItem(); } catch (Exception) { }
            }
            transferRunning = false;
            transferCts?.Dispose();
            transferCts = null;
            ExitBusy();
            UpdateQueueUi();
        }
    }

    private void ApplyTransferredItemsToDevice(IMediaDevice device, IReadOnlyList<TransferRow> targets)
    {
        var transferred = targets
            .Where(r => r.Item.State is TransferItemState.Completed or TransferItemState.Skipped)
            .Select(r => r.Item)
            .ToList();
        if (transferred.Count == 0) return;

        var selected = deviceRows
            .Where(r => r.IsSelected)
            .Select(r => r.Item.DevicePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        deviceItems = MediaTransferService.MergeTransferredItems(deviceItems, transferred);
        deviceCache = deviceScanner.MergeCacheDocument(deviceCache, device.Descriptor.Id, deviceItems);
        deviceCacheStore.Save(deviceCache);
        BuildDeviceRows(deviceItems, selected);
        UpdateLocalTransferredFlags();
        log.Info($"端末一覧を転送結果で更新しました: {transferred.Count}件を反映（端末 {deviceItems.Count}件）");
    }

    private async Task WriteGeneratedPlaylistAsync(CancellationToken cancellationToken)
    {
        var device = currentDevice;
        if (device is null) return;
        var tracks = transferRows
            .Where(r => r.Item.State is TransferItemState.Completed or TransferItemState.Skipped)
            .Select(r => new PlaylistTrack(r.Item.DestinationPath, r.Item.Item.Title, r.Item.Item.Artist, r.Item.Item.Duration))
            .ToList();
        if (tracks.Count == 0) return;
        var playlistPath = PlaylistService.GetDefaultPlaylistPath(settings.PlaylistFileName);
        await playlistService.WritePlaylistAsync(device, playlistPath, tracks, tempDirectory, cancellationToken);
        StatusText.Text = $"プレイリスト {DevicePath.ToDisplayPath(playlistPath)} を作成しました（{tracks.Count}曲）";
        log.Info($"プレイリストを作成: {DevicePath.ToDisplayPath(playlistPath)} ({tracks.Count}曲)");
    }

    private async void RetryFailedQueue_Click(object sender, RoutedEventArgs e)
    {
        if (transferRunning || discovering) return;
        if (currentDevice is null)
        {
            MessageBox.Show(this, "端末が接続されていません。", "端末未接続", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (deviceBusy)
        {
            StatusText.Text = "端末を処理中です。完了してから再試行してください。";
            return;
        }
        var failed = transferRows.Where(r => r.Item.State == TransferItemState.Failed).ToList();
        if (failed.Count == 0)
        {
            StatusText.Text = "再試行する失敗項目はありません。";
            return;
        }
        foreach (var row in failed)
        {
            row.Item.ErrorMessage = null;
            row.Item.Progress = 0;
            row.Item.State = TransferItemState.Pending;
            row.SyncFromItem();
        }
        await RunTransferAsync(failed, "再試行");
    }

    private void QueueMoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (transferRunning) return;
        if (TransferGrid.SelectedItem is not TransferRow row) return;
        var index = transferRows.IndexOf(row);
        if (index <= 0) return;
        transferRows.Move(index, index - 1);
        RenumberQueue();
        TransferGrid.SelectedItem = row;
        TransferGrid.ScrollIntoView(row);
        UpdateQueueUi();
    }

    private void QueueMoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (transferRunning) return;
        if (TransferGrid.SelectedItem is not TransferRow row) return;
        var index = transferRows.IndexOf(row);
        if (index < 0 || index >= transferRows.Count - 1) return;
        transferRows.Move(index, index + 1);
        RenumberQueue();
        TransferGrid.SelectedItem = row;
        TransferGrid.ScrollIntoView(row);
        UpdateQueueUi();
    }

    private void QueueRemove_Click(object sender, RoutedEventArgs e)
    {
        RemoveSelectedQueueRow();
    }

    private void RemoveSelectedQueueRow()
    {
        if (transferRunning) return;
        if (TransferGrid.SelectedItem is not TransferRow row) return;
        transferRows.Remove(row);
        RenumberQueue();
        UpdateQueueUi();
    }

    private void QueueClearDone_Click(object sender, RoutedEventArgs e)
    {
        if (transferRunning) return;
        var done = transferRows.Where(r => r.Item.State is TransferItemState.Completed or TransferItemState.Skipped).ToList();
        if (done.Count == 0) return;
        foreach (var row in done) transferRows.Remove(row);
        RenumberQueue();
        UpdateQueueUi();
        StatusText.Text = $"完了済みの {done.Count}件をキューから削除しました。";
    }

    private void TransferGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && !transferRunning)
        {
            e.Handled = true;
            RemoveSelectedQueueRow();
        }
    }

    // ---------------------------------------------------------------------
    // Device
    // ---------------------------------------------------------------------

    private async void RefreshDevice_Click(object sender, RoutedEventArgs e)
    {
        await DiscoverDeviceAsync();
    }

    private async void DeviceRefresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshActiveDeviceAsync();
    }

    private async Task RefreshActiveDeviceAsync()
    {
        if (currentDevice is null)
        {
            await DiscoverDeviceAsync();
        }
        else
        {
            await RefreshDeviceAsync();
        }
    }

    private async Task DiscoverDeviceAsync()
    {
        if (discovering || deviceBusy || transferRunning) return;
        discovering = true;
        UpdateTransferButtons();
        EnterBusy("Garmin端末を検索しています...");
        try
        {
            await ClearDeviceStateAsync("端末 未接続");
            var found = await deviceProvider.DiscoverDevicesAsync(operationCts?.Token ?? CancellationToken.None);
            if (found.Count == 0)
            {
                StatusText.Text = "Garmin端末が見つかりません。USB接続と端末のロック解除を確認し、Garmin Expressやエクスプローラーが端末を使用中なら終了して「端末を再検索」を押してください。";
                log.Info("Garmin端末が見つかりませんでした");
                return;
            }
            currentDevice = found[0];
            for (var i = 1; i < found.Count; i++)
            {
                try { await found[i].DisposeAsync(); } catch (Exception) { }
            }
            var descriptor = currentDevice.Descriptor;
            DeviceStatusText.Text = $"{descriptor.DisplayName} 接続済み";
            DeviceDot.Fill = ConnectedBrush;
            log.Info($"端末に接続しました: {descriptor.DisplayName} (ID={descriptor.Id}, IsGarmin={descriptor.IsGarmin})");
            await RefreshStorageAsync(currentDevice);
            await RefreshDeviceCoreAsync(null);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (currentDevice is not null)
            {
                await HandleDeviceLostAsync(ex, "端末の検索", false);
            }
            else
            {
                log.Error("端末の検索に失敗しました", ex);
                await ClearDeviceStateAsync("端末 未接続");
                StatusText.Text = "端末の検索に失敗しました: " + ex.Message;
            }
        }
        finally
        {
            discovering = false;
            ExitBusy();
        }
    }

    private async Task RefreshDeviceAsync()
    {
        if (currentDevice is null || deviceBusy || discovering || transferRunning) return;
        deviceBusy = true;
        UpdateTransferButtons();
        EnterBusy("端末のメディアを更新しています...");
        try
        {
            await RefreshDeviceCoreAsync(null);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await HandleDeviceLostAsync(ex, "端末の更新", false);
        }
        finally
        {
            deviceBusy = false;
            ExitBusy();
        }
    }

    private async Task RefreshDeviceCoreAsync(HashSet<string>? restoreSelection)
    {
        var device = currentDevice ?? throw new InvalidOperationException("端末が接続されていません。");
        var scanId = ++deviceScanGeneration;
        var progress = new Progress<DeviceScanProgress>(p =>
        {
            if (scanId != deviceScanGeneration) return;
            if (p.Total > 0)
            {
                StatusText.Text = $"端末をスキャン中... {p.Processed}/{p.Total} {p.CurrentFile}";
            }
        });
        var result = await deviceScanner.ScanAsync(device, deviceCache, progress, operationCts?.Token ?? CancellationToken.None);
        deviceCache = deviceScanner.MergeCacheDocument(deviceCache, device.Descriptor.Id, result.Items);
        deviceCacheStore.Save(deviceCache);
        deviceItems = result.Items.ToList();
        BuildDeviceRows(deviceItems, restoreSelection);
        UpdateLocalTransferredFlags();
        await RefreshStorageAsync(device);
        await RefreshPlaylistsAsync(device);

        var message = $"端末: {result.Items.Count}件（新規 {result.Added} / 更新 {result.Updated} / 変更なし {result.Unchanged} / 削除 {result.Removed}）" +
                      (result.Errors.Count > 0 ? $"  エラー {result.Errors.Count}件" : "");
        deviceScanGeneration++;
        StatusText.Text = message;
        log.Info(message + $" device={device.Descriptor.DisplayName}");
        if (result.Errors.Count > 0)
        {
            log.Warn("端末スキャンのエラー: " + string.Join(" | ", result.Errors.Take(5).Select(err => $"{err.Path}: {err.Message}")));
        }
    }

    private async Task RefreshStorageAsync(IMediaDevice device)
    {
        var storages = await device.GetStorageAsync(operationCts?.Token ?? CancellationToken.None);
        deviceStorage = storages.FirstOrDefault(s => s.IsKnown) ?? storages.FirstOrDefault();
        UpdateStorageUi();
        UpdateQueueUi();
    }

    private void UpdateStorageUi()
    {
        var connected = currentDevice is not null;
        if (connected && deviceStorage is { IsKnown: true } storage)
        {
            var capacity = storage.CapacityBytes;
            var free = Math.Clamp(storage.FreeBytes, 0L, capacity);
            var used = capacity - free;
            var music = Math.Clamp(deviceItems.Sum(i => i.Size), 0L, used);
            var other = used - music;

            var storageDescription = $"端末の空き容量: {DisplayFormat.Bytes(free)} / 全体 {DisplayFormat.Bytes(capacity)}（確保 {DisplayFormat.Bytes(settings.ReserveBytes)}）";
            var legend = $"音楽 {DisplayFormat.Bytes(music)} / その他 {DisplayFormat.Bytes(other)} / 空き {DisplayFormat.Bytes(free)}";
            DeviceStorageText.Text = storageDescription;
            LocalStorageText.Text = storageDescription;
            DeviceStorageLegendText.Text = legend;
            FooterStorageText.Text = $"端末 空き {DisplayFormat.Bytes(free)} / {DisplayFormat.Bytes(capacity)}";
            FooterStorageBar.ToolTip = legend;

            DeviceStorageBar.CapacityBytes = capacity;
            DeviceStorageBar.FreeBytes = free;
            DeviceStorageBar.MusicBytes = music;
            LocalStorageBar.CapacityBytes = capacity;
            LocalStorageBar.FreeBytes = free;
            LocalStorageBar.MusicBytes = music;
            FooterStorageBar.CapacityBytes = capacity;
            FooterStorageBar.FreeBytes = free;
            FooterStorageBar.MusicBytes = music;
            UpdateLocalStorageSelection(localRows.Where(r => r.IsSelected).Sum(r => r.Item.Size));
            return;
        }

        DeviceStorageBar.CapacityBytes = 0;
        DeviceStorageBar.FreeBytes = 0;
        DeviceStorageBar.MusicBytes = 0;
        LocalStorageBar.CapacityBytes = 0;
        LocalStorageBar.FreeBytes = 0;
        LocalStorageBar.MusicBytes = 0;
        FooterStorageBar.CapacityBytes = 0;
        FooterStorageBar.FreeBytes = 0;
        FooterStorageBar.MusicBytes = 0;
        DeviceStorageLegendText.Text = string.Empty;
        LocalStorageBar.SelectedBytes = 0;
        LocalStorageLegendText.Text = string.Empty;
        LocalStorageBar.ToolTip = null;
        FooterStorageBar.ToolTip = "端末の保存容量: 青=音楽 / グレー=その他の使用量 / 薄灰=空き";

        if (!connected)
        {
            DeviceStorageText.Text = "端末の空き容量: 端末未接続";
            LocalStorageText.Text = "端末の空き容量: 端末未接続";
            FooterStorageText.Text = "端末未接続";
        }
        else if (deviceStorage is null)
        {
            DeviceStorageText.Text = "端末の空き容量を取得できませんでした";
            LocalStorageText.Text = "端末の空き容量を取得できませんでした";
            FooterStorageText.Text = "空き容量を取得できません";
        }
        else
        {
            DeviceStorageText.Text = "端末の空き容量は不明です";
            LocalStorageText.Text = "端末の空き容量は不明です";
            FooterStorageText.Text = "空き容量不明";
        }
    }

    private async Task RefreshPlaylistsAsync(IMediaDevice device)
    {
        devicePlaylists = await playlistService.ReadPlaylistsAsync(device, tempDirectory, operationCts?.Token ?? CancellationToken.None);
        danglingReferences = PlaylistService.FindDangling(devicePlaylists, deviceItems.Select(i => i.DevicePath));
        if (danglingReferences.Count > 0)
        {
            var count = danglingReferences.Sum(d => d.Entries.Count);
            PlaylistBannerText.Text = $"プレイリストに存在しないファイルへの参照が {count}件 あります（{danglingReferences.Count}個のプレイリスト）。";
            PlaylistBanner.Visibility = Visibility.Visible;
        }
        else
        {
            PlaylistBanner.Visibility = Visibility.Collapsed;
        }
        BuildPlaylistRows();
    }

    private async Task ReloadPlaylistsAsync()
    {
        if (currentDevice is null || deviceBusy || discovering || transferRunning) return;
        deviceBusy = true;
        UpdateTransferButtons();
        EnterBusy("プレイリストを読み込んでいます...");
        try
        {
            await RefreshPlaylistsAsync(currentDevice);
            StatusText.Text = devicePlaylists.Count == 0
                ? "端末にプレイリストが見つかりませんでした。"
                : $"端末のプレイリストを {devicePlaylists.Count}件読み込みました。";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await HandleDeviceLostAsync(ex, "プレイリストの読み込み", false);
        }
        finally
        {
            deviceBusy = false;
            ExitBusy();
        }
    }

    private async void RefreshPlaylists_Click(object sender, RoutedEventArgs e)
    {
        await ReloadPlaylistsAsync();
    }

    private void BuildPlaylistRows(string? preferredPlaylistPath = null)
    {
        var selectedPath = preferredPlaylistPath
            ?? (PlaylistList.SelectedItem as PlaylistRow)?.Playlist.PlaylistPath;
        var existing = BuildDeviceItemIndex();
        var rows = devicePlaylists
            .OrderBy(p => DevicePath.ToDisplayPath(p.PlaylistPath), StringComparer.OrdinalIgnoreCase)
            .Select(p => new PlaylistRow(
                p,
                p.Entries.Count(e => !existing.ContainsKey(DevicePath.Normalize(e.ResolvedDevicePath)))))
            .ToList();

        playlistSelectionSuppress = true;
        try
        {
            PlaylistList.ItemsSource = rows;
            var selected = rows.FirstOrDefault(r =>
                    string.Equals(r.Playlist.PlaylistPath, selectedPath, StringComparison.OrdinalIgnoreCase))
                ?? rows.FirstOrDefault();
            PlaylistList.SelectedItem = selected;
        }
        finally
        {
            playlistSelectionSuppress = false;
        }
        UpdatePlaylistEntries();
    }

    private Dictionary<string, DeviceMediaItem> BuildDeviceItemIndex()
    {
        var index = new Dictionary<string, DeviceMediaItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in deviceItems)
        {
            index.TryAdd(DevicePath.Normalize(item.DevicePath), item);
        }
        return index;
    }

    private void PlaylistList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (playlistSelectionSuppress) return;
        UpdatePlaylistEntries();
    }

    private void UpdatePlaylistEntries()
    {
        if (PlaylistList.SelectedItem is not PlaylistRow playlistRow)
        {
            PlaylistEntryGrid.ItemsSource = null;
            PlaylistSummaryText.Text = currentDevice is null
                ? "端末未接続"
                : devicePlaylists.Count == 0
                    ? "端末にプレイリストが見つかりませんでした。"
                    : "プレイリストを選択してください。";
            return;
        }

        var index = BuildDeviceItemIndex();
        var entries = new List<PlaylistEntryRow>(playlistRow.Playlist.Entries.Count);
        for (var i = 0; i < playlistRow.Playlist.Entries.Count; i++)
        {
            var entry = playlistRow.Playlist.Entries[i];
            index.TryGetValue(DevicePath.Normalize(entry.ResolvedDevicePath), out var item);
            entries.Add(new PlaylistEntryRow(i + 1, entry, item));
        }
        PlaylistEntryGrid.ItemsSource = entries;
        var missing = entries.Count(e => !e.Exists);
        PlaylistSummaryText.Text = $"プレイリスト: {playlistRow.PlaylistPathDisplay} / {entries.Count}曲 / 欠落 {missing}件";
    }

    private void BuildDeviceRows(IReadOnlyList<DeviceMediaItem> items, HashSet<string>? selectionToRestore)
    {
        var selected = selectionToRestore ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<DeviceRow>(items.Count);
        foreach (var item in items)
        {
            var row = new DeviceRow(item) { IsSelected = selected.Contains(item.DevicePath) };
            row.PropertyChanged += DeviceRow_PropertyChanged;
            rows.Add(row);
        }
        deviceRows = rows;
        PopulateDeviceGroupFilter();
        deviceAnchor = -1;
        ApplyDeviceView();
    }

    private void PopulateDeviceGroupFilter()
    {
        var previous = DeviceGroupFilter.SelectedItem as string;
        var groups = deviceRows.Select(r => r.Item.GroupKey)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(g => g, NaturalStringComparer.Instance)
            .ToList();
        var items = new List<string> { AllGroupsLabel };
        items.AddRange(groups);

        deviceGroupSuppress = true;
        try
        {
            DeviceGroupFilter.ItemsSource = items;
            if (previous is not null && items.Contains(previous, StringComparer.CurrentCultureIgnoreCase))
            {
                DeviceGroupFilter.SelectedItem = previous;
            }
            else
            {
                DeviceGroupFilter.SelectedIndex = 0;
            }
        }
        finally
        {
            deviceGroupSuppress = false;
        }
    }

    private void DeviceRow_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (suppressSummary) return;
        if (e.PropertyName == nameof(DeviceRow.IsSelected))
        {
            RefreshSummaries();
        }
    }

    private void ApplyDeviceView()
    {
        IEnumerable<DeviceRow> query = deviceRows;
        var kind = GetKindFilter(DeviceKindFilter);
        if (kind != MediaKind.Unknown)
        {
            query = query.Where(r => r.Item.Kind == kind);
        }
        var group = DeviceGroupFilter.SelectedItem as string;
        if (!string.IsNullOrEmpty(group) && group != AllGroupsLabel)
        {
            query = query.Where(r => string.Equals(r.Item.GroupKey, group, StringComparison.CurrentCultureIgnoreCase));
        }
        var terms = ParseSearchTerms(DeviceSearchBox.Text);
        if (terms.Length > 0)
        {
            query = query.Where(r => MatchesSearch(r.Item, terms));
        }

        var byItem = query.ToDictionary(r => r.Item);
        var sorted = MediaSorter.Sort(byItem.Keys, settings.DeviceSortField, settings.DeviceSortDirection);
        deviceView = sorted.Select(i => byItem[i]).ToList();
        DeviceGrid.ItemsSource = deviceView;
        deviceAnchor = -1;
        UpdateSortIndicators(DeviceGrid, settings.DeviceSortField, settings.DeviceSortDirection);
        RefreshSummaries();
    }

    private void DeviceSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!isLoaded) return;
        ApplyDeviceView();
    }

    private void DeviceKindFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!isLoaded) return;
        ApplyDeviceView();
    }

    private void DeviceGroupFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!isLoaded || deviceGroupSuppress) return;
        ApplyDeviceView();
    }

    private void DeviceGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        if (!Enum.TryParse<MediaSortField>(e.Column.SortMemberPath, true, out var field)) return;
        if (settings.DeviceSortField == field)
        {
            settings.DeviceSortDirection = settings.DeviceSortDirection == SortDirection.Ascending ? SortDirection.Descending : SortDirection.Ascending;
        }
        else
        {
            settings.DeviceSortField = field;
            settings.DeviceSortDirection = SortDirection.Ascending;
        }
        SaveSettings();
        SyncSortControls();
        ApplyDeviceView();
    }

    private void DeviceRowCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox checkBox && checkBox.DataContext is DeviceRow row)
        {
            row.IsSelected = checkBox.IsChecked == true;
            var index = deviceView.IndexOf(row);
            if (index >= 0) deviceAnchor = index;
        }
    }

    private void DeviceGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!isLoaded || suppressAnchor) return;
        if (DeviceGrid.SelectedItem is DeviceRow row)
        {
            var index = deviceView.IndexOf(row);
            if (index >= 0) deviceAnchor = index;
        }
    }

    private void DeviceGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        deviceCheckDrag = null;
        var source = e.OriginalSource as DependencyObject;
        var row = FindRow<DeviceRow>(source);
        if (row is null) return;
        var index = deviceView.IndexOf(row);
        if (index < 0) return;
        if (FindAncestor<CheckBox>(source) is not null)
        {
            deviceAnchor = index;
            dragStartPoint = e.GetPosition(DeviceGrid);
            deviceCheckDrag = new CheckDragState(
                index,
                !row.IsSelected,
                deviceView.Select(r => r.IsSelected).ToArray());
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Shift && deviceAnchor >= 0)
        {
            e.Handled = true;
            RunBulk(() => RangeSelection.Apply(deviceView, deviceAnchor, index, true, (r, v) => r.IsSelected = v));
            suppressAnchor = true;
            try
            {
                DeviceGrid.SelectedItem = row;
            }
            finally
            {
                suppressAnchor = false;
            }
            return;
        }
        deviceAnchor = index;
    }

    private void DeviceGrid_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (deviceCheckDrag is not { } checkDrag || e.LeftButton != MouseButtonState.Pressed) return;
        if (!checkDrag.IsDragging)
        {
            var startPosition = e.GetPosition(DeviceGrid);
            if (Math.Abs(startPosition.X - dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(startPosition.Y - dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }
            checkDrag.IsDragging = true;
            DeviceGrid.CaptureMouse();
            ApplyDeviceCheckDrag(checkDrag);
        }
        if (DeviceGrid.InputHitTest(e.GetPosition(DeviceGrid)) is DependencyObject hit)
        {
            var hitRow = FindRow<DeviceRow>(hit);
            if (hitRow is not null)
            {
                var hitIndex = deviceView.IndexOf(hitRow);
                if (hitIndex >= 0 && hitIndex != checkDrag.CurrentIndex)
                {
                    checkDrag.CurrentIndex = hitIndex;
                    ApplyDeviceCheckDrag(checkDrag);
                }
            }
        }
        e.Handled = true;
    }

    private void DeviceGrid_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (deviceCheckDrag is { IsDragging: true })
        {
            e.Handled = true;
        }
        EndDeviceCheckDrag();
    }

    private void ApplyDeviceCheckDrag(CheckDragState state)
    {
        if (deviceView.Count == 0) return;
        var start = Math.Clamp(state.StartIndex, 0, deviceView.Count - 1);
        var end = Math.Clamp(state.CurrentIndex, 0, deviceView.Count - 1);
        var low = Math.Min(start, end);
        var high = Math.Max(start, end);
        RunBulk(() =>
        {
            for (var i = 0; i < deviceView.Count; i++)
            {
                var original = i < state.OriginalStates.Length && state.OriginalStates[i];
                deviceView[i].IsSelected = i >= low && i <= high ? state.DesiredState : original;
            }
        });
    }

    private void EndDeviceCheckDrag()
    {
        if (deviceCheckDrag?.IsDragging == true && DeviceGrid.IsMouseCaptured)
        {
            DeviceGrid.ReleaseMouseCapture();
        }
        deviceCheckDrag = null;
    }

    private void DeviceGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.A)
        {
            e.Handled = true;
            RunBulk(() =>
            {
                foreach (var row in deviceView) row.IsSelected = true;
            });
            return;
        }
        var current = DeviceGrid.SelectedItem as DeviceRow;
        var currentIndex = current is null ? -1 : deviceView.IndexOf(current);
        if (e.Key == Key.Space && current is not null && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            deviceAnchor = currentIndex;
            current.IsSelected = !current.IsSelected;
            return;
        }
        if (e.Key is Key.Up or Key.Down && deviceView.Count > 0)
        {
            var delta = e.Key == Key.Down ? 1 : -1;
            var nextIndex = currentIndex < 0 ? 0 : Math.Clamp(currentIndex + delta, 0, deviceView.Count - 1);
            if (Keyboard.Modifiers == ModifierKeys.Shift && deviceAnchor >= 0)
            {
                e.Handled = true;
                RunBulk(() => RangeSelection.Apply(deviceView, deviceAnchor, nextIndex, true, (r, v) => r.IsSelected = v));
                suppressAnchor = true;
                try
                {
                    DeviceGrid.SelectedIndex = nextIndex;
                }
                finally
                {
                    suppressAnchor = false;
                }
                DeviceGrid.ScrollIntoView(deviceView[nextIndex]);
                return;
            }
            if (Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                suppressAnchor = true;
                try
                {
                    DeviceGrid.SelectedIndex = nextIndex;
                }
                finally
                {
                    suppressAnchor = false;
                }
                deviceAnchor = nextIndex;
                DeviceGrid.ScrollIntoView(deviceView[nextIndex]);
            }
        }
    }

    private void DeviceSelectAll_Click(object sender, RoutedEventArgs e)
    {
        RunBulk(() => { foreach (var row in deviceView) row.IsSelected = true; });
    }

    private void DeviceClearSelection_Click(object sender, RoutedEventArgs e)
    {
        RunBulk(() => { foreach (var row in deviceRows) row.IsSelected = false; });
    }

    private void DeviceSelectFirst_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParsePositiveInt(DeviceFirstNBox.Text, out var count))
        {
            StatusText.Text = "件数は 1 以上の整数で入力してください。";
            return;
        }
        var items = SelectionPolicy.First(deviceView.Select(r => r.Item), count);
        SelectDeviceItems(items);
        StatusText.Text = $"先頭 {items.Count}件を選択しました。";
    }

    private void DeviceSelectGroup_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceGrid.SelectedItem is not DeviceRow selected)
        {
            StatusText.Text = "同じアーティスト/番組を選択したい行を先にクリックしてください。";
            return;
        }
        var key = selected.Item.GroupKey;
        var matched = deviceView.Where(r => string.Equals(r.Item.GroupKey, key, StringComparison.CurrentCultureIgnoreCase)).ToList();
        RunBulk(() =>
        {
            foreach (var row in deviceRows) row.IsSelected = false;
            foreach (var row in matched) row.IsSelected = true;
        });
        StatusText.Text = $"「{key}」の {matched.Count}件を選択しました。";
    }

    private void SelectDeviceItems(IReadOnlyCollection<DeviceMediaItem> items)
    {
        var chosen = items.ToHashSet();
        RunBulk(() =>
        {
            foreach (var row in deviceRows) row.IsSelected = chosen.Contains(row.Item);
        });
    }

    private async void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        if (deviceBusy || discovering || transferRunning || currentDevice is null)
        {
            StatusText.Text = "端末が接続されていないか、端末を処理中です。";
            return;
        }
        var rows = deviceView.Where(r => r.IsSelected).ToList();
        if (rows.Count == 0)
        {
            StatusText.Text = "端末から削除する項目を選択してください。";
            return;
        }
        var items = rows.Select(r => r.Item).ToList();
        var summary = SelectionPolicy.Summarize(items);
        var preview = string.Join("\n", items.Take(8).Select(i => $"{i.Title}（{DisplayFormat.Bytes(i.Size)}）"));
        if (items.Count > 8) preview += $"\n... 他 {items.Count - 8}件";
        var message = $"端末から {items.Count}件（{DisplayFormat.Bytes(summary.TotalSize)}）を削除します。\n" +
                      "PC上の元ファイルとライブラリの登録は削除されません。\n\n" +
                      preview + "\n\n削除しますか？";
        var answer = MessageBox.Show(this, message, "端末から削除", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        await DeleteDeviceItemsAsync(items, "端末から削除");
    }

    private async void DeleteRetry_Click(object sender, RoutedEventArgs e)
    {
        if (lastFailedDeletion.Count == 0) return;
        if (currentDevice is null || deviceBusy || discovering || transferRunning)
        {
            StatusText.Text = "端末が接続されていないか、端末を処理中です。";
            return;
        }
        await DeleteDeviceItemsAsync(lastFailedDeletion.ToList(), "失敗分の再削除");
    }

    private async Task DeleteDeviceItemsAsync(IReadOnlyList<DeviceMediaItem> items, string label)
    {
        if (currentDevice is null || deviceBusy || discovering || transferRunning || items.Count == 0) return;
        deviceBusy = true;
        UpdateTransferButtons();
        EnterBusy($"{label}を実行しています...");
        try
        {
            var device = currentDevice;
            var progress = new Progress<DeletionProgress>(p =>
            {
                StatusText.Text = $"{label}中... {p.Processed}/{p.Total} {p.CurrentFile}";
            });
            var outcomes = await deletionService.DeleteAsync(device, items, progress, operationCts?.Token ?? CancellationToken.None);
            var success = outcomes.Count(o => o.Success);
            var failedItems = outcomes.Where(o => !o.Success).Select(o => o.Item).ToList();
            lastFailedDeletion = failedItems;
            DeleteRetryButton.Visibility = failedItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            log.Info($"{label}: 成功 {success}件 / 失敗 {failedItems.Count}件");
            if (failedItems.Count > 0)
            {
                log.Warn("削除に失敗: " + string.Join(" | ", outcomes.Where(o => !o.Success).Take(5).Select(o => $"{o.Item.FileName}: {o.Error}")));
            }

            var restore = failedItems.Select(i => i.DevicePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            await RefreshDeviceCoreAsync(restore);

            StatusText.Text = $"{label}: 成功 {success}件 / 失敗 {failedItems.Count}件" +
                              (failedItems.Count > 0 ? "（失敗分は「失敗分のみ再削除」で再試行できます）" : "");
            if (failedItems.Count > 0)
            {
                var preview = string.Join("\n", outcomes.Where(o => !o.Success).Take(5).Select(o => $"{o.Item.FileName}: {o.Error}"));
                MessageBox.Show(this, $"{failedItems.Count}件の削除に失敗しました。\n\n{preview}", "削除結果", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            await HandleDeviceLostAsync(ex, label, true);
        }
        finally
        {
            deviceBusy = false;
            ExitBusy();
        }
    }

    private async void CleanupPlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (currentDevice is null || deviceBusy || discovering || transferRunning || danglingReferences.Count == 0) return;
        var total = danglingReferences.Sum(d => d.Entries.Count);
        var answer = MessageBox.Show(this,
            $"プレイリストから、存在しないファイルへの参照 {total}件 を削除します。\n（端末上の音声ファイルは削除しません）\n\n続行しますか？",
            "プレイリストの整理", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        deviceBusy = true;
        UpdateTransferButtons();
        EnterBusy("プレイリストを整理しています...");
        try
        {
            var device = currentDevice;
            var updated = 0;
            foreach (var dangling in danglingReferences)
            {
                var playlist = devicePlaylists.FirstOrDefault(p =>
                    p.PlaylistPath.Equals(dangling.PlaylistPath, StringComparison.OrdinalIgnoreCase));
                if (playlist is null) continue;
                var paths = dangling.Entries.Select(e => e.ResolvedDevicePath).ToList();
                var newText = PlaylistService.RemoveEntries(playlist.Text, playlist.PlaylistPath, paths);
                await playlistService.WriteTextAsync(device, playlist.PlaylistPath, newText, tempDirectory, operationCts?.Token ?? CancellationToken.None);
                updated++;
            }
            await RefreshPlaylistsAsync(device);
            StatusText.Text = $"プレイリスト {updated}個から参照 {total}件を削除しました。";
            log.Info($"プレイリスト整理: {updated}個 / {total}件");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            log.Error("プレイリストの整理に失敗しました", ex);
            StatusText.Text = "プレイリストの整理に失敗しました: " + ex.Message;
            MessageBox.Show(this, "プレイリストの整理に失敗しました。\n\n" + ex.Message, "プレイリスト", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            deviceBusy = false;
            ExitBusy();
        }
    }

    private async Task ClearDeviceStateAsync(string statusText)
    {
        await DisposeCurrentDeviceAsync();
        deviceItems = new List<DeviceMediaItem>();
        deviceStorage = null;
        devicePlaylists = Array.Empty<DevicePlaylist>();
        danglingReferences = Array.Empty<PlaylistDanglingReferences>();
        lastFailedDeletion = new List<DeviceMediaItem>();
        DeleteRetryButton.Visibility = Visibility.Collapsed;
        BuildDeviceRows(deviceItems, null);
        UpdateStorageUi();
        PlaylistBanner.Visibility = Visibility.Collapsed;
        BuildPlaylistRows();
        DeviceDot.Fill = DisconnectedBrush;
        DeviceStatusText.Text = statusText;
        UpdateLocalTransferredFlags();
        UpdateQueueUi();
    }

    private async Task DisposeCurrentDeviceAsync()
    {
        var device = currentDevice;
        currentDevice = null;
        if (device is null) return;
        try
        {
            await Task.Run(() =>
            {
                try { device.Dispose(); } catch (Exception) { }
            });
        }
        catch (Exception)
        {
        }
    }

    private async Task HandleDeviceLostAsync(Exception ex, string context, bool showDialog)
    {
        log.Error($"{context}中に端末との接続が失われました", ex);
        if (transferRunning)
        {
            try { transferCts?.Cancel(); } catch (ObjectDisposedException) { }
        }
        await ClearDeviceStateAsync("端末 未接続");
        StatusText.Text = $"{context}中に端末との接続が切れました。USB接続とロック解除を確認し、「端末を再検索」を押してください。";
        if (showDialog)
        {
            MessageBox.Show(this,
                $"端末との接続が切れました。\n\n{context}: {ex.Message}\n\nUSBケーブルと端末のロック解除を確認して「端末を再検索」を押してください。",
                "端末の接続", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------------------------------------------------------------------
    // Drag and drop
    // ---------------------------------------------------------------------

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        var data = e.Data;
        if (data.GetDataPresent(LocalRowsFormat) || data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Handled) return;
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            e.Handled = true;
            var folders = CollectLibraryFolders(paths);
            if (folders.Count > 0)
            {
                await AddLibraryFoldersAsync(folders);
            }
        }
    }

    private static List<string> CollectLibraryFolders(IEnumerable<string> paths)
    {
        var folders = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    folders.Add(path);
                }
                else if (File.Exists(path) && MediaFileTypes.IsAudioFile(path))
                {
                    var dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir)) folders.Add(dir);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
            }
        }
        return folders.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void TransferGrid_DragOver(object sender, DragEventArgs e)
    {
        var data = e.Data;
        if (data.GetDataPresent(LocalRowsFormat) || data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private async void TransferGrid_Drop(object sender, DragEventArgs e)
    {
        if (e.Handled) return;
        e.Handled = true;
        try
        {
            if (e.Data.GetData(LocalRowsFormat) is List<LocalRow> rows && rows.Count > 0)
            {
                EnqueueLocalItems(rows.Select(r => r.Item));
                return;
            }
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            {
                var toQueue = new List<LocalMediaItem>();
                var folders = new List<string>();
                foreach (var path in paths)
                {
                    try
                    {
                        if (Directory.Exists(path))
                        {
                            folders.Add(path);
                        }
                        else if (File.Exists(path) && MediaFileTypes.IsAudioFile(path))
                        {
                            var info = new FileInfo(path);
                            if (!info.Exists) continue;
                            AudioMetadata metadata;
                            var loaded = true;
                            try
                            {
                                metadata = await metadataReader.ReadAsync(info.FullName, operationCts?.Token ?? CancellationToken.None);
                            }
                            catch (OperationCanceledException)
                            {
                                throw;
                            }
                            catch (Exception ex) when (ex is not OutOfMemoryException)
                            {
                                metadata = new AudioMetadata();
                                loaded = false;
                                log.Warn($"タグを読めませんでした: {info.FullName}: {ex.Message}");
                            }
                            toQueue.Add(LocalMediaItem.Create(info.FullName, info.Name, info.Length, info.LastWriteTimeUtc, metadata, loaded));
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                    {
                        log.Warn($"ドロップされたファイルを処理できませんでした: {path}: {ex.Message}");
                    }
                }
                if (toQueue.Count > 0) EnqueueLocalItems(toQueue);
                var addedFolders = CollectLibraryFolders(folders);
                if (addedFolders.Count > 0) await AddLibraryFoldersAsync(addedFolders);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            log.Error("ドロップされた項目の処理に失敗しました", ex);
            StatusText.Text = "ドロップされた項目を処理できませんでした: " + ex.Message;
        }
    }

    // ---------------------------------------------------------------------
    // Shared helpers
    // ---------------------------------------------------------------------

    private void RunBulk(Action action)
    {
        var previous = suppressSummary;
        suppressSummary = true;
        try
        {
            action();
        }
        finally
        {
            suppressSummary = previous;
        }
        RefreshSummaries();
    }

    private void RefreshSummaries()
    {
        UpdateLocalSummary();
        UpdateDeviceSummary();
        UpdateQueueUi();
    }

    private void UpdateLocalSummary()
    {
        var selected = localRows.Where(r => r.IsSelected).Select(r => r.Item).ToList();
        var summary = SelectionPolicy.Summarize(selected);
        var unknown = summary.UnknownDurationCount > 0 ? $"（時間不明 {summary.UnknownDurationCount}件）" : "";
        var duplicateCount = localRows.Count(r => r.IsDuplicate);
        LocalSummaryText.Text =
            $"表示 {localView.Count}件 / 全 {localRows.Count}件 / 選択 {summary.Count}件" +
            $"  選択合計 {DisplayFormat.TotalDuration(summary.TotalDuration)}{unknown} / {DisplayFormat.Bytes(summary.TotalSize)}" +
            (duplicateCount > 0 ? $" / 重複 {duplicateCount}件" : "");
        UpdateLocalStorageSelection(summary.TotalSize);
    }

    private void UpdateLocalStorageSelection(long selectedBytes)
    {
        LocalStorageBar.SelectedBytes = selectedBytes;
        if (currentDevice is null || deviceStorage is not { IsKnown: true } storage) return;
        var capacity = storage.CapacityBytes;
        var free = Math.Clamp(storage.FreeBytes, 0L, capacity);
        var used = capacity - free;
        var music = Math.Clamp(deviceItems.Sum(i => i.Size), 0L, used);
        var other = used - music;
        var legend = $"音楽 {DisplayFormat.Bytes(music)} / その他 {DisplayFormat.Bytes(other)} / 空き {DisplayFormat.Bytes(free)}";
        if (selectedBytes > 0) legend += $" / 選択 {DisplayFormat.Bytes(selectedBytes)}";
        LocalStorageLegendText.Text = legend;
        LocalStorageBar.ToolTip = $"端末の保存容量: 青=音楽 / グレー=その他 / 橙=選択 / 薄灰=空き\n{legend}";
    }

    private void UpdateDeviceSummary()
    {
        var selected = deviceRows.Where(r => r.IsSelected).Select(r => r.Item).ToList();
        var summary = SelectionPolicy.Summarize(selected);
        var all = SelectionPolicy.Summarize(deviceRows.Select(r => r.Item));
        var unknown = summary.UnknownDurationCount > 0 ? $"（時間不明 {summary.UnknownDurationCount}件）" : "";
        DeviceSummaryText.Text =
            $"表示 {deviceView.Count}件 / 端末全体 {all.Count}件 / 選択 {summary.Count}件" +
            $"  選択合計 {DisplayFormat.TotalDuration(summary.TotalDuration)}{unknown} / {DisplayFormat.Bytes(summary.TotalSize)}";
    }

    private static void UpdateSortIndicators(DataGrid grid, MediaSortField field, SortDirection direction)
    {
        var name = field.ToString();
        foreach (var column in grid.Columns)
        {
            column.SortDirection = string.Equals(column.SortMemberPath, name, StringComparison.OrdinalIgnoreCase)
                ? (direction == SortDirection.Ascending ? ListSortDirection.Ascending : ListSortDirection.Descending)
                : null;
        }
    }

    private static T? FindRow<T>(DependencyObject? source) where T : class
    {
        var row = FindAncestor<DataGridRow>(source);
        return row?.DataContext as T;
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        var current = source;
        while (current is not null)
        {
            if (current is T match) return match;
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }
}
