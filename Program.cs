using Velopack;

namespace DiskLoom;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        VelopackApp.Build().Run();
        ApplicationConfiguration.Initialize();
        string? initialPath = args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]) ? args[0] : null;
        Application.Run(new MainForm(initialPath));
    }
}
