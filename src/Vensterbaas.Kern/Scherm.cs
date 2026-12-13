using System.Runtime.InteropServices;
using Vensterbaas.Kern.Interop;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.Kern;

/// <summary>Eén fysieke monitor. Nummer = positie van links naar rechts (1-based), zoals de gebruiker ze ziet.</summary>
public sealed record Scherm(int Nummer, IntPtr Handle, string Apparaat, Rechthoek Grenzen, Rechthoek Werkgebied, bool Hoofdscherm)
{
    public static IReadOnlyList<Scherm> Alle()
    {
        var ruw = new List<(IntPtr h, string dev, Rechthoek g, Rechthoek w, bool p)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(h, ref info))
            {
                ruw.Add((h, info.szDevice, Naar(info.rcMonitor), Naar(info.rcWork), (info.dwFlags & MONITORINFOF_PRIMARY) != 0));
            }
            return true;
        }, IntPtr.Zero);

        return ruw.OrderBy(m => m.g.Links).ThenBy(m => m.g.Boven)
            .Select((m, i) => new Scherm(i + 1, m.h, m.dev, m.g, m.w, m.p)).ToList();
    }

    public static Scherm VanVenster(IntPtr hwnd, IReadOnlyList<Scherm>? schermen = null)
    {
        schermen ??= Alle();
        var h = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        return schermen.FirstOrDefault(s => s.Handle == h) ?? schermen[0];
    }

    internal static Rechthoek Naar(RECT r) => Rechthoek.VanRanden(r.Left, r.Top, r.Right, r.Bottom);
}
