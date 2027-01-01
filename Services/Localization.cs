namespace DiskLoom.Services;

public static class L
{
    public static string CurrentLanguage { get; set; } = "tr";
    public static bool IsEnglish => string.Equals(CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase);

    public static string Get(string tr, string en) => IsEnglish ? en : tr;
}
