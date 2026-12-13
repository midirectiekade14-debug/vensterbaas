using Vensterbaas.Kern;

namespace Vensterbaas.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Apart verhoogd hulpproces voor HKLM-tweaks (gestart met UAC-bevestiging door TweaksModule).
        if (args.Length == 4 && args[0] == "--verhoogd-tweak")
        {
            return Tweaks.VoerVerhoogdUit(new EchtRegister(), args[1], args[2], args[3]);
        }
        // Alleen lezen: huidige vergrendelschermafbeelding via WinRT, naar een bestand (toont dat de WinRT-laag werkt).
        if (args.Length == 2 && args[0] == "--lees-vergrendelscherm")
        {
            try { File.WriteAllText(args[1], "OK " + VergrendelschermWinRT.Huidig()); }
            catch (Exception ex) { File.WriteAllText(args[1], "FOUT " + ex.GetType().Name + ": " + ex.Message); return 1; }
            return 0;
        }
        // Voor publiceren en controle: antwoorden en meteen stoppen, zonder tray of venster.
        if (args.Contains("--versie")) { Console.WriteLine(Application.ProductVersion); return 0; }
        if (args.Contains("--zelftest")) return Zelftest();

        // Alleen een afbeelding: het koppel-QR-venster onzichtbaar getekend naar een PNG (controle zonder iets te tonen).
        if (args.Length == 2 && args[0] == "--koppel-qr-beeld") { QrVenster.BewaarBeeld(args[1]); return 0; }
        // Eén exemplaar per gegevensmap, zodat de proefbank naast een gewone Vensterbaas kan draaien.
        string sleutel = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Instellingen.Map.ToLowerInvariant())))[..16];
        using var eenKeer = new Mutex(true, @"Local\Vensterbaas.EenKeer." + sleutel, out bool eerste);
        if (!eerste) return 0;

        Application.ThreadException += (_, e) => Log.Schrijf("FOUT (UI): " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Schrijf("FOUT: " + e.ExceptionObject);

        ApplicationConfiguration.Initialize();
        Log.Schrijf($"Start Vensterbaas {Application.ProductVersion}");
        Application.Run(new TrayApp());
        Log.Schrijf("Gestopt");
        return 0;
    }

    /// <summary>Compileert en draait een klein script: in een single-file exe breekt dat als assemblies niet uitgepakt zijn.</summary>
    private static int Zelftest()
    {
        var motor = new ScriptMotor(Path.Combine(Instellingen.Map, "scripts")) { Verboden = () => false };
        var uit = motor.VoerCodeUit("var x = new[] { 1, 2 }.Sum(); if (x != 3) throw new Exception(); Venster.Actief();", null, "zelftest");
        Console.WriteLine(uit.Gelukt ? "zelftest script: ok" : "zelftest script: " + uit.Melding);
        return uit.Gelukt ? 0 : 1;
    }
}
