namespace Vensterbaas.Kern;

/// <summary>Eén extra knop in de titelbalk: voert een functie uit Functies.cs uit op het venster eronder.</summary>
public sealed class TitelbalkKnop
{
    /// <summary>Functie-id uit Functies.cs, bijvoorbeeld "volgend-scherm".</summary>
    public string Functie { get; set; } = "";
    /// <summary>Korte tekst op de knop (1-3 tekens); leeg = pictogram of standaardtekst.</summary>
    public string Tekst { get; set; } = "";
    /// <summary>Ingebouwd pictogram: scherm, punaise, uitrekken, min, max, of leeg.</summary>
    public string Pictogram { get; set; } = "";
}

public sealed class TitelbalkInstellingen
{
    public bool Aan { get; set; }
    public List<TitelbalkKnop> Knoppen { get; set; } = Titelbalk.StandaardKnoppen();
    /// <summary>Procesnamen zonder .exe waarbij geen knoppen verschijnen.</summary>
    public List<string> NegeerProcessen { get; set; } = new();
}

public enum KnopWeergave { Pictogram, Tekst }

/// <summary>Alles wat de module over het doelvenster weet; de module vult dit in, Titelbalk beslist.</summary>
public readonly record struct TitelbalkStaat(
    Rechthoek Venster,            // GetWindowRect, fysieke pixels
    Rechthoek? Systeemknoppen,     // DWMWA_CAPTION_BUTTON_BOUNDS omgerekend naar scherm, of null
    Rechthoek Scherm,             // grenzen van de monitor waar het venster op staat
    bool HeeftTitelbalk,
    bool Zichtbaar,
    Toestand Toestand,
    bool Uitgesloten,
    double Schaal);               // DPI / 96

public static class Titelbalk
{
    /// <summary>Terugval als DWM geen knoprechthoek geeft: drie systeemknoppen van 46x30 logische pixels.</summary>
    public const int SysteemknopBreedte = 46, SysteemknopHoogte = 30, AantalSysteemknoppen = 3;
    /// <summary>Ruimte tussen onze knoppen en de systeemknoppen, logische pixels.</summary>
    public const int Marge = 4;
    /// <summary>Minstens zoveel titelbalk (logisch) moet links van onze knoppen overblijven, anders verbergen.</summary>
    public const int MinimaalVrij = 120;

    public static List<TitelbalkKnop> StandaardKnoppen() => new()
    {
        new() { Functie = "volgend-scherm", Pictogram = "scherm" },
        new() { Functie = "altijd-bovenop", Pictogram = "punaise" },
        new() { Functie = "over-alle-schermen", Pictogram = "uitrekken" },
    };

    public static readonly IReadOnlySet<string> Pictogrammen =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "scherm", "punaise", "uitrekken", "min", "max" };

    /// <summary>Wat er op een knop komt: een bekend pictogram, anders de tekst, anders de eerste twee letters van de functie.</summary>
    public static (KnopWeergave soort, string inhoud) Weergave(TitelbalkKnop k)
    {
        if (!string.IsNullOrWhiteSpace(k.Tekst)) return (KnopWeergave.Tekst, k.Tekst.Trim());
        if (Pictogrammen.Contains(k.Pictogram ?? "")) return (KnopWeergave.Pictogram, k.Pictogram!.ToLowerInvariant());
        var f = (k.Functie ?? "").Trim();
        return (KnopWeergave.Tekst, f.Length == 0 ? "?" : f[..Math.Min(2, f.Length)].ToUpperInvariant());
    }

    /// <summary>Volledig scherm: niet gemaximaliseerd en toch de hele monitor bedekt.</summary>
    public static bool IsVolledigScherm(Rechthoek venster, Rechthoek scherm, Toestand t) =>
        t == Toestand.Normaal && venster.Links <= scherm.Links && venster.Boven <= scherm.Boven
        && venster.Rechts >= scherm.Rechts && venster.Onder >= scherm.Onder;

    /// <summary>Reden om geen knoppen te tonen, of null als ze getoond mogen worden.</summary>
    public static string? RedenVerbergen(TitelbalkStaat s)
    {
        if (!s.Zichtbaar) return "onzichtbaar";
        if (s.Uitgesloten) return "uitgesloten";
        if (s.Toestand == Toestand.Minimaal) return "geminimaliseerd";
        if (!s.HeeftTitelbalk) return "geen titelbalk";
        if (IsVolledigScherm(s.Venster, s.Scherm, s.Toestand)) return "volledig scherm";
        return null;
    }

    /// <summary>
    /// Systeemknoppen in schermcoördinaten: de DWM-rechthoek als die geloofwaardig is (binnen het venster, bovenaan,
    /// rechts), anders drie knoppen van vaste breedte tegen de rechterbovenhoek.
    /// </summary>
    public static Rechthoek Systeemknoppen(Rechthoek venster, Rechthoek? dwm, double schaal, int rand = 0)
    {
        if (dwm is { } d && d.Breedte > 0 && d.Hoogte > 0
            && d.Links >= venster.Links && d.Rechts <= venster.Rechts
            && d.Boven >= venster.Boven && d.Onder <= venster.Boven + venster.Hoogte / 2)
            return d;
        int b = (int)Math.Round(SysteemknopBreedte * AantalSysteemknoppen * schaal);
        int h = (int)Math.Round(SysteemknopHoogte * schaal);
        return new Rechthoek(venster.Rechts - rand - b, venster.Boven + rand, b, h);
    }

    /// <summary>Breedte van één eigen knop: iets smaller dan een systeemknop, in verhouding tot de titelbalkhoogte.</summary>
    public static int KnopBreedte(int hoogte) => Math.Max(16, (int)Math.Round(hoogte * 1.2));

    /// <summary>Plaats van de knoppenbalk direct links van de systeemknoppen, of null als hij niet past.</summary>
    public static Rechthoek? Plaats(Rechthoek venster, Rechthoek systeemknoppen, int aantal, double schaal)
    {
        if (aantal <= 0 || systeemknoppen.Hoogte <= 0) return null;
        int h = systeemknoppen.Hoogte;
        int breedte = KnopBreedte(h) * aantal;
        int rechts = systeemknoppen.Links - (int)Math.Round(Marge * schaal);
        int links = rechts - breedte;
        if (links < venster.Links + (int)Math.Round(MinimaalVrij * schaal)) return null;
        return new Rechthoek(links, systeemknoppen.Boven, breedte, h);
    }

    /// <summary>De hele beslissing: verbergen (null) of tonen op deze rechthoek.</summary>
    public static Rechthoek? Bepaal(TitelbalkStaat s, int aantalKnoppen, int rand = 0)
    {
        if (RedenVerbergen(s) is not null) return null;
        var sys = Systeemknoppen(s.Venster, s.Systeemknoppen, s.Schaal, rand);
        return Plaats(s.Venster, sys, aantalKnoppen, s.Schaal);
    }

    /// <summary>Welke knop (0-based) ligt onder x (clientcoördinaat in de knoppenbalk), of -1.</summary>
    public static int KnopOp(int x, int balkBreedte, int aantal)
    {
        if (aantal <= 0 || balkBreedte <= 0 || x < 0 || x >= balkBreedte) return -1;
        return Math.Min(aantal - 1, x * aantal / balkBreedte);
    }

    /// <summary>Knoppen die een aan/uit-toestand tonen: altijd bovenop staat 'ingedrukt' als het venster bovenop ligt.</summary>
    public static bool IsIngedrukt(TitelbalkKnop k, bool altijdBovenop) =>
        altijdBovenop && string.Equals(k.Functie, "altijd-bovenop", StringComparison.OrdinalIgnoreCase);

    public static bool IsUitgesloten(string proces, IEnumerable<string> negeer) =>
        negeer.Any(n => string.Equals(Path.GetFileNameWithoutExtension(n.Trim()), proces, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Drossel: hoogstens één bijwerking per interval; geeft terug hoelang er nog gewacht moet worden (0 = nu doen).</summary>
public sealed class Drossel
{
    private readonly int _intervalMs;
    private long _laatste = long.MinValue / 2;

    public Drossel(int intervalMs) => _intervalMs = intervalMs;

    public int Wacht(long nuMs)
    {
        long over = _laatste + _intervalMs - nuMs;
        return over <= 0 ? 0 : (int)over;
    }

    public void Gedaan(long nuMs) => _laatste = nuMs;
}
