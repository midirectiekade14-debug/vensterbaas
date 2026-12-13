using System.Text.Json;
using Vensterbaas.Kern.Interop;

namespace Vensterbaas.Kern;

public sealed record VensterPositie(string Proces, string Klasse, string Titel, Rechthoek Rechthoek, Toestand Toestand);

public sealed record VensterProfiel(string Naam, DateTime Opgeslagen, List<VensterPositie> Vensters);

/// <summary>Opslaan en terugzetten van vensterposities (Window Position Profiles).</summary>
public static class Profielen
{
    public static string Map => Path.Combine(Instellingen.Map, "profielen");

    public static VensterProfiel Vastleggen(string naam, IEnumerable<Venster> vensters) =>
        new(naam, DateTime.Now, vensters.Select(v =>
        {
            var wp = v.Plaatsing;
            // Normale positie ook bewaren als het venster gemaximaliseerd of geminimaliseerd is.
            var r = v.Toestand == Toestand.Normaal
                ? v.Rechthoek
                : Rechthoek.VanRanden(wp.rcNormalPosition.Left, wp.rcNormalPosition.Top, wp.rcNormalPosition.Right, wp.rcNormalPosition.Bottom);
            return new VensterPositie(v.Proces, v.Klasse, v.Titel, r, v.Toestand);
        }).ToList());

    public static string Bestand(string naam)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) naam = naam.Replace(c, '_');
        return Path.Combine(Map, naam + ".json");
    }

    public static void Bewaar(VensterProfiel p)
    {
        Directory.CreateDirectory(Map);
        var pad = Bestand(p.Naam);
        File.WriteAllText(pad + ".tmp", JsonSerializer.Serialize(p, Instellingen.Json));
        File.Move(pad + ".tmp", pad, overwrite: true);
    }

    public static IReadOnlyList<string> Namen() =>
        Directory.Exists(Map)
            ? Directory.GetFiles(Map, "*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>().OrderBy(n => n).ToList()
            : new List<string>();

    public static VensterProfiel? Laad(string naam)
    {
        var pad = Bestand(naam);
        return File.Exists(pad) ? JsonSerializer.Deserialize<VensterProfiel>(File.ReadAllText(pad), Instellingen.Json) : null;
    }

    /// <summary>
    /// Koppelt opgeslagen posities aan levende vensters. Proces moet gelijk zijn; daarna telt klasse (1) en exacte titel (2).
    /// Elk levend venster krijgt hooguit één positie. Geeft paren (index levend, positie).
    /// </summary>
    public static List<(int Levend, VensterPositie Positie)> Koppel(
        IReadOnlyList<(string Proces, string Klasse, string Titel)> levend, IEnumerable<VensterPositie> opgeslagen)
    {
        var kandidaten = new List<(int score, int levend, VensterPositie pos)>();
        foreach (var pos in opgeslagen)
            for (int i = 0; i < levend.Count; i++)
            {
                var l = levend[i];
                if (!string.Equals(l.Proces, pos.Proces, StringComparison.OrdinalIgnoreCase)) continue;
                int score = 0;
                if (l.Klasse == pos.Klasse) score += 1;
                if (l.Titel == pos.Titel) score += 2;
                kandidaten.Add((score, i, pos));
            }

        var gebruiktLevend = new HashSet<int>();
        var gebruiktPos = new HashSet<VensterPositie>(ReferenceEqualityComparer.Instance);
        var uit = new List<(int, VensterPositie)>();
        foreach (var k in kandidaten.OrderByDescending(k => k.score))
        {
            if (gebruiktLevend.Contains(k.levend) || gebruiktPos.Contains(k.pos)) continue;
            gebruiktLevend.Add(k.levend);
            gebruiktPos.Add(k.pos);
            uit.Add((k.levend, k.pos));
        }
        return uit;
    }

    public static int Toepassen(VensterProfiel p)
    {
        var vensters = Venster.AlleAppVensters();
        var levend = vensters.Select(v => (v.Proces, v.Klasse, v.Titel)).ToList();
        int n = 0;
        foreach (var (i, pos) in Koppel(levend, p.Vensters))
        {
            var v = vensters[i];
            v.ZetRechthoek(pos.Rechthoek);
            if (pos.Toestand == Toestand.Maximaal) v.Maximaliseer();
            else if (pos.Toestand == Toestand.Minimaal) v.Minimaliseer();
            n++;
        }
        return n;
    }
}
