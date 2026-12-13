using Vensterbaas.Kern;
using Vensterbaas.Kern.Interop;

namespace Vensterbaas.App;

/// <summary>
/// Monitorprofielen in het traymenu: huidige schermindeling opslaan en een profiel laden.
/// Laden toetst altijd eerst met SDC_VALIDATE; na echt toepassen 15 s "Houden? / Terugzetten" met automatisch terugzetten.
/// </summary>
internal static class MonitorProfielModule
{
    private const int Bedenktijd = 15;

    public static ToolStripMenuItem Menu(Action<string, ToolTipIcon> melding)
    {
        var menu = Tekst.Item("menu.monitorprofielen");
        menu.DropDownItems.Add(Tekst.Item("monitor.opslaan", (_, _) => Opslaan(melding)));
        var namen = MonitorProfielen.Namen();
        if (namen.Count > 0) menu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var naam in namen)
            menu.DropDownItems.Add(Tekst.Item("profiel.laad", (_, _) => Laden(naam, melding), naam.Replace("&", "&&")));
        return menu;
    }

    private static void Opslaan(Action<string, ToolTipIcon> melding)
    {
        var naam = Vraag.Tekst(Tekst.T("monitor.opslaanTitel"), Tekst.T("profiel.naamVraag"), Tekst.T("monitor.standaardNaam", DateTime.Now));
        if (string.IsNullOrWhiteSpace(naam)) return;
        try
        {
            var p = MonitorProfielen.Huidig(naam.Trim());
            MonitorProfielen.Bewaar(p);
            melding(Tekst.T("monitor.opgeslagen", p.Naam) + "\n" + string.Join("\n", p.Schermen.Select(s => s.Weergave)), ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Log.Schrijf("Monitorprofiel opslaan: " + ex.Message);
            melding(Tekst.T("monitor.opslaanMislukt", MeldingFout.Van(ex)), ToolTipIcon.Error);
        }
    }

    private static void Laden(string naam, Action<string, ToolTipIcon> melding)
    {
        try
        {
            var p = MonitorProfielen.Laad(naam);
            if (p is null) return;
            var terug = Ccd.Lees(Ccd.QDC_ONLY_ACTIVE_PATHS); // momentopname om naar terug te keren
            var doel = MonitorProfielen.Doel(p);

            // Eerst streng toetsen; weigert Windows, dan toetsen met toestemming om kleine aanpassingen te doen.
            bool aanpassen = false;
            int code = Ccd.Valideer(doel.Indeling);
            if (code != Ccd.ERROR_SUCCESS)
            {
                aanpassen = true;
                code = Ccd.Valideer(doel.Indeling, aanpassenToestaan: true);
            }
            if (code != Ccd.ERROR_SUCCESS)
            {
                Log.Schrijf($"Monitorprofiel {naam}: SetDisplayConfig(VALIDATE) = {code}");
                melding(Tekst.T("monitor.geweigerd", naam, code), ToolTipIcon.Warning);
                return;
            }

            code = Ccd.Toepassen(doel.Indeling, bewaarInDatabase: false, aanpassenToestaan: aanpassen);
            if (code != Ccd.ERROR_SUCCESS)
            {
                Log.Schrijf($"Monitorprofiel {naam}: SetDisplayConfig(APPLY) = {code}");
                melding(Tekst.T("monitor.toepassenMislukt", naam, code), ToolTipIcon.Warning);
                return;
            }

            if (Houden.Vraag(Bedenktijd))
            {
                // Pas na 'Houden' in de Windows-database zetten, zodat de stand ook na herstart blijft.
                Ccd.Toepassen(Ccd.Lees(Ccd.QDC_ONLY_ACTIVE_PATHS), bewaarInDatabase: true);
                var extra = doel.Overgeslagen.Count > 0 ? "\n" + Tekst.T("monitor.overgeslagen") + " " + string.Join("; ", doel.Overgeslagen) : "";
                melding(Tekst.T("monitor.toegepast", naam) + extra, doel.Overgeslagen.Count > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info);
            }
            else
            {
                code = Ccd.Toepassen(terug, bewaarInDatabase: false);
                if (code != Ccd.ERROR_SUCCESS) Log.Schrijf($"Monitorprofiel terugzetten: SetDisplayConfig = {code}");
                melding(Tekst.T("monitor.teruggezet"), ToolTipIcon.Info);
            }
        }
        catch (Exception ex)
        {
            Log.Schrijf($"Monitorprofiel {naam}: {ex.Message}");
            melding(Tekst.T("monitor.fout", naam, MeldingFout.Van(ex)), ToolTipIcon.Error);
        }
    }

    /// <summary>Venster "Houden? / Terugzetten" dat na de bedenktijd vanzelf voor terugzetten kiest.</summary>
    private static class Houden
    {
        public static bool Vraag(int seconden)
        {
            using var f = new Form
            {
                Text = "Vensterbaas", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterScreen,
                MinimizeBox = false, MaximizeBox = false, TopMost = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                AutoScaleMode = AutoScaleMode.Dpi, Padding = new Padding(12),
            };
            var tekst = new Label { AutoSize = true, Margin = new Padding(0, 0, 0, 12) };
            var houden = new Button { Text = Tekst.T("monitor.houden"), DialogResult = DialogResult.Yes, AutoSize = true };
            var terug = new Button { Text = Tekst.T("monitor.terugzetten"), DialogResult = DialogResult.No, AutoSize = true };
            var knoppen = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
            knoppen.Controls.AddRange(new Control[] { terug, houden });
            var raster = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
            raster.Controls.Add(tekst);
            raster.Controls.Add(knoppen);
            f.Controls.Add(raster);
            f.AcceptButton = houden;
            f.CancelButton = terug;

            int over = seconden;
            void Toon() => tekst.Text = Tekst.T("monitor.houdenVraag", over);
            Toon();
            using var klok = new System.Windows.Forms.Timer { Interval = 1000 };
            klok.Tick += (_, _) =>
            {
                over--;
                if (over <= 0) { f.DialogResult = DialogResult.No; f.Close(); }
                else Toon();
            };
            klok.Start();
            return f.ShowDialog() == DialogResult.Yes; // sluiten met X of Esc telt als terugzetten
        }
    }
}
