using System.Runtime.InteropServices;
using Vensterbaas.Kern.Interop;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.Kern;

/// <summary>Eén fysieke monitor. Nummer = positie van links naar rechts (1-based), zoals de gebruiker ze ziet.
/// Deel &gt; 0: een virtueel deel van een gesplitst scherm (zie Splitsen), 1-based binnen dat scherm.</summary>
public sealed record Scherm(int Nummer, IntPtr Handle, string Apparaat, Rechthoek Grenzen, Rechthoek Werkgebied, bool Hoofdscherm, int Deel = 0)
{
    /// <summary>Zoals Alle(), maar met elk gesplitst scherm als losse virtuele schermen (Splitsen.Actief).</summary>
    public static IReadOnlyList<Scherm> AlleVirtueel() => Splitsen.Virtueel(Alle(), Splitsen.Actief, Splitsen.Ids);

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
        var kandidaten = schermen.Where(s => s.Handle == h).ToList();
        if (kandidaten.Count > 1) // gesplitst scherm: het deel waar het venster het meest op ligt
            return kandidaten[Geometrie.MeesteOverlap(new Venster(hwnd).Rechthoek, kandidaten.Select(k => k.Werkgebied).ToList())];
        return kandidaten.FirstOrDefault() ?? schermen[0];
    }

    internal static Rechthoek Naar(RECT r) => Rechthoek.VanRanden(r.Left, r.Top, r.Right, r.Bottom);
}
