using System.Diagnostics;
using Vensterbaas.Kern;

namespace Proefbank;

// Proef Talen: een tweede Vensterbaas met eigen gegevensmap (alles uit, Taal "nl") en --taalproef. Die bouwt het traymenu,
// kiest via het menu-item "Taal / Language" > English (menu wordt opnieuw opgebouwd, geen herstart), en bouwt het daarna
// nog eens met een vergrendeld beleid uit een nep-register. Draait op het onzichtbare bureaublad (geërfd van dit proces).
internal static partial class Program
{
    private static void ProefTalen()
    {
        string map = Path.Combine(Map, "taalproef");
        Directory.CreateDirectory(map);
        new Instellingen { Taal = "nl" }.Bewaar(Path.Combine(map, "instellingen.json"));
        string uit = Path.Combine(map, "menu.txt");
        var psi = new ProcessStartInfo(Exe, $"--taalproef \"{uit}\"") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Exe) };
        psi.Environment["VENSTERBAAS_MAP"] = map;
        using var p = Process.Start(psi)!;
        bool klaar = p.WaitForExit(30_000);
        if (!klaar) try { p.Kill(); } catch { }
        Uitslagen.Add(("taal: --taalproef stopt vanzelf", klaar && File.Exists(uit), klaar ? $"exit {p.ExitCode}" : "tijd op"));
        if (!File.Exists(uit)) return;

        // Blokken: "## start nl", "## na-english en", "## vergrendeld en"; regels: sleutel \t enabled \t tekst \t tooltip.
        var blokken = new Dictionary<string, List<string[]>>();
        List<string[]>? huidig = null;
        foreach (var r in File.ReadAllLines(uit))
            if (r.StartsWith("## ")) blokken[r[3..]] = huidig = new();
            else huidig?.Add(r.Split('\t'));
        string Tekst(string blok, string sleutel) => blokken.GetValueOrDefault(blok)?.FirstOrDefault(d => d[0] == sleutel)?[2] ?? "?";
        string Bovenste(string blok) => string.Join(" | ", blokken.GetValueOrDefault(blok)?.Take(6).Select(d => d[2]) ?? Array.Empty<string>());

        Uitslagen.Add(("taal: traymenu start in NL", Tekst("start nl", "menu.functies") == "Functies (actief venster)" && Tekst("start nl", "menu.afsluiten") == "Afsluiten",
            Bovenste("start nl")));
        bool en = Tekst("na-english en", "menu.functies") == "Functions (active window)" && Tekst("na-english en", "menu.achtergrond") == "Wallpaper"
                  && Tekst("na-english en", "menu.dimmen") == "Dim monitors" && Tekst("na-english en", "menu.afsluiten") == "Exit";
        Uitslagen.Add(("taal: English via menu, menu opnieuw opgebouwd", en, Bovenste("na-english en")));
        Uitslagen.Add(("taal: functiesubmenu in EN", Tekst("start nl", "functie.links-helft") == "Linkerhelft" && Tekst("na-english en", "functie.links-helft") == "Left half"
                && Tekst("na-english en", "groep.Plaatsen") == "Position" && Tekst("na-english en", "functie.maximaal") == "Maximize / restore",
            $"{Tekst("na-english en", "groep.Plaatsen")} > {Tekst("na-english en", "functie.links-helft")}, {Tekst("na-english en", "functie.maximaal")}"));
        var bewaard = File.ReadAllText(Path.Combine(map, "instellingen.json"));
        Uitslagen.Add(("taal: keuze bewaard in instellingen", bewaard.Contains("\"Taal\": \"en\""), ""));

        var slot = blokken.GetValueOrDefault("vergrendeld en") ?? new();
        var dim = slot.FirstOrDefault(d => d[0] == MenuSleutels.Dimmen);
        var herladen = slot.FirstOrDefault(d => d[0] == "menu.instellingenHerladen");
        bool grijs = dim is { } && dim[1] == "0" && dim[2] == "Dim monitors" && dim.Length > 3 && dim[3] == "Set by your administrator"
                     && herladen is { } && herladen[1] == "1";
        Uitslagen.Add(("taal: beleid grijst vergrendeld item in EN", grijs,
            dim is null ? "geen dimmen-item" : $"{dim[2]}: enabled={dim[1]}, tooltip '{(dim.Length > 3 ? dim[3] : "")}'"));
    }
}
