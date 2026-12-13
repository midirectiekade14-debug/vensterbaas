using Microsoft.Win32;
using Vensterbaas.Kern;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>
/// Monitor Splitting: zet de splitsing voor de hele app (Splitsen.Actief), onderschept desgewenst een echt maximaliseren
/// (venster gaat in zijn deel) en tekent desgewenst klik-door scheidingslijnen tussen de delen.
/// </summary>
internal sealed class SplitsModule : IDisposable
{
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const int CHILDID_SELF = 0;

    private readonly Func<SplitsInstellingen> _instellingen;
    private readonly Action _bewaar;
    private readonly SynchronizationContext _ui;
    private readonly List<LijnOverlay> _lijnen = new();
    private readonly Dictionary<IntPtr, Rechthoek> _laatsteNormaal = new();
    private readonly Dictionary<IntPtr, Rechthoek> _voorDeel = new();
    private WinEventHook? _hook;

    public SplitsModule(Func<SplitsInstellingen> instellingen, Action bewaar)
    {
        _instellingen = instellingen;
        _bewaar = bewaar;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        SystemEvents.DisplaySettingsChanged += OpSchermWijziging;
        Herlaad();
    }

    public void Herlaad()
    {
        var inst = _instellingen();
        bool iets = inst.Schermen.Values.Any(d => d is { Count: > 1 });
        // Monitor-ids alleen lezen (CCD); oude sleutels met een apparaatnaam stil omzetten naar de id.
        Splitsen.Ids = iets ? Splitsen.LeesMonitorIds() : new Dictionary<string, string>();
        if (iets && Splitsen.Migreer(inst, Splitsen.Ids))
        {
            Log.Schrijf("Splitsen: sleutels omgezet naar monitor-id");
            _bewaar();
        }
        Splitsen.Actief = iets ? inst : null;

        bool hookNodig = iets && inst.MaximaliserenInDeel;
        if (hookNodig && _hook is null)
            _hook = new WinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, OpLocatie);
        else if (!hookNodig && _hook is not null) { _hook.Dispose(); _hook = null; _laatsteNormaal.Clear(); _voorDeel.Clear(); }

        TekenLijnen(iets && inst.Scheidingslijnen ? inst : null);
        if (iets) Log.Schrijf($"Splitsen: {Scherm.AlleVirtueel().Count} virtuele schermen" +
            (hookNodig ? ", maximaliseren in deel aan" : "") + (inst.Scheidingslijnen ? ", scheidingslijnen aan" : ""));
    }

    private void OpSchermWijziging(object? s, EventArgs e) => _ui.Post(_ => Herlaad(), null);

    private void OpLocatie(uint e, IntPtr hwnd, int obj, int child)
    {
        if (obj != OBJID_WINDOW || child != CHILDID_SELF || hwnd == IntPtr.Zero) return;
        if (!IsZoomed(hwnd))
        {
            if (!IsIconic(hwnd) && _laatsteNormaal.Count < 4096) _laatsteNormaal[hwnd] = new Venster(hwnd).Rechthoek;
            return;
        }
        var v = new Venster(hwnd);
        if (!v.IsAppVenster) return;
        // Niet binnen de hook zelf verplaatsen: na afloop op de UI-thread.
        _ui.Post(_ => ZetInDeel(v), null);
    }

    private void ZetInDeel(Venster v)
    {
        if (!v.Bestaat || v.Toestand != Toestand.Maximaal || Splitsen.Actief is null) return;
        var schermen = Scherm.AlleVirtueel();
        var h = MonitorFromWindow(v.Handle, MONITOR_DEFAULTTONEAREST);
        var delen = schermen.Where(s => s.Handle == h && s.Deel > 0).ToList();
        if (delen.Count == 0) return; // dit scherm is niet gesplitst: gewoon maximaal laten

        _laatsteNormaal.TryGetValue(v.Handle, out var normaal);
        var bron = normaal.Breedte > 0 ? normaal : v.Rechthoek;
        var deel = delen[Geometrie.MeesteOverlap(bron, delen.Select(d => d.Werkgebied).ToList())];

        // Vulde het venster het deel al, dan werkt maximaliseren als herstellen naar de plek van daarvoor.
        Rechthoek doel = deel.Werkgebied;
        if (bron == deel.Werkgebied && _voorDeel.TryGetValue(v.Handle, out var vorig)) { doel = vorig; _voorDeel.Remove(v.Handle); }
        else if (normaal.Breedte > 0) _voorDeel[v.Handle] = normaal;

        v.ZetRechthoek(doel); // herstelt eerst (SW_RESTORE), zet daarna de rand precies op het deel
        Log.Schrijf($"Splitsen: maximaliseren {v.Proces} -> {(doel == deel.Werkgebied ? $"deel {deel.Nummer}" : "terug")} {doel}");
    }

    private void TekenLijnen(SplitsInstellingen? inst)
    {
        var stroken = inst is null ? new List<Rechthoek>() : Splitsen.Scheidingslijnen(Scherm.AlleVirtueel(), inst.LijnDikte);
        while (_lijnen.Count > stroken.Count) { _lijnen[^1].Dispose(); _lijnen.RemoveAt(_lijnen.Count - 1); }
        while (_lijnen.Count < stroken.Count) _lijnen.Add(new LijnOverlay());
        var kleur = Kleur(inst?.LijnKleur);
        for (int i = 0; i < stroken.Count; i++) _lijnen[i].Toon(stroken[i], kleur);
    }

    private static Color Kleur(string? hex)
    {
        try { return hex is { Length: > 0 } ? ColorTranslator.FromHtml(hex) : Color.Gray; }
        catch { return Color.Gray; }
    }

    /// <summary>Traymenu: "Scherm splitsen" voor het scherm onder de muis (bepaald bij het openen van het menu).</summary>
    public static ToolStripMenuItem Menu(SplitsInstellingen inst, Action bewaar, Action herlaad)
    {
        var pos = Cursor.Position;
        var schermen = Scherm.Alle();
        var scherm = schermen.FirstOrDefault(s => s.Grenzen.Bevat(pos.X, pos.Y)) ?? schermen[0];
        var ids = Splitsen.LeesMonitorIds();
        var huidig = Splitsen.DelenVan(inst, scherm, ids);
        var item = Tekst.Item(MenuSleutels.Splitsen, null, scherm.Nummer);
        void Keuze(string tekst, List<SplitsDeel>? delen)
        {
            bool aan = delen is null ? huidig is not { Count: > 1 } : Gelijk(huidig, delen);
            item.DropDownItems.Add(new ToolStripMenuItem(tekst, null, (_, _) =>
            {
                Splitsen.Zet(inst, scherm, ids, delen);
                bewaar(); herlaad();
            }) { Checked = aan });
        }
        Keuze(Tekst.T("splitsen.uit"), null);
        Keuze(Tekst.T("splitsen.kolommen", 2), Splitsen.Kolommen(2));
        Keuze(Tekst.T("splitsen.kolommen", 3), Splitsen.Kolommen(3));
        Keuze("2x2", Splitsen.Raster(2, 2));
        item.DropDownItems.Add(new ToolStripSeparator());
        item.DropDownItems.Add(new ToolStripMenuItem(Tekst.T("splitsen.maximaliseren"), null, (_, _) =>
        {
            inst.MaximaliserenInDeel = !inst.MaximaliserenInDeel; bewaar(); herlaad();
        }) { Checked = inst.MaximaliserenInDeel });
        item.DropDownItems.Add(new ToolStripMenuItem(Tekst.T("splitsen.scheidingslijnen"), null, (_, _) =>
        {
            inst.Scheidingslijnen = !inst.Scheidingslijnen; bewaar(); herlaad();
        }) { Checked = inst.Scheidingslijnen });
        return item;
    }

    private static bool Gelijk(List<SplitsDeel>? a, List<SplitsDeel> b) =>
        a is not null && a.Count == b.Count && a.Zip(b).All(p =>
            Math.Abs(p.First.Links - p.Second.Links) < 1e-6 && Math.Abs(p.First.Boven - p.Second.Boven) < 1e-6 &&
            Math.Abs(p.First.Breedte - p.Second.Breedte) < 1e-6 && Math.Abs(p.First.Hoogte - p.Second.Hoogte) < 1e-6);

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OpSchermWijziging;
        _hook?.Dispose();
        foreach (var l in _lijnen) l.Dispose();
        _lijnen.Clear();
        Splitsen.Actief = null;
    }
}

/// <summary>Dunne scheidingslijn: klik-door, nooit actief, altijd bovenop (zelfde stijl als de dim-overlay).</summary>
internal sealed class LijnOverlay : Form
{
    private const int WM_NCHITTEST = 0x0084, HTTRANSPARENT = -1, WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
    private const uint SWP_SHOWWINDOW = 0x0040;

    public LijnOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Text = "Vensterbaas scheidingslijn";
        BackColor = Color.Gray;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= (int)(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST);
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetLayeredWindowAttributes(Handle, 0, 200, LWA_ALPHA);
    }

    public void Toon(Rechthoek r, Color kleur)
    {
        if (BackColor != kleur) BackColor = kleur;
        // Fysieke pixels via SetWindowPos: geen WinForms-schaling ertussen.
        SetWindowPos(Handle, HWND_TOPMOST, r.Links, r.Boven, r.Breedte, r.Hoogte, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST) { m.Result = (IntPtr)HTTRANSPARENT; return; }
        if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
        base.WndProc(ref m);
    }
}
