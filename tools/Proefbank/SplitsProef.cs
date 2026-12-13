using System.Diagnostics;
using Vensterbaas.Kern;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Proefbank;

// Proef Monitor Splitting: het ene scherm van het onzichtbare bureaublad in 2 kolommen.
// Deel 1 draait de functies in dit proces (Splitsen.Actief), deel 2 herstart Vensterbaas met de splitsing in de
// instellingen en toetst maximaliseren-in-deel (onderscheppen), snappen op de deelrand en de scheidingslijn.
internal static partial class Program
{
    private static class SplitsImports
    {
        public const long LijnStijlen = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
    }

    private static void SplitsHerstart(Action<Instellingen> wijzig)
    {
        using (var oud = Process.GetProcessById(AppPid)) { oud.Kill(); oud.WaitForExit(5000); }
        var pad = Path.Combine(Map, "instellingen.json");
        var inst = Instellingen.Laad(pad);
        wijzig(inst);
        inst.Bewaar(pad);
        var nieuw = Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Exe) })!;
        File.WriteAllText(Path.Combine(Map, "app.pid"), nieuw.Id.ToString());
        Pomp(2500);
    }

    /// <summary>--lees-splitsids: alleen lezen, op het huidige bureaublad: apparaatnaam en monitor-id per scherm.</summary>
    private static int LeesSplitsIds()
    {
        // Log niet in de echte gegevensmap laten schrijven.
        Environment.SetEnvironmentVariable("VENSTERBAAS_MAP", Path.Combine(Path.GetTempPath(), "VensterbaasLeesIds"));
        try { Console.WriteLine($"QueryDisplayConfig: {Vensterbaas.Kern.Interop.Ccd.Lees(Vensterbaas.Kern.Interop.Ccd.QDC_ONLY_ACTIVE_PATHS).Paden.Length} actieve paden"); }
        catch (Exception ex) { Console.WriteLine("QueryDisplayConfig: " + ex.Message); }
        var ids = Splitsen.LeesMonitorIds();
        foreach (var s in Scherm.Alle())
            Console.WriteLine($"{s.Nummer}\t{s.Apparaat}\t{Splitsen.Sleutel(s, ids)}");
        Console.WriteLine($"{ids.Count} ids gelezen");
        return ids.Count > 0 ? 0 : 1;
    }

    private static void ProefSplitsen()
    {
        var fysiek = Scherm.Alle();
        Uitslagen.Add(("splitsen: één scherm op proefbureaublad", fysiek.Count == 1, $"{fysiek.Count} schermen"));
        var scherm = fysiek[0];
        var delen = Splitsen.Delen(scherm.Werkgebied, Splitsen.Kolommen(2));
        Rechthoek links = delen[0], rechts = delen[1];

        // Monitor-id van dit scherm (alleen lezen); onleesbaar = terugval op apparaatnaam.
        var ids = Splitsen.LeesMonitorIds();
        string sleutel = Splitsen.Sleutel(scherm, ids);
        // Op het onzichtbare bureaublad weigert QueryDisplayConfig (fout 5): dan moet de sleutel netjes de apparaatnaam zijn.
        bool sleutelOk = ids.Count > 0 ? sleutel != scherm.Apparaat : sleutel == scherm.Apparaat;
        Uitslagen.Add(("splitsen: sleutel = monitor-id of terugval", sleutelOk,
            $"{scherm.Apparaat} -> {sleutel}{(ids.Count == 0 ? " (ids onleesbaar, terugval)" : "")}"));

        // Deel 1: functies met virtuele schermen, gesleuteld op de monitor-id.
        Splitsen.Ids = ids;
        Splitsen.Actief = new SplitsInstellingen { Schermen = { [sleutel] = Splitsen.Kolommen(2) } };
        var virt = Scherm.AlleVirtueel();
        Uitslagen.Add(("splitsen: 2 virtuele schermen", virt.Count == 2 && virt[0].Werkgebied == links && virt[1].Werkgebied == rechts,
            string.Join(" | ", virt.Select(s => $"{s.Nummer}:{s.Werkgebied}"))));

        var f = MaakVenster("Proef V 1");
        var v = new Venster(f.Handle);
        v.ZetRechthoek(new Rechthoek(links.Links + 100, links.Boven + 100, 600, 400)); Pomp(200);

        Functies.Zoek("links-helft")!.Uitvoeren(v); Pomp(200);
        var linkerHelft = Geometrie.Indeel(links, Indeling.LinkerHelft, default);
        Check("splitsen: linkerhelft = linkerhelft van linkerdeel", linkerHelft, v.Rechthoek);

        Functies.Zoek("volgend-scherm")!.Uitvoeren(v); Pomp(200);
        var inRechts = Geometrie.Indeel(rechts, Indeling.LinkerHelft, default);
        Check("splitsen: volgend scherm -> rechterdeel", inRechts, v.Rechthoek);
        Uitslagen.Add(("splitsen: venster ligt binnen rechterdeel", rechts.Overlap(v.Rechthoek) == (long)v.Rechthoek.Breedte * v.Rechthoek.Hoogte, v.Rechthoek.ToString()));

        Functies.Zoek("maximaal-in-deel")!.Uitvoeren(v); Pomp(200);
        Check("splitsen: maximaal-in-deel vult precies het deel", rechts, v.Rechthoek);
        Uitslagen.Add(("splitsen: maximaal-in-deel is geen echte max", v.Toestand == Toestand.Normaal, v.Toestand.ToString()));

        Functies.Zoek("naar-scherm-1")!.Uitvoeren(v); Pomp(200);
        Check("splitsen: naar scherm 1 -> linkerdeel", links, v.Rechthoek);
        Splitsen.Actief = null;
        Functies.Zoek("links-helft")!.Uitvoeren(v); Pomp(200);
        Check("splitsen: uit -> linkerhelft van hele scherm", Geometrie.Indeel(scherm.Werkgebied, Indeling.LinkerHelft, default), v.Rechthoek);

        // Deel 2: de app zelf, met oude JSON (sleutel = apparaatnaam), maximaliseren-in-deel en scheidingslijnen aan.
        SplitsHerstart(i => i.Splitsen = new SplitsInstellingen
        {
            Schermen = { [scherm.Apparaat] = Splitsen.Kolommen(2) }, MaximaliserenInDeel = true, Scheidingslijnen = true,
        });
        Uitslagen.Add(("splitsen: app meldt virtuele schermen", WachtOp(() => LogTekst().Contains("Splitsen: 2 virtuele schermen"), 3000), ""));
        var bewaard = Instellingen.Laad(Path.Combine(Map, "instellingen.json")).Splitsen.Schermen.Keys.ToList();
        Uitslagen.Add(("splitsen: JSON-sleutel na start = id (of terugval)", bewaard.Count == 1 && bewaard[0] == sleutel,
            string.Join(" | ", bewaard)));

        // Echt maximaliseren wordt onderschept: het venster komt in zijn deel (rechts), niet maximaal.
        var start = new Rechthoek(rechts.Links + 50, rechts.Boven + 80, 500, 350);
        v.ZetRechthoek(start); Pomp(400);
        v.Maximaliseer();
        bool inDeel = WachtOp(() => v.Toestand == Toestand.Normaal && v.Rechthoek == rechts, 3000);
        Uitslagen.Add(("splitsen: maximaliseren -> in rechterdeel", inDeel, $"{v.Toestand} {v.Rechthoek}, deel {rechts}"));
        Pomp(300);
        v.Maximaliseer(); // nogmaals: terug naar de plek van daarvoor
        bool terug = WachtOp(() => v.Toestand == Toestand.Normaal && v.Rechthoek == start, 3000);
        Uitslagen.Add(("splitsen: nogmaals maximaliseren -> terug", terug, $"{v.Toestand} {v.Rechthoek}, verwacht {start}"));

        // Snappen op de deelrand: rechterrand 12 px links van de scheiding -> tegen de scheiding.
        var bijRand = new Rechthoek(links.Rechts - 12 - 500, links.Boven + 150, 500, 350);
        v.ZetRechthoek(bijRand); Pomp(300);
        SleepAlsGebruiker(f);
        Check("splitsen: snappen tegen deelrand", bijRand with { Links = links.Rechts - 500 }, v.Rechthoek);

        // Scheidingslijn: klik-door overlay op de grens van de delen.
        IntPtr lijn = FindWindow(null, "Vensterbaas scheidingslijn");
        Uitslagen.Add(("splitsen: scheidingslijn bestaat en zichtbaar", lijn != IntPtr.Zero && IsWindowVisible(lijn), $"hwnd {lijn}"));
        if (lijn != IntPtr.Zero)
        {
            Check("splitsen: scheidingslijn op de deelgrens", new Rechthoek(links.Rechts - 1, links.Boven, 2, links.Hoogte), RectVan(lijn));
            long ex = GetWindowLongPtr(lijn, GWL_EXSTYLE).ToInt64();
            Uitslagen.Add(("splitsen: scheidingslijn klik-door stijlen", (ex & SplitsImports.LijnStijlen) == SplitsImports.LijnStijlen, $"0x{ex:X8}"));
        }
        f.Close(); Pomp(200);

        // Opruimen: splitsing uit, zodat de app weer gewoon draait voor de eindcontrole.
        SplitsHerstart(i => i.Splitsen = new SplitsInstellingen());
        Uitslagen.Add(("splitsen: lijn weg na uitzetten", FindWindow(null, "Vensterbaas scheidingslijn") == IntPtr.Zero, ""));
    }
}
