using System.Globalization;

namespace GarminMediaSync.Core.Formatting;

/// <summary>Deterministic display formatting for sizes, durations and dates.</summary>
public static class DisplayFormat
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Bytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return string.Create(Inv, $"{bytes} B");
        double value = bytes;
        string[] units = { "KB", "MB", "GB", "TB" };
        int unit = -1;
        do
        {
            value /= 1024;
            unit++;
        } while (value >= 1024 && unit < units.Length - 1);
        return string.Create(Inv, $"{value:0.##} {units[unit]}");
    }

    public static string Duration(TimeSpan? duration)
    {
        if (duration is not { } d) return "不明";
        if (d < TimeSpan.Zero) d = TimeSpan.Zero;
        return d.TotalHours >= 1
            ? string.Create(Inv, $"{(int)d.TotalHours}:{d.Minutes:00}:{d.Seconds:00}")
            : string.Create(Inv, $"{d.Minutes}:{d.Seconds:00}");
    }

    public static string TotalDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) return "0分";
        int days = (int)duration.TotalDays;
        int hours = duration.Hours;
        int minutes = duration.Minutes;
        int seconds = duration.Seconds;
        var parts = new List<string>();
        if (days > 0) parts.Add($"{days}日");
        if (hours > 0) parts.Add($"{hours}時間");
        if (minutes > 0) parts.Add($"{minutes}分");
        if (seconds > 0 && parts.Count == 0) parts.Add($"{seconds}秒");
        if (parts.Count == 0) parts.Add("0分");
        return string.Join("", parts);
    }

    public static string Date(DateTime? date)
    {
        if (date is not { } d) return "不明";
        return d.ToString("yyyy/MM/dd", Inv);
    }

    public static string Count(int count) => string.Create(Inv, $"{count:N0}件");
}

