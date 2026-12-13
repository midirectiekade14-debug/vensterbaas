using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Vensterbaas.Kern;
using Vensterbaas.Kern.Interop;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>
/// TitleBar Buttons: een klein eigen knopvenster dat in de titelbalk van het actieve venster ligt, links van
/// minimaliseren/maximaliseren/sluiten. Volgt het venster via WinEvents (gedrosseld), pakt nooit de focus.
/// </summary>
internal sealed class TitelbalkModule : IDisposable
{
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const int DWMWA_CAPTION_BUTTON_BOUNDS = 5;

    private readonly Func<TitelbalkInstellingen> _inst;
    private readonly uint _eigenPid = (uint)Environment.ProcessId;
    private readonly Drossel _drossel = new(16);
    private readonly Stopwatch _klok = Stopwatch.StartNew();
    private readonly System.Windows.Forms.Timer _uitgesteld = new();
    private readonly System.Windows.Forms.Timer _ronde = new() { Interval = 250 };
    private readonly List<WinEventHook> _globaal = new();
    private readonly WinEventDelegate _procesProc;
    private IntPtr _procesHook;
    private uint _procesHookPid;
    private KnopVenster? _knoppen;
    private IntPtr _doel;
    private string _procesNaam = "";
    private bool _forceer;

    public TitelbalkModule(Func<TitelbalkInstellingen> inst)
    {
        _inst = inst;
        _procesProc = (_, e, hwnd, obj, child, _, _) =>
        {
            try { if (hwnd == _doel && obj == OBJID_WINDOW && child == 0) Plan(); }
            catch (Exception ex) { Log.Schrijf("FOUT in titelbalkhook: " + ex.Message); }
        };
        _uitgesteld.Tick += (_, _) => { _uitgesteld.Stop(); Bijwerken(); };
        // Vangnet: vensters die verdwijnen, en bureaubladen zonder invoer (proefbank) waar FOREGROUND niet vuurt.
        _ronde.Tick += (_, _) => Bijwerken();
        Herlaad();
    }

    private TitelbalkInstellingen Inst => _inst() ?? new TitelbalkInstellingen();

    /// <summary>Na aan/uit of "Instellingen herladen".</summary>
    public void Herlaad()
    {
        var inst = Inst;
        if (inst.Aan)
        {
            if (_knoppen is null)
            {
                _knoppen = new KnopVenster();
                _knoppen.Geklikt += OpKlik;
                _knoppen.DpiGewijzigd += () => { _forceer = true; Plan(); };
            }
            _knoppen.Knoppen = inst.Knoppen.ToList();
            if (_globaal.Count == 0)
            {
                _globaal.Add(new WinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, (_, _, _, _) => { _forceer = true; Plan(); }));
                _globaal.Add(new WinEventHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND, (_, _, _, _) => Plan()));
            }
            _ronde.Start();
            _forceer = true;
            Bijwerken();
            Log.Schrijf($"Titelbalkknoppen aan ({inst.Knoppen.Count} knoppen)");
        }
        else
        {
            _ronde.Stop();
            _uitgesteld.Stop();
            foreach (var h in _globaal) h.Dispose();
            _globaal.Clear();
            HaakProcesLos();
            _doel = IntPtr.Zero;
            _knoppen?.Verberg();
        }
    }

    /// <summary>Gedrosseld bijwerken: hoogstens eens per 16 ms, de laatste gebeurtenis gaat nooit verloren.</summary>
    private void Plan()
    {
        int wacht = _drossel.Wacht(_klok.ElapsedMilliseconds);
        if (wacht == 0) { _uitgesteld.Stop(); Bijwerken(); return; }
        if (!_uitgesteld.Enabled) { _uitgesteld.Interval = Math.Max(1, wacht); _uitgesteld.Start(); }
    }

    private void Bijwerken()
    {
        _drossel.Gedaan(_klok.ElapsedMilliseconds);
        var inst = Inst;
        if (_knoppen is null || !inst.Aan) return;

        var doel = BepaalDoel();
        if (doel != _doel) { _doel = doel; _forceer = true; WisselProces(doel); }
        if (doel == IntPtr.Zero) { _knoppen.Verberg(); return; }

        var staat = MaakStaat(doel, inst);
        var plaats = Titelbalk.Bepaal(staat, _knoppen.Knoppen.Count);
        if (plaats is not { } r) { _knoppen.Verberg(); return; }
        _knoppen.Bovenop = new Venster(doel).AltijdBovenop;
        _knoppen.Toon(r, _forceer);
        _forceer = false;
    }

    /// <summary>Het actieve appvenster; zonder invoerbureaublad (GetForegroundWindow = 0) het bovenste niet-geminimaliseerde appvenster.</summary>
    private IntPtr BepaalDoel()
    {
        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero)
        {
            var root = GetAncestor(fg, GA_ROOT);
            if (_knoppen is not null && root == _knoppen.Handle) return _doel;
            GetWindowThreadProcessId(root, out var pid);
            if (pid == _eigenPid) return IntPtr.Zero;
            return new Venster(root).IsAppVenster ? root : IntPtr.Zero;
        }
        IntPtr gevonden = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var pid);
            if (pid == _eigenPid || IsIconic(h) || !new Venster(h).IsAppVenster) return true;
            gevonden = h;
            return false;
        }, IntPtr.Zero);
        return gevonden;
    }

    private TitelbalkStaat MaakStaat(IntPtr h, TitelbalkInstellingen inst)
    {
        var v = new Venster(h);
        GetWindowRect(h, out RECT ruw);
        Rechthoek? sys = null;
        // Knoprechthoek is relatief aan GetWindowRect.
        if (DwmGetWindowAttribute(h, DWMWA_CAPTION_BUTTON_BOUNDS, out RECT kb, Marshal.SizeOf<RECT>()) == 0 && kb.Right > kb.Left && kb.Bottom > kb.Top)
            sys = Rechthoek.VanRanden(ruw.Left + kb.Left, ruw.Top + kb.Top, ruw.Left + kb.Right, ruw.Top + kb.Bottom);
        uint dpi = GetDpiForWindow(h);
        return new TitelbalkStaat(
            Venster: v.Rechthoek,
            Systeemknoppen: sys,
            Scherm: Scherm.VanVenster(h).Grenzen,
            HeeftTitelbalk: (v.Stijl & WS_CAPTION) == WS_CAPTION,
            Zichtbaar: IsWindowVisible(h) && !v.IsVerborgenDoorDwm,
            Toestand: v.Toestand,
            Uitgesloten: inst.NegeerProcessen.Count > 0 && Titelbalk.IsUitgesloten(_procesNaam, inst.NegeerProcessen),
            Schaal: dpi == 0 ? 1.0 : dpi / 96.0);
    }

    /// <summary>Nieuw doelvenster: procesnaam één keer opzoeken en de LOCATIONCHANGE-hook op dat proces zetten.</summary>
    private void WisselProces(IntPtr doel)
    {
        uint pid = 0;
        if (doel != IntPtr.Zero) GetWindowThreadProcessId(doel, out pid);
        _procesNaam = doel == IntPtr.Zero ? "" : new Venster(doel).Proces;
        if (pid == _procesHookPid) return;
        HaakProcesLos();
        if (pid == 0) return;
        _procesHook = SetWinEventHook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _procesProc, pid, 0, WINEVENT_OUTOFCONTEXT);
        _procesHookPid = pid;
    }

    private void HaakProcesLos()
    {
        if (_procesHook != IntPtr.Zero) UnhookWinEvent(_procesHook);
        _procesHook = IntPtr.Zero;
        _procesHookPid = 0;
    }

    private void OpKlik(int index)
    {
        var knoppen = _knoppen?.Knoppen;
        if (knoppen is null || index < 0 || index >= knoppen.Count || _doel == IntPtr.Zero || !IsWindow(_doel)) return;
        var k = knoppen[index];
        var f = Functies.Zoek(k.Functie);
        if (f is null) { Log.Schrijf($"Titelbalkknop: onbekende functie '{k.Functie}'"); return; }
        try
        {
            f.Uitvoeren(new Venster(_doel));
            Log.Schrijf($"Titelbalkknop '{k.Functie}' op \"{new Venster(_doel).Titel}\"");
        }
        catch (Exception ex) { Log.Schrijf($"Titelbalkknop {k.Functie}: {ex.Message}"); }
        _forceer = true; // bv. altijd-bovenop: ons venster weer boven het doel leggen
        Plan();
    }

    public void Dispose()
    {
        _ronde.Dispose();
        _uitgesteld.Dispose();
        foreach (var h in _globaal) h.Dispose();
        _globaal.Clear();
        HaakProcesLos();
        _knoppen?.Dispose();
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);

    /// <summary>Het knopvenster zelf: gereedschapsvenster, nooit actief, altijd bovenop, sleutelkleur doorzichtig.</summary>
    private sealed class KnopVenster : Form
    {
        public const string Titel = "Vensterbaas titelbalkknoppen";
        private const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;
        private const int WM_DPICHANGED = 0x02E0;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private static readonly Color Sleutel = Color.FromArgb(255, 1, 254);

        private int _boven = -1, _ingedrukt = -1;
        private Rechthoek _plaats;
        private bool _zichtbaar;
        private bool _bovenop;

        public List<TitelbalkKnop> Knoppen { get; set; } = new();
        public event Action<int>? Geklikt;
        public event Action? DpiGewijzigd;

        public bool Bovenop
        {
            get => _bovenop;
            set { if (_bovenop != value) { _bovenop = value; Invalidate(); } }
        }

        public KnopVenster()
        {
            Text = Titel;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            BackColor = Sleutel;
            TransparencyKey = Sleutel;
            DoubleBuffered = true;
            _ = Handle; // handle nu maken, onzichtbaar
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style = unchecked((int)0x80000000); // WS_POPUP, verder niets
                cp.ExStyle |= (int)(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST);
                cp.ExStyle &= ~(int)WS_EX_APPWINDOW;
                return cp;
            }
        }

        public void Toon(Rechthoek r, bool forceer)
        {
            if (_zichtbaar && r == _plaats && !forceer) return;
            bool nieuweMaat = r.Breedte != _plaats.Breedte || r.Hoogte != _plaats.Hoogte;
            _plaats = r;
            _zichtbaar = true;
            SetWindowPos(Handle, HWND_TOPMOST, r.Links, r.Boven, r.Breedte, r.Hoogte, SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER);
            if (nieuweMaat) Invalidate();
        }

        public void Verberg()
        {
            if (!_zichtbaar) return;
            _zichtbaar = false;
            _boven = _ingedrukt = -1;
            ShowWindow(Handle, SW_HIDE);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_MOUSEACTIVATE:
                    m.Result = (IntPtr)MA_NOACTIVATE;
                    return;
                case WM_DPICHANGED: // zelf plaatsen; niet door WinForms laten schalen
                    m.Result = IntPtr.Zero;
                    DpiGewijzigd?.Invoke();
                    return;
                case WM_LBUTTONDOWN:
                    _ingedrukt = KnopBij(m.LParam);
                    Invalidate();
                    return;
                case WM_LBUTTONUP:
                    int i = KnopBij(m.LParam);
                    bool raak = i >= 0 && i == _ingedrukt;
                    _ingedrukt = -1;
                    Invalidate();
                    if (raak) Geklikt?.Invoke(i);
                    return;
            }
            base.WndProc(ref m);
        }

        private int KnopBij(IntPtr lParam) => Titelbalk.KnopOp((short)(lParam.ToInt64() & 0xFFFF), ClientSize.Width, Knoppen.Count);

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = Titelbalk.KnopOp(e.X, ClientSize.Width, Knoppen.Count);
            if (i != _boven) { _boven = i; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _boven = _ingedrukt = -1;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Sleutel);
            int n = Knoppen.Count;
            if (n == 0) return;
            bool licht = LichtThema();
            float schaal = ClientSize.Height / (float)Titelbalk.SysteemknopHoogte;
            int kb = ClientSize.Width / n;
            int inzetX = Math.Max(1, (int)Math.Round(3 * schaal)), inzetY = Math.Max(1, (int)Math.Round(5 * schaal));
            for (int i = 0; i < n; i++)
            {
                var k = Knoppen[i];
                var vak = new Rectangle(i * kb + inzetX, inzetY, kb - 2 * inzetX, ClientSize.Height - 2 * inzetY);
                bool aan = Titelbalk.IsIngedrukt(k, _bovenop);
                Color vul = aan ? Color.FromArgb(0, 103, 192)
                    : i == _ingedrukt ? (licht ? Color.FromArgb(190, 190, 190) : Color.FromArgb(100, 100, 100))
                    : i == _boven ? (licht ? Color.FromArgb(210, 210, 210) : Color.FromArgb(80, 80, 80))
                    : (licht ? Color.FromArgb(228, 228, 228) : Color.FromArgb(58, 58, 58));
                Color inkt = aan ? Color.White : licht ? Color.FromArgb(32, 32, 32) : Color.FromArgb(235, 235, 235);

                // Rand van de knop zonder anti-aliasing: halfdoorzichtige randpixels zouden met de sleutelkleur mengen.
                g.SmoothingMode = SmoothingMode.None;
                using (var pad = AfgerondeRechthoek(vak, Math.Max(2, (int)Math.Round(4 * schaal))))
                using (var b = new SolidBrush(vul))
                    g.FillPath(b, pad);

                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                var (soort, inhoud) = Titelbalk.Weergave(k);
                if (soort == KnopWeergave.Pictogram) TekenPictogram(g, inhoud, vak, inkt, schaal);
                else
                {
                    using var font = new Font("Segoe UI", Math.Max(7f, 10f * schaal), FontStyle.Regular, GraphicsUnit.Pixel);
                    TextRenderer.DrawText(g, inhoud, font, vak, inkt, vul,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                }
            }
        }

        private static GraphicsPath AfgerondeRechthoek(Rectangle r, int straal)
        {
            int d = straal * 2;
            var p = new GraphicsPath();
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static void TekenPictogram(Graphics g, string naam, Rectangle vak, Color inkt, float schaal)
        {
            float z = Math.Min(vak.Width, vak.Height) * 0.62f;
            float cx = vak.Left + vak.Width / 2f, cy = vak.Top + vak.Height / 2f;
            float l = cx - z / 2, t = cy - z / 2, r = cx + z / 2, o = cy + z / 2;
            using var pen = new Pen(inkt, Math.Max(1f, 1.3f * schaal)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var vul = new SolidBrush(inkt);
            switch (naam)
            {
                case "scherm": // beeldscherm met pijl naar rechts
                    g.DrawRectangle(pen, l, t, z * 0.62f, z * 0.5f);
                    g.DrawLine(pen, l + z * 0.31f, t + z * 0.5f, l + z * 0.31f, t + z * 0.66f);
                    g.DrawLine(pen, l + z * 0.15f, t + z * 0.66f, l + z * 0.47f, t + z * 0.66f);
                    g.DrawLine(pen, l + z * 0.55f, o - z * 0.12f, r, o - z * 0.12f);
                    g.DrawLine(pen, r - z * 0.18f, o - z * 0.28f, r, o - z * 0.12f);
                    g.DrawLine(pen, r - z * 0.18f, o + z * 0.04f, r, o - z * 0.12f);
                    break;
                case "punaise": // punaise: kop, schouder en naald
                    g.FillRectangle(vul, cx - z * 0.2f, t, z * 0.4f, z * 0.38f);
                    g.DrawLine(pen, cx - z * 0.38f, t + z * 0.42f, cx + z * 0.38f, t + z * 0.42f);
                    g.DrawLine(pen, cx, t + z * 0.42f, cx, o);
                    break;
                case "uitrekken": // twee pijlen naar buiten tussen twee staanders
                    g.DrawLine(pen, l, t, l, o);
                    g.DrawLine(pen, r, t, r, o);
                    g.DrawLine(pen, l + z * 0.15f, cy, r - z * 0.15f, cy);
                    g.DrawLine(pen, l + z * 0.15f, cy, l + z * 0.32f, cy - z * 0.17f);
                    g.DrawLine(pen, l + z * 0.15f, cy, l + z * 0.32f, cy + z * 0.17f);
                    g.DrawLine(pen, r - z * 0.15f, cy, r - z * 0.32f, cy - z * 0.17f);
                    g.DrawLine(pen, r - z * 0.15f, cy, r - z * 0.32f, cy + z * 0.17f);
                    break;
                case "min":
                    g.DrawLine(pen, l, cy, r, cy);
                    break;
                case "max":
                    g.DrawRectangle(pen, l, t, z, z);
                    break;
            }
        }

        /// <summary>Alleen lezen: licht of donker appthema.</summary>
        private static bool LichtThema()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return k?.GetValue("AppsUseLightTheme") is not int i || i != 0;
            }
            catch { return true; }
        }
    }
}
