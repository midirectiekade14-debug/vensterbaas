using System.Runtime.InteropServices;
using Vensterbaas.Kern;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>
/// Eén wisselaar op één scherm: randloos, topmost, neemt de focus niet over, gecentreerd in het werkgebied.
/// Alle maten in fysieke pixels, geschaald met de DPI van dát scherm; WinForms mag niets zelf herschalen.
/// </summary>
internal sealed class AltTabVenster : Form
{
    public const string Titel = "Vensterbaas Alt+Tab";

    private const int MDT_EFFECTIVE_DPI = 0;
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int soort, out uint dpiX, out uint dpiY);

    private static readonly Color Achtergrond = Color.FromArgb(32, 32, 40);
    private static readonly Color Rand = Color.FromArgb(70, 70, 84);
    private static readonly Color Accent = Color.FromArgb(0, 120, 215);
    private static readonly Color Tekst = Color.FromArgb(240, 240, 240);

    private readonly AltTabPaneel _paneel;
    private readonly IReadOnlyDictionary<IntPtr, Icon?> _iconen;
    private readonly double _schaal;
    private readonly int _rij, _marge, _icoon, _maxRijen;
    private readonly Rechthoek _plek;
    private readonly Font _letter;
    private IntPtr _selectie;

    public AltTabVenster(AltTabPaneel paneel, Scherm scherm, IReadOnlyDictionary<IntPtr, Icon?> iconen)
    {
        _paneel = paneel;
        _iconen = iconen;
        _schaal = GetDpiForMonitor(scherm.Handle, MDT_EFFECTIVE_DPI, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1.0;
        int S(double px) => (int)Math.Round(px * _schaal);
        _rij = S(44); _marge = S(10); _icoon = S(32);
        var werk = scherm.Werkgebied;
        _maxRijen = Math.Max(1, (int)((werk.Hoogte * 0.8 - 2 * _marge) / _rij));
        int rijen = Math.Clamp(paneel.Items.Count, 1, _maxRijen);
        _plek = AltTab.Gecentreerd(werk, S(640), 2 * _marge + rijen * _rij);
        _letter = new Font("Segoe UI", S(16), FontStyle.Regular, GraphicsUnit.Pixel);

        Text = Titel;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        BackColor = Achtergrond;
        DoubleBuffered = true;
        DpiChanged += (_, e) => { e.Cancel = true; ZetPlek(); }; // eigen fysieke maten houden
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= (int)(WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE);
            return cp;
        }
    }

    /// <summary>Plaatsen en tonen zonder de voorgrond over te nemen.</summary>
    public void Toon(IntPtr selectie)
    {
        _selectie = selectie;
        CreateHandle();
        ZetPlek();
        Show();
        ZetPlek();
    }

    private void ZetPlek() =>
        SetWindowPos(Handle, HWND_TOPMOST, _plek.Links, _plek.Boven, _plek.Breedte, _plek.Hoogte, SWP_NOACTIVATE);

    public void Selecteer(IntPtr selectie)
    {
        if (_selectie == selectie) return;
        _selectie = selectie;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        using (var rand = new Pen(Rand, Math.Max(1, (int)_schaal)))
            g.DrawRectangle(rand, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);

        var items = _paneel.Items;
        if (items.Count == 0)
        {
            TextRenderer.DrawText(g, Vensterbaas.Kern.Tekst.T("alttab.geenVensters"), _letter, ClientRectangle, Color.FromArgb(170, 170, 180),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        int sel = items.ToList().FindIndex(i => i.Handle == _selectie);
        int eerste = AltTab.EersteZichtbaar(Math.Max(0, sel), items.Count, _maxRijen);
        int breedte = ClientSize.Width - 2 * _marge;
        for (int n = 0; n < _maxRijen && eerste + n < items.Count; n++)
        {
            var item = items[eerste + n];
            var rij = new Rectangle(_marge, _marge + n * _rij, breedte, _rij);
            if (item.Handle == _selectie)
            {
                using var b = new SolidBrush(Accent);
                g.FillRectangle(b, rij);
            }
            int pad = (_rij - _icoon) / 2;
            var icoonVlak = new Rectangle(rij.Left + pad, rij.Top + pad, _icoon, _icoon);
            if (_iconen.TryGetValue(item.Handle, out var icoon) && icoon is not null)
            {
                try { g.DrawIcon(icoon, icoonVlak); } catch (Exception) { TekenLeegIcoon(g, icoonVlak); }
            }
            else TekenLeegIcoon(g, icoonVlak);
            var tekstVlak = Rectangle.FromLTRB(icoonVlak.Right + pad * 2, rij.Top, rij.Right - pad, rij.Bottom);
            TextRenderer.DrawText(g, item.Titel, _letter, tekstVlak, Tekst,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    private static void TekenLeegIcoon(Graphics g, Rectangle vlak)
    {
        using var b = new SolidBrush(Color.FromArgb(90, 90, 110));
        g.FillRectangle(b, vlak);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _letter.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Pictogram van een venster ophalen zonder te blijven hangen op een app die niet reageert.</summary>
internal static class VensterIcoon
{
    private const int WM_GETICON = 0x007F, ICON_BIG = 1, ICON_SMALL2 = 2, GCLP_HICON = -14, GCLP_HICONSM = -34;
    private const uint SMTO_ABORTIFHUNG = 0x0002;

    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr resultaat);
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] private static extern IntPtr GetClassLongPtr(IntPtr h, int index);

    /// <summary>Geeft een niet-eigen Icon terug (de handle blijft van de app); null als er geen is.</summary>
    public static Icon? Van(IntPtr h)
    {
        IntPtr hicon = IntPtr.Zero;
        foreach (var soort in new[] { ICON_BIG, ICON_SMALL2 })
        {
            if (SendMessageTimeout(h, WM_GETICON, (IntPtr)soort, IntPtr.Zero, SMTO_ABORTIFHUNG, 50, out hicon) != IntPtr.Zero && hicon != IntPtr.Zero) break;
            hicon = IntPtr.Zero;
        }
        if (hicon == IntPtr.Zero) hicon = GetClassLongPtr(h, GCLP_HICON);
        if (hicon == IntPtr.Zero) hicon = GetClassLongPtr(h, GCLP_HICONSM);
        if (hicon == IntPtr.Zero) return null;
        try { return Icon.FromHandle(hicon); } catch (Exception) { return null; }
    }
}
