using System.Runtime.InteropServices;
using Microsoft.Win32;
using Vensterbaas.Kern;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>
/// Monitor Fading: dimt inactieve schermen, of alles behalve het actieve venster, met een klik-door overlay per scherm.
/// Volgt het actieve venster via EVENT_SYSTEM_FOREGROUND en (gedrosseld) EVENT_OBJECT_LOCATIONCHANGE.
/// </summary>
internal sealed class DimModule : IDisposable
{
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;

    private readonly Func<DimInstellingen> _instellingen;
    private readonly List<DimOverlay> _overlays = new();
    private readonly System.Windows.Forms.Timer _drossel = new() { Interval = 33 };
    private readonly System.Windows.Forms.Timer _wacht = new() { Interval = 250 };
    private readonly uint _eigenPid = (uint)Environment.ProcessId;
    private WinEventHook? _voorgrondHook, _plekHook;
    private IReadOnlyList<Scherm> _schermen = Array.Empty<Scherm>();
    private IntPtr _actief;
    private volatile bool _schermenGewijzigd;

    public DimModule(Func<DimInstellingen> instellingen)
    {
        _instellingen = instellingen;
        _drossel.Tick += (_, _) => { _drossel.Stop(); Bijwerken(); };
        // Vangnet: schermwijzigingen (komen van een andere thread) en een voorgrond die zonder event verandert.
        _wacht.Tick += (_, _) =>
        {
            if (_schermenGewijzigd) { _schermenGewijzigd = false; Herlaad(); }
            else if (BepaalActief() != _actief) Bijwerken();
        };
        SystemEvents.DisplaySettingsChanged += OpSchermWijziging;
        Herlaad();
    }

    private void OpSchermWijziging(object? sender, EventArgs e) => _schermenGewijzigd = true;

    /// <summary>Instellingen of schermen gewijzigd: hooks en overlays opnieuw opzetten.</summary>
    public void Herlaad()
    {
        var inst = _instellingen();
        if (inst.Stand == DimStand.Uit)
        {
            StopVolgen();
            foreach (var o in _overlays) o.Dispose();
            _overlays.Clear();
            return;
        }
        if (_voorgrondHook is null)
        {
            _voorgrondHook = new WinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, (_, _, _, _) => Bijwerken());
            _plekHook = new WinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, (_, hwnd, obj, child) =>
            {
                if (obj == OBJID_WINDOW && child == 0 && hwnd == _actief && !_drossel.Enabled) _drossel.Start();
            });
            _wacht.Start();
        }
        _schermen = Scherm.Alle();
        while (_overlays.Count > _schermen.Count) { _overlays[^1].Dispose(); _overlays.RemoveAt(_overlays.Count - 1); }
        while (_overlays.Count < _schermen.Count) _overlays.Add(new DimOverlay());
        Bijwerken();
    }

    private void StopVolgen()
    {
        _voorgrondHook?.Dispose(); _voorgrondHook = null;
        _plekHook?.Dispose(); _plekHook = null;
        _wacht.Stop(); _drossel.Stop();
    }

    /// <summary>Het venster waar de gebruiker mee werkt. Eigen vensters (traymenu) en het bureaublad laten de vorige keuze staan.</summary>
    private IntPtr BepaalActief()
    {
        var h = GetForegroundWindow();
        if (h != IntPtr.Zero)
        {
            h = GetAncestor(h, GA_ROOT);
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == _eigenPid) return _actief;
            return new Venster(h).Klasse is "Progman" or "WorkerW" ? _actief : h;
        }
        // Geen voorgrondvenster (bijv. een bureaublad zonder invoer): het bovenste appvenster in de Z-volgorde.
        return Venster.AlleAppVensters().FirstOrDefault(v => v.ProcesId != _eigenPid)?.Handle ?? IntPtr.Zero;
    }

    private void Bijwerken()
    {
        var inst = _instellingen();
        if (inst.Stand == DimStand.Uit || _schermen.Count == 0) return;
        _actief = BepaalActief();

        Rechthoek? rand = null;
        int? scherm = null;
        if (_actief != IntPtr.Zero && IsWindow(_actief) && IsWindowVisible(_actief) && !IsIconic(_actief))
        {
            rand = new Venster(_actief).Rechthoek;
            scherm = Scherm.VanVenster(_actief, _schermen).Nummer;
        }
        var plan = Dimmen.Plan(inst.Stand, _schermen.Select(s => s.Grenzen).ToList(), scherm, rand);
        byte alpha = Dimmen.Alpha(inst.Procent);
        var (r, g, b) = Dimmen.Kleur(inst.Kleur);
        var kleur = Color.FromArgb(r, g, b);
        for (int i = 0; i < _overlays.Count; i++)
        {
            var vlak = plan.FirstOrDefault(p => p.Scherm == i + 1);
            if (vlak is null) _overlays[i].Verberg();
            else _overlays[i].Toon(vlak, alpha, kleur);
        }
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OpSchermWijziging;
        StopVolgen();
        _drossel.Dispose(); _wacht.Dispose();
        foreach (var o in _overlays) o.Dispose();
        _overlays.Clear();
    }
}

/// <summary>Randloze, klik-door, altijd-bovenop overlay die nooit focus krijgt. Grenzen in fysieke pixels.</summary>
internal sealed class DimOverlay : Form
{
    private const int WM_NCHITTEST = 0x0084, HTTRANSPARENT = -1, WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3,
        WM_DPICHANGED = 0x02E0;
    private const uint SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll")] private static extern bool SetWindowRgn(IntPtr hwnd, IntPtr rgn, bool redraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(IntPtr doel, IntPtr a, IntPtr b, int modus);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    private const int RGN_OR = 2;

    private Rechthoek _grenzen;
    private Rechthoek? _gat;
    private bool _vormGezet, _zichtbaar;
    private byte _alpha = 128;

    public DimOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Text = "Vensterbaas dimmen";
        BackColor = Color.Black;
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
        SetLayeredWindowAttributes(Handle, 0, _alpha, LWA_ALPHA);
    }

    public void Toon(DimVlak vlak, byte alpha, Color kleur)
    {
        var stukken = Dimmen.VormMetGat(new Rechthoek(0, 0, vlak.Grenzen.Breedte, vlak.Grenzen.Hoogte), vlak.Gat);
        if (stukken.Count == 0) { Verberg(); return; } // venster dekt het hele scherm
        if (BackColor != kleur) BackColor = kleur;
        var h = Handle; // maakt het venster aan als dat nog niet bestond
        if (alpha != _alpha) { _alpha = alpha; SetLayeredWindowAttributes(h, 0, alpha, LWA_ALPHA); }
        if (!_vormGezet || vlak.Gat != _gat || vlak.Grenzen.Breedte != _grenzen.Breedte || vlak.Grenzen.Hoogte != _grenzen.Hoogte)
        {
            ZetVorm(h, vlak.Gat is null ? null : stukken);
            _gat = vlak.Gat;
            _vormGezet = true;
        }
        _grenzen = vlak.Grenzen;
        SetWindowPos(h, HWND_TOPMOST, _grenzen.Links, _grenzen.Boven, _grenzen.Breedte, _grenzen.Hoogte,
            SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_SHOWWINDOW);
        _zichtbaar = true;
    }

    public void Verberg()
    {
        if (!_zichtbaar || !IsHandleCreated) return;
        ShowWindow(Handle, SW_HIDE);
        _zichtbaar = false;
    }

    /// <summary>Vensterregio uit losse rechthoeken; null = hele venster.</summary>
    private static void ZetVorm(IntPtr h, IReadOnlyList<Rechthoek>? stukken)
    {
        if (stukken is null) { SetWindowRgn(h, IntPtr.Zero, true); return; }
        var rgn = CreateRectRgn(0, 0, 0, 0);
        foreach (var s in stukken)
        {
            var stuk = CreateRectRgn(s.Links, s.Boven, s.Rechts, s.Onder);
            CombineRgn(rgn, rgn, stuk, RGN_OR);
            DeleteObject(stuk);
        }
        if (!SetWindowRgn(h, rgn, true)) DeleteObject(rgn); // bij succes is de regio van Windows
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_NCHITTEST: m.Result = (IntPtr)HTTRANSPARENT; return;
            case WM_MOUSEACTIVATE: m.Result = (IntPtr)MA_NOACTIVATE; return;
            case WM_DPICHANGED:
                // Niet schalen: de overlay blijft precies op de fysieke schermgrenzen.
                SetWindowPos(Handle, IntPtr.Zero, _grenzen.Links, _grenzen.Boven, _grenzen.Breedte, _grenzen.Hoogte,
                    SWP_NOZORDER | SWP_NOACTIVATE);
                m.Result = IntPtr.Zero;
                return;
        }
        base.WndProc(ref m);
    }
}
