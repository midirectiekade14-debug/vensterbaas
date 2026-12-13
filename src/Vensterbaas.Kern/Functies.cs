namespace Vensterbaas.Kern;

public sealed record Functie(string Id, string Naam, string Groep, Action<Venster> Uitvoeren);

/// <summary>Bibliotheek met ingebouwde functies. Elke functie werkt op één doelvenster.</summary>
public static class Functies
{
    public static IReadOnlyList<Functie> Alle { get; } = Bouw();

    private static readonly List<(Func<IEnumerable<Functie>> Lijst, Func<string, Functie?> Zoek)> Bronnen = new();

    /// <summary>Extra functiebron (zoals de scripts in de gegevensmap), naast de ingebouwde functies.</summary>
    public static void RegistreerBron(Func<IEnumerable<Functie>> lijst, Func<string, Functie?> zoek)
    {
        lock (Bronnen) Bronnen.Add((lijst, zoek));
    }

    /// <summary>Ingebouwde functies plus alles uit de geregistreerde bronnen (voor het menu).</summary>
    public static IEnumerable<Functie> AlleMetExtra
    {
        get
        {
            List<(Func<IEnumerable<Functie>> Lijst, Func<string, Functie?> Zoek)> b;
            lock (Bronnen) b = Bronnen.ToList();
            return Alle.Concat(b.SelectMany(x => x.Lijst())).ToList();
        }
    }

    public static Functie? Zoek(string id)
    {
        var f = Alle.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));
        if (f is not null) return f;
        List<(Func<IEnumerable<Functie>> Lijst, Func<string, Functie?> Zoek)> b;
        lock (Bronnen) b = Bronnen.ToList();
        foreach (var bron in b)
            if (bron.Zoek(id) is { } extra) return extra;
        return null;
    }

    private static List<Functie> Bouw()
    {
        var l = new List<Functie>();
        void Indeling(string id, string naam, Indeling i) =>
            l.Add(new(id, naam, "Plaatsen", v => DeelIn(v, i)));

        Indeling("links-helft", "Linkerhelft", Kern.Indeling.LinkerHelft);
        Indeling("rechts-helft", "Rechterhelft", Kern.Indeling.RechterHelft);
        Indeling("boven-helft", "Bovenhelft", Kern.Indeling.BovenHelft);
        Indeling("onder-helft", "Onderhelft", Kern.Indeling.OnderHelft);
        Indeling("links-boven", "Kwart linksboven", Kern.Indeling.LinksBoven);
        Indeling("rechts-boven", "Kwart rechtsboven", Kern.Indeling.RechtsBoven);
        Indeling("links-onder", "Kwart linksonder", Kern.Indeling.LinksOnder);
        Indeling("rechts-onder", "Kwart rechtsonder", Kern.Indeling.RechtsOnder);
        Indeling("linker-derde", "Linkerderde", Kern.Indeling.LinkerDerde);
        Indeling("midden-derde", "Middelste derde", Kern.Indeling.MiddenDerde);
        Indeling("rechter-derde", "Rechterderde", Kern.Indeling.RechterDerde);
        Indeling("linker-tweederde", "Linker tweederde", Kern.Indeling.LinkerTweeDerde);
        Indeling("rechter-tweederde", "Rechter tweederde", Kern.Indeling.RechterTweeDerde);
        Indeling("centreren", "Centreren", Kern.Indeling.Centreren);

        l.Add(new("maximaal", "Maximaliseren / herstellen", "Venster",
            v => { if (v.Toestand == Toestand.Maximaal) v.Herstel(); else v.Maximaliseer(); }));
        l.Add(new("minimaliseren", "Minimaliseren", "Venster", v => v.Minimaliseer()));
        l.Add(new("altijd-bovenop", "Altijd bovenop aan/uit", "Venster", v => v.ZetAltijdBovenop(!v.AltijdBovenop)));
        l.Add(new("transparantie", "Doorzichtig aan/uit (80%)", "Venster",
            v => v.Doorzichtigheid = v.Doorzichtigheid == 255 ? (byte)204 : (byte)255));

        l.Add(new("volgend-scherm", "Naar volgend scherm", "Schermen", v => NaarScherm(v, +1)));
        l.Add(new("vorig-scherm", "Naar vorig scherm", "Schermen", v => NaarScherm(v, -1)));
        l.Add(new("over-alle-schermen", "Over alle schermen", "Schermen", v =>
        {
            var gebied = Geometrie.Omhullende(Scherm.Alle().Select(s => s.Werkgebied));
            v.ZetRechthoek(gebied);
        }));
        for (int n = 1; n <= 6; n++)
        {
            int nummer = n;
            l.Add(new($"naar-scherm-{nummer}", $"Naar scherm {nummer}", "Schermen", v => NaarSchermNummer(v, nummer)));
        }
        l.Add(new("minimaliseer-rest-op-scherm", "Andere vensters op dit scherm minimaliseren", "Schermen", v =>
        {
            var schermen = Scherm.Alle();
            var mijn = Scherm.VanVenster(v.Handle, schermen);
            foreach (var ander in Venster.AlleAppVensters())
                if (ander.Handle != v.Handle && ander.Toestand != Toestand.Minimaal
                    && Scherm.VanVenster(ander.Handle, schermen).Handle == mijn.Handle)
                    ander.Minimaliseer();
        }));
        l.Add(new("alles-naar-dit-scherm", "Alle vensters naar dit scherm halen", "Schermen", v =>
        {
            var schermen = Scherm.Alle();
            var doel = Scherm.VanVenster(v.Handle, schermen);
            foreach (var ander in Venster.AlleAppVensters())
            {
                var van = Scherm.VanVenster(ander.Handle, schermen);
                if (van.Handle == doel.Handle || ander.Toestand == Toestand.Minimaal) continue;
                ander.ZetRechthoek(Geometrie.NaarAnderWerkgebied(ander.Rechthoek, van.Werkgebied, doel.Werkgebied));
            }
        }));
        return l;
    }

    public static void DeelIn(Venster v, Indeling i)
    {
        var scherm = Scherm.VanVenster(v.Handle);
        if (i == Kern.Indeling.Maximaal) { v.Maximaliseer(); return; }
        v.ZetRechthoek(Geometrie.Indeel(scherm.Werkgebied, i, v.Rechthoek));
    }

    public static void NaarScherm(Venster v, int stap)
    {
        var schermen = Scherm.Alle();
        if (schermen.Count < 2) return;
        var van = Scherm.VanVenster(v.Handle, schermen);
        var naar = schermen[Geometrie.Rond(van.Nummer - 1, schermen.Count, stap)];
        Verplaats(v, van, naar);
    }

    public static void NaarSchermNummer(Venster v, int nummer)
    {
        var schermen = Scherm.Alle();
        if (nummer < 1 || nummer > schermen.Count) return;
        var van = Scherm.VanVenster(v.Handle, schermen);
        var naar = schermen[nummer - 1];
        if (van.Handle != naar.Handle) Verplaats(v, van, naar);
    }

    private static void Verplaats(Venster v, Scherm van, Scherm naar)
    {
        bool wasMax = v.Toestand == Toestand.Maximaal;
        if (wasMax) v.Herstel();
        v.ZetRechthoek(Geometrie.NaarAnderWerkgebied(v.Rechthoek, van.Werkgebied, naar.Werkgebied));
        if (wasMax) v.Maximaliseer();
    }
}
