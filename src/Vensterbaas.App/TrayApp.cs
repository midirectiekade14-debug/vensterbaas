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
    private readonly string? _taalproef;
    private Instellingen _inst;
    private RegisteredWaitHandle? _toonWacht;

    public TrayApp(string? taalproef = null, EventWaitHandle? toon = null)
    {
        _taalproef = taalproef;
        _inst = LaadVeilig();
        Tekst.Zet(_inst.Taal);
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
        if (_taalproef is not null) StartTaalproef();

        // Een tweede start van Vensterbaas stopt meteen, maar seint eerst: dan opent hier het traymenu.
        var ui = SynchronizationContext.Current;
        if (toon is not null && ui is not null)
            _toonWacht = ThreadPool.RegisterWaitForSingleObject(toon, (_, _) => ui.Post(_ => ToonMenu(), null), null, -1, false);
        // Explorer maakt de icooninstelling pas na het tonen aan; daarna zetten we hem één keer vast.
        if (_taalproef is null)
        {
            var later = new System.Windows.Forms.Timer { Interval = 5000 };
            later.Tick += (_, _) => { later.Stop(); later.Dispose(); TrayZichtbaar.MaakZichtbaar(); };
            later.Start();
        }
    }

    /// <summary>Opent het traymenu zoals een klik op het icoon dat doet (met de juiste voorgrond, zodat het weer sluit).</summary>
    private void ToonMenu()
    {
        var toon = typeof(NotifyIcon).GetMethod("ShowContextMenu",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Log.Schrijf("Tweede start: traymenu geopend");
        if (toon is not null) toon.Invoke(_icoon, null);
        else _icoon.ShowBalloonTip(5000, "Vensterbaas", Tekst.T("melding.draaitAl"), ToolTipIcon.Info);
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
            _icoon.ShowBalloonTip(5000, "Vensterbaas", Tekst.T("melding.sneltoetsenNietActief", problemen.Count) + "\n" + string.Join("\n", problemen.Take(5).Select(SneltoetsProbleem)), ToolTipIcon.Warning);
    }

    /// <summary>Hooks meldt problemen in het Nederlands (voor het logboek); de ballon toont ze in de gekozen taal.</summary>
    private static string SneltoetsProbleem(string p) => p.Split(": ", 2) is [var soort, var rest]
        ? soort switch
        {
            "onleesbaar" => Tekst.T("sneltoets.onleesbaar", rest),
            "onbekende functie" => Tekst.T("sneltoets.onbekend", rest),
            "al in gebruik" => Tekst.T("sneltoets.inGebruik", rest),
            _ => p,
        }
        : p;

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

        var functies = Tekst.Item("menu.functies");
        var sneltoetsVan = _inst.Sneltoetsen.GroupBy(s => s.Functie, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Toetsen, StringComparer.OrdinalIgnoreCase);
        foreach (var groep in Functies.AlleMetExtra.GroupBy(f => f.Groep))
        {
            var sub = new ToolStripMenuItem(Tekst.GroepNaam(groep.Key)) { Name = "groep." + groep.Key };
            foreach (var f in groep)
            {
                var item = new ToolStripMenuItem(f.Weergave, null, (_, _) => VoerUit(f.Id)) { Name = "functie." + f.Id };
                if (sneltoetsVan.TryGetValue(f.Id, out var t)) item.ShortcutKeyDisplayString = t;
                sub.DropDownItems.Add(item);
            }
            functies.DropDownItems.Add(sub);
        }
        menu.Items.Add(functies);

        var profielen = Tekst.Item("menu.vensterprofielen");
        profielen.DropDownItems.Add(Tekst.Item("profiel.opslaan", (_, _) => ProfielOpslaan()));
        var namen = Profielen.Namen();
        if (namen.Count > 0) profielen.DropDownItems.Add(new ToolStripSeparator());
        foreach (var naam in namen)
            profielen.DropDownItems.Add(Tekst.Item("profiel.laad", (_, _) => ProfielLaden(naam), naam.Replace("&", "&&")));
        menu.Items.Add(profielen);
        menu.Items.Add(IconenModule.Menu(_icoon));
        menu.Items.Add(SplitsModule.Menu(_inst.Splitsen, Bewaar, _splitsen.Herlaad));
        menu.Items.Add(MonitorProfielModule.Menu((tekst, soort) => _icoon.ShowBalloonTip(5000, "Vensterbaas", tekst, soort)));

        var wallpaper = Tekst.Item("menu.achtergrond");
        wallpaper.DropDownItems.Add(Tekst.Item(MenuSleutels.Diashow, (_, _) =>
        {
            _inst.Wallpaper.Aan = !_inst.Wallpaper.Aan; Bewaar(); _wallpaper.Herlaad();
        }).Vink(_inst.Wallpaper.Aan));
        wallpaper.DropDownItems.Add(Tekst.Item("achtergrond.volgende", (_, _) => _wallpaper.Volgende()));
        var schermen = Scherm.Alle();
        foreach (var s in schermen)
            wallpaper.DropDownItems.Add(Tekst.Item(MenuSleutels.KiesMap, (_, _) => KiesWallpaperMap(s.Nummer), s.Nummer, s.Grenzen.Breedte, s.Grenzen.Hoogte));
        foreach (var s in schermen)
            wallpaper.DropDownItems.Add(Tekst.Item(MenuSleutels.OnlineBron, (_, _) => KiesOnlineBron(s.Nummer), s.Nummer));
        menu.Items.Add(wallpaper);
        menu.Items.Add(OverAchtergrondMenu());

        menu.Items.Add(Tekst.Item(MenuSleutels.Snappen, (_, _) =>
        {
            _inst.Snappen.Aan = !_inst.Snappen.Aan; Bewaar();
        }).Vink(_inst.Snappen.Aan));

        bool muisAan = _inst.Muis.Wrap || _inst.Muis.AntiHaken;
        menu.Items.Add(Tekst.Item(MenuSleutels.Muisbeheer, (_, _) =>
        {
            _inst.Muis.Wrap = _inst.Muis.AntiHaken = !muisAan; Bewaar(); _muis.Herlaad();
        }).Vink(muisAan));
        var dimmen = Tekst.Item(MenuSleutels.Dimmen);
        foreach (var (stand, sleutel) in new[] { (DimStand.Uit, "dimmen.uit"), (DimStand.InactieveSchermen, "dimmen.inactieveSchermen"), (DimStand.AllesBehalveActief, "dimmen.allesBehalveActief") })
            dimmen.DropDownItems.Add(Tekst.Item(sleutel, (_, _) =>
            {
                _inst.Dimmen.Stand = stand; Bewaar(); _dimmen.Herlaad();
            }).Vink(_inst.Dimmen.Stand == stand));
        menu.Items.Add(dimmen);

        menu.Items.Add(Tekst.Item(MenuSleutels.Titelbalk, (_, _) =>
        {
            _inst.Titelbalk.Aan = !_inst.Titelbalk.Aan; Bewaar(); _titelbalk.Herlaad();
        }).Vink(_inst.Titelbalk.Aan));
        menu.Items.Add(AltTabMenu.Maak(_inst.AltTab, Bewaar, _altTab.Herlaad));
        menu.Items.Add(Tekst.Item(MenuSleutels.Taakbalk, (_, _) =>
        {
            _inst.Taakbalk.Aan = !_inst.Taakbalk.Aan; Bewaar(); _taakbalk.Herlaad();
        }).Vink(_inst.Taakbalk.Aan));
        menu.Items.Add(_schermbeveiliging.Menu(Bewaar));
        menu.Items.Add(_tweaks.TweaksMenu());
        menu.Items.Add(_tweaks.VergrendelMenu());
        menu.Items.Add(_opAfstand.Menu());

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(TaalMenu());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Tekst.Item("menu.autostart", (_, _) => ZetAutostart(!Autostart)).Vink(Autostart));
        menu.Items.Add(Tekst.Item(MenuSleutels.InstellingenOpenen, (_, _) => Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Instellingen.Bestand}\""))));
        menu.Items.Add(Tekst.Item("menu.instellingenHerladen", (_, _) =>
        {
            _inst = LaadVeilig(); Tekst.Zet(_inst.Taal); RegistreerSneltoetsen(melden: true); _wallpaper.Herlaad(); _triggers.Herlaad(); _muis.Herlaad(); _dimmen.Herlaad(); _titelbalk.Herlaad(); _altTab.Herlaad(); _taakbalk.Herlaad(); _splitsen.Herlaad(); _opAfstand.Herlaad();
        }));
        menu.Items.Add(Tekst.Item("menu.logboek", (_, _) => { if (File.Exists(Log.Bestand)) Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Log.Bestand}\"")); }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Tekst.Item("menu.afsluiten", (_, _) => ExitThread()));
        BeleidMenu.Pas(menu.Items, _inst.Beleid);
    }

    /// <summary>"Taal / Language": wisselen bewaart de instelling en bouwt het traymenu meteen opnieuw op.</summary>
    private ToolStripMenuItem TaalMenu()
    {
        var menu = Tekst.Item("menu.taal");
        foreach (var (waarde, sleutel) in new[] { ("auto", "taal.auto"), ("nl", "taal.nl"), ("en", "taal.en") })
            menu.DropDownItems.Add(Tekst.Item(sleutel, (_, _) => ZetTaal(waarde))
                .Vink(string.Equals(_inst.Taal, waarde, StringComparison.OrdinalIgnoreCase)));
        return menu;
    }

    private void ZetTaal(string waarde)
    {
        _inst.Taal = waarde;
        Bewaar();
        Tekst.Zet(waarde);
        Log.Schrijf($"Taal: {waarde} ({Tekst.Taal})");
        BouwMenu(_icoon.ContextMenuStrip!);
    }

    /// <summary>
    /// Alleen voor de Proefbank (onzichtbaar bureaublad): schrijft het traymenu weg, kiest English via het menu-item zelf,
    /// schrijft het opnieuw weg en daarna nog eens met een vergrendeld beleid (nep-register, raakt het echte register niet).
    /// </summary>
    private void StartTaalproef()
    {
        var klok = new System.Windows.Forms.Timer { Interval = 300 };
        klok.Tick += (_, _) =>
        {
            klok.Stop(); klok.Dispose();
            var menu = _icoon.ContextMenuStrip!;
            var regels = new List<string>();
            void Schrijf(string kop)
            {
                regels.Add("## " + kop + " " + Tekst.Taal);
                foreach (var m in menu.Items.OfType<ToolStripMenuItem>())
                    regels.Add($"{m.Name}\t{(m.Enabled ? 1 : 0)}\t{m.Text}\t{m.ToolTipText}");
                // Daarna de groepen en functies uit "Functies (actief venster)".
                if (menu.Items["menu.functies"] is ToolStripMenuItem functies)
                    foreach (var g in functies.DropDownItems.OfType<ToolStripMenuItem>())
                        foreach (var m in new[] { g }.Concat(g.DropDownItems.OfType<ToolStripMenuItem>()))
                            regels.Add($"{m.Name}\t{(m.Enabled ? 1 : 0)}\t{m.Text}\t{m.ToolTipText}");
            }
            Schrijf("start");
            var taal = (ToolStripMenuItem)menu.Items[TaalSleutel]!;
            taal.DropDownItems["taal.en"]!.PerformClick();
            Schrijf("na-english");
            _inst = Instellingen.Laad(null, new VergrendeldBeleid());
            BouwMenu(menu);
            Schrijf("vergrendeld");
            File.WriteAllLines(_taalproef!, regels);
            ExitThread();
        };
        klok.Start();
    }

    private const string TaalSleutel = "menu.taal";

    private sealed class VergrendeldBeleid : IBeleidRegister
    {
        public object? Lees(BeleidHive hive, string naam) => naam == Beleid.VergrendelenWaarde ? 1 : null;
    }

    private void Bewaar()
    {
        try { _inst.Bewaar(); } catch (Exception ex) { Log.Schrijf("Bewaren mislukt: " + ex.Message); }
    }

    private void ProfielOpslaan()
    {
        var naam = Vraag.Tekst(Tekst.T("profiel.opslaanTitel"), Tekst.T("profiel.naamVraag"), Tekst.T("profiel.standaardNaam", DateTime.Now));
        if (string.IsNullOrWhiteSpace(naam)) return;
        var p = Profielen.Vastleggen(naam.Trim(), Venster.AlleAppVensters());
        Profielen.Bewaar(p);
        _icoon.ShowBalloonTip(3000, "Vensterbaas", Tekst.T("profiel.opgeslagen", p.Naam, p.Vensters.Count), ToolTipIcon.Info);
    }

    private void ProfielLaden(string naam)
    {
        var p = Profielen.Laad(naam);
        if (p is null) return;
        int n = Profielen.Toepassen(p);
        _icoon.ShowBalloonTip(3000, "Vensterbaas", Tekst.T("profiel.teruggezet", naam, n, p.Vensters.Count), ToolTipIcon.Info);
    }

    private void KiesWallpaperMap(int scherm)
    {
        using var dlg = new FolderBrowserDialog { Description = Tekst.T("achtergrond.mapDialoog", scherm) };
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
        var menu = Tekst.Item("menu.overAchtergrond");
        foreach (var (scherm, bestand, v) in _wallpaper.Huidige())
        {
            var kort = v is null ? Path.GetFileName(bestand) : v.Titel.Length > 0 ? v.Titel : v.Maker;
            if (kort.Length > 60) kort = kort[..59] + "…";
            menu.DropDownItems.Add(Tekst.Item("achtergrond.overScherm", (_, _) => ToonAchtergrond(scherm, bestand, v), scherm, kort.Replace("&", "&&")));
        }
        if (menu.DropDownItems.Count == 0)
            menu.DropDownItems.Add(Tekst.Item("achtergrond.nogGeen").Uit());
        return menu;
    }

    private static void ToonAchtergrond(int scherm, string bestand, Bronvermelding? v)
    {
        var titel = Tekst.T("achtergrond.overTitel", scherm);
        var tekst = (v?.Tekst ?? Tekst.T("achtergrond.eigenBestand")) + Environment.NewLine + Environment.NewLine + bestand;
        if (v is null || !v.Link.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            MessageBox.Show(tekst, titel);
        else if (MessageBox.Show(tekst + Environment.NewLine + Environment.NewLine + Tekst.T("achtergrond.paginaOpenen"), titel,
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
            _toonWacht?.Unregister(null);
        }
        base.Dispose(disposing);
    }
}

internal static class MenuHulp
{
    public static ToolStripMenuItem Vink(this ToolStripMenuItem item, bool aan) { item.Checked = aan; return item; }
    public static ToolStripMenuItem Uit(this ToolStripMenuItem item) { item.Enabled = false; return item; }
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
        var ok = new Button { Text = Vensterbaas.Kern.Tekst.T("knop.opslaan"), DialogResult = DialogResult.OK, Left = 212, Top = 72, Width = 75 };
        var annuleer = new Button { Text = Vensterbaas.Kern.Tekst.T("knop.annuleren"), DialogResult = DialogResult.Cancel, Left = 293, Top = 72, Width = 75 };
        f.Controls.AddRange(new Control[] { label, invoer, ok, annuleer });
        f.AcceptButton = ok;
        f.CancelButton = annuleer;
        return f.ShowDialog() == DialogResult.OK ? invoer.Text : null;
    }
}
