using System.Runtime.InteropServices;
using Vensterbaas.Kern;
using Vensterbaas.Kern.Interop;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>Appbar-registratie via SHAppBarMessage, plus een vangnet dat alle balken afmeldt bij afsluiten of een crash.</summary>
internal static class Appbars
{
    public const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3, ABM_ACTIVATE = 6, ABM_WINDOWPOSCHANGED = 9;
    public const uint ABE_TOP = 1, ABE_BOTTOM = 3;
    public const int ABN_POSCHANGED = 1, ABN_FULLSCREENAPP = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string naam);

    public static readonly uint Terugmelding = RegisterWindowMessage("Vensterbaas.Taakbalk.Appbar");
    private static readonly HashSet<IntPtr> Actief = new();
    private static bool _vangnet;

    public static APPBARDATA Data(IntPtr hwnd, uint rand = ABE_BOTTOM, RECT rc = default) => new()
    {
        cbSize = (uint)Marshal.SizeOf<APPBARDATA>(), hWnd = hwnd, uCallbackMessage = Terugmelding, uEdge = rand, rc = rc,
    };

    public static UIntPtr Bericht(uint msg, ref APPBARDATA data) => SHAppBarMessage(msg, ref data);

    /// <summary>ABM_NEW; false als er op dit bureaublad geen shell is die appbars beheert.</summary>
    public static bool Nieuw(IntPtr hwnd)
    {
        ZetVangnet();
        var d = Data(hwnd);
        bool ok = SHAppBarMessage(ABM_NEW, ref d) != UIntPtr.Zero;
        if (ok) lock (Actief) Actief.Add(hwnd);
        return ok;
    }

    public static void Verwijder(IntPtr hwnd)
    {
        lock (Actief) if (!Actief.Remove(hwnd)) return;
        var d = Data(hwnd);
        SHAppBarMessage(ABM_REMOVE, ref d);
        Log.Schrijf($"Taakbalk: ABM_REMOVE {hwnd}");
    }

    /// <summary>Alle balken afmelden (afsluiten, sessie-einde, crash): het werkgebied moet weer heel worden.</summary>
    public static void VerwijderAlles()
    {
        List<IntPtr> lijst;
        lock (Actief) lijst = Actief.ToList();
        foreach (var h in lijst) Verwijder(h);
    }

    private static void ZetVangnet()
    {
        if (_vangnet) return;
        _vangnet = true;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => VerwijderAlles();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => VerwijderAlles();
    }
}

/// <summary>De balk op één scherm: appbar aan de rand, knoppen voor de vensters van dat scherm, klok rechts.</summary>
internal sealed class BalkVenster : Form
{
    public const string VensterTitel = "Vensterbaas taakbalk";
    private const int WM_ACTIVATE = 0x0006, WM_WINDOWPOSCHANGED = 0x0047, WM_ENDSESSION = 0x0016, WS_POPUP = unchecked((int)0x80000000);
    private const int MDT_EFFECTIVE_DPI = 0;
    private static readonly IntPtr HWND_BOTTOM = new(1);

    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hmon, int soort, out uint x, out uint y);

    private readonly Dictionary<IntPtr, BalkKnop> _knoppen = new();
    private List<IntPtr> _volgorde = new();
    private bool _geenShell, _volScherm;
    private string _klokTekst = "";
    private int _verborgen;
    private Font? _letter;

    /// <summary>Proefhaak: wParam = knopvenster; doet hetzelfde als met de muis boven die knop blijven (voor de proefbank, waar geen echte cursor is).</summary>
    public static readonly uint ToonVoorbeeldBericht = Appbars.RegisterWindowMessage("Vensterbaas.Taakbalk.ToonVoorbeeld");

    public Scherm Scherm { get; private set; }
    public TaakbalkInstellingen Inst { get; set; }
    public double Schaal { get; private set; } = 1.0;
    public TaakbalkPositie Positie => Taakbalk.LeesPositie(Inst.Positie);
    public bool IsAppbar { get; private set; }
    public event Action<BalkKnop, MouseButtons>? Geklikt;
    public event Action<BalkKnop?>? Zweeft;

    public BalkVenster(Scherm scherm, TaakbalkInstellingen inst)
    {
        Scherm = scherm;
        Inst = inst;
        Text = VensterTitel;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(28, 30, 36);
        ForeColor = Color.FromArgb(235, 235, 240);
        DoubleBuffered = true;
        TopMost = true;
        Schaal = DpiVan(scherm) / 96.0;
        Bounds = new Rectangle(scherm.Grenzen.Links, scherm.Grenzen.Onder - Taakbalk.Px(Taakbalk.LogischeHoogte, Schaal),
            scherm.Grenzen.Breedte, Taakbalk.Px(Taakbalk.LogischeHoogte, Schaal));
    }

    private static uint DpiVan(Scherm s) => GetDpiForMonitor(s.Handle, MDT_EFFECTIVE_DPI, out uint x, out _) == 0 && x > 0 ? x : 96;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style = WS_POPUP;
            cp.ExStyle |= (int)(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST);
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        IsAppbar = Appbars.Nieuw(Handle);
        _geenShell = !IsAppbar;
        Log.Schrijf(IsAppbar
            ? $"Taakbalk scherm {Scherm.Nummer}: ABM_NEW gelukt"
            : $"Taakbalk scherm {Scherm.Nummer}: ABM_NEW mislukt (geen appbar-shell op dit bureaublad), balk zonder werkgebiedreservering");
        Plaats();
    }

    /// <summary>ABM_QUERYPOS + ABM_SETPOS met de DPI-bewuste hoogte, daarna de balk op die plek zetten.</summary>
    public void Plaats()
    {
        if (!IsHandleCreated) return;
        Schaal = DpiVan(Scherm) / 96.0;
        int hoogte = Taakbalk.Px(Taakbalk.LogischeHoogte, Schaal);
        var rand = Positie == TaakbalkPositie.Boven ? Appbars.ABE_TOP : Appbars.ABE_BOTTOM;
        var doel = Taakbalk.Voorstel(Scherm.Grenzen, Positie, hoogte);
        if (!_geenShell)
        {
            var d = Appbars.Data(Handle, rand, Naar(doel));
            Appbars.Bericht(Appbars.ABM_QUERYPOS, ref d);
            d.rc = Naar(Taakbalk.NaQuery(Rechthoek.VanRanden(d.rc.Left, d.rc.Top, d.rc.Right, d.rc.Bottom), Positie, hoogte));
            Appbars.Bericht(Appbars.ABM_SETPOS, ref d);
            doel = Rechthoek.VanRanden(d.rc.Left, d.rc.Top, d.rc.Right, d.rc.Bottom);
        }
        SetWindowPos(Handle, _volScherm ? HWND_BOTTOM : HWND_TOPMOST, doel.Links, doel.Boven, doel.Breedte, doel.Hoogte, SWP_NOACTIVATE);
        var oud = _letter; // alleen het eigen lettertype opruimen, nooit het gedeelde standaardlettertype
        _letter = new Font("Segoe UI", Taakbalk.Px(12, Schaal), GraphicsUnit.Pixel);
        Font = _letter;
        oud?.Dispose();
        Indelen();
        Log.Schrijf($"Taakbalk scherm {Scherm.Nummer}: {doel} (schaal {Schaal:0.##}, appbar {(IsAppbar ? "ja" : "nee")})");
    }

    private static RECT Naar(Rechthoek r) => new() { Left = r.Links, Top = r.Boven, Right = r.Rechts, Bottom = r.Onder };

    /// <summary>Nieuwe vensterlijst voor deze balk; knoppen worden hergebruikt, de volgorde blijft staan.</summary>
    public void ZetVensters(IReadOnlyList<TaakbalkVenster> vensters, IntPtr actief, Func<IntPtr, IntPtr> icoon)
    {
        _volgorde = Taakbalk.Volgorde(_volgorde, vensters.Select(v => v.Handle));
        var perHandle = vensters.ToDictionary(v => v.Handle);
        foreach (var weg in _knoppen.Keys.Where(h => !perHandle.ContainsKey(h)).ToList())
        {
            var k = _knoppen[weg];
            _knoppen.Remove(weg);
            Controls.Remove(k);
            k.Dispose();
        }
        foreach (var h in _volgorde)
        {
            if (!_knoppen.TryGetValue(h, out var k))
            {
                k = new BalkKnop(h);
                k.MouseUp += (_, e) => Geklikt?.Invoke(k, e.Button);
                k.MouseEnter += (_, _) => Zweeft?.Invoke(k);
                k.MouseLeave += (_, _) => Zweeft?.Invoke(null);
                _knoppen[h] = k;
                Controls.Add(k);
            }
            k.Bijwerken(perHandle[h].Titel, h == actief, icoon(h));
        }
        Indelen();
    }

    private void Indelen()
    {
        var gebied = Taakbalk.KnopGebied(ClientSize.Width, ClientSize.Height, Inst.ToonKlok, Schaal);
        var indeling = Taakbalk.Indeling(_volgorde.Count, gebied, Taakbalk.Px(Math.Max(1, Inst.KnopBreedte), Schaal),
            Taakbalk.Px(Taakbalk.LogischeMinKnop, Schaal), Taakbalk.Px(Taakbalk.LogischeTussenruimte, Schaal));
        for (int i = 0; i < _volgorde.Count; i++)
        {
            if (!_knoppen.TryGetValue(_volgorde[i], out var k)) continue;
            if (i < indeling.Knoppen.Count)
            {
                var r = indeling.Knoppen[i];
                k.Schaal = Schaal;
                k.SetBounds(r.Links, r.Boven, r.Breedte, r.Hoogte);
                k.Visible = true;
            }
            else k.Visible = false;
        }
        _verborgen = indeling.Verborgen;
        Invalidate();
    }

    public IEnumerable<BalkKnop> Knoppen => _volgorde.Where(_knoppen.ContainsKey).Select(h => _knoppen[h]);

    public void KlokTik()
    {
        var nu = Inst.ToonKlok ? DateTime.Now.ToString("HH:mm") + "\n" + DateTime.Now.ToString(Tekst.T("taakbalk.datumnotatie")) : "";
        if (nu == _klokTekst) return;
        _klokTekst = nu;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int klokB = Taakbalk.Px(Taakbalk.LogischeKlokBreedte, Schaal);
        if (Inst.ToonKlok && _klokTekst.Length > 0)
            TextRenderer.DrawText(e.Graphics, _klokTekst, Font, new Rectangle(ClientSize.Width - klokB, 0, klokB, ClientSize.Height), ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        if (_verborgen > 0)
        {
            var gebied = Taakbalk.KnopGebied(ClientSize.Width, ClientSize.Height, Inst.ToonKlok, Schaal);
            TextRenderer.DrawText(e.Graphics, $"+{_verborgen}", Font,
                new Rectangle(gebied.Rechts - Taakbalk.Px(32, Schaal), 0, Taakbalk.Px(32, Schaal), ClientSize.Height), ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Plaats();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == (int)ToonVoorbeeldBericht)
        {
            var gezocht = m.WParam;
            var knop = _knoppen.Values.FirstOrDefault(k => k.IsHandleCreated && k.Handle == gezocht);
            if (knop is not null) Zweeft?.Invoke(knop);
            return;
        }
        if (m.Msg == (int)Appbars.Terugmelding)
        {
            switch ((int)m.WParam)
            {
                case Appbars.ABN_POSCHANGED: Plaats(); break;
                case Appbars.ABN_FULLSCREENAPP:
                    _volScherm = m.LParam != IntPtr.Zero; // schermvullende app: balk zakt naar achteren
                    SetWindowPos(Handle, _volScherm ? HWND_BOTTOM : HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    break;
            }
            return;
        }
        base.WndProc(ref m);
        if (!IsAppbar) return;
        if (m.Msg == WM_ACTIVATE) { var d = Appbars.Data(Handle); Appbars.Bericht(Appbars.ABM_ACTIVATE, ref d); }
        else if (m.Msg == WM_WINDOWPOSCHANGED) { var d = Appbars.Data(Handle); Appbars.Bericht(Appbars.ABM_WINDOWPOSCHANGED, ref d); }
        else if (m.Msg == WM_ENDSESSION && m.WParam != IntPtr.Zero) Appbars.VerwijderAlles();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (IsAppbar) Appbars.Verwijder(Handle);
        IsAppbar = false;
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { _letter?.Dispose(); _letter = null; }
    }
}

/// <summary>Eén vensterknop: icoon + titel, actief venster gemarkeerd. Echte kindvensters met de titel als tekst.</summary>
internal sealed class BalkKnop : Control
{
    private const int DI_NORMAL = 3;
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr icon, int cx, int cy, int stap, IntPtr rand, int vlaggen);

    public IntPtr Doel { get; }
    public bool IsActief { get; private set; }
    public IntPtr Icoon { get; private set; }
    public double Schaal { get; set; } = 1.0;
    private bool _zweeft;

    public BalkKnop(IntPtr doel)
    {
        Doel = doel;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    public void Bijwerken(string titel, bool actief, IntPtr icoon)
    {
        if (titel == Text && actief == IsActief && icoon == Icoon) return;
        Text = titel;
        IsActief = actief;
        Icoon = icoon;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { _zweeft = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _zweeft = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var achter = IsActief ? Color.FromArgb(64, 70, 86) : _zweeft ? Color.FromArgb(48, 52, 62) : Color.FromArgb(38, 40, 48);
        using (var b = new SolidBrush(achter)) g.FillRectangle(b, ClientRectangle);
        if (IsActief)
        {
            using var accent = new SolidBrush(Color.FromArgb(70, 160, 255));
            int dik = Taakbalk.Px(3, Schaal);
            g.FillRectangle(accent, 0, Height - dik, Width, dik);
        }
        int marge = Taakbalk.Px(6, Schaal), ic = Taakbalk.Px(20, Schaal);
        int x = marge;
        if (Icoon != IntPtr.Zero && Width >= ic + 2 * marge)
        {
            var hdc = g.GetHdc();
            try { DrawIconEx(hdc, x, (Height - ic) / 2, Icoon, ic, ic, 0, IntPtr.Zero, DI_NORMAL); }
            finally { g.ReleaseHdc(hdc); }
            x += ic + marge;
        }
        if (Width - x - marge > Taakbalk.Px(12, Schaal))
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x - marge, Height), ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Hover-preview: live DWM-miniatuur van het venster, boven (of onder) de knop. Pakt nooit de focus.</summary>
internal sealed class VoorbeeldVenster : Form
{
    public const string VensterTitel = "Vensterbaas voorbeeld";
    private const uint DWM_TNP_RECTDESTINATION = 0x1, DWM_TNP_OPACITY = 0x4, DWM_TNP_VISIBLE = 0x8, DWM_TNP_SOURCECLIENTAREAONLY = 0x10;
    private const int WS_POPUP = unchecked((int)0x80000000);

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public uint dwFlags;
        public RECT rcDestination, rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
    }

    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr doel, IntPtr bron, out IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES p);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE s);

    private IntPtr _thumb;
    public IntPtr Bron { get; private set; }

    public VoorbeeldVenster()
    {
        Text = VensterTitel;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(28, 30, 36);
        TopMost = true;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style = WS_POPUP;
            cp.ExStyle |= (int)(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST);
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>Toon een miniatuur van bron, gecentreerd boven de knop (balk onder) of eronder (balk boven).</summary>
    public bool Toon(IntPtr bron, Rectangle knopScherm, Rechthoek scherm, bool boven, double schaal)
    {
        Verberg();
        CreateControl();
        if (DwmRegisterThumbnail(Handle, bron, out _thumb) != 0 || _thumb == IntPtr.Zero) { _thumb = IntPtr.Zero; return false; }
        DwmQueryThumbnailSourceSize(_thumb, out var bronMaat);
        int maxB = Taakbalk.Px(240, schaal), maxH = Taakbalk.Px(160, schaal), rand = Taakbalk.Px(6, schaal);
        double f = Math.Min(1.0, Math.Min(maxB / (double)Math.Max(1, bronMaat.cx), maxH / (double)Math.Max(1, bronMaat.cy)));
        int b = Math.Max(1, (int)(bronMaat.cx * f)), h = Math.Max(1, (int)(bronMaat.cy * f));
        int x = Math.Clamp(knopScherm.Left + knopScherm.Width / 2 - (b + 2 * rand) / 2, scherm.Links, scherm.Rechts - b - 2 * rand);
        int y = boven ? knopScherm.Bottom + rand : knopScherm.Top - h - 3 * rand;
        var p = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_VISIBLE | DWM_TNP_OPACITY | DWM_TNP_SOURCECLIENTAREAONLY,
            rcDestination = new RECT { Left = rand, Top = rand, Right = rand + b, Bottom = rand + h },
            opacity = 255, fVisible = true, fSourceClientAreaOnly = false,
        };
        DwmUpdateThumbnailProperties(_thumb, ref p);
        Bron = bron;
        SetWindowPos(Handle, HWND_TOPMOST, x, y, b + 2 * rand, h + 2 * rand, SWP_NOACTIVATE);
        ShowWindow(Handle, SW_SHOWNOACTIVATE);
        Log.Schrijf($"Taakbalk: voorbeeld van {bron} ({bronMaat.cx}x{bronMaat.cy} -> {b}x{h}) op {x},{y}");
        return true;
    }

    public void Verberg()
    {
        if (_thumb != IntPtr.Zero) { DwmUnregisterThumbnail(_thumb); _thumb = IntPtr.Zero; }
        Bron = IntPtr.Zero;
        if (IsHandleCreated) ShowWindow(Handle, SW_HIDE);
    }

    protected override void Dispose(bool disposing)
    {
        if (_thumb != IntPtr.Zero) { DwmUnregisterThumbnail(_thumb); _thumb = IntPtr.Zero; }
        base.Dispose(disposing);
    }
}
