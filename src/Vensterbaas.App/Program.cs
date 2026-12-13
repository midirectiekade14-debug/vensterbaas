using Vensterbaas.Kern;

namespace Vensterbaas.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Eén exemplaar per gegevensmap, zodat de proefbank naast een gewone Vensterbaas kan draaien.
        string sleutel = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Instellingen.Map.ToLowerInvariant())))[..16];
        using var eenKeer = new Mutex(true, @"Local\Vensterbaas.EenKeer." + sleutel, out bool eerste);
        if (!eerste) return;

        Application.ThreadException += (_, e) => Log.Schrijf("FOUT (UI): " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Schrijf("FOUT: " + e.ExceptionObject);

        ApplicationConfiguration.Initialize();
        Log.Schrijf($"Start Vensterbaas {Application.ProductVersion}");
        Application.Run(new TrayApp());
        Log.Schrijf("Gestopt");
    }
}
