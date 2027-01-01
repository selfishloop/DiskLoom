using DiskLoom.Models;

namespace DiskLoom.Services;

public static class SizeFormatter
{
    public static string Format(long bytes, SizeUnit unit, double? percentValue = null)
    {
        if (unit == SizeUnit.Percent && percentValue.HasValue)
        {
            return $"{percentValue.Value:F1} %";
        }

        return unit switch
        {
            SizeUnit.Bytes => $"{bytes:N0} B",
            SizeUnit.KB => $"{bytes / 1024.0:N1} KB",
            SizeUnit.MB => $"{bytes / (1024.0 * 1024.0):N2} MB",
            SizeUnit.GB => $"{bytes / (1024.0 * 1024.0 * 1024.0):N2} GB",
            _ => FormatAuto(bytes)
        };
    }

    public static string FormatAuto(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:F1} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:F1} MB";
        double gb = mb / 1024.0;
        if (gb < 1024) return $"{gb:F2} GB";
        double tb = gb / 1024.0;
        return $"{tb:F2} TB";
    }
}
