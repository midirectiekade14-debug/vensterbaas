namespace Vensterbaas.Kern;

/// <summary>Eén deel van een gesplitst scherm, als fracties (0..1) van het werkgebied.</summary>
public sealed class SplitsDeel
{
    public double Links { get; set; }
    public double Boven { get; set; }
    public double Breedte { get; set; } = 1;
    public double Hoogte { get; set; } = 1;

    public SplitsDeel() { }
    public SplitsDeel(double links, double boven, double breedte, double hoogte)
    {
        Links = links; Boven = boven; Breedte = breedte; Hoogte = hoogte;
    }
}

/// <summary>Monitor Splitting: per scherm (sleutel = apparaatnaam zoals \\.\DISPLAY1) een lijst delen.</summary>
public sealed class SplitsInstellingen
{
    public Dictionary<string, List<SplitsDeel>> Schermen { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Een echt maximaliseren onderscheppen en het venster in plaats daarvan in zijn deel zetten.</summary>
    public bool MaximaliserenInDeel { get; set; }
    /// <summary>Dunne klik-door lijn tussen de delen.</summary>
    public bool Scheidingslijnen { get; set; }
    public int LijnDikte { get; set; } = 2;
    /// <summary>Kleur van de scheidingslijn als #RRGGBB.</summary>
    public string LijnKleur { get; set; } = "#808080";
}

/// <summary>Pure rekenwerk voor virtuele schermdelen. Geen Win32: volledig testbaar. Alles in fysieke pixels.</summary>
public static class Splitsen
{
    /// <summary>De splitsing die de app gebruikt; null = niets gesplitst. Gezet door de SplitsModule (of een proef).</summary>
    public static volatile SplitsInstellingen? Actief;

    public static List<SplitsDeel> Kolommen(int aantal) =>
        Enumerable.Range(0, Math.Max(1, aantal)).Select(i => new SplitsDeel((double)i / aantal, 0, 1.0 / aantal, 1)).ToList();

    public static List<SplitsDeel> Rijen(int aantal) =>
        Enumerable.Range(0, Math.Max(1, aantal)).Select(i => new SplitsDeel(0, (double)i / aantal, 1, 1.0 / aantal)).ToList();

    public static List<SplitsDeel> Raster(int kolommen, int rijen)
    {
        var l = new List<SplitsDeel>();
        for (int r = 0; r < rijen; r++)
            for (int k = 0; k < kolommen; k++)
                l.Add(new SplitsDeel((double)k / kolommen, (double)r / rijen, 1.0 / kolommen, 1.0 / rijen));
        return l;
    }

    /// <summary>Kolommen met eigen breedtes in procenten (worden genormaliseerd naar het totaal).</summary>
    public static List<SplitsDeel> Percentages(params double[] kolomProcenten)
    {
        var geldig = kolomProcenten.Where(p => p > 0).ToArray();
        double totaal = geldig.Sum(), links = 0;
        var l = new List<SplitsDeel>();
        foreach (var p in geldig)
        {
            l.Add(new SplitsDeel(links / totaal, 0, p / totaal, 1));
            links += p;
        }
        return l;
    }

    /// <summary>
    /// Rekent fracties om naar pixelrechthoeken binnen het gebied. Randen worden per positie afgerond,
    /// zodat aangrenzende delen precies op dezelfde pixel aansluiten (geen gaten, geen overlap).
    /// Ongeldige delen (leeg of buiten 0..1) vallen weg; blijft er minder dan twee over, dan is het één deel.
    /// </summary>
    public static List<Rechthoek> Delen(Rechthoek gebied, IReadOnlyList<SplitsDeel>? delen)
    {
        var uit = new List<Rechthoek>();
        if (delen is not null)
        {
            foreach (var d in delen)
            {
                double l = Klem(d.Links), b = Klem(d.Boven), r = Klem(d.Links + d.Breedte), o = Klem(d.Boven + d.Hoogte);
                if (double.IsNaN(l + b + r + o) || r <= l || o <= b) continue;
                var rh = Rechthoek.VanRanden(Pixel(gebied.Links, gebied.Breedte, l), Pixel(gebied.Boven, gebied.Hoogte, b),
                    Pixel(gebied.Links, gebied.Breedte, r), Pixel(gebied.Boven, gebied.Hoogte, o));
                if (rh.Breedte > 0 && rh.Hoogte > 0) uit.Add(rh);
            }
        }
        if (uit.Count < 2) return new List<Rechthoek> { gebied };
        return uit;
    }

    private static double Klem(double f) => Math.Clamp(f, 0, 1);

    // Fractie eerst op 6 decimalen, zodat 1/3 + 1/3 en 2/3 op dezelfde pixel uitkomen.
    private static int Pixel(int start, int lengte, double fractie) =>
        start + (int)Math.Round(Math.Round(fractie, 6) * lengte, MidpointRounding.AwayFromZero);

    /// <summary>Indices van de delen in leesvolgorde: boven naar onder, dan links naar rechts.</summary>
    public static List<int> Leesvolgorde(IReadOnlyList<Rechthoek> delen) =>
        Enumerable.Range(0, delen.Count).OrderBy(i => delen[i].Boven).ThenBy(i => delen[i].Links).ToList();

    /// <summary>
    /// Maakt van de fysieke schermen de virtuele lijst: een gesplitst scherm wordt één Scherm per deel
    /// (zelfde Handle en Apparaat, Deel = 1..n). Nummers lopen door: schermen in hun eigen volgorde (links→rechts),
    /// binnen een scherm de delen in leesvolgorde.
    /// </summary>
    public static List<Scherm> Virtueel(IReadOnlyList<Scherm> fysiek, SplitsInstellingen? inst)
    {
        var uit = new List<Scherm>();
        foreach (var s in fysiek)
        {
            List<SplitsDeel>? fr = null;
            inst?.Schermen.TryGetValue(s.Apparaat, out fr);
            var werk = Delen(s.Werkgebied, fr);
            if (werk.Count < 2) { uit.Add(s with { Nummer = uit.Count + 1, Deel = 0 }); continue; }
            var grens = Delen(s.Grenzen, fr);
            if (grens.Count != werk.Count) grens = werk; // kan alleen bij een gedegenereerd klein scherm
            int deel = 1;
            foreach (var i in Leesvolgorde(werk))
                uit.Add(s with { Nummer = uit.Count + 1, Grenzen = grens[i], Werkgebied = werk[i], Deel = deel++ });
        }
        return uit;
    }

    /// <summary>Index van het deel dat het punt bevat; ligt het nergens in, dan het deel met de kleinste afstand. -1 bij een lege lijst.</summary>
    public static int PuntNaarDeel(Punt p, IReadOnlyList<Rechthoek> delen)
    {
        int beste = -1; long kortst = long.MaxValue;
        for (int i = 0; i < delen.Count; i++)
        {
            if (delen[i].Bevat(p.X, p.Y)) return i;
            long dx = Math.Max(Math.Max(delen[i].Links - p.X, p.X - (delen[i].Rechts - 1)), 0);
            long dy = Math.Max(Math.Max(delen[i].Boven - p.Y, p.Y - (delen[i].Onder - 1)), 0);
            long afstand = dx * dx + dy * dy;
            if (afstand < kortst) { kortst = afstand; beste = i; }
        }
        return beste;
    }

    /// <summary>
    /// Scheidingslijnen tussen de delen van gesplitste schermen: per interne rand één strook van 'dikte' pixels,
    /// gecentreerd op de rand. Randen van het fysieke werkgebied krijgen geen lijn.
    /// </summary>
    public static List<Rechthoek> Scheidingslijnen(IReadOnlyList<Scherm> virtueel, int dikte)
    {
        dikte = Math.Max(1, dikte);
        var uit = new List<Rechthoek>();
        foreach (var groep in virtueel.Where(s => s.Deel > 0).GroupBy(s => (s.Handle, s.Apparaat)))
        {
            var totaal = Geometrie.Omhullende(groep.Select(s => s.Werkgebied));
            foreach (var s in groep)
            {
                var w = s.Werkgebied;
                if (w.Rechts < totaal.Rechts) uit.Add(new Rechthoek(w.Rechts - dikte / 2, w.Boven, dikte, w.Hoogte));
                if (w.Onder < totaal.Onder) uit.Add(new Rechthoek(w.Links, w.Onder - dikte / 2, w.Breedte, dikte));
            }
        }
        return uit.Distinct().ToList();
    }
}
