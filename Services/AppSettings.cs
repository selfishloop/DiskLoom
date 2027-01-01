using System.Text.Json;
using Microsoft.Win32;
using DiskLoom.Models;

namespace DiskLoom.Services;

public sealed class AppSettings
{
    public string Language { get; set; } = "tr"; // "tr" or "en"
    public bool IsDarkTheme { get; set; } = true;
    public SizeUnit DefaultSizeUnit { get; set; } = SizeUnit.Auto;
    public bool ShowInlineBars { get; set; } = true;
    public bool PercentRelativeToRoot { get; set; } = false;
    public bool ShowRightPanel { get; set; } = true;
    public bool AutoScanLastPath { get; set; } = false;
    public string? LastScannedPath { get; set; }

    private static string SettingsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DiskLoom");

    private static string SettingsPath => Path.Combine(SettingsDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded != null) return loaded;
            }
        }
        catch
        {
            // Fall back to defaults on corrupt file
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            var options = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, options));
        }
        catch
        {
            // Non-fatal
        }
    }

    private const string DirShellKey = @"Software\Classes\Directory\shell\DiskLoom";
    private const string DirBgShellKey = @"Software\Classes\Directory\Background\shell\DiskLoom";
    private const string DriveShellKey = @"Software\Classes\Drive\shell\DiskLoom";

    public static bool IsExplorerContextMenuEnabled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(DirShellKey);
            return k != null;
        }
        catch
        {
            return false;
        }
    }

    public static bool SetExplorerContextMenu(bool enable, string language)
    {
        try
        {
            if (!enable)
            {
                Registry.CurrentUser.DeleteSubKeyTree(DirShellKey, throwOnMissingSubKey: false);
                Registry.CurrentUser.DeleteSubKeyTree(DirBgShellKey, throwOnMissingSubKey: false);
                Registry.CurrentUser.DeleteSubKeyTree(DriveShellKey, throwOnMissingSubKey: false);
                return true;
            }

            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return false;

            string label = language == "en" ? "Scan with DiskLoom" : "DiskLoom ile Tara";

            WriteShellKey(DirShellKey, label, exe, $"\"{exe}\" \"%1\"");
            WriteShellKey(DirBgShellKey, label, exe, $"\"{exe}\" \"%V\"");
            WriteShellKey(DriveShellKey, label, exe, $"\"{exe}\" \"%1\"");
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void WriteShellKey(string subKeyPath, string label, string iconExe, string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(subKeyPath);
        key.SetValue("", label);
        key.SetValue("Icon", $"\"{iconExe}\",0");
        using var cmd = key.CreateSubKey("command");
        cmd.SetValue("", command);
    }
}
