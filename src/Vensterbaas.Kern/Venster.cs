using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Vensterbaas.Kern.Interop;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.Kern;

public enum Toestand { Normaal, Maximaal, Minimaal }

/// <summary>Een topvenster van een andere app. Rechthoeken zijn de zichtbare rand (zonder onzichtbare resizerand van Windows 10/11).</summary>
public sealed class Venster
{
    public IntPtr Handle { get; }

    public Venster(IntPtr handle) => Handle = handle;

    public static Venster? Actief()
    {
        var h = GetForegroundWindow();
        return h == IntPtr.Zero ? null : new Venster(GetAncestor(h, GA_ROOT));
    }

    public bool Bestaat => IsWindow(Handle);

    public string Titel
    {
        get
        {
            int n = GetWindowTextLength(Handle);
            if (n <= 0) return "";
            var sb = new StringBuilder(n + 1);
            GetWindowText(Handle, sb, sb.Capacity);
            return sb.ToString();
        }
    }

    public string Klasse
    {
        get
        {
            var sb = new StringBuilder(256);
            GetClassName(Handle, sb, sb.Capacity);
            return sb.ToString();
        }
    }

    public uint ProcesId
    {
        get { GetWindowThreadProcessId(Handle, out var pid); return pid; }
    }

    public string Proces
    {
        get
        {
            try { using var p = Process.GetProcessById((int)ProcesId); return p.ProcessName; }
            catch { return ""; }
        }
    }

    public Toestand Toestand => IsIconic(Handle) ? Toestand.Minimaal : IsZoomed(Handle) ? Toestand.Maximaal : Toestand.Normaal;

    public long Stijl => GetWindowLongPtr(Handle, GWL_STYLE).ToInt64();
    public long ExStijl => GetWindowLongPtr(Handle, GWL_EXSTYLE).ToInt64();

    public bool IsVerborgenDoorDwm
    {
        get { return DwmGetWindowAttribute(Handle, DWMWA_CLOAKED, out int c, sizeof(int)) == 0 && c != 0; }
    }

    /// <summary>Hetzelfde filter dat Alt+Tab ongeveer gebruikt: zichtbaar, niet verborgen, geen gereedschapsvenster, eigen taakbalkknop.</summary>
    public bool IsAppVenster
    {
        get
        {
            if (!IsWindowVisible(Handle) || IsVerborgenDoorDwm) return false;
            long ex = ExStijl;
            if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return false;
            if ((ex & WS_EX_NOACTIVATE) != 0 && (ex & WS_EX_APPWINDOW) == 0) return false;
            if (GetWindow(Handle, GW_OWNER) != IntPtr.Zero && (ex & WS_EX_APPWINDOW) == 0) return false;
            if (GetWindowTextLength(Handle) == 0) return false;
            string k = Klasse;
            return k is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
        }
    }

    public static IReadOnlyList<Venster> AlleAppVensters()
    {
        var lijst = new List<Venster>();
        EnumWindows((h, _) => { var v = new Venster(h); if (v.IsAppVenster) lijst.Add(v); return true; }, IntPtr.Zero);
        return lijst; // in Z-volgorde, bovenste eerst
    }

    public Rechthoek Rechthoek
    {
        get
        {
            if (DwmGetWindowAttribute(Handle, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, Marshal.SizeOf<RECT>()) == 0)
                return Scherm.Naar(r);
            GetWindowRect(Handle, out r);
            return Scherm.Naar(r);
        }
    }

    /// <summary>Zet de zichtbare rand op de gevraagde plek; compenseert de onzichtbare resizerand.</summary>
    public void ZetRechthoek(Rechthoek doel)
    {
        if (IsZoomed(Handle) || IsIconic(Handle)) ShowWindow(Handle, SW_RESTORE);
        GetWindowRect(Handle, out RECT ruw);
        var zichtbaar = Rechthoek;
        int l = zichtbaar.Links - ruw.Left, b = zichtbaar.Boven - ruw.Top;
        int r = ruw.Right - zichtbaar.Rechts, o = ruw.Bottom - zichtbaar.Onder;
        SetWindowPos(Handle, IntPtr.Zero, doel.Links - l, doel.Boven - b,
            doel.Breedte + l + r, doel.Hoogte + b + o, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    public void Maximaliseer() => ShowWindow(Handle, SW_SHOWMAXIMIZED);
    public void Minimaliseer() => ShowWindow(Handle, SW_MINIMIZE);
    public void Herstel() => ShowWindow(Handle, SW_RESTORE);
    public void Activeer() => SetForegroundWindow(Handle);

    public bool AltijdBovenop => (ExStijl & WS_EX_TOPMOST) != 0;

    public void ZetAltijdBovenop(bool aan) =>
        SetWindowPos(Handle, aan ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    /// <summary>Doorzichtigheid 0-255; 255 = gewoon venster.</summary>
    public byte Doorzichtigheid
    {
        get
        {
            if ((ExStijl & WS_EX_LAYERED) == 0) return 255;
            return GetLayeredWindowAttributes(Handle, out _, out byte a, out uint f) && (f & LWA_ALPHA) != 0 ? a : (byte)255;
        }
        set
        {
            long ex = ExStijl;
            if (value == 255)
            {
                SetLayeredWindowAttributes(Handle, 0, 255, LWA_ALPHA);
                SetWindowLongPtr(Handle, GWL_EXSTYLE, new IntPtr(ex & ~WS_EX_LAYERED));
                return;
            }
            if ((ex & WS_EX_LAYERED) == 0) SetWindowLongPtr(Handle, GWL_EXSTYLE, new IntPtr(ex | WS_EX_LAYERED));
            SetLayeredWindowAttributes(Handle, 0, value, LWA_ALPHA);
        }
    }

    public WINDOWPLACEMENT Plaatsing
    {
        get
        {
            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            GetWindowPlacement(Handle, ref wp);
            return wp;
        }
    }

    public override string ToString() => $"{Proces} [{Klasse}] \"{Titel}\" {Rechthoek}";
}
