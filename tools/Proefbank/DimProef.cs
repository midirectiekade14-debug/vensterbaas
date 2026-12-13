using System.Diagnostics;
using System.Runtime.InteropServices;
using Vensterbaas.Kern;
using Vensterbaas.Kern.Interop;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Proefbank;

// Proef Monitor Fading: zoekt de overlays van Vensterbaas op het onzichtbare bureaublad (EnumWindows)
// en controleert grenzen, alpha, extended styles en het gat op de plek van het actieve venster.
internal static partial class Program
{
    private static string Map = "", Exe = "";

    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] private static extern bool PtInRegion(IntPtr rgn, int x, int y);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")] private static extern int GetWindowRgn(IntPtr hwnd, IntPtr rgn);
    private const int GEEN_REGIO = 0; // ERROR: venster heeft geen regio

    private const long DimStijlen = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;

    private static int AppPid => int.Parse(File.ReadAllText(Path.Combine(Map, "app.pid")));

    /// <summary>Zichtbare topniveauvensters van Vensterbaas met alle dimstijlen (klik-door) = de dim-overlays.
    /// Het knopvenster van de titelbalkknoppen is ook zichtbaar, maar niet klik-door, en telt dus niet mee.</summary>
    private static List<IntPtr> Overlays()
    {
        int pid = AppPid;
        var lijst = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint p);
            if (p == pid && IsWindowVisible(h) && (GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & DimStijlen) == DimStijlen) lijst.Add(h);
            return true;
        }, IntPtr.Zero);
        return lijst;
    }

    private static Rechthoek Grenzen(IntPtr h)
    {
        GetWindowRect(h, out RECT r);
        return Rechthoek.VanRanden(r.Left, r.Top, r.Right, r.Bottom);
    }

    /// <summary>Herstart Vensterbaas op dit bureaublad met een andere dimstand.</summary>
    private static void HerstartMet(DimStand stand)
    {
        using (var oud = Process.GetProcessById(AppPid)) { oud.Kill(); oud.WaitForExit(5000); }
        var pad = Path.Combine(Map, "instellingen.json");
        var inst = Instellingen.Laad(pad);
        inst.Dimmen.Stand = stand;
        inst.Bewaar(pad);
        var nieuw = Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Exe) })!;
        File.WriteAllText(Path.Combine(Map, "app.pid"), nieuw.Id.ToString());
        Pomp(2500);
    }

    /// <summary>Controleert één overlay: grenzen = scherm, alle extended styles, alpha 50% = 128.</summary>
    private static void CheckOverlay(string naam, IntPtr h, Scherm s)
    {
        Check($"{naam}: grenzen scherm {s.Nummer}", s.Grenzen, Grenzen(h));
        long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
        Uitslagen.Add(($"{naam}: extended styles", (ex & DimStijlen) == DimStijlen, $"0x{ex:X8}"));
        bool ok = GetLayeredWindowAttributes(h, out _, out byte alpha, out uint vlaggen);
        Uitslagen.Add(($"{naam}: alpha", ok && alpha == Dimmen.Alpha(50) && (vlaggen & LWA_ALPHA) != 0, $"alpha {alpha}, vlaggen {vlaggen}"));
        Uitslagen.Add(($"{naam}: nooit voorgrond", GetForegroundWindow() != h, ""));
    }

    /// <summary>Gat in de vensterregio precies op de zichtbare rand van het venster (regio in overlaycoördinaten).</summary>
    private static void CheckGat(string naam, IntPtr overlay, Scherm s, Rechthoek venster)
    {
        var rgn = CreateRectRgn(0, 0, 0, 0);
        try
        {
            int soort = GetWindowRgn(overlay, rgn);
            var v = venster.Verschuif(-s.Grenzen.Links, -s.Grenzen.Boven);
            bool binnenOpen = !PtInRegion(rgn, v.Links, v.Boven) && !PtInRegion(rgn, v.Rechts - 1, v.Onder - 1) && !PtInRegion(rgn, v.MiddenX, v.MiddenY);
            bool buitenDicht = PtInRegion(rgn, v.Links - 1, v.Boven) && PtInRegion(rgn, v.Rechts, v.Onder - 1) && PtInRegion(rgn, v.Links, v.Onder);
            Uitslagen.Add((naam, soort != GEEN_REGIO && binnenOpen && buitenDicht,
                $"regio {soort}, gat open {binnenOpen}, rand gedimd {buitenDicht}, venster {venster}"));
        }
        finally { DeleteObject(rgn); }
    }

    private static void ProevenDimmen()
    {
        var schermen = Scherm.Alle();
        var f = MaakVenster("Proef Dimmen");
        var v = new Venster(f.Handle);
        var werk = Scherm.VanVenster(f.Handle, schermen).Werkgebied;
        v.ZetRechthoek(new Rechthoek(werk.Links + 250, werk.Boven + 150, 900, 600));
        f.Activate(); Pomp(800);
        var voorgrond = GetForegroundWindow();
        Uitslagen.Add(("dimmen: voorgrond op proefbureaublad", true, voorgrond == f.Handle ? "testvenster" : $"0x{voorgrond:X} (module valt terug op bovenste appvenster)"));

        // Stand (b): alles behalve het actieve venster. Eén overlay per scherm, met gat op het testvenster.
        var overlays = Overlays();
        Uitslagen.Add(("dimmen (b): overlay per scherm", overlays.Count == schermen.Count, $"{overlays.Count} overlays, {schermen.Count} schermen"));
        var actiefScherm = Scherm.VanVenster(f.Handle, schermen);
        foreach (var s in schermen)
        {
            var o = overlays.FirstOrDefault(h => Grenzen(h) == s.Grenzen);
            if (o == IntPtr.Zero) { Uitslagen.Add(($"dimmen (b): overlay scherm {s.Nummer}", false, "niet gevonden")); continue; }
            CheckOverlay("dimmen (b)", o, s);
            if (s.Nummer == actiefScherm.Nummer) CheckGat("dimmen (b): gat op actief venster", o, s, v.Rechthoek);
        }

        // Venster verplaatsen: het gat volgt (EVENT_OBJECT_LOCATIONCHANGE, gedrosseld).
        v.ZetRechthoek(new Rechthoek(werk.Links + 40, werk.Boven + 60, 700, 450)); Pomp(500);
        var o2 = Overlays().FirstOrDefault(h => Grenzen(h) == actiefScherm.Grenzen);
        if (o2 != IntPtr.Zero) CheckGat("dimmen (b): gat volgt verplaatsing", o2, actiefScherm, v.Rechthoek);
        else Uitslagen.Add(("dimmen (b): gat volgt verplaatsing", false, "overlay weg"));

        // Stand (a): alleen schermen zonder het actieve venster, zonder gat.
        HerstartMet(DimStand.InactieveSchermen);
        f.Activate(); Pomp(800);
        var verwacht = schermen.Where(s => s.Nummer != actiefScherm.Nummer).ToList();
        var inactief = Overlays();
        Uitslagen.Add(("dimmen (a): alleen inactieve schermen", inactief.Count == verwacht.Count
            && verwacht.All(s => inactief.Any(h => Grenzen(h) == s.Grenzen)),
            $"{inactief.Count} overlays, verwacht {verwacht.Count} (actief scherm {actiefScherm.Nummer} van {schermen.Count})"));
        foreach (var h in inactief)
        {
            var s = schermen.First(x => x.Grenzen == Grenzen(h));
            CheckOverlay("dimmen (a)", h, s);
            var rgn = CreateRectRgn(0, 0, 0, 0);
            Uitslagen.Add(("dimmen (a): geen gat", GetWindowRgn(h, rgn) == GEEN_REGIO, ""));
            DeleteObject(rgn);
        }

        // Stand (c): uit, geen overlays.
        HerstartMet(DimStand.Uit);
        Uitslagen.Add(("dimmen (c): uit, geen overlays", Overlays().Count == 0, $"{Overlays().Count} overlays"));

        f.Close(); Pomp(200);
    }
}
