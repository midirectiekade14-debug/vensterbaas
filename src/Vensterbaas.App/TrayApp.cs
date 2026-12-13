using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;
using Vensterbaas.Kern;

namespace Vensterbaas.App;

internal sealed class TrayApp : ApplicationContext
{
    private const string RunSleutel = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly NotifyIcon _icoon;
    private readonly SneltoetsVenster _sneltoetsen = new();
    private readonly VoorgrondVolger _voorgrond = new();
    private readonly SnapModule _snap;
    private readonly WallpaperModule _wallpaper;
    private readonly TriggerModule _triggers;
    private readonly MuisModule _muis;
    private readonly DimModule _dimmen;
    private readonly ScriptModule _scripts;
    private readonly TitelbalkModule _titelbalk;
    private readonly AltTabModule _altTab;
    private readonly TaakbalkModule _taakbalk;
    private readonly SchermbeveiligingModule _schermbeveiliging;
    private readonly TweaksModule _tweaks;
    private readonly SplitsModule _splitsen;
    private readonly OpAfstandModule _opAfstand;
    private Instellingen _inst;

    public TrayApp()
    {
        _inst = LaadVeilig();
        _snap = new SnapModule(() => _inst.Snappen);
        _wallpaper = new WallpaperModule(() => _inst.Wallpaper,
            tekst => _icoon?.ShowBalloonTip(5000, "Vensterbaas", tekst, ToolTipIcon.Warning));
        _triggers = new TriggerModule(() => _inst.Triggers, () => _voorgrond.Doel());
        _muis = new MuisModule(() => _inst.Muis);
        _dimmen = new DimModule(() => _inst.Dimmen);
        _scripts = new ScriptModule((titel, tekst) => _icoon?.ShowBalloonTip(5000, titel, tekst, ToolTipIcon.Warning));
        _titelbalk = new TitelbalkModule(() => _inst.Titelbalk);
        _altTab = new AltTabModule(() => _inst.AltTab);
        _taakbalk = new TaakbalkModule(() => _inst.Taakbalk);
        _schermbeveiliging = new SchermbeveiligingModule(() => _inst.Schermbeveiliging);
        _tweaks = new TweaksModule((tekst, soort) => _icoon?.ShowBalloonTip(5000, "Vensterbaas", tekst, soort));
        _splitsen = new SplitsModule(() => _inst.Splitsen, Bewaar);
        _sneltoetsen.Ingedrukt += VoerUit;
        _opAfstand = new OpAfstandModule(() => _inst.Remote, Bewaar, new OpAfstandHandelingen(
            () => _voorgrond.Doel(), VoerUit, () => _wallpaper.Volgende(), () => _inst.Dimmen, () => _dimmen.Herlaad()),
            (tekst, soort) => _icoon?.ShowBalloonTip(5000, "Vensterbaas", tekst, soort));

        _icoon = new NotifyIcon
        {
            Icon = MaakPictogram(),
            Text = "Vensterbaas",
            Visible = true,
            ContextMenuStrip = new ContextMenuStrip(),
        };
        _icoon.ContextMenuStrip.Opening += (_, _) => BouwMenu(_icoon.ContextMenuStrip);
        BouwMenu(_icoon.ContextMenuStrip);
        RegistreerSneltoetsen(melden: false);
    }

    private static Instellingen LaadVeilig()
    {
        try { return Instellingen.Laad(); }
        catch (Exception ex)
        {
            Log.Schrijf("Instellingen onleesbaar, standaard gebruikt: " + ex.Message);
            return Instellingen.Standaard().MetBeleid();
        }
    }

    private void RegistreerSneltoetsen(bool melden)
    {
        var problemen = _sneltoetsen.Registreer(_inst.Sneltoetsen);
        foreach (var p in problemen) Log.Schrijf("Sneltoets " + p);
        if (problemen.Count > 0 && melden)
            _icoon.ShowBalloonTip(5000, "Vensterbaas", $"{problemen.Count} sneltoets(en) niet actief:\n" + string.Join("\n", problemen.Take(5)), ToolTipIcon.Warning);
    }

    private void VoerUit(string functieId) => VoerUit(functieId, _voorgrond.Doel());

    /// <summary>Eén route voor sneltoetsen, menu, triggers en bediening op afstand.</summary>
    private void VoerUit(string functieId, Venster? doel)
    {
        if (_scripts.VoerUit(functieId, doel) || _schermbeveiliging.VoerUit(functieId)) return;
        var f = Functies.Zoek(functieId);
        if (f is null || doel is null) return;
        try { f.Uitvoeren(doel); }
        catch (Exception ex) { Log.Schrijf($"Functie {functieId}: {ex.Message}"); }
    }

    private void BouwMenu(ContextMenuStrip menu)
    {
        menu.Items.Clear();
        menu.Items.Add(new ToolStripLabel("Vensterbaas") { Font = new Font(menu.Font, FontStyle.Bold) });
        menu.Items.Add(new ToolStripSeparator());

        var functies = new ToolStripMenuItem("Functies (actief venster)");
        var sneltoetsVan = _inst.Sneltoetsen.GroupBy(s => s.Functie, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Toetsen, StringComparer.OrdinalIgnoreCase);
        foreach (var groep in Functies.AlleMetExtra.GroupBy(f => f.Groep))
        {
            var sub = new ToolStripMenuItem(groep.Key);
            foreach (var f in groep)
            {
                var item = new ToolStripMenuItem(f.Naam, null, (_, _) => VoerUit(f.Id));
                if (sneltoetsVan.TryGetValue(f.Id, out var t)) item.ShortcutKeyDisplayString = t;
                sub.DropDownItems.Add(item);
            }
            functies.DropDownItems.Add(sub);
        }
        menu.Items.Add(functies);

        var profielen = new ToolStripMenuItem("Vensterprofielen");
        profielen.DropDownItems.Add("Huidige indeling opslaan…", null, (_, _) => ProfielOpslaan());
        var namen = Profielen.Namen();
        if (namen.Count > 0) profielen.DropDownItems.Add(new ToolStripSeparator());
        foreach (var naam in namen)
            profielen.DropDownItems.Add("Laad: " + naam, null, (_, _) => ProfielLaden(naam));
        menu.Items.Add(profielen);
        menu.Items.Add(IconenModule.Menu(_icoon));
        menu.Items.Add(SplitsModule.Menu(_inst.Splitsen, Bewaar, _splitsen.Herlaad));
        menu.Items.Add(MonitorProfielModule.Menu((tekst, soort) => _icoon.ShowBalloonTip(5000, "Vensterbaas", tekst, soort)));

        var wallpaper = new ToolStripMenuItem("Achtergrond");
        wallpaper.DropDownItems.Add(new ToolStripMenuItem("Diashow aan", null, (_, _) =>
        {
            _inst.Wallpaper.Aan = !_inst.Wallpaper.Aan; Bewaar(); _wallpaper.Herlaad();
        }) { Checked = _inst.Wallpaper.Aan });
        wallpaper.DropDownItems.Add("Volgende afbeelding", null, (_, _) => _wallpaper.Volgende());
        var schermen = Scherm.Alle();
        foreach (var s in schermen)
            wallpaper.DropDownItems.Add($"Kies map voor scherm {s.Nummer} ({s.Grenzen.Breedte}x{s.Grenzen.Hoogte})…", null, (_, _) => KiesWallpaperMap(s.Nummer));
        foreach (var s in schermen)
            wallpaper.DropDownItems.Add($"Online bron voor scherm {s.Nummer}…", null, (_, _) => KiesOnlineBron(s.Nummer));
        menu.Items.Add(wallpaper);
        menu.Items.Add(OverAchtergrondMenu());

        menu.Items.Add(new ToolStripMenuItem("Window snapping", null, (_, _) =>
        {
            _inst.Snappen.Aan = !_inst.Snappen.Aan; Bewaar();
        }) { Checked = _inst.Snappen.Aan });

        bool muisAan = _inst.Muis.Wrap || _inst.Muis.AntiHaken;
        menu.Items.Add(new ToolStripMenuItem("Muisbeheer", null, (_, _) =>
        {
            _inst.Muis.Wrap = _inst.Muis.AntiHaken = !muisAan; Bewaar(); _muis.Herlaad();
        }) { Checked = muisAan });
        var dimmen = new ToolStripMenuItem("Schermen dimmen");
        foreach (var (stand, tekst) in new[] { (DimStand.Uit, "Uit"), (DimStand.InactieveSchermen, "Inactieve schermen"), (DimStand.AllesBehalveActief, "Alles behalve actief venster") })
            dimmen.DropDownItems.Add(new ToolStripMenuItem(tekst, null, (_, _) =>
            {
                _inst.Dimmen.Stand = stand; Bewaar(); _dimmen.Herlaad();
            }) { Checked = _inst.Dimmen.Stand == stand });
        menu.Items.Add(dimmen);

        menu.Items.Add(new ToolStripMenuItem("Titelbalkknoppen", null, (_, _) =>
        {
            _inst.Titelbalk.Aan = !_inst.Titelbalk.Aan; Bewaar(); _titelbalk.Herlaad();
        }) { Checked = _inst.Titelbalk.Aan });
        menu.Items.Add(AltTabMenu.Maak(_inst.AltTab, Bewaar, _altTab.Herlaad));
        menu.Items.Add(new ToolStripMenuItem("Taakbalk per scherm", null, (_, _) =>
        {
            _inst.Taakbalk.Aan = !_inst.Taakbalk.Aan; Bewaar(); _taakbalk.Herlaad();
        }) { Checked = _inst.Taakbalk.Aan });
        menu.Items.Add(_schermbeveiliging.Menu(Bewaar));
        menu.Items.Add(_tweaks.TweaksMenu());
        menu.Items.Add(_tweaks.VergrendelMenu());
        menu.Items.Add(_opAfstand.Menu());

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Starten met Windows", null, (_, _) => ZetAutostart(!Autostart)) { Checked = Autostart });
        menu.Items.Add("Instellingen openen (JSON)", null, (_, _) => Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Instellingen.Bestand}\"")));
        menu.Items.Add("Instellingen herladen", null, (_, _) =>
        {
            _inst = LaadVeilig(); RegistreerSneltoetsen(melden: true); _wallpaper.Herlaad(); _triggers.Herlaad(); _muis.Herlaad(); _dimmen.Herlaad(); _titelbalk.Herlaad(); _altTab.Herlaad(); _taakbalk.Herlaad(); _splitsen.Herlaad(); _opAfstand.Herlaad();
        });
        menu.Items.Add("Logboek openen", null, (_, _) => { if (File.Exists(Log.Bestand)) Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Log.Bestand}\"")); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Afsluiten", null, (_, _) => ExitThread());
        BeleidMenu.Pas(menu.Items, _inst.Beleid);
    }

    private void Bewaar()
    {
        try { _inst.Bewaar(); } catch (Exception ex) { Log.Schrijf("Bewaren mislukt: " + ex.Message); }
    }

    private void ProfielOpslaan()
    {
        var naam = Vraag.Tekst("Vensterprofiel opslaan", "Naam van het profiel:", $"Indeling {DateTime.Now:dd-MM HH.mm}");
        if (string.IsNullOrWhiteSpace(naam)) return;
        var p = Profielen.Vastleggen(naam.Trim(), Venster.AlleAppVensters());
        Profielen.Bewaar(p);
        _icoon.ShowBalloonTip(3000, "Vensterbaas", $"Profiel '{p.Naam}' opgeslagen ({p.Vensters.Count} vensters).", ToolTipIcon.Info);
    }

    private void ProfielLaden(string naam)
    {
        var p = Profielen.Laad(naam);
        if (p is null) return;
        int n = Profielen.Toepassen(p);
        _icoon.ShowBalloonTip(3000, "Vensterbaas", $"Profiel '{naam}': {n} van {p.Vensters.Count} vensters teruggezet.", ToolTipIcon.Info);
    }

    private void KiesWallpaperMap(int scherm)
    {
        using var dlg = new FolderBrowserDialog { Description = $"Map met achtergronden voor scherm {scherm}" };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        ZetWallpaperBron(scherm, dlg.SelectedPath);
    }

    private void KiesOnlineBron(int scherm)
    {
        using var dlg = new OnlineBronDialoog(scherm, _inst.Wallpaper.Schermen.FirstOrDefault(s => s.Scherm == scherm)?.Bron ?? "");
        if (dlg.ShowDialog() == DialogResult.OK) ZetWallpaperBron(scherm, dlg.Bron);
    }

    private void ZetWallpaperBron(int scherm, string bron)
    {
        var bestaand = _inst.Wallpaper.Schermen.FirstOrDefault(s => s.Scherm == scherm);
        if (bestaand is null) _inst.Wallpaper.Schermen.Add(new WallpaperScherm { Scherm = scherm, Bron = bron });
        else bestaand.Bron = bron;
        _inst.Wallpaper.Aan = true;
        Bewaar();
        _wallpaper.Herlaad();
    }

    private ToolStripMenuItem OverAchtergrondMenu()
    {
        var menu = new ToolStripMenuItem("Over deze achtergrond");
        foreach (var (scherm, bestand, v) in _wallpaper.Huidige())
        {
            var kort = v is null ? Path.GetFileName(bestand) : v.Titel.Length > 0 ? v.Titel : v.Maker;
            if (kort.Length > 60) kort = kort[..59] + "…";
            menu.DropDownItems.Add($"Scherm {scherm}: {kort.Replace("&", "&&")}", null, (_, _) => ToonAchtergrond(scherm, bestand, v));
        }
        if (menu.DropDownItems.Count == 0)
            menu.DropDownItems.Add(new ToolStripMenuItem("Nog geen achtergrond gezet door Vensterbaas") { Enabled = false });
        return menu;
    }

    private static void ToonAchtergrond(int scherm, string bestand, Bronvermelding? v)
    {
        var titel = $"Achtergrond van scherm {scherm}";
        var tekst = (v?.Tekst ?? "Eigen bestand") + Environment.NewLine + Environment.NewLine + bestand;
        if (v is null || !v.Link.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            MessageBox.Show(tekst, titel);
        else if (MessageBox.Show(tekst + Environment.NewLine + Environment.NewLine + "Pagina openen in de browser?", titel,
                     MessageBoxButtons.YesNo, MessageBoxIcon.None, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            Process.Start(new ProcessStartInfo(v.Link) { UseShellExecute = true });
    }

    private static bool Autostart
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunSleutel);
            return k?.GetValue("Vensterbaas") is string;
        }
    }

    private static void ZetAutostart(bool aan)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunSleutel);
        if (aan) k.SetValue("Vensterbaas", $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue("Vensterbaas", throwOnMissingValue: false);
    }

    /// <summary>Pictogram: vier vensters in een raster, getekend in code (geen los bestand nodig).</summary>
    private static Icon MaakPictogram()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var kader = new SolidBrush(Color.FromArgb(32, 32, 40));
            g.FillRectangle(kader, 1, 3, 30, 26);
            var kleuren = new[] { Color.FromArgb(70, 160, 255), Color.FromArgb(255, 180, 60), Color.FromArgb(90, 210, 120), Color.FromArgb(240, 90, 90) };
            for (int i = 0; i < 4; i++)
            {
                using var b = new SolidBrush(kleuren[i]);
                g.FillRectangle(b, 3 + (i % 2) * 14, 5 + (i / 2) * 12, 12, 10);
            }
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _icoon.Visible = false;
            _icoon.Dispose();
            _sneltoetsen.Dispose();
            _voorgrond.Dispose();
            _snap.Dispose();
            _wallpaper.Dispose();
            _triggers.Dispose();
            _muis.Dispose();
            _dimmen.Dispose();
            _scripts.Dispose();
            _titelbalk.Dispose();
            _altTab.Dispose();
            _taakbalk.Dispose();
            _schermbeveiliging.Dispose();
            _tweaks.Dispose();
            _splitsen.Dispose();
            _opAfstand.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal static class Vraag
{
    public static string? Tekst(string titel, string vraag, string standaard)
    {
        using var f = new Form
        {
            Text = titel, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterScreen,
            MinimizeBox = false, MaximizeBox = false, ClientSize = new Size(380, 110), TopMost = true,
        };
        var label = new Label { Text = vraag, Left = 12, Top = 12, AutoSize = true };
        var invoer = new TextBox { Text = standaard, Left = 12, Top = 36, Width = 356 };
        var ok = new Button { Text = "Opslaan", DialogResult = DialogResult.OK, Left = 212, Top = 72, Width = 75 };
        var annuleer = new Button { Text = "Annuleren", DialogResult = DialogResult.Cancel, Left = 293, Top = 72, Width = 75 };
        f.Controls.AddRange(new Control[] { label, invoer, ok, annuleer });
        f.AcceptButton = ok;
        f.CancelButton = annuleer;
        return f.ShowDialog() == DialogResult.OK ? invoer.Text : null;
    }
}
