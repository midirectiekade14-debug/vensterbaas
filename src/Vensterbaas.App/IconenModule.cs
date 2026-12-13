using Vensterbaas.Kern;

namespace Vensterbaas.App;

/// <summary>Traysubmenu "Bureaubladiconen": indeling van de bureaubladiconen opslaan en terugzetten.</summary>
internal static class IconenModule
{
    public static ToolStripMenuItem Menu(NotifyIcon icoon)
    {
        var menu = Tekst.Item("menu.iconen");
        menu.DropDownItems.Add(Tekst.Item("iconen.opslaan", (_, _) => Opslaan(icoon)));
        var namen = Iconen.Namen();
        if (namen.Count > 0) menu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var naam in namen)
            menu.DropDownItems.Add(Tekst.Item("iconen.laden", (_, _) => Laden(icoon, naam), naam.Replace("&", "&&")));
        return menu;
    }

    private static List<Rechthoek> Schermen() => Scherm.Alle().Select(s => s.Grenzen).ToList();

    private static void Opslaan(NotifyIcon icoon)
    {
        try
        {
            var lijst = IconenLijst.Bureaublad() ?? throw new InvalidOperationException(Tekst.T("iconen.geenListview"));
            var naam = Vraag.Tekst(Tekst.T("iconen.opslaanTitel"), Tekst.T("profiel.naamVraag"), Tekst.T("iconen.standaardNaam", DateTime.Now));
            if (string.IsNullOrWhiteSpace(naam)) return;
            var p = lijst.Vastleggen(naam.Trim(), Schermen());
            Iconen.Bewaar(p);
            icoon.ShowBalloonTip(3000, "Vensterbaas", Tekst.T("iconen.opgeslagen", p.Naam, p.Iconen.Count), ToolTipIcon.Info);
        }
        catch (Exception ex) { Fout(icoon, Tekst.T("iconen.opslaanMislukt"), ex); }
    }

    private static void Laden(NotifyIcon icoon, string naam)
    {
        try
        {
            var p = Iconen.Laad(naam);
            if (p is null) return;
            var lijst = IconenLijst.Bureaublad() ?? throw new InvalidOperationException(Tekst.T("iconen.geenListview"));
            var u = lijst.Toepassen(p, Schermen());
            var tekst = Tekst.T("iconen.teruggezet", naam, u.Gezet, u.Nieuw, u.Ontbrekend);
            if (u.AutomatischSchikken || u.UitlijnenOpRaster)
                tekst += "\n" + Tekst.T("iconen.letOp", Tekst.T(u.AutomatischSchikken ? "iconen.autoSchikken" : "iconen.uitlijnen"));
            Log.Schrijf("Iconenprofiel " + tekst.Replace('\n', ' '));
            icoon.ShowBalloonTip(5000, "Vensterbaas", tekst, u.AutomatischSchikken || u.UitlijnenOpRaster ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }
        catch (Exception ex) { Fout(icoon, Tekst.T("iconen.ladenMislukt"), ex); }
    }

    private static void Fout(NotifyIcon icoon, string wat, Exception ex)
    {
        Log.Schrijf($"{wat}: {ex.Message}");
        icoon.ShowBalloonTip(5000, "Vensterbaas", Tekst.T("melding.mislukt", wat, MeldingFout.Van(ex)), ToolTipIcon.Error);
    }
}
