namespace Vensterbaas.Kern;

/// <summary>Een punt in schermpixels (fysiek, per-monitor DPI-bewust), zoals WH_MOUSE_LL en SetCursorPos ze gebruiken.</summary>
public readonly record struct Punt(int X, int Y)
{
    public override string ToString() => $"{X},{Y}";
}

/// <summary>Wat muisbeheer mag doen. Zie <see cref="Muis.Opties"/> voor de vertaling uit de instellingen.</summary>
public readonly record struct MuisOpties(bool WrapHorizontaal, bool WrapVerticaal, bool AntiHaken)
{
    public bool IetsAan => WrapHorizontaal || WrapVerticaal || AntiHaken;
}

/// <summary>
/// Pure rekenwerk voor muisbeheer: cursor laten doorlopen (wrap) en niet blijven haken op ongelijke randen.
/// Alles in fysieke pixels; schermen mogen negatieve coördinaten hebben en verschillende schaal (DPI),
/// want in fysieke pixels is elk scherm gewoon een rechthoek in één doorlopend vlak.
/// </summary>
/// <remarks>
/// "Duwen tegen een rand" wordt op twee manieren herkend, omdat Windows de positie in de hook
/// soms al op de rand heeft vastgezet en soms nog niet:
/// 1) de nieuwe positie ligt voorbij de rand van het huidige scherm, of
/// 2) de nieuwe positie ligt op de laatste pixel van die rand en de cursor bewoog die kant op.
/// Er wordt alleen ingegrepen als het punt net voorbij de rand op géén scherm ligt (anders laat Windows de cursor zelf door).
/// </remarks>
public static class Muis
{
    public static MuisOpties Opties(MuisInstellingen i) =>
        new(i.Wrap && i.WrapHorizontaal, i.Wrap && i.WrapVerticaal, i.AntiHaken);

    /// <summary>
    /// Nieuwe cursorpositie, of null als Windows het zelf mag afhandelen (geen ingreep).
    /// </summary>
    /// <param name="schermen">Grenzen van alle schermen in fysieke pixels.</param>
    /// <param name="vorige">Laatst bekende cursorpositie.</param>
    /// <param name="nieuwe">Positie die de muisbeweging voorstelt.</param>
    public static Punt? NieuwePositie(IReadOnlyList<Rechthoek> schermen, Punt vorige, Punt nieuwe, MuisOpties opties)
    {
        if (schermen.Count == 0 || !opties.IetsAan) return null;
        var huidig = SchermVan(schermen, vorige);

        int richtingX = Duwrichting(nieuwe.X, nieuwe.X - vorige.X, huidig.Links, huidig.Rechts);
        int richtingY = Duwrichting(nieuwe.Y, nieuwe.Y - vorige.Y, huidig.Boven, huidig.Onder);
        if (richtingX == 0 && richtingY == 0) return null;

        Punt? uitkomst = null;
        if (richtingX != 0) uitkomst = Horizontaal(schermen, huidig, nieuwe, richtingX, opties);
        if (uitkomst is null && richtingY != 0) uitkomst = Verticaal(schermen, huidig, nieuwe, richtingY, opties);
        return uitkomst == nieuwe ? null : uitkomst;
    }

    /// <summary>+1 = duwt voorbij de hoge rand, -1 = voorbij de lage rand, 0 = niet.</summary>
    private static int Duwrichting(int nieuw, int delta, int laag, int hoog)
    {
        if (nieuw >= hoog || (nieuw == hoog - 1 && delta > 0)) return 1;
        if (nieuw < laag || (nieuw == laag && delta < 0)) return -1;
        return 0;
    }

    private static Punt? Horizontaal(IReadOnlyList<Rechthoek> schermen, Rechthoek huidig, Punt nieuwe, int richting, MuisOpties opties)
    {
        int randX = richting > 0 ? Math.Max(nieuwe.X, huidig.Rechts) : Math.Min(nieuwe.X, huidig.Links - 1);
        var voorbij = new Punt(randX, nieuwe.Y);
        if (OpEenScherm(schermen, voorbij)) return null; // Windows laat de cursor zelf door

        var buren = schermen.Where(s => richting > 0 ? s.Links >= huidig.Rechts : s.Rechts <= huidig.Links).ToList();
        if (buren.Count > 0)
            return opties.AntiHaken ? Dichtstbij(buren, voorbij) : null; // binnenrand: niet wrappen

        if (!opties.WrapHorizontaal) return null;
        int overkant = richting > 0 ? schermen.Min(s => s.Links) : schermen.Max(s => s.Rechts) - 1;
        return Dichtstbij(schermen, new Punt(overkant, nieuwe.Y));
    }

    private static Punt? Verticaal(IReadOnlyList<Rechthoek> schermen, Rechthoek huidig, Punt nieuwe, int richting, MuisOpties opties)
    {
        int randY = richting > 0 ? Math.Max(nieuwe.Y, huidig.Onder) : Math.Min(nieuwe.Y, huidig.Boven - 1);
        var voorbij = new Punt(nieuwe.X, randY);
        if (OpEenScherm(schermen, voorbij)) return null;

        var buren = schermen.Where(s => richting > 0 ? s.Boven >= huidig.Onder : s.Onder <= huidig.Boven).ToList();
        if (buren.Count > 0)
            return opties.AntiHaken ? Dichtstbij(buren, voorbij) : null;

        if (!opties.WrapVerticaal) return null;
        int overkant = richting > 0 ? schermen.Min(s => s.Boven) : schermen.Max(s => s.Onder) - 1;
        return Dichtstbij(schermen, new Punt(nieuwe.X, overkant));
    }

    /// <summary>Het scherm waarop het punt ligt, of anders het dichtstbijzijnde.</summary>
    public static Rechthoek SchermVan(IReadOnlyList<Rechthoek> schermen, Punt p)
    {
        foreach (var s in schermen) if (s.Bevat(p.X, p.Y)) return s;
        return schermen.MinBy(s => Afstand2(DichtstbijOp(s, p), p));
    }

    /// <summary>Dichtstbijzijnde pixel binnen één scherm.</summary>
    public static Punt DichtstbijOp(Rechthoek s, Punt p) =>
        new(Math.Clamp(p.X, s.Links, s.Rechts - 1), Math.Clamp(p.Y, s.Boven, s.Onder - 1));

    /// <summary>Dichtstbijzijnde pixel op een van de schermen.</summary>
    public static Punt Dichtstbij(IEnumerable<Rechthoek> schermen, Punt p) =>
        schermen.Select(s => DichtstbijOp(s, p)).MinBy(q => Afstand2(q, p));

    private static bool OpEenScherm(IReadOnlyList<Rechthoek> schermen, Punt p)
    {
        foreach (var s in schermen) if (s.Bevat(p.X, p.Y)) return true;
        return false;
    }

    private static long Afstand2(Punt a, Punt b)
    {
        long dx = a.X - b.X, dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }
}
