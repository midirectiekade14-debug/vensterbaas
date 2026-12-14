using Microsoft.Win32;
using Vensterbaas.Kern;

namespace Vensterbaas.App;

/// <summary>
/// Windows 11 zet een nieuw trayicoon standaard achter het pijltje, waardoor Vensterbaas onzichtbaar lijkt.
/// Eén keer na de start zetten we ons eigen icoon vast in de taakbalk (IsPromoted = 1), maar alleen als de
/// gebruiker daar nog niets over koos: een bestaande waarde, ook 0, blijft staan.
/// </summary>
internal static class TrayZichtbaar
{
    private const string Sleutel = @"Control Panel\NotifyIconSettings";

    public static void MaakZichtbaar()
    {
        // Proefbank en andere gegevensmappen raken het register van de gebruiker niet.
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VENSTERBAAS_MAP"))) return;
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;
        try
        {
            using var basis = Registry.CurrentUser.OpenSubKey(Sleutel, writable: false);
            if (basis is null) return;
            foreach (var naam in basis.GetSubKeyNames())
            {
                using var k = basis.OpenSubKey(naam, writable: true);
                if (k?.GetValue("ExecutablePath") is not string pad) continue;
                if (!string.Equals(pad, exe, StringComparison.OrdinalIgnoreCase)) continue;
                if (k.GetValue("IsPromoted") is not null) continue;
                k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                Log.Schrijf("Trayicoon vastgezet in de taakbalk");
            }
        }
        catch (Exception ex)
        {
            Log.Schrijf("Trayicoon niet vast te zetten: " + ex.Message);
        }
    }
}
