using System.ComponentModel;
using System.Diagnostics;
using Vensterbaas.Kern;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>
/// Windows 10/11-tweaks (elk los aan/uit, altijd terug te draaien) en het vergrendelscherm.
/// HKLM-tweaks lopen alleen via een apart verhoogd hulpproces dat de gebruiker zelf bevestigt (UAC).
/// Verkenner herstart alleen op verzoek, na een waarschuwing.
/// </summary>
internal sealed class TweaksModule : IDisposable
{
    private readonly Action<string, ToolTipIcon> _melding;
    private readonly IRegister _register = new EchtRegister();
    private readonly TweakInstellingen _inst = TweakInstellingen.Laad();
    private readonly VergrendelInstellingen _vergrendel = VergrendelInstellingen.Laad();
    private readonly WinXSneltoets _winX;
    private readonly System.Windows.Forms.Timer _wissel = new();
    private readonly Random _rnd = new();

    public TweaksModule(Action<string, ToolTipIcon> melding)
    {
        _melding = melding;
        _winX = new WinXSneltoets();
        // Beheerder heeft tweaks uitgeschakeld: geen Win+X-sneltoets registreren.
        _winX.Zet(_inst.WinXOpMuis && !Beleid.Huidig.Uit(BeleidFunctie.Tweaks), _inst.WinXSneltoets);
        _wissel.Tick += (_, _) => VergrendelschermToepassen(volgende: true, stil: true);
        ZetWisseltimer();
    }

    private static string TerugzetPad => TerugzetBestand.StandaardBestand;

    // ---------------------------------------------------------------- Tweaks

    public ToolStripMenuItem TweaksMenu()
    {
        var menu = Tekst.Item(MenuSleutels.Tweaks);
        foreach (var t in Tweaks.RegisterTweaks)
        {
            bool? aan = null;
            try { aan = t.Lees(_register); } catch (Exception ex) { Log.Schrijf($"Tweak {t.Id} lezen: {ex.Message}"); }
            var item = new ToolStripMenuItem(TNaam(t) + (t.VraagtBeheerder ? "  " + Tekst.T("tweaks.beheerderKort") : ""), null, (_, _) => ZetRegisterTweak(t, aan != true))
            {
                Checked = aan == true,
                ToolTipText = TUitleg(t) + "\n" + Tekst.T("tweaks.raakt") + "\n" + string.Join("\n", t.Raakt),
            };
            if (t.VraagtBeheerder) item.Image = SystemIcons.Shield.ToBitmap();
            menu.DropDownItems.Add(item);
        }
        menu.DropDownItems.Add(new ToolStripMenuItem($"{TNaam(Tweaks.WinX)} ({_inst.WinXSneltoets})", null, (_, _) => ZetWinX(!_inst.WinXOpMuis))
        {
            Checked = _inst.WinXOpMuis,
            ToolTipText = TUitleg(Tweaks.WinX) + "\n" + Tekst.T("tweaks.winxUitleg"),
        });
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(Tekst.Item("tweaks.welke", (_, _) => MessageBox.Show(Overzicht(), Tekst.T("tweaks.titel"), MessageBoxButtons.OK, MessageBoxIcon.Information)));
        menu.DropDownItems.Add(Tekst.Item("tweaks.verkennerHerstarten", (_, _) => VerkennerHerstarten()));
        menu.DropDownItems.Add(Tekst.Item("tweaks.allesTerugzetten", (_, _) => AllesTerugzetten()));
        return menu;
    }

    private static string TNaam(Tweak t) => Tekst.TOf("tweak." + t.Id, t.Naam);
    private static string TUitleg(Tweak t) => Tekst.TOf("tweak." + t.Id + ".uitleg", t.Uitleg);

    private string Overzicht() => string.Join("\n\n", Tweaks.Alle.Select(t =>
        TNaam(t) + (t.VraagtBeheerder ? " " + Tekst.T("tweaks.beheerderLang") : "") + ":\n" +
        (t.Raakt.Count == 0 ? "  " + Tekst.T("tweaks.geenRegister") : string.Join("\n", t.Raakt.Select(p => "  " + p))))) +
        "\n\n" + Tekst.T("tweaks.oudeWaarden") + "\n" + TerugzetPad;

    private void ZetRegisterTweak(RegisterTweak t, bool aan)
    {
        try
        {
            if (t.VraagtBeheerder)
            {
                if (!VerhoogdUitvoeren(t, aan ? "aan" : "uit")) return;
            }
            else
            {
                var terug = TerugzetBestand.Laad(TerugzetPad);
                t.OnthoudOud(_register, terug);
                terug.Bewaar(TerugzetPad); // oude waarde staat op schijf vóór het schrijven
                t.Zet(_register, aan, terug);
            }
            Log.Schrijf($"Tweak {t.Id} {(aan ? "aan" : "uit")}");
            if (t.VraagtVerkennerHerstart)
                _melding(Tekst.T(aan ? "tweaks.aanHerstart" : "tweaks.uitHerstart", TNaam(t)), ToolTipIcon.Info);
            else
                _melding(Tekst.T(aan ? "tweaks.aan" : "tweaks.uit", TNaam(t)), ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Log.Schrijf($"Tweak {t.Id}: {ex.Message}");
            _melding(Tekst.T("melding.mislukt", TNaam(t), MeldingFout.Van(ex)), ToolTipIcon.Error);
        }
    }

    /// <summary>Start Vensterbaas.exe verhoogd voor één HKLM-tweak, na duidelijke uitleg; de gebruiker bevestigt zelf in UAC.</summary>
    private bool VerhoogdUitvoeren(RegisterTweak t, string actie)
    {
        var vraag = Tekst.T("tweaks.hklmVraag1", TNaam(t)) + "\n\n" +
                    string.Join("\n", t.Raakt) + "\n\n" + Tekst.T("tweaks.hklmVraag2", actie);
        if (MessageBox.Show(vraag, Tekst.T("tweaks.beheerderTitel"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return false;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Tweaks.VerhoogdeArgumenten(t.Id, actie, TerugzetPad))
            {
                UseShellExecute = true,
                Verb = "runas",
            });
            if (p is null) return false;
            p.WaitForExit(60_000);
            if (!p.HasExited || p.ExitCode != 0) throw new InvalidOperationException(p.HasExited ? Tekst.T("tweaks.hulpprocesCode", p.ExitCode) : Tekst.T("tweaks.hulpprocesStil"));
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED: gebruiker weigerde UAC
        {
            _melding(Tekst.T("tweaks.geenRechten"), ToolTipIcon.Warning);
            return false;
        }
    }

    private void ZetWinX(bool aan)
    {
        var terug = TerugzetBestand.Laad(TerugzetPad);
        terug.OnthoudEigen(Tweaks.WinX.Id, _inst.WinXOpMuis);
        terug.Bewaar(TerugzetPad);
        Tweaks.WinX.Zet(_inst, aan, terug);
        _inst.Bewaar();
        if (!_winX.Zet(_inst.WinXOpMuis, _inst.WinXSneltoets))
            _melding(Tekst.T("tweaks.sneltoetsBezet", _inst.WinXSneltoets), ToolTipIcon.Warning);
    }

    private void AllesTerugzetten()
    {
        var terug = TerugzetBestand.Laad(TerugzetPad);
        if (terug.Register.Count == 0 && terug.Eigen.Count == 0) { _melding(Tekst.T("tweaks.nietsTerug"), ToolTipIcon.Info); return; }
        if (MessageBox.Show(Tekst.T("tweaks.terugVraag") + "\n\n" +
                string.Join("\n", terug.Register.Select(o => $"{o.Pad}\\{(o.Naam.Length == 0 ? Tekst.T("tweaks.standaardWaarde") : o.Naam)} → {(o.Bestond ? (object?)o.Tekst ?? o.Dword : Tekst.T("tweaks.verwijderen"))}")),
                Tekst.T("tweaks.terugTitel"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            var gedaan = terug.ZetTerug(_register, filter: o => !o.Pad.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase));
            if (terug.Eigen.TryGetValue(Tweaks.WinX.Id, out var winx)) { _inst.WinXOpMuis = winx; _inst.Bewaar(); _winX.Zet(winx, _inst.WinXSneltoets); }
            terug.Eigen.Clear();
            terug.Bewaar(TerugzetPad);
            var hklm = terug.Register.Select(o => o.Tweak).Distinct().Select(Tweaks.ZoekRegister).OfType<RegisterTweak>().ToList();
            foreach (var t in hklm) VerhoogdUitvoeren(t, "terug");
            _melding(Tekst.T(hklm.Count > 0 ? "tweaks.teruggezetHklm" : "tweaks.teruggezet", gedaan.Count) +
                     (gedaan.Any(o => Tweaks.ZoekRegister(o.Tweak)?.VraagtVerkennerHerstart == true) ? " " + Tekst.T("tweaks.herstartZichtbaar") : ""), ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Log.Schrijf("Terugzetten: " + ex.Message);
            _melding(Tekst.T("tweaks.terugMislukt", MeldingFout.Van(ex)), ToolTipIcon.Error);
        }
    }

    /// <summary>Alleen op verzoek: sluit Verkenner in deze sessie en start hem opnieuw.</summary>
    private void VerkennerHerstarten()
    {
        if (MessageBox.Show(Tekst.T("tweaks.verkennerVraag"),
                Tekst.T("tweaks.verkennerTitel"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        Task.Run(() =>
        {
            try
            {
                int sessie = Process.GetCurrentProcess().SessionId;
                foreach (var p in Process.GetProcessesByName("explorer").Where(p => p.SessionId == sessie))
                    using (p) { p.Kill(); p.WaitForExit(5000); }
                Thread.Sleep(2000); // Windows start de shell meestal zelf opnieuw
                if (!Process.GetProcessesByName("explorer").Any(p => p.SessionId == sessie))
                    Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
                Log.Schrijf("Verkenner herstart op verzoek");
            }
            catch (Exception ex) { Log.Schrijf("Verkenner herstarten: " + ex.Message); }
        });
    }

    // ---------------------------------------------------------------- Vergrendelscherm

    public ToolStripMenuItem VergrendelMenu()
    {
        var menu = Tekst.Item(MenuSleutels.Vergrendelscherm);
        menu.DropDownItems.Add(Tekst.Item("vergrendel.afbeelding", (_, _) => KiesBron(map: false)));
        menu.DropDownItems.Add(Tekst.Item("vergrendel.map", (_, _) => KiesBron(map: true)));
        menu.DropDownItems.Add(new ToolStripMenuItem(Tekst.T("vergrendel.volgende"), null, (_, _) => VergrendelschermToepassen(volgende: true))
        { Enabled = _vergrendel.Bron.Length > 0 });

        var kleur = Tekst.Item("vergrendel.kleur");
        foreach (var (k, tekst) in new[] { (VergrendelKleur.Geen, Tekst.T("vergrendel.kleurGeen")), (VergrendelKleur.Grijswaarden, Tekst.T("vergrendel.grijs")), (VergrendelKleur.Sepia, Tekst.T("vergrendel.sepia")) })
            kleur.DropDownItems.Add(new ToolStripMenuItem(tekst, null, (_, _) => { _vergrendel.Kleur = k; BewaarEnToepassen(); }) { Checked = _vergrendel.Kleur == k });
        menu.DropDownItems.Add(kleur);

        var positie = Tekst.Item("vergrendel.positie");
        foreach (var (p, tekst) in new[] { (VergrendelPositie.Vullen, Tekst.T("vergrendel.vullen")), (VergrendelPositie.Passen, Tekst.T("vergrendel.passen")) })
            positie.DropDownItems.Add(new ToolStripMenuItem(tekst, null, (_, _) => { _vergrendel.Positie = p; BewaarEnToepassen(); }) { Checked = _vergrendel.Positie == p });
        menu.DropDownItems.Add(positie);

        var wissel = Tekst.Item("vergrendel.wisselen");
        foreach (var (m, tekst) in new[] { (0, Tekst.T("vergrendel.niet")), (15, Tekst.T("vergrendel.kwartier")), (60, Tekst.T("vergrendel.uur")), (1440, Tekst.T("vergrendel.dag")) })
            wissel.DropDownItems.Add(new ToolStripMenuItem(tekst, null, (_, _) => { _vergrendel.WisselMinuten = m; _vergrendel.Bewaar(); ZetWisseltimer(); }) { Checked = _vergrendel.WisselMinuten == m });
        wissel.DropDownItems.Add(new ToolStripSeparator());
        wissel.DropDownItems.Add(new ToolStripMenuItem(Tekst.T("vergrendel.willekeurig"), null, (_, _) => { _vergrendel.Willekeurig = !_vergrendel.Willekeurig; _vergrendel.Bewaar(); }) { Checked = _vergrendel.Willekeurig });
        menu.DropDownItems.Add(wissel);
        return menu;
    }

    private void KiesBron(bool map)
    {
        string? bron = null;
        if (map)
        {
            using var d = new FolderBrowserDialog { Description = Tekst.T("vergrendel.mapDialoog") };
            if (d.ShowDialog() == DialogResult.OK) bron = d.SelectedPath;
        }
        else
        {
            using var d = new OpenFileDialog
            {
                Title = Tekst.T("vergrendel.dialoogTitel"),
                Filter = Tekst.T("vergrendel.filter") + "|" + string.Join(";", Wallpaper.Extensies.Select(e => "*" + e)),
            };
            if (d.ShowDialog() == DialogResult.OK) bron = d.FileName;
        }
        if (bron is null) return;
        _vergrendel.Bron = bron;
        _vergrendel.Huidig = null;
        _vergrendel.Bewaar();
        ZetWisseltimer();
        VergrendelschermToepassen(volgende: true);
    }

    private void BewaarEnToepassen()
    {
        _vergrendel.Bewaar();
        if (_vergrendel.Bron.Length > 0) VergrendelschermToepassen(volgende: false);
    }

    private void ZetWisseltimer()
    {
        _wissel.Stop();
        bool isMap = Directory.Exists(_vergrendel.Bron);
        if (isMap && _vergrendel.WisselMinuten > 0)
        {
            _wissel.Interval = (int)Math.Min(int.MaxValue, _vergrendel.WisselMinuten * 60_000L);
            _wissel.Start();
        }
    }

    /// <summary>Kiest (zo nodig) de volgende afbeelding, bewerkt hem in de gegevensmap en zet hem via WinRT als vergrendelscherm.</summary>
    private void VergrendelschermToepassen(bool volgende, bool stil = false)
    {
        string? bron = !volgende && _vergrendel.Huidig is { } h && File.Exists(h) ? h : Vergrendelscherm.KiesVolgende(_vergrendel, _rnd);
        if (bron is null) { if (!stil) _melding(Tekst.T("vergrendel.geenAfbeeldingen", _vergrendel.Bron), ToolTipIcon.Warning); return; }
        _vergrendel.Huidig = bron;
        _vergrendel.Bewaar();
        var hoofd = Scherm.Alle().FirstOrDefault(s => s.Hoofdscherm)?.Grenzen ?? new Rechthoek(0, 0, 1920, 1080);
        var doel = new Size(hoofd.Breedte, hoofd.Hoogte); // fysieke pixels (PerMonitorV2)
        var kleur = _vergrendel.Kleur; var positie = _vergrendel.Positie;
        var ui = SynchronizationContext.Current;
        Task.Run(async () =>
        {
            try
            {
                string bestand = Vergrendelscherm.Voorbereid(bron, doel, positie, kleur);
                await VergrendelschermWinRT.Zet(bestand);
                Log.Schrijf($"Vergrendelscherm: {bron} -> {bestand}");
                if (!stil) Meld(ui, Tekst.T("vergrendel.ingesteld", Path.GetFileName(bron)), ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                Log.Schrijf("Vergrendelscherm: " + ex);
                Meld(ui, Tekst.T("vergrendel.mislukt", MeldingFout.Van(ex)), ToolTipIcon.Error);
            }
        });
    }

    private void Meld(SynchronizationContext? ui, string tekst, ToolTipIcon soort)
    {
        if (ui is null) _melding(tekst, soort); else ui.Post(_ => _melding(tekst, soort), null);
    }

    public void Dispose()
    {
        _wissel.Dispose();
        _winX.Dispose();
    }

    /// <summary>Eigen sneltoets die het Win+X-snelmenu op de muispositie opent.</summary>
    private sealed class WinXSneltoets : NativeWindow, IDisposable
    {
        private const int Id = 0x5758; // "WX"
        private bool _geregistreerd;
        private readonly ContextMenuStrip _menu = new();

        public WinXSneltoets()
        {
            CreateHandle(new CreateParams());
        }

        /// <summary>Bij elk openen opnieuw vullen, zodat een taalwissel meteen zichtbaar is.</summary>
        private void Vul()
        {
            _menu.Items.Clear();
            foreach (var i in Tweaks.WinXMenu)
            {
                if (i.Tekst == "-") { _menu.Items.Add(new ToolStripSeparator()); continue; }
                _menu.Items.Add(i.Weergave, null, (_, _) => Start(i));
            }
        }

        private static void Start(WinXItem i)
        {
            try { Process.Start(new ProcessStartInfo(i.Programma, i.Argumenten) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { Log.Schrijf($"Win+X {i.Tekst}: {ex.Message}"); }
        }

        public bool Zet(bool aan, string sneltoets)
        {
            if (_geregistreerd) { UnregisterHotKey(Handle, Id); _geregistreerd = false; }
            if (!aan) return true;
            if (!Sneltoets.TryParse(sneltoets, out var s)) return false;
            _geregistreerd = RegisterHotKey(Handle, Id, s.Modifiers | MOD_NOREPEAT, (uint)s.Toets);
            if (!_geregistreerd) Log.Schrijf($"Win+X-sneltoets {sneltoets} niet beschikbaar");
            return _geregistreerd;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == Id) { Vul(); _menu.Show(Cursor.Position); } // fysieke pixels
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (_geregistreerd) UnregisterHotKey(Handle, Id);
            _menu.Dispose();
            DestroyHandle();
        }
    }
}

/// <summary>De WinRT-aanroep voor het vergrendelscherm (vraagt TargetFramework net8.0-windows10.0.19041.0).</summary>
internal static class VergrendelschermWinRT
{
    public static async Task Zet(string bestand)
    {
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(bestand);
        await Windows.System.UserProfile.LockScreen.SetImageFileAsync(file);
    }

    /// <summary>Alleen lezen: het pad of de uri van de huidige vergrendelschermafbeelding.</summary>
    public static string Huidig() => Windows.System.UserProfile.LockScreen.OriginalImageFile?.ToString() ?? "(geen)";
}
