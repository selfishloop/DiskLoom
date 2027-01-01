using Velopack;
using Velopack.Sources;

namespace DiskLoom.Services;

public static class UpdateService
{
    public const string RepoUrl = "https://github.com/selfishloop/DiskLoom";

    public static async Task CheckForUpdatesInteractiveAsync(IWin32Window owner)
    {
        try
        {
            var mgr = new UpdateManager(new GithubSource(RepoUrl, null, false));
            if (!mgr.IsInstalled)
            {
                MessageBox.Show(
                    owner,
                    L.Get(
                        "Otomatik güncelleme yalnızca Velopack kurulumu (Setup.exe) ile kurulan sürümlerde aktiftir.",
                        "Auto-update is only active when installed via the Velopack installer (Setup.exe)."),
                    "DiskLoom",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var newVersion = await mgr.CheckForUpdatesAsync();
            if (newVersion == null)
            {
                MessageBox.Show(
                    owner,
                    L.Get("DiskLoom güncel! En son sürümü kullanıyorsunuz.", "DiskLoom is up to date! You are running the latest version."),
                    "DiskLoom",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var answer = MessageBox.Show(
                owner,
                L.Get(
                    $"Yeni sürüm mevcut: v{newVersion.TargetFullRelease.Version}\n\nŞimdi indirip güncellemek ister misiniz?",
                    $"A new version is available: v{newVersion.TargetFullRelease.Version}\n\nWould you like to download and install it now?"),
                L.Get("Güncelleme Mevcut", "Update Available"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (answer != DialogResult.Yes) return;

            await mgr.DownloadUpdatesAsync(newVersion);
            mgr.ApplyUpdatesAndRestart(newVersion);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                owner,
                L.Get(
                    $"Güncelleme kontrolü başarısız oldu:\n{ex.Message}",
                    $"Failed to check for updates:\n{ex.Message}"),
                L.Get("Güncelleme Hatası", "Update Error"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }
}
