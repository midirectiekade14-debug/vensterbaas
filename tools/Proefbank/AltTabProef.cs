using System.Runtime.InteropServices;
using Vensterbaas.Kern;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Proefbank;

// Proef Alt+Tab Handler, zonder toetsen: het geregistreerde bericht "Vensterbaas.AltTab.Proef" gaat naar het
// ontvangervenster van Vensterbaas en volgt hetzelfde pad als de toetsen na de hook (wParam = AltTabOpdracht).
internal static partial class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string naam);

    private const int Open = 0, Volgende = 1, Vorige = 2, Kies = 3, Annuleer = 4, VraagAantal = 10, VraagItem = 11, VraagSelectie = 12, VraagPanelen = 13;

    private static void ProevenAltTab()
    {
        uint bericht = RegisterWindowMessage("Vensterbaas.AltTab.Proef");
        IntPtr ontvanger = FindWindow(null, "Vensterbaas Alt+Tab ontvanger");
        Uitslagen.Add(("alttab: ontvangervenster gevonden", ontvanger != IntPtr.Zero, $"hwnd {ontvanger}"));
        bool hook = WachtOp(() => LogTekst().Contains("Alt+Tab aan: hook gezet"), 3000);
        Uitslagen.Add(("alttab: hook gezet zonder fout", hook && !LogTekst().Contains("Alt+Tab: hook niet gezet"),
            LogTekst().Split('\n').FirstOrDefault(r => r.Contains("Alt+Tab aan") || r.Contains("hook niet gezet"))?.Trim() ?? "geen logregel"));
        if (ontvanger == IntPtr.Zero) return;

        IntPtr Stuur(int w, int l = 0) { var r = SendMessage(ontvanger, (int)bericht, (IntPtr)w, (IntPtr)l); Pomp(150); return r; }

        // Drie testvensters op hetzelfde scherm (titels botsen niet met de triggers 'Proef T/K/S').
        var vensters = new[] { MaakVenster("Wissel Een"), MaakVenster("Wissel Twee"), MaakVenster("Wissel Drie") };
        var handles = vensters.Select(f => f.Handle).ToHashSet();
        var werk = Scherm.VanVenster(vensters[0].Handle).Werkgebied;
        List<IntPtr> Z() => Venster.AlleAppVensters().Select(v => v.Handle).Where(handles.Contains).ToList();
        string Namen(IEnumerable<IntPtr> lijst) => string.Join(" | ", lijst.Select(h => new Venster(h).Titel));
        List<IntPtr> Getoond() => Enumerable.Range(0, (int)Stuur(VraagAantal)).Select(i => Stuur(VraagItem, i)).ToList();
        var z0 = Z();

        // 1. Openen: drie vensters in Z-volgorde, selectie op het bovenste, één wisselaar midden op het scherm.
        Stuur(Open);
        var getoond = Getoond();
        Uitslagen.Add(("alttab: toont drie vensters in Z-volgorde", getoond.SequenceEqual(z0) && z0.Count == 3,
            $"Z {Namen(z0)}; getoond {Namen(getoond)}"));
        Uitslagen.Add(("alttab: selectie start bovenaan", Stuur(VraagSelectie) == z0[0], Namen(new[] { Stuur(VraagSelectie) })));
        IntPtr wv = FindWindow(null, "Vensterbaas Alt+Tab");
        long ex = wv == IntPtr.Zero ? 0 : GetWindowLongPtr(wv, GWL_EXSTYLE).ToInt64();
        var r = wv == IntPtr.Zero ? default : RectVan(wv);
        bool midden = Math.Abs(r.Links + r.Breedte / 2 - (werk.Links + werk.Breedte / 2)) <= 1 && Math.Abs(r.Boven + r.Hoogte / 2 - (werk.Boven + werk.Hoogte / 2)) <= 1;
        Uitslagen.Add(("alttab: wisselaar zichtbaar, topmost, toolwindow, noactivate", wv != IntPtr.Zero && IsWindowVisible(wv)
            && (ex & WS_EX_TOPMOST) != 0 && (ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_NOACTIVATE) != 0, $"hwnd {wv}, exstijl 0x{ex:X8}"));
        Uitslagen.Add(("alttab: gecentreerd in werkgebied", midden, $"wisselaar {r}, werkgebied {werk}"));
        Uitslagen.Add(("alttab: één wisselaar (stand DitScherm)", Stuur(VraagPanelen) == 1, $"{Stuur(VraagPanelen)} panelen"));

        // 2. Twee keer volgende: selectie op het onderste venster; beeld bewaren.
        Stuur(Volgende); Stuur(Volgende);
        Uitslagen.Add(("alttab: twee keer volgende -> derde", Stuur(VraagSelectie) == z0[2], Namen(new[] { Stuur(VraagSelectie) })));
        BewaarWisselaar("alttab", wv);

        // 3. Kies: het gekozen venster is het bovenste, de wisselaar is weg.
        Stuur(Kies); Pomp(300);
        var z1 = Z();
        Uitslagen.Add(("alttab: kies -> gekozen venster bovenaan", z1.Count == 3 && z1[0] == z0[2], $"voor {Namen(z0)}; na {Namen(z1)}"));
        Uitslagen.Add(("alttab: wisselaar weg na kiezen", FindWindow(null, "Vensterbaas Alt+Tab") == IntPtr.Zero && Stuur(VraagAantal) == -1, ""));
        Uitslagen.Add(("alttab: kiezen gelogd", LogTekst().Contains("Alt+Tab gekozen: \"" + new Venster(z0[2]).Titel + "\""),
            LogTekst().Split('\n').LastOrDefault(x => x.Contains("Alt+Tab gekozen"))?.Trim() ?? "geen logregel"));

        // 4. Volgende vanuit dicht (Alt+Tab): tweede venster; dan annuleren: Z-volgorde ongewijzigd.
        Stuur(Volgende);
        Uitslagen.Add(("alttab: Alt+Tab opent op tweede venster", Stuur(VraagSelectie) == z1[1], Namen(new[] { Stuur(VraagSelectie) })));
        Stuur(Annuleer); Pomp(300);
        var z2 = Z();
        Uitslagen.Add(("alttab: annuleer verandert niets", z2.SequenceEqual(z1) && FindWindow(null, "Vensterbaas Alt+Tab") == IntPtr.Zero,
            $"voor {Namen(z1)}; na {Namen(z2)}"));

        // 5. Vorige vanuit dicht (Alt+Shift+Tab): laatste venster, nog eens vorige: middelste; annuleren.
        Stuur(Vorige);
        bool laatste = Stuur(VraagSelectie) == z2[2];
        Stuur(Vorige);
        Uitslagen.Add(("alttab: vorige opent op laatste, dan terug", laatste && Stuur(VraagSelectie) == z2[1], ""));
        Stuur(Annuleer);

        foreach (var f in vensters) f.Close();
        Pomp(200);
    }

    /// <summary>Alleen met PROEFBANK_BEELDEN=&lt;map&gt;: opname van de wisselaar.</summary>
    private static void BewaarWisselaar(string naam, IntPtr h)
    {
        var map = Environment.GetEnvironmentVariable("PROEFBANK_BEELDEN");
        if (string.IsNullOrEmpty(map) || h == IntPtr.Zero) return;
        var r = RectVan(h);
        using var bmp = new Bitmap(r.Breedte, r.Hoogte);
        using (var g = Graphics.FromImage(bmp)) { IntPtr dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc); }
        Directory.CreateDirectory(map);
        bmp.Save(Path.Combine(map, naam + ".png"));
    }
}
