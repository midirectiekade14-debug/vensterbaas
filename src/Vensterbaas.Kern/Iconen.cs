using System.Text.Json;

namespace Vensterbaas.Kern;

/// <summary>Eén bureaubladicoon: naam zoals Explorer hem toont en linkerbovenhoek in schermcoördinaten (fysieke pixels).</summary>
public sealed record IconPositie(string Naam, Punt Positie);

/// <summary>Desktop Icon Profile: iconen plus de schermgrenzen (van links naar rechts) op het moment van opslaan.</summary>
public sealed record IconenProfiel(string Naam, DateTime Opgeslagen, List<Rechthoek> Schermen, List<IconPositie> Iconen);

/// <summary>Uitkomst van het koppelen: welk levend item (index) naar welke schermpositie gaat, plus wat is overgeslagen.</summary>
public sealed record IconenPlan(List<(int Index, Punt Positie)> Zetten, int Nieuw, int Ontbrekend);

/// <summary>Pure logica voor bureaubladicoonprofielen: koppelen op naam, schalen naar een andere schermindeling, opslag.</summary>
public static class Iconen
{
    public static string Map => Path.Combine(Instellingen.Map, "iconen");

    /// <summary>
    /// Koppelt levende iconen op naam (hoofdletters tellen niet) aan het profiel. Dubbele namen worden in volgorde gekoppeld.
    /// Nieuw = levend icoon zonder opgeslagen positie (blijft staan), Ontbrekend = opgeslagen icoon dat er niet meer is.
    /// </summary>
    public static IconenPlan Koppel(IReadOnlyList<string> levend, IEnumerable<IconPositie> opgeslagen)
    {
        var rij = new Dictionary<string, Queue<Punt>>(StringComparer.OrdinalIgnoreCase);
        foreach (var ic in opgeslagen)
        {
            if (!rij.TryGetValue(ic.Naam, out var q)) rij[ic.Naam] = q = new Queue<Punt>();
            q.Enqueue(ic.Positie);
        }
        var zetten = new List<(int, Punt)>();
        int nieuw = 0;
        for (int i = 0; i < levend.Count; i++)
        {
            if (rij.TryGetValue(levend[i], out var q) && q.Count > 0) zetten.Add((i, q.Dequeue()));
            else nieuw++;
        }
        return new IconenPlan(zetten, nieuw, rij.Values.Sum(q => q.Count));
    }

    /// <summary>
    /// Zet een punt uit de oude schermindeling om naar de nieuwe. Gelijke indeling: ongewijzigd.
    /// Anders: het scherm met hetzelfde volgnummer (of het laatste als er minder zijn), op dezelfde relatieve plek.
    /// </summary>
    public static Punt Schaal(Punt p, IReadOnlyList<Rechthoek> oud, IReadOnlyList<Rechthoek> nieuw)
    {
        if (oud.Count == 0 || nieuw.Count == 0 || oud.SequenceEqual(nieuw)) return p;
        int i = SchermVan(p, oud);
        var o = oud[i];
        var n = nieuw[Math.Min(i, nieuw.Count - 1)];
        // Gelijk formaat (scherm alleen verschoven): pixelgetrouw meeschuiven.
        if (o.Breedte == n.Breedte && o.Hoogte == n.Hoogte)
            return new Punt(n.Links + (p.X - o.Links), n.Boven + (p.Y - o.Boven));
        double fx = (double)(p.X - o.Links) / o.Breedte, fy = (double)(p.Y - o.Boven) / o.Hoogte;
        int x = n.Links + (int)Math.Round(fx * n.Breedte), y = n.Boven + (int)Math.Round(fy * n.Hoogte);
        return new Punt(Math.Clamp(x, n.Links, n.Rechts - 1), Math.Clamp(y, n.Boven, n.Onder - 1));
    }

    /// <summary>Index van het scherm dat het punt bevat, anders het dichtstbijzijnde.</summary>
    public static int SchermVan(Punt p, IReadOnlyList<Rechthoek> schermen)
    {
        int beste = 0; long besteAfstand = long.MaxValue;
        for (int i = 0; i < schermen.Count; i++)
        {
            var s = schermen[i];
            long dx = p.X < s.Links ? s.Links - p.X : p.X >= s.Rechts ? p.X - s.Rechts + 1 : 0;
            long dy = p.Y < s.Boven ? s.Boven - p.Y : p.Y >= s.Onder ? p.Y - s.Onder + 1 : 0;
            long d = dx * dx + dy * dy;
            if (d < besteAfstand) { besteAfstand = d; beste = i; }
        }
        return beste;
    }

    /// <summary>Koppelen plus schalen: doelposities in schermcoördinaten voor de huidige schermindeling.</summary>
    public static IconenPlan Plan(IconenProfiel profiel, IReadOnlyList<string> levend, IReadOnlyList<Rechthoek> huidigeSchermen)
    {
        var k = Koppel(levend, profiel.Iconen);
        var zetten = k.Zetten.Select(z => (z.Index, Schaal(z.Positie, profiel.Schermen, huidigeSchermen))).ToList();
        return k with { Zetten = zetten };
    }

    public static string Bestand(string naam)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) naam = naam.Replace(c, '_');
        return Path.Combine(Map, naam + ".json");
    }

    public static void Bewaar(IconenProfiel p)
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

    public static IconenProfiel? Laad(string naam)
    {
        var pad = Bestand(naam);
        return File.Exists(pad) ? JsonSerializer.Deserialize<IconenProfiel>(File.ReadAllText(pad), Instellingen.Json) : null;
    }
}
