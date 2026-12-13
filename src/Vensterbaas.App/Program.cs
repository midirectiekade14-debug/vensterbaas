using Vensterbaas.Kern;

namespace Vensterbaas.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Apart verhoogd hulpproces voor HKLM-tweaks (gestart met UAC-bevestiging door TweaksModule).
        if (args.Length == 4 && args[0] == "--verhoogd-tweak")
        {
            Environment.ExitCode = Tweaks.VoerVerhoogdUit(new EchtRegister(), args[1], args[2], args[3]);
            return;
        }
        // Alleen lezen: huidige vergrendelschermafbeelding via WinRT, naar een bestand (toont dat de WinRT-laag werkt).
        if (args.Length == 2 && args[0] == "--lees-vergrendelscherm")
        {
            try { File.WriteAllText(args[1], "OK " + VergrendelschermWinRT.Huidig()); }
            catch (Exception ex) { File.WriteAllText(args[1], "FOUT " + ex.GetType().Name + ": " + ex.Message); Environment.ExitCode = 1; }
            return;
        }

        // Alleen een afbeelding: het koppel-QR-venster onzichtbaar getekend naar een PNG (controle zonder iets te tonen).
        if (args.Length == 2 && args[0] == "--koppel-qr-beeld") { QrVenster.BewaarBeeld(args[1]); return; }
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
