using System.Runtime.InteropServices;
using System.Text;
using Vensterbaas.Kern;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>
/// Multi-Monitor Taskbars: een appbar per gekozen scherm met alleen de vensters van dat scherm.
/// Vensterlijst via WinEvents (gedrosseld) plus een rustige ronde als vangnet; herbouw bij WM_DISPLAYCHANGE.
/// </summary>
internal sealed class TaakbalkModule : IDisposable
{
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003,
        EVENT_OBJECT_LOCATIONCHANGE = 0x800B, EVENT_OBJECT_NAMECHANGE = 0x800C;
    private const int WM_GETICON = 0x007F, WM_CLOSE = 0x0010, ICON_SMALL = 0, ICON_BIG = 1, ICON_SMALL2 = 2;
    private const int GCLP_HICON = -14, GCLP_HICONSM = -34;
    private const uint SMTO_ABORTIFHUNG = 0x2;

    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, uint vlaggen, uint ms, out IntPtr uit);
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] private static extern IntPtr GetClassLongPtr(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint toegang, bool erf, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr p, int vlaggen, StringBuilder pad, ref int lengte);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    private readonly Func<TaakbalkInstellingen> _inst;
    private readonly Dictionary<int, BalkVenster> _balken = new();
    private readonly List<WinEventHook> _hooks = new();
    private readonly System.Windows.Forms.Timer _uitgesteld = new() { Interval = 80 };
    private readonly System.Windows.Forms.Timer _ronde = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer _herbouw = new() { Interval = 500 };
    private readonly System.Windows.Forms.Timer _zweefKlok = new() { Interval = 450 };
    private readonly Dictionary<IntPtr, IntPtr> _iconen = new();
    private readonly Dictionary<string, Icon?> _procesIconen = new(StringComparer.OrdinalIgnoreCase);
    private SchermLuisteraar? _luisteraar;
    private VoorbeeldVenster? _voorbeeld;
    private BalkKnop? _zweefKnop;

    public TaakbalkModule(Func<TaakbalkInstellingen> inst)
    {
        _inst = inst;
        _uitgesteld.Tick += (_, _) => { _uitgesteld.Stop(); Vernieuw(); };
        _ronde.Tick += (_, _) => { Vernieuw(); foreach (var b in _balken.Values) b.KlokTik(); };
        _herbouw.Tick += (_, _) => { _herbouw.Stop(); Herbouw(); };
        _zweefKlok.Tick += (_, _) => { _zweefKlok.Stop(); ToonVoorbeeld(); };
        Herlaad();
    }

    private TaakbalkInstellingen Inst => _inst() ?? new TaakbalkInstellingen();

    /// <summary>Na aan/uit of "Instellingen herladen".</summary>
    public void Herlaad()
    {
        if (!Inst.Aan) { Opruimen(); return; }
        _luisteraar ??= new SchermLuisteraar(() => { _herbouw.Stop(); _herbouw.Start(); });
        if (_hooks.Count == 0)
        {
            _hooks.Add(new WinEventHook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_NAMECHANGE, (e, _, obj, child) =>
            {
                if (obj != OBJID_WINDOW || child != 0) return;
                if (e is EVENT_OBJECT_DESTROY or EVENT_OBJECT_SHOW or EVENT_OBJECT_HIDE or EVENT_OBJECT_LOCATIONCHANGE or EVENT_OBJECT_NAMECHANGE) Plan();
            }));
            _hooks.Add(new WinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, (_, _, _, _) => Plan()));
            _hooks.Add(new WinEventHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND, (_, _, _, _) => Plan()));
        }
        Herbouw();
        _ronde.Start();
    }

    private void Plan()
    {
        if (!_uitgesteld.Enabled) _uitgesteld.Start();
    }

    /// <summary>Alle balken opnieuw: na aanzetten, instellingen herladen of een schermwijziging.</summary>
    private void Herbouw()
    {
        SluitBalken();
        var inst = Inst;
        var schermen = Scherm.Alle();
        foreach (var s in Taakbalk.SchermenMetBalk(schermen, inst))
        {
            var balk = new BalkVenster(s, inst);
            balk.Geklikt += OpKlik;
            balk.Zweeft += k => { _zweefKnop = k; _zweefKlok.Stop(); if (k is null) _voorbeeld?.Verberg(); else _zweefKlok.Start(); };
            balk.Show();
            balk.KlokTik();
            _balken[s.Nummer] = balk;
        }
        Log.Schrijf($"Taakbalk aan op scherm(en): {(_balken.Count == 0 ? "geen" : string.Join(", ", _balken.Keys))} van {schermen.Count}");
        Vernieuw();
    }

    private void SluitBalken()
    {
        _voorbeeld?.Verberg();
        _zweefKnop = null;
        foreach (var b in _balken.Values) { b.Close(); b.Dispose(); }
        _balken.Clear();
    }

    /// <summary>Actief venster; op een bureaublad zonder invoer (proefbank) het bovenste appvenster, zoals DimModule.</summary>
    private static IntPtr Actief(IReadOnlyList<Venster> vensters)
    {
        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero) return GetAncestor(fg, GA_ROOT);
        return vensters.Count > 0 ? vensters[0].Handle : IntPtr.Zero;
    }

    private void Vernieuw()
    {
        if (_balken.Count == 0) return;
        var schermen = Scherm.Alle();
        var app = Venster.AlleAppVensters();
        var actief = Actief(app);
        var lijst = app.Select(v => new TaakbalkVenster(v.Handle, v.Titel, Plek(v))).ToList();
        var verdeeld = Taakbalk.Verdeel(lijst, schermen, _balken.Keys);
        foreach (var weg in _iconen.Keys.Where(h => !IsWindow(h)).ToList()) _iconen.Remove(weg);
        foreach (var (nummer, balk) in _balken)
            balk.ZetVensters(verdeeld[nummer], actief, Icoon);
        if (_voorbeeld?.Bron is { } bron && bron != IntPtr.Zero && !IsWindow(bron)) _voorbeeld.Verberg();
    }

    /// <summary>Plek om het scherm te bepalen; een geminimaliseerd venster telt op zijn normale plek.</summary>
    private static Rechthoek Plek(Venster v)
    {
        if (v.Toestand != Toestand.Minimaal) return v.Rechthoek;
        var r = v.Plaatsing.rcNormalPosition;
        return Rechthoek.VanRanden(r.Left, r.Top, r.Right, r.Bottom);
    }

    /// <summary>WM_GETICON (klein, dan groot), dan het klassepictogram, dan het pictogram van het programmabestand.</summary>
    private IntPtr Icoon(IntPtr h)
    {
        if (_iconen.TryGetValue(h, out var bekend) && bekend != IntPtr.Zero) return bekend;
        IntPtr icoon = IntPtr.Zero;
        foreach (var soort in new[] { ICON_SMALL2, ICON_SMALL, ICON_BIG })
        {
            if (SendMessageTimeout(h, WM_GETICON, new IntPtr(soort), IntPtr.Zero, SMTO_ABORTIFHUNG, 50, out var uit) != IntPtr.Zero && uit != IntPtr.Zero)
            { icoon = uit; break; }
        }
        if (icoon == IntPtr.Zero) icoon = GetClassLongPtr(h, GCLP_HICONSM);
        if (icoon == IntPtr.Zero) icoon = GetClassLongPtr(h, GCLP_HICON);
        if (icoon == IntPtr.Zero) icoon = ProcesIcoon(new Venster(h).ProcesId)?.Handle ?? IntPtr.Zero;
        _iconen[h] = icoon;
        return icoon;
    }

    private Icon? ProcesIcoon(uint pid)
    {
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        var p = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (p == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int n = sb.Capacity;
            if (!QueryFullProcessImageName(p, 0, sb, ref n)) return null;
            var pad = sb.ToString();
            if (!_procesIconen.TryGetValue(pad, out var icoon))
            {
                try { icoon = Icon.ExtractAssociatedIcon(pad); } catch { icoon = null; }
                _procesIconen[pad] = icoon;
            }
            return icoon;
        }
        finally { CloseHandle(p); }
    }

    private void OpKlik(BalkKnop knop, MouseButtons muis)
    {
        var v = new Venster(knop.Doel);
        if (!v.Bestaat) { Plan(); return; }
        var soort = muis switch { MouseButtons.Middle => TaakbalkMuisknop.Midden, MouseButtons.Right => TaakbalkMuisknop.Rechts, _ => TaakbalkMuisknop.Links };
        var actie = Taakbalk.BijKlik(soort, knop.IsActief, v.Toestand == Toestand.Minimaal);
        _voorbeeld?.Verberg();
        switch (actie)
        {
            case TaakbalkActie.Activeren:
                if (v.Toestand == Toestand.Minimaal) v.Herstel();
                v.Activeer();
                break;
            case TaakbalkActie.Minimaliseren: v.Minimaliseer(); break;
            case TaakbalkActie.Sluiten: PostMessage(v.Handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); break;
            case TaakbalkActie.Menu: ToonMenu(knop, v); return;
        }
        Log.Schrijf($"Taakbalk klik {muis}: {actie} \"{v.Titel}\"");
        Plan();
    }

    private void ToonMenu(BalkKnop knop, Venster v)
    {
        var schermen = Scherm.Alle();
        var eigen = Taakbalk.SchermVan(Plek(v), schermen);
        var menu = new ContextMenuStrip();
        foreach (var id in Taakbalk.MenuFuncties(eigen, schermen.Count))
        {
            var f = Functies.Zoek(id);
            if (f is null) continue;
            var item = new ToolStripMenuItem(Tekst.FunctieNaam(f.Id, f.Naam), null, (_, _) =>
            {
                try { f.Uitvoeren(v); } catch (Exception ex) { Log.Schrijf($"Taakbalk {id}: {ex.Message}"); }
                Plan();
            });
            if (id == "altijd-bovenop") item.Checked = v.AltijdBovenop;
            menu.Items.Add(item);
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Tekst.T("taakbalk.sluiten"), null, (_, _) => PostMessage(v.Handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero));
        menu.Closed += (_, _) => BeginInvokeVeilig(knop, menu.Dispose);
        menu.Show(Cursor.Position);
    }

    private static void BeginInvokeVeilig(Control c, Action a)
    {
        if (c.IsHandleCreated && !c.IsDisposed) c.BeginInvoke(a); else a();
    }

    private void ToonVoorbeeld()
    {
        var k = _zweefKnop;
        if (k is null || k.IsDisposed || !k.Visible || k.Parent is not BalkVenster balk) return;
        _voorbeeld ??= new VoorbeeldVenster();
        var scherm = k.RectangleToScreen(k.ClientRectangle);
        bool ok = _voorbeeld.Toon(k.Doel, scherm, balk.Scherm.Grenzen, balk.Positie == TaakbalkPositie.Boven, balk.Schaal);
        if (!ok) Log.Schrijf("Taakbalk: voorbeeld niet beschikbaar (DwmRegisterThumbnail mislukt)");
    }

    private void Opruimen()
    {
        _ronde.Stop();
        _uitgesteld.Stop();
        _herbouw.Stop();
        _zweefKlok.Stop();
        foreach (var h in _hooks) h.Dispose();
        _hooks.Clear();
        SluitBalken();
        _voorbeeld?.Dispose();
        _voorbeeld = null;
        _luisteraar?.Dispose();
        _luisteraar = null;
        _iconen.Clear();
    }

    public void Dispose()
    {
        Opruimen();
        Appbars.VerwijderAlles();
        _ronde.Dispose(); _uitgesteld.Dispose(); _herbouw.Dispose(); _zweefKlok.Dispose();
        foreach (var i in _procesIconen.Values) i?.Dispose();
    }
}

/// <summary>Verborgen topniveauvenster dat WM_DISPLAYCHANGE ontvangt (berichtvensters krijgen geen broadcasts).</summary>
internal sealed class SchermLuisteraar : NativeWindow, IDisposable
{
    private const int WM_DISPLAYCHANGE = 0x007E, WM_SETTINGCHANGE = 0x001A, SPI_SETWORKAREA = 0x002F, WM_DPICHANGED = 0x02E0;
    private readonly Action _gewijzigd;

    public SchermLuisteraar(Action gewijzigd)
    {
        _gewijzigd = gewijzigd;
        CreateHandle(new CreateParams { Caption = "Vensterbaas schermluisteraar", Style = unchecked((int)0x80000000) });
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_DISPLAYCHANGE || m.Msg == WM_DPICHANGED) { Log.Schrijf("Taakbalk: schermwijziging, balken opnieuw"); _gewijzigd(); }
        base.WndProc(ref m);
    }

    public void Dispose() => DestroyHandle();
}
