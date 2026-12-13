using System.Diagnostics;
using System.Text;
using Vensterbaas.Kern;
using Vensterbaas.Kern.Interop;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Proefbank;

// Proef Multi-Monitor Screen Savers: start de screensaver met een proefbericht (geen invoer nagebootst),
// controleert per scherm venster, grenzen en topmost, het .scr-kindproces in /p-modus, en dat stoppen alles opruimt.
internal static partial class Program
{
    private const string SbTitel = "Vensterbaas schermbeveiliging";
    private const int SB_STARTEN = 0x8000 + 0x51, SB_STOPPEN = 0x8000 + 0x52; // zelfde waarden als SchermbeveiligingModule

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr ouder, EnumWindowsProc proc, IntPtr l);

    /// <summary>Zichtbare screensavervensters van Vensterbaas, op titel ("... 0" = gespreid, "... n" = scherm n).</summary>
    private static Dictionary<int, IntPtr> SbVensters()
    {
        int pid = AppPid;
        var uit = new Dictionary<int, IntPtr>();
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint p);
            if (p != pid || !IsWindowVisible(h)) return true;
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, sb.Capacity);
            var t = sb.ToString();
            if (t.StartsWith(SbTitel + " ") && int.TryParse(t[(SbTitel.Length + 1)..], out int n)) uit[n] = h;
            return true;
        }, IntPtr.Zero);
        return uit;
    }

    /// <summary>Kindvensters van een ander proces in het screensavervenster: (pid, hwnd) van het .scr-preview.</summary>
    private static (int pid, IntPtr kind) ScrKind(IntPtr host)
    {
        int app = AppPid; (int, IntPtr) gevonden = (0, IntPtr.Zero);
        EnumChildWindows(host, (h, _) =>
        {
            GetWindowThreadProcessId(h, out uint p);
            if (p != app) { gevonden = ((int)p, h); return false; }
            return true;
        }, IntPtr.Zero);
        return gevonden;
    }

    private static bool Topmost(IntPtr h) => (GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & WS_EX_TOPMOST) != 0;

    private static bool ProcesWeg(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.HasExited; }
        catch (ArgumentException) { return true; }
    }

    private static void HerstartMetSchermbeveiliging(Action<SchermbeveiligingInstellingen> zet)
    {
        using (var oud = Process.GetProcessById(AppPid)) { oud.Kill(); oud.WaitForExit(5000); }
        var pad = Path.Combine(Map, "instellingen.json");
        var inst = Instellingen.Laad(pad);
        inst.Schermbeveiliging = new SchermbeveiligingInstellingen(); // standaard: Aan = false, idle start dus nooit
        zet(inst.Schermbeveiliging);
        inst.Bewaar(pad);
        var nieuw = Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Exe) })!;
        File.WriteAllText(Path.Combine(Map, "app.pid"), nieuw.Id.ToString());
        Pomp(2500);
    }

    private static void ProevenSchermbeveiliging()
    {
        var start = DateTime.Now;
        var schermen = Scherm.Alle();
        string scr = new[] { "Mystify.scr", "ssText3d.scr", "Ribbons.scr", "Bubbles.scr" }
            .FirstOrDefault(n => File.Exists(Path.Combine(Environment.SystemDirectory, n))) ?? "";
        string scrNaam = Path.GetFileNameWithoutExtension(scr);
        // Map met één afbeelding voor de ingebouwde diashow.
        var dia = Path.Combine(Map, "diashow");
        Directory.CreateDirectory(dia);
        using (var bmp = new Bitmap(160, 90)) { using (var g = Graphics.FromImage(bmp)) g.Clear(Color.SteelBlue); bmp.Save(Path.Combine(dia, "proef.png")); }

        // Ronde 1: per scherm. Scherm 1 = .scr, scherm 2 = diashow, verder zwart.
        HerstartMetSchermbeveiliging(s =>
        {
            s.Modus = SchermbeveiligingModus.PerScherm;
            s.Schermen.Add(new SchermbeveiligingScherm { Scherm = 1, Bron = scr.Length > 0 ? scr : "zwart" });
            s.Schermen.Add(new SchermbeveiligingScherm { Scherm = 2, Bron = "diashow:" + dia });
        });
        var bericht = FindWindow(null, SbTitel);
        Uitslagen.Add(("schermbeveiliging: berichtvenster", bericht != IntPtr.Zero, $"0x{bericht:X}, {schermen.Count} scherm(en), scr '{scr}'"));
        Uitslagen.Add(("schermbeveiliging: standaard niets", SbVensters().Count == 0, $"{SbVensters().Count} vensters voor start"));
        PostMessage(bericht, SB_STARTEN, IntPtr.Zero, IntPtr.Zero);
        bool alle = WachtOp(() => SbVensters().Count == schermen.Count, 5000);
        var vensters = SbVensters();
        Uitslagen.Add(("schermbeveiliging per scherm: aantal", alle, $"verwacht {schermen.Count}, kreeg {vensters.Count}"));
        foreach (var s in schermen)
        {
            if (!vensters.TryGetValue(s.Nummer, out var h)) { Uitslagen.Add(($"schermbeveiliging scherm {s.Nummer}", false, "geen venster")); continue; }
            Check($"schermbeveiliging scherm {s.Nummer}: grenzen", s.Grenzen, RectVan(h));
            Uitslagen.Add(($"schermbeveiliging scherm {s.Nummer}: topmost", Topmost(h), $"exstyle 0x{GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64():X}"));
        }
        int scrPid = 0;
        if (scr.Length > 0 && vensters.TryGetValue(1, out var host))
        {
            WachtOp(() => ScrKind(host).pid != 0, 8000);
            var (pid, kind) = ScrKind(host);
            scrPid = pid;
            string naam = "";
            try { using var p = Process.GetProcessById(pid); naam = p.ProcessName; } catch { }
            Uitslagen.Add(("schermbeveiliging scherm 1: scr-kindvenster", pid != 0 && (naam.Equals(scr, StringComparison.OrdinalIgnoreCase) || naam.Equals(scrNaam, StringComparison.OrdinalIgnoreCase)),
                $"proces {naam} pid {pid}, kindvenster 0x{kind:X}, grenzen {(kind != IntPtr.Zero ? RectVan(kind).ToString() : "-")}"));
            // De app logt de opdrachtregel en de pid: bewijst /p met precies dit venster.
            string verwacht = $"{scr} /p {host.ToInt64()}, pid {pid}";
            Uitslagen.Add(("schermbeveiliging scherm 1: /p-modus", WachtOp(() => LogTekst().Contains(verwacht), 2000), verwacht));
            BewaarBeeldSb("schermbeveiliging-scherm1", host);
        }
        else Uitslagen.Add(("schermbeveiliging: .scr gevonden", false, "geen Mystify/ssText3d/Ribbons/Bubbles in System32"));

        PostMessage(bericht, SB_STOPPEN, IntPtr.Zero, IntPtr.Zero);
        bool weg = WachtOp(() => SbVensters().Count == 0, 5000);
        Uitslagen.Add(("schermbeveiliging per scherm: vensters weg na stoppen", weg, $"{SbVensters().Count} over"));
        if (scrPid != 0) Uitslagen.Add(("schermbeveiliging: scr-proces weg na stoppen", WachtOp(() => ProcesWeg(scrPid), 3000), $"pid {scrPid}"));
        Uitslagen.Add(("schermbeveiliging: stoppen gelogd", LogTekst().Contains("Schermbeveiliging gestopt (bericht), 1 scr-proces(sen) beëindigd") || scr.Length == 0,
            LogTekst().Split('\n').LastOrDefault(r => r.Contains("Schermbeveiliging gestopt"))?.Trim() ?? "geen logregel"));

        // Ronde 2: gespreid, één diashowvenster over de omhullende van alle schermen.
        HerstartMetSchermbeveiliging(s => { s.Modus = SchermbeveiligingModus.Gespreid; s.Bron = "diashow:" + dia; });
        bericht = FindWindow(null, SbTitel);
        PostMessage(bericht, SB_STARTEN, IntPtr.Zero, IntPtr.Zero);
        WachtOp(() => SbVensters().Count > 0, 5000);
        vensters = SbVensters();
        Uitslagen.Add(("schermbeveiliging gespreid: één venster", vensters.Count == 1 && vensters.ContainsKey(0), string.Join(",", vensters.Keys)));
        if (vensters.TryGetValue(0, out var gespreid))
        {
            Check("schermbeveiliging gespreid: grenzen = alle schermen", Geometrie.Omhullende(schermen.Select(s => s.Grenzen)), RectVan(gespreid));
            Uitslagen.Add(("schermbeveiliging gespreid: topmost", Topmost(gespreid), ""));
            BewaarBeeldSb("schermbeveiliging-gespreid", gespreid);
        }
        PostMessage(bericht, SB_STOPPEN, IntPtr.Zero, IntPtr.Zero);
        Uitslagen.Add(("schermbeveiliging gespreid: weg na stoppen", WachtOp(() => SbVensters().Count == 0, 5000), ""));

        // Geen achtergebleven .scr-processen die tijdens deze proef gestart zijn.
        // ProcessName van een .scr bevat de extensie ("Mystify.scr").
        var over = scrNaam.Length == 0 ? new List<int>() : Process.GetProcesses()
            .Where(p => p.ProcessName.Equals(scr, StringComparison.OrdinalIgnoreCase) || p.ProcessName.Equals(scrNaam, StringComparison.OrdinalIgnoreCase))
            .Where(p => { try { return p.StartTime >= start; } catch { return false; } }).Select(p => p.Id).ToList();
        Uitslagen.Add(("schermbeveiliging: geen achtergebleven processen", over.Count == 0, over.Count == 0 ? "" : "pids " + string.Join(",", over)));
    }

    /// <summary>Alleen met PROEFBANK_BEELDEN: opname van een screensavervenster.</summary>
    private static void BewaarBeeldSb(string naam, IntPtr h)
    {
        var map = Environment.GetEnvironmentVariable("PROEFBANK_BEELDEN");
        if (string.IsNullOrEmpty(map)) return;
        var r = RectVan(h);
        using var bmp = new Bitmap(Math.Max(1, r.Breedte), Math.Max(1, r.Hoogte));
        using (var g = Graphics.FromImage(bmp)) { IntPtr dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc); }
        Directory.CreateDirectory(map);
        using var klein = new Bitmap(bmp, Math.Max(1, r.Breedte / 4), Math.Max(1, r.Hoogte / 4));
        klein.Save(Path.Combine(map, naam + ".png"));
    }
}
