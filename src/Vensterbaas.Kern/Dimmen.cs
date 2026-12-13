using System.Globalization;
using System.Text.Json.Serialization;

namespace Vensterbaas.Kern;

/// <summary>Monitor Fading: wat er gedimd wordt.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DimStand>))]
public enum DimStand
{
    /// <summary>Niets dimmen.</summary>
    Uit,
    /// <summary>Elk scherm zonder het actieve venster dimmen.</summary>
    InactieveSchermen,
    /// <summary>Alles dimmen behalve het actieve venster.</summary>
    AllesBehalveActief,
}

/// <summary>Eén overlay over één scherm. Gat = uitgespaarde plek, in coördinaten van de overlay zelf (0,0 = linksboven van het scherm).</summary>
public sealed record DimVlak(int Scherm, Rechthoek Grenzen, Rechthoek? Gat);

/// <summary>Pure rekenwerk voor Monitor Fading. Geen Win32: volledig testbaar.</summary>
public static class Dimmen
{
    public const int MaxProcent = 90;

    /// <summary>Dimniveau in procent (begrensd op 0-90) naar alpha 0-255 voor SetLayeredWindowAttributes.</summary>
    public static byte Alpha(int procent)
    {
        int p = Math.Clamp(procent, 0, MaxProcent);
        return (byte)Math.Round(p * 255 / 100.0, MidpointRounding.AwayFromZero);
    }

    /// <summary>"#RRGGBB" of "RRGGBB" naar (r, g, b); alles wat onleesbaar is wordt zwart.</summary>
    public static (byte R, byte G, byte B) Kleur(string? tekst)
    {
        var t = (tekst ?? "").Trim().TrimStart('#');
        if (t.Length == 6 && int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            return ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return (0, 0, 0);
    }

    /// <summary>Doorsnede van twee rechthoeken, of null als ze elkaar niet raken.</summary>
    public static Rechthoek? Doorsnede(Rechthoek a, Rechthoek b)
    {
        int l = Math.Max(a.Links, b.Links), o = Math.Max(a.Boven, b.Boven);
        int r = Math.Min(a.Rechts, b.Rechts), d = Math.Min(a.Onder, b.Onder);
        return r > l && d > o ? Rechthoek.VanRanden(l, o, r, d) : null;
    }

    /// <summary>
    /// Welke overlays er moeten staan. <paramref name="schermen"/> = grenzen per scherm (index = schermnummer - 1),
    /// <paramref name="actiefScherm"/> = nummer van het scherm met het actieve venster, <paramref name="actief"/> = zichtbare rand van dat venster.
    /// Zonder actief venster wordt niets gedimd (dan valt er niets te focussen).
    /// </summary>
    public static IReadOnlyList<DimVlak> Plan(DimStand stand, IReadOnlyList<Rechthoek> schermen, int? actiefScherm, Rechthoek? actief)
    {
        var plan = new List<DimVlak>();
        if (stand == DimStand.Uit || actief is null) return plan;
        for (int i = 0; i < schermen.Count; i++)
        {
            int nummer = i + 1;
            var s = schermen[i];
            if (stand == DimStand.InactieveSchermen)
            {
                if (nummer != actiefScherm) plan.Add(new DimVlak(nummer, s, null));
                continue;
            }
            // AllesBehalveActief: elk scherm een overlay; waar het venster overlapt komt een gat.
            var gat = Doorsnede(s, actief.Value);
            plan.Add(new DimVlak(nummer, s, gat?.Verschuif(-s.Links, -s.Boven)));
        }
        return plan;
    }

    /// <summary>
    /// Vorm van een overlay met een gat, als rechthoeken zonder overlap (boven, links, rechts, onder van het gat).
    /// Vlak en gat in dezelfde coördinaten; samen dekken ze precies vlak min gat.
    /// </summary>
    public static IReadOnlyList<Rechthoek> VormMetGat(Rechthoek vlak, Rechthoek? gat)
    {
        var g = gat is null ? null : Doorsnede(vlak, gat.Value);
        if (g is null) return new[] { vlak };
        var stukken = new List<Rechthoek>(4);
        var x = g.Value;
        void Voeg(int l, int o, int r, int d) { if (r > l && d > o) stukken.Add(Rechthoek.VanRanden(l, o, r, d)); }
        Voeg(vlak.Links, vlak.Boven, vlak.Rechts, x.Boven);   // boven
        Voeg(vlak.Links, x.Boven, x.Links, x.Onder);          // links
        Voeg(x.Rechts, x.Boven, vlak.Rechts, x.Onder);        // rechts
        Voeg(vlak.Links, x.Onder, vlak.Rechts, vlak.Onder);   // onder
        return stukken;
    }
}
