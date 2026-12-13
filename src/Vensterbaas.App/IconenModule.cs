using Vensterbaas.Kern;

namespace Vensterbaas.App;

/// <summary>Traysubmenu "Bureaubladiconen": indeling van de bureaubladiconen opslaan en terugzetten.</summary>
internal static class IconenModule
{
    public static ToolStripMenuItem Menu(NotifyIcon icoon)
    {
        var menu = new ToolStripMenuItem("Bureaubladiconen");
        menu.DropDownItems.Add("Indeling opslaan…", null, (_, _) => Opslaan(icoon));
        var namen = Iconen.Namen();
        if (namen.Count > 0) menu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var naam in namen)
            menu.DropDownItems.Add("Laden: " + naam, null, (_, _) => Laden(icoon, naam));
        return menu;
    }

    private static List<Rechthoek> Schermen() => Scherm.Alle().Select(s => s.Grenzen).ToList();

    private static void Opslaan(NotifyIcon icoon)
    {
        try
        {
            var lijst = IconenLijst.Bureaublad() ?? throw new InvalidOperationException("Bureaublad-listview niet gevonden.");
            var naam = Vraag.Tekst("Bureaubladiconen opslaan", "Naam van het profiel:", $"Iconen {DateTime.Now:dd-MM HH.mm}");
            if (string.IsNullOrWhiteSpace(naam)) return;
            var p = lijst.Vastleggen(naam.Trim(), Schermen());
            Iconen.Bewaar(p);
            icoon.ShowBalloonTip(3000, "Vensterbaas", $"Iconenprofiel '{p.Naam}' opgeslagen ({p.Iconen.Count} iconen).", ToolTipIcon.Info);
        }
        catch (Exception ex) { Fout(icoon, "Iconen opslaan", ex); }
    }

    private static void Laden(NotifyIcon icoon, string naam)
    {
        try
        {
            var p = Iconen.Laad(naam);
            if (p is null) return;
            var lijst = IconenLijst.Bureaublad() ?? throw new InvalidOperationException("Bureaublad-listview niet gevonden.");
            var u = lijst.Toepassen(p, Schermen());
            var tekst = $"'{naam}': {u.Gezet} iconen teruggezet, {u.Nieuw} nieuw overgeslagen, {u.Ontbrekend} ontbrekend.";
            if (u.AutomatischSchikken || u.UitlijnenOpRaster)
                tekst += $"\nLet op: {(u.AutomatischSchikken ? "automatisch schikken" : "uitlijnen op raster")} staat aan; Windows kan iconen verschuiven.";
            Log.Schrijf("Iconenprofiel " + tekst.Replace('\n', ' '));
            icoon.ShowBalloonTip(5000, "Vensterbaas", tekst, u.AutomatischSchikken || u.UitlijnenOpRaster ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }
        catch (Exception ex) { Fout(icoon, "Iconen laden", ex); }
    }

    private static void Fout(NotifyIcon icoon, string wat, Exception ex)
    {
        Log.Schrijf($"{wat}: {ex.Message}");
        icoon.ShowBalloonTip(5000, "Vensterbaas", $"{wat} mislukt: {ex.Message}", ToolTipIcon.Error);
    }
}
