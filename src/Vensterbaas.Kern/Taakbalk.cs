namespace Vensterbaas.Kern;

/// <summary>Multi-Monitor Taskbars: een eigen taakbalk per scherm met alleen de vensters van dat scherm.</summary>
public sealed class TaakbalkInstellingen
{
    public bool Aan { get; set; }
    /// <summary>Schermnummers (1, 2, ... van links naar rechts) met een balk; leeg = alle schermen behalve het hoofdscherm.</summary>
    public List<int> Schermen { get; set; } = new();
    /// <summary>Onder of Boven.</summary>
    public string Positie { get; set; } = "Onder";
    /// <summary>Gewenste knopbreedte in logische pixels (96 dpi); knoppen krimpen als er veel vensters zijn.</summary>
    public int KnopBreedte { get; set; } = 200;
    public bool ToonKlok { get; set; } = true;
}

public enum TaakbalkPositie { Onder, Boven }

public enum TaakbalkMuisknop { Links, Midden, Rechts }

public enum TaakbalkActie { Activeren, Minimaliseren, Sluiten, Menu }

/// <summary>Eén venster zoals de taakbalk het ziet; de module vult dit in, Taakbalk beslist.</summary>
public readonly record struct TaakbalkVenster(IntPtr Handle, string Titel, Rechthoek Plek);

/// <summary>Knoppen in de balk; Verborgen = vensters die er niet meer bij passen.</summary>
public sealed record TaakbalkIndeling(IReadOnlyList<Rechthoek> Knoppen, int Verborgen);

/// <summary>Pure logica van de taakbalken: welke schermen, welke vensters, volgorde, maten. Alles in fysieke pixels.</summary>
public static class Taakbalk
{
    /// <summary>Hoogte van de balk in logische pixels.</summary>
    public const int LogischeHoogte = 40;
    public const int LogischeMinKnop = 48;
    public const int LogischeTussenruimte = 2;
    public const int LogischeKlokBreedte = 80;

    public static int Px(int logisch, double schaal) => Math.Max(1, (int)Math.Round(logisch * schaal));

    public static TaakbalkPositie LeesPositie(string? tekst) =>
        Enum.TryParse<TaakbalkPositie>(tekst, true, out var p) ? p : TaakbalkPositie.Onder;

    /// <summary>Schermen die een balk krijgen: de gekozen nummers, of alle behalve het hoofdscherm als er niets gekozen is.</summary>
    public static IReadOnlyList<Scherm> SchermenMetBalk(IReadOnlyList<Scherm> schermen, TaakbalkInstellingen inst)
    {
        if (inst.Schermen.Count == 0) return schermen.Where(s => !s.Hoofdscherm).ToList();
        return schermen.Where(s => inst.Schermen.Contains(s.Nummer)).ToList();
    }

    /// <summary>Voorstel voor ABM_QUERYPOS: de volle schermbreedte langs de gekozen rand.</summary>
    public static Rechthoek Voorstel(Rechthoek scherm, TaakbalkPositie positie, int hoogte) => positie switch
    {
        TaakbalkPositie.Boven => new(scherm.Links, scherm.Boven, scherm.Breedte, hoogte),
        _ => new(scherm.Links, scherm.Onder - hoogte, scherm.Breedte, hoogte),
    };

    /// <summary>
    /// Na ABM_QUERYPOS kan de shell de rand verschoven hebben (andere appbars). De balk houdt zijn hoogte vanaf
    /// de rand die bij de schermrand hoort, zoals de appbar-documentatie voorschrijft.
    /// </summary>
    public static Rechthoek NaQuery(Rechthoek aangepast, TaakbalkPositie positie, int hoogte) => positie switch
    {
        TaakbalkPositie.Boven => new(aangepast.Links, aangepast.Boven, aangepast.Breedte, hoogte),
        _ => new(aangepast.Links, aangepast.Onder - hoogte, aangepast.Breedte, hoogte),
    };

    /// <summary>Werkgebied dat overblijft als de balk aan die rand gereserveerd is.</summary>
    public static Rechthoek WerkgebiedMetBalk(Rechthoek werk, Rechthoek balk, TaakbalkPositie positie)
    {
        if (werk.Overlap(balk) == 0) return werk;
        return positie == TaakbalkPositie.Boven
            ? Rechthoek.VanRanden(werk.Links, Math.Max(werk.Boven, balk.Onder), werk.Rechts, werk.Onder)
            : Rechthoek.VanRanden(werk.Links, werk.Boven, werk.Rechts, Math.Min(werk.Onder, balk.Boven));
    }

    /// <summary>Schermnummer van een venster: meeste overlap, anders dichtstbijzijnde (geminimaliseerd: geef de normale plek).</summary>
    public static int SchermVan(Rechthoek plek, IReadOnlyList<Scherm> schermen) =>
        schermen.Count == 0 ? 0 : schermen[Geometrie.MeesteOverlap(plek, schermen.Select(s => s.Grenzen).ToList())].Nummer;

    /// <summary>Vensters per balkscherm. Vensters op schermen zonder balk vallen weg.</summary>
    public static Dictionary<int, List<TaakbalkVenster>> Verdeel(IEnumerable<TaakbalkVenster> vensters,
        IReadOnlyList<Scherm> schermen, IEnumerable<int> balkSchermen)
    {
        var uit = balkSchermen.Distinct().ToDictionary(n => n, _ => new List<TaakbalkVenster>());
        foreach (var v in vensters)
            if (uit.TryGetValue(SchermVan(v.Plek, schermen), out var lijst)) lijst.Add(v);
        return uit;
    }

    /// <summary>
    /// Vaste volgorde zoals een gewone taakbalk: bestaande knoppen houden hun plek, nieuwe komen achteraan
    /// (in de volgorde waarin ze binnenkomen), verdwenen vensters vallen weg.
    /// </summary>
    public static List<IntPtr> Volgorde(IReadOnlyList<IntPtr> vorige, IEnumerable<IntPtr> nu)
    {
        var nuLijst = nu.Distinct().ToList();
        var nuSet = new HashSet<IntPtr>(nuLijst);
        var uit = vorige.Where(nuSet.Contains).Distinct().ToList();
        var bekend = new HashSet<IntPtr>(uit);
        uit.AddRange(nuLijst.Where(h => !bekend.Contains(h)));
        return uit;
    }

    /// <summary>
    /// Knoppen naast elkaar in het gebied: elk de gewenste breedte, of smaller als ze niet passen,
    /// maar niet smaller dan minBreedte; wat dan nog niet past, telt als verborgen.
    /// </summary>
    public static TaakbalkIndeling Indeling(int aantal, Rechthoek gebied, int voorkeur, int minBreedte, int tussen)
    {
        var knoppen = new List<Rechthoek>();
        if (aantal <= 0 || gebied.Breedte <= 0) return new(knoppen, Math.Max(0, aantal));
        minBreedte = Math.Max(1, Math.Min(minBreedte, voorkeur));
        int passend = (gebied.Breedte + tussen) / (minBreedte + tussen);
        int zichtbaar = Math.Min(aantal, Math.Max(0, passend));
        if (zichtbaar == 0) return new(knoppen, aantal);
        int breedte = Math.Min(voorkeur, (gebied.Breedte - tussen * (zichtbaar - 1)) / zichtbaar);
        breedte = Math.Max(breedte, minBreedte);
        for (int i = 0; i < zichtbaar; i++)
            knoppen.Add(new(gebied.Links + i * (breedte + tussen), gebied.Boven, breedte, gebied.Hoogte));
        return new(knoppen, aantal - zichtbaar);
    }

    /// <summary>Gebied voor de knoppen: de balk min marges en, als hij aan staat, de klok rechts.</summary>
    public static Rechthoek KnopGebied(int balkBreedte, int balkHoogte, bool klok, double schaal)
    {
        int marge = Px(2, schaal);
        int rechts = balkBreedte - marge - (klok ? Px(LogischeKlokBreedte, schaal) : 0);
        return Rechthoek.VanRanden(marge, marge, Math.Max(marge, rechts), Math.Max(marge, balkHoogte - marge));
    }

    /// <summary>Wat een klik op een knop doet: links = activeren, of minimaliseren als het al actief is; midden = sluiten; rechts = menu.</summary>
    public static TaakbalkActie BijKlik(TaakbalkMuisknop knop, bool isActief, bool isMinimaal) => knop switch
    {
        TaakbalkMuisknop.Midden => TaakbalkActie.Sluiten,
        TaakbalkMuisknop.Rechts => TaakbalkActie.Menu,
        _ => isActief && !isMinimaal ? TaakbalkActie.Minimaliseren : TaakbalkActie.Activeren,
    };

    /// <summary>Functies in het rechtsklikmenu: naar elk ander scherm, altijd bovenop (sluiten doet de module zelf met WM_CLOSE).</summary>
    public static IReadOnlyList<string> MenuFuncties(int eigenScherm, int aantalSchermen)
    {
        var l = new List<string>();
        for (int n = 1; n <= Math.Min(aantalSchermen, 6); n++)
            if (n != eigenScherm) l.Add($"naar-scherm-{n}");
        l.Add("altijd-bovenop");
        return l;
    }
}
