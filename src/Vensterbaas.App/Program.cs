using Vensterbaas.Kern;

namespace Vensterbaas.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Voor publiceren en controle: antwoorden en meteen stoppen, zonder tray of venster.
        if (args.Contains("--versie")) { Console.WriteLine(Application.ProductVersion); return 0; }
        if (args.Contains("--zelftest")) return Zelftest();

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
