using System.Windows;
using System.Windows.Media;

namespace GarminMediaSync.App;

/// <summary>
/// Compact capacity bar showing device storage split into media, other used data and free space.
/// </summary>
public sealed class StorageBar : FrameworkElement
{
    private static readonly Brush MediaBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)));
    private static readonly Brush OtherBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)));
    private static readonly Brush SelectedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF9, 0x73, 0x16)));
    private static readonly Brush FreeBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)));

    public static readonly DependencyProperty CapacityBytesProperty =
        DependencyProperty.Register(nameof(CapacityBytes), typeof(long), typeof(StorageBar),
            new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FreeBytesProperty =
        DependencyProperty.Register(nameof(FreeBytes), typeof(long), typeof(StorageBar),
            new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MusicBytesProperty =
        DependencyProperty.Register(nameof(MusicBytes), typeof(long), typeof(StorageBar),
            new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedBytesProperty =
        DependencyProperty.Register(nameof(SelectedBytes), typeof(long), typeof(StorageBar),
            new FrameworkPropertyMetadata(0L, FrameworkPropertyMetadataOptions.AffectsRender));

    public long CapacityBytes
    {
        get => (long)GetValue(CapacityBytesProperty);
        set => SetValue(CapacityBytesProperty, value);
    }

    public long FreeBytes
    {
        get => (long)GetValue(FreeBytesProperty);
        set => SetValue(FreeBytesProperty, value);
    }

    public long MusicBytes
    {
        get => (long)GetValue(MusicBytesProperty);
        set => SetValue(MusicBytesProperty, value);
    }

    public long SelectedBytes
    {
        get => (long)GetValue(SelectedBytesProperty);
        set => SetValue(SelectedBytesProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        var radius = height / 2;
        drawingContext.PushClip(new RectangleGeometry(new Rect(0, 0, width, height), radius, radius));
        drawingContext.DrawRectangle(FreeBrush, null, new Rect(0, 0, width, height));

        var capacity = CapacityBytes;
        if (capacity > 0)
        {
            var free = Math.Clamp(FreeBytes, 0L, capacity);
            var used = capacity - free;
            var media = Math.Clamp(MusicBytes, 0L, used);
            var other = used - media;

            var mediaWidth = width * media / capacity;
            var otherWidth = width * other / capacity;
            if (mediaWidth > 0)
            {
                drawingContext.DrawRectangle(MediaBrush, null, new Rect(0, 0, mediaWidth, height));
            }
            if (otherWidth > 0)
            {
                drawingContext.DrawRectangle(OtherBrush, null, new Rect(mediaWidth, 0, otherWidth, height));
            }
            var selected = Math.Clamp(SelectedBytes, 0L, free);
            var selectedWidth = width * selected / capacity;
            if (selectedWidth > 0)
            {
                drawingContext.DrawRectangle(SelectedBrush, null, new Rect(mediaWidth + otherWidth, 0, selectedWidth, height));
            }
        }

        drawingContext.Pop();
    }

    private static Brush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
