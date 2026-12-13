using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Vensterbaas.Kern;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Proefbank;

// Proef Multi-Monitor Taskbars: de proefinstellingen zetten de balk op scherm 1 (hier is maar één scherm).
// Klikken gaan alleen als bericht naar de knopvensters van de balk; geen nagebootste muis.
internal static partial class Program
{
    private const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208,
        WM_MOUSEMOVE = 0x0200, WM_QUIT = 0x0012, MK_LBUTTON = 1, MK_MBUTTON = 0x10;
    private const long WS_POPUP_STIJL = 0x80000000L;

    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr ouder, EnumWindowsProc proc, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string naam);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, int msg, IntPtr w, IntPtr l);

    private static List<(IntPtr h, string titel)> BalkKnoppen(IntPtr balk)
    {
        var l = new List<(IntPtr, string)>();
        EnumChildWindows(balk, (h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            int n = GetWindowTextLength(h);
            var sb = new StringBuilder(n + 1);
            GetWindowText(h, sb, sb.Capacity);
            l.Add((h, sb.ToString()));
            return true;
        }, IntPtr.Zero);
        return l;
    }

    private static IntPtr KnopVan(IntPtr balk, string titel) => BalkKnoppen(balk).FirstOrDefault(k => k.titel == titel).h;

    private static void Klik(IntPtr knop, bool midden = false)
    {
        IntPtr punt = (IntPtr)((8 << 16) | 8);
        SendMessage(knop, midden ? WM_MBUTTONDOWN : WM_LBUTTONDOWN, (IntPtr)(midden ? MK_MBUTTON : MK_LBUTTON), punt);
        SendMessage(knop, midden ? WM_MBUTTONUP : WM_LBUTTONUP, IntPtr.Zero, punt);
    }

    private static void ProefTaakbalk()
    {
        var scherm = Scherm.Alle()[0];
        var werkVoor = scherm.Werkgebied;
        var balk = IntPtr.Zero;
        WachtOp(() => (balk = FindWindow(null, "Vensterbaas taakbalk")) != IntPtr.Zero, 5000);
        GetWindowThreadProcessId(balk, out uint balkPid);
        Uitslagen.Add(("taakbalk: balk bestaat op scherm 1, van Vensterbaas", balk != IntPtr.Zero && IsWindowVisible(balk) && balkPid == AppPid,
            $"hwnd {balk}, pid {balkPid}"));
        if (balk == IntPtr.Zero) return;

        long ex = GetWindowLongPtr(balk, GWL_EXSTYLE).ToInt64(), st = GetWindowLongPtr(balk, GWL_STYLE).ToInt64();
        long nodig = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
        Uitslagen.Add(("taakbalk: POPUP + TOOLWINDOW|NOACTIVATE|TOPMOST, geen APPWINDOW",
            (ex & nodig) == nodig && (ex & WS_EX_APPWINDOW) == 0 && (st & WS_POPUP_STIJL) != 0 && (st & WS_CAPTION) == 0,
            $"stijl 0x{st:X8}, exstijl 0x{ex:X8}"));

        var m1 = MaakVenster("Proef M 1");
        double schaal = m1.DeviceDpi / 96.0;
        var verwacht = Taakbalk.Voorstel(scherm.Grenzen, TaakbalkPositie.Onder, Taakbalk.Px(Taakbalk.LogischeHoogte, schaal));
        Check($"taakbalk: onderrand, volle breedte, hoogte 40 x {schaal:0.##}", verwacht, RectVan(balk));

        var log = LogTekst();
        bool shellWeg = log.Contains("ABM_NEW mislukt (geen appbar-shell");
        Uitslagen.Add(("taakbalk: SHAppBarMessage ABM_NEW aangeroepen", shellWeg || log.Contains("ABM_NEW gelukt"),
            shellWeg ? "proefbureaublad heeft geen Shell_TrayWnd: ABM_NEW geeft FALSE" : "ABM_NEW gelukt"));
        // Het werkgebied is sessiebreed: hier moet het onaangeroerd blijven, anders zou Harms bureaublad meekrimpen.
        Check("taakbalk: werkgebied sessie onaangeroerd (geen shell hier)", werkVoor, Scherm.Alle()[0].Werkgebied);

        var m2 = MaakVenster("Proef M 2");
        bool twee = WachtOp(() => KnopVan(balk, "Proef M 1") != IntPtr.Zero && KnopVan(balk, "Proef M 2") != IntPtr.Zero, 4000);
        var knoppen = BalkKnoppen(balk);
        Uitslagen.Add(("taakbalk: twee testvensters -> twee knoppen met titels", twee && knoppen.Count(k => k.titel.StartsWith("Proef M ")) == 2,
            string.Join(" | ", knoppen.Select(k => k.titel))));

        m2.Text = "Proef M 2 hernoemd";
        Uitslagen.Add(("taakbalk: titelwijziging volgt", WachtOp(() => KnopVan(balk, "Proef M 2 hernoemd") != IntPtr.Zero, 4000), ""));

        m2.Close(); Pomp(100);
        bool weg = WachtOp(() => !BalkKnoppen(balk).Any(k => k.titel.StartsWith("Proef M 2")), 4000);
        Uitslagen.Add(("taakbalk: venster sluiten -> knop weg", weg, string.Join(" | ", BalkKnoppen(balk).Select(k => k.titel))));

        // Klik op de knop van een geminimaliseerd venster: herstellen en activeren.
        var h1 = m1.Handle;
        ShowWindow(h1, SW_MINIMIZE); Pomp(1500);
        Klik(KnopVan(balk, "Proef M 1")); Pomp(300);
        bool hersteld = WachtOp(() => !IsIconic(h1), 3000);
        Uitslagen.Add(("taakbalk: klik op knop -> venster hersteld", hersteld, $"iconic {IsIconic(h1)}"));

        // Nu is het het actieve (bovenste) venster: nog een klik minimaliseert het.
        Pomp(1500); // module ziet het venster als actief (ronde of WinEvent)
        Klik(KnopVan(balk, "Proef M 1"));
        bool klein = WachtOp(() => IsIconic(h1), 3000);
        Uitslagen.Add(("taakbalk: klik op knop van actief venster -> geminimaliseerd", klein, $"iconic {IsIconic(h1)}"));
        ShowWindow(h1, SW_RESTORE); Pomp(800);

        // Hover-preview: hier is geen echte cursor (TrackMouseEvent meldt meteen 'muis weg'), dus vraagt de proefhaak
        // van de balk om hetzelfde als blijven zweven boven de knop; daarna moet er een DWM-miniatuur staan.
        var knop1 = KnopVan(balk, "Proef M 1");
        SendMessage(balk, (int)RegisterWindowMessage("Vensterbaas.Taakbalk.ToonVoorbeeld"), knop1, IntPtr.Zero);
        IntPtr voorbeeld = IntPtr.Zero;
        bool getoond = WachtOp(() => (voorbeeld = FindWindow(null, "Vensterbaas voorbeeld")) != IntPtr.Zero && IsWindowVisible(voorbeeld), 2000);
        var vr = voorbeeld == IntPtr.Zero ? default : RectVan(voorbeeld);
        var thumbRegel = LogTekst().Split('\n').LastOrDefault(r => r.Contains("Taakbalk: voorbeeld van"))?.Trim() ?? "";
        Uitslagen.Add(("taakbalk: hover-preview (DWM-miniatuur) boven de balk", getoond && vr.Onder <= RectVan(balk).Boven && vr.Breedte > 0 && thumbRegel.Contains(" -> "),
            getoond ? $"voorbeeld {vr}; {thumbRegel}" : "niet getoond: " + (LogTekst().Contains("voorbeeld niet beschikbaar") ? "DwmRegisterThumbnail mislukt" : "geen hover ontvangen")));
        SendMessage(knop1, 0x02A3, IntPtr.Zero, IntPtr.Zero); // WM_MOUSELEAVE: voorbeeld moet weer weg
        Uitslagen.Add(("taakbalk: preview weg bij muis weg", WachtOp(() => !IsWindowVisible(voorbeeld), 2000), ""));
        PrintBalk(balk);

        // Middelklik = sluiten (WM_CLOSE).
        Klik(KnopVan(balk, "Proef M 1"), midden: true);
        bool dicht = WachtOp(() => m1.IsDisposed || !IsWindow(h1), 3000);
        Uitslagen.Add(("taakbalk: middelklik -> venster gesloten", dicht, ""));
        Uitslagen.Add(("taakbalk: knop weg na middelklik", WachtOp(() => KnopVan(balk, "Proef M 1") == IntPtr.Zero, 3000), ""));

        // Netjes afsluiten: WM_QUIT naar de UI-thread van Vensterbaas; balken weg, werkgebied heel.
        uint tid = GetWindowThreadProcessId(balk, out _);
        using (var app = Process.GetProcessById(AppPid))
        {
            PostThreadMessage(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            bool gestopt = app.WaitForExit(8000);
            Uitslagen.Add(("taakbalk: Vensterbaas sluit netjes af", gestopt && LogTekst().TrimEnd().EndsWith("Gestopt"), gestopt ? "Gestopt gelogd" : "draait nog"));
        }
        Pomp(300);
        Uitslagen.Add(("taakbalk: balk weg na afsluiten", !IsWindow(balk), ""));
        Check("taakbalk: werkgebied heel na afsluiten", werkVoor, Scherm.Alle()[0].Werkgebied);

        // Weer starten, zodat de eindcontrole 'app draait nog' klopt.
        var nieuw = Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Exe) })!;
        File.WriteAllText(Path.Combine(Map, "app.pid"), nieuw.Id.ToString());
        Pomp(2500);
        Uitslagen.Add(("taakbalk: balk terug na herstart", FindWindow(null, "Vensterbaas taakbalk") != IntPtr.Zero, ""));
    }

    /// <summary>PROEFBANK_BEELDEN=map: opname van de balk bewaren (PrintWindow werkt ook op het onzichtbare bureaublad).</summary>
    private static void PrintBalk(IntPtr balk)
    {
        var map = Environment.GetEnvironmentVariable("PROEFBANK_BEELDEN");
        if (string.IsNullOrEmpty(map)) return;
        var r = RectVan(balk);
        using var bmp = new Bitmap(Math.Max(1, r.Breedte), Math.Max(1, r.Hoogte));
        using (var g = Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            PrintWindow(balk, hdc, 2);
            g.ReleaseHdc(hdc);
        }
        Directory.CreateDirectory(map);
        bmp.Save(Path.Combine(map, "taakbalk.png"));
    }
}
