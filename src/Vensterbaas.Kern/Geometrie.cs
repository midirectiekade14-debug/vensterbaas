namespace Vensterbaas.Kern;

/// <summary>Rechthoek in schermpixels (fysiek, per-monitor DPI-bewust).</summary>
public readonly record struct Rechthoek(int Links, int Boven, int Breedte, int Hoogte)
{
    public int Rechts => Links + Breedte;
    public int Onder => Boven + Hoogte;
    public int MiddenX => Links + Breedte / 2;
    public int MiddenY => Boven + Hoogte / 2;

    public static Rechthoek VanRanden(int links, int boven, int rechts, int onder) =>
        new(links, boven, rechts - links, onder - boven);

    public Rechthoek Verschuif(int dx, int dy) => this with { Links = Links + dx, Boven = Boven + dy };

    public bool Bevat(int x, int y) => x >= Links && x < Rechts && y >= Boven && y < Onder;

    public long Overlap(Rechthoek o)
    {
        long w = Math.Min(Rechts, o.Rechts) - Math.Max(Links, o.Links);
        long h = Math.Min(Onder, o.Onder) - Math.Max(Boven, o.Boven);
        return w > 0 && h > 0 ? w * h : 0;
    }

    public override string ToString() => $"{Links},{Boven} {Breedte}x{Hoogte}";
}

public enum Indeling
{
    Maximaal,
    LinkerHelft, RechterHelft, BovenHelft, OnderHelft,
    LinksBoven, RechtsBoven, LinksOnder, RechtsOnder,
    LinkerDerde, MiddenDerde, RechterDerde, LinkerTweeDerde, RechterTweeDerde,
    Centreren,
}

/// <summary>Pure rekenwerk voor vensterplaatsing. Geen Win32: volledig testbaar.</summary>
public static class Geometrie
{
    public static Rechthoek Indeel(Rechthoek werk, Indeling indeling, Rechthoek huidig)
    {
        int l = werk.Links, b = werk.Boven, w = werk.Breedte, h = werk.Hoogte;
        int hw = w / 2, hh = h / 2, d = w / 3;
        return indeling switch
        {
            Indeling.Maximaal => werk,
            Indeling.LinkerHelft => new(l, b, hw, h),
            Indeling.RechterHelft => new(l + hw, b, w - hw, h),
            Indeling.BovenHelft => new(l, b, w, hh),
            Indeling.OnderHelft => new(l, b + hh, w, h - hh),
            Indeling.LinksBoven => new(l, b, hw, hh),
            Indeling.RechtsBoven => new(l + hw, b, w - hw, hh),
            Indeling.LinksOnder => new(l, b + hh, hw, h - hh),
            Indeling.RechtsOnder => new(l + hw, b + hh, w - hw, h - hh),
            Indeling.LinkerDerde => new(l, b, d, h),
            Indeling.MiddenDerde => new(l + d, b, w - 2 * d, h),
            Indeling.RechterDerde => new(l + w - d, b, d, h),
            Indeling.LinkerTweeDerde => new(l, b, w - d, h),
            Indeling.RechterTweeDerde => new(l + d, b, w - d, h),
            Indeling.Centreren => Centreer(werk, huidig),
            _ => huidig,
        };
    }

    public static Rechthoek Centreer(Rechthoek werk, Rechthoek venster)
    {
        int bw = Math.Min(venster.Breedte, werk.Breedte);
        int bh = Math.Min(venster.Hoogte, werk.Hoogte);
        return new(werk.Links + (werk.Breedte - bw) / 2, werk.Boven + (werk.Hoogte - bh) / 2, bw, bh);
    }

    /// <summary>Verplaatst een venster naar een ander werkgebied met dezelfde relatieve positie en grootte.</summary>
    public static Rechthoek NaarAnderWerkgebied(Rechthoek venster, Rechthoek van, Rechthoek naar)
    {
        if (van.Breedte <= 0 || van.Hoogte <= 0) return Centreer(naar, venster);
        double sx = (double)naar.Breedte / van.Breedte, sy = (double)naar.Hoogte / van.Hoogte;
        int nl = naar.Links + (int)Math.Round((venster.Links - van.Links) * sx);
        int nb = naar.Boven + (int)Math.Round((venster.Boven - van.Boven) * sy);
        int nw = Math.Min((int)Math.Round(venster.Breedte * sx), naar.Breedte);
        int nh = Math.Min((int)Math.Round(venster.Hoogte * sy), naar.Hoogte);
        return Binnen(new Rechthoek(nl, nb, nw, nh), naar);
    }

    /// <summary>Schuift een rechthoek zo dat hij binnen het gebied valt (krimpt als hij te groot is).</summary>
    public static Rechthoek Binnen(Rechthoek r, Rechthoek gebied)
    {
        int w = Math.Min(r.Breedte, gebied.Breedte), h = Math.Min(r.Hoogte, gebied.Hoogte);
        int l = Math.Clamp(r.Links, gebied.Links, gebied.Rechts - w);
        int b = Math.Clamp(r.Boven, gebied.Boven, gebied.Onder - h);
        return new(l, b, w, h);
    }

    public static Rechthoek Omhullende(IEnumerable<Rechthoek> gebieden)
    {
        var lijst = gebieden.ToList();
        if (lijst.Count == 0) return default;
        return Rechthoek.VanRanden(lijst.Min(g => g.Links), lijst.Min(g => g.Boven),
            lijst.Max(g => g.Rechts), lijst.Max(g => g.Onder));
    }

    /// <summary>Index van het gebied waar het venster het meest op ligt; bij geen overlap het dichtstbijzijnde midden.</summary>
    public static int MeesteOverlap(Rechthoek venster, IReadOnlyList<Rechthoek> gebieden)
    {
        if (gebieden.Count == 0) return -1;
        int beste = 0; long max = -1;
        for (int i = 0; i < gebieden.Count; i++)
        {
            long o = venster.Overlap(gebieden[i]);
            if (o > max) { max = o; beste = i; }
        }
        if (max > 0) return beste;
        double kortst = double.MaxValue;
        for (int i = 0; i < gebieden.Count; i++)
        {
            double dx = venster.MiddenX - gebieden[i].MiddenX, dy = venster.MiddenY - gebieden[i].MiddenY;
            double afstand = dx * dx + dy * dy;
            if (afstand < kortst) { kortst = afstand; beste = i; }
        }
        return beste;
    }

    public static int Rond(int index, int aantal, int stap) =>
        aantal <= 0 ? 0 : ((index + stap) % aantal + aantal) % aantal;

    /// <summary>
    /// Snapt een verplaatst venster naar schermranden en randen van buurvensters binnen de drempel.
    /// Alleen verplaatsen, de grootte blijft gelijk.
    /// </summary>
    public static Rechthoek Snap(Rechthoek venster, IEnumerable<Rechthoek> werkgebieden, IEnumerable<Rechthoek> buren, int drempel)
    {
        int? besteX = null, besteY = null;

        void KandidaatX(int delta) { if (Math.Abs(delta) <= drempel && (besteX is null || Math.Abs(delta) < Math.Abs(besteX.Value))) besteX = delta; }
        void KandidaatY(int delta) { if (Math.Abs(delta) <= drempel && (besteY is null || Math.Abs(delta) < Math.Abs(besteY.Value))) besteY = delta; }

        foreach (var w in werkgebieden)
        {
            if (venster.Overlap(Uitgezet(w, drempel)) == 0) continue;
            KandidaatX(w.Links - venster.Links);
            KandidaatX(w.Rechts - venster.Rechts);
            KandidaatY(w.Boven - venster.Boven);
            KandidaatY(w.Onder - venster.Onder);
        }

        foreach (var b in buren)
        {
            bool verticaalNaast = venster.Boven < b.Onder + drempel && venster.Onder > b.Boven - drempel;
            bool horizontaalNaast = venster.Links < b.Rechts + drempel && venster.Rechts > b.Links - drempel;
            if (verticaalNaast)
            {
                KandidaatX(b.Rechts - venster.Links);   // links tegen rechterrand buur
                KandidaatX(b.Links - venster.Rechts);   // rechts tegen linkerrand buur
            }
            if (horizontaalNaast)
            {
                KandidaatY(b.Onder - venster.Boven);
                KandidaatY(b.Boven - venster.Onder);
            }
            if (verticaalNaast && horizontaalNaast)
            {
                // randen uitlijnen als ze al tegen elkaar liggen
                KandidaatX(b.Links - venster.Links);
                KandidaatX(b.Rechts - venster.Rechts);
                KandidaatY(b.Boven - venster.Boven);
                KandidaatY(b.Onder - venster.Onder);
            }
        }

        return venster.Verschuif(besteX ?? 0, besteY ?? 0);
    }

    private static Rechthoek Uitgezet(Rechthoek r, int marge) =>
        new(r.Links - marge, r.Boven - marge, r.Breedte + 2 * marge, r.Hoogte + 2 * marge);
}
