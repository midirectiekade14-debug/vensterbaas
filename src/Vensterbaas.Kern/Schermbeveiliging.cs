using System.Text.Json.Serialization;

namespace Vensterbaas.Kern;

/// <summary>Gespreid = één screensaver over alle schermen samen; PerScherm = elk scherm zijn eigen bron.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SchermbeveiligingModus>))]
public enum SchermbeveiligingModus { Gespreid, PerScherm }

public sealed class SchermbeveiligingScherm
{
    /// <summary>Scherm 1, 2, ... van links naar rechts.</summary>
    public int Scherm { get; set; } = 1;
    /// <summary>Zie <see cref="SchermbeveiligingBron.Lees"/>: "zwart", "diashow:&lt;map&gt;" of een .scr-bestand.</summary>
    public string Bron { get; set; } = "zwart";
}

/// <summary>
/// Eigen screensaver van Vensterbaas; Windows' eigen screensaverinstelling blijft onaangeroerd.
/// Standaard uit.
/// </summary>
public sealed class SchermbeveiligingInstellingen
{
    public bool Aan { get; set; }
    /// <summary>Minuten zonder invoer voordat de screensaver start.</summary>
    public int Minuten { get; set; } = 10;
    public SchermbeveiligingModus Modus { get; set; } = SchermbeveiligingModus.PerScherm;
    /// <summary>Bron bij Gespreid, en voor schermen zonder eigen regel bij PerScherm.</summary>
    public string Bron { get; set; } = "zwart";
    public List<SchermbeveiligingScherm> Schermen { get; set; } = new();
    /// <summary>Niet starten zolang een van deze processen draait (bijv. "vlc.exe").</summary>
    public List<string> Uitsluiten { get; set; } = new();
    /// <summary>Muisbeweging (fysieke pixels, per as) die de screensaver stopt; kleiner = negeren.</summary>
    public int StopDrempel { get; set; } = 10;
    /// <summary>Wisseltijd van de ingebouwde diashow.</summary>
    public int DiashowSeconden { get; set; } = 10;
}

public enum BronSoort { Zwart, Diashow, Scr }

/// <summary>Wat er op een scherm draait: zwart, een diashow uit een map, of een Windows-screensaver (.scr) in preview-modus.</summary>
public readonly record struct SchermbeveiligingBron(BronSoort Soort, string Pad)
{
    public const string DiashowVoorvoegsel = "diashow:";

    /// <summary>"zwart" (of leeg), "diashow:&lt;map&gt;", of een pad/bestandsnaam die op .scr eindigt. Onbekend = zwart.</summary>
    public static SchermbeveiligingBron Lees(string? tekst)
    {
        var t = (tekst ?? "").Trim();
        if (t.StartsWith(DiashowVoorvoegsel, StringComparison.OrdinalIgnoreCase))
            return new(BronSoort.Diashow, t[DiashowVoorvoegsel.Length..].Trim());
        if (t.EndsWith(".scr", StringComparison.OrdinalIgnoreCase))
            return new(BronSoort.Scr, t);
        return new(BronSoort.Zwart, "");
    }

    public string AlsTekst() => Soort switch
    {
        BronSoort.Diashow => DiashowVoorvoegsel + Pad,
        BronSoort.Scr => Pad,
        _ => "zwart",
    };

    /// <summary>Volledig pad van een .scr: een kale bestandsnaam staat in de systeemmap.</summary>
    public static string ScrPad(string pad, string systeemMap)
    {
        var p = Environment.ExpandEnvironmentVariables(pad);
        return Path.IsPathRooted(p) ? p : Path.Combine(systeemMap, p);
    }

    /// <summary>Opdrachtregel voor preview-modus in een eigen venster: "/p &lt;hwnd&gt;" (decimaal).</summary>
    public static string PreviewArgumenten(IntPtr hwnd) => "/p " + hwnd.ToInt64();
}

/// <summary>Eén screensavervenster: scherm 0 = gespreid over alle schermen.</summary>
public sealed record SchermbeveiligingVlak(int Scherm, Rechthoek Grenzen, SchermbeveiligingBron Bron);

public static class Schermbeveiliging
{
    /// <summary>Welke vensters met welke bron: één over de omhullende van alle schermen, of één per scherm.</summary>
    public static List<SchermbeveiligingVlak> Plan(SchermbeveiligingInstellingen inst, IReadOnlyList<Rechthoek> schermen)
    {
        if (schermen.Count == 0) return new();
        if (inst.Modus == SchermbeveiligingModus.Gespreid)
            return new() { new(0, Geometrie.Omhullende(schermen), SchermbeveiligingBron.Lees(inst.Bron)) };
        return schermen.Select((g, i) =>
        {
            var eigen = inst.Schermen.LastOrDefault(s => s.Scherm == i + 1);
            return new SchermbeveiligingVlak(i + 1, g, SchermbeveiligingBron.Lees(eigen?.Bron ?? inst.Bron));
        }).ToList();
    }

    // Waarden van SHQueryUserNotificationState.
    public const int QUNS_NOT_PRESENT = 1, QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4,
        QUNS_ACCEPTS_NOTIFICATIONS = 5, QUNS_QUIET_TIME = 6, QUNS_APP = 7;

    /// <summary>
    /// Mag de screensaver na idle starten? Niet bij een volledig-scherm-app, presentatiemodus, vergrendeld scherm
    /// of als een proces uit de uitsluitlijst draait (met of zonder ".exe", hoofdletters tellen niet).
    /// </summary>
    public static bool MagStarten(int meldingsStand, IEnumerable<string> lopendeProcessen, IEnumerable<string> uitsluiten)
    {
        if (meldingsStand is QUNS_NOT_PRESENT or QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE or QUNS_APP)
            return false;
        var lijst = uitsluiten.Select(Kaal).Where(n => n.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return lijst.Count == 0 || !lopendeProcessen.Any(p => lijst.Contains(Kaal(p)));
    }

    private static string Kaal(string naam)
    {
        var n = Path.GetFileName(naam.Trim());
        return n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n;
    }

    /// <summary>De .scr-bestanden in een map (voor het menu), op naam.</summary>
    public static IReadOnlyList<string> ScrBestanden(string map) =>
        Directory.Exists(map)
            ? Directory.EnumerateFiles(map, "*.scr").Select(Path.GetFileName).OfType<string>()
                .Where(n => !n.Equals("scrnsave.scr", StringComparison.OrdinalIgnoreCase)) // leeg zwart scherm, geen preview
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList()
            : Array.Empty<string>();
}

/// <summary>
/// Idle-overgang voor de screensaver, gevoed met periodiek gemeten idle-tijd (GetLastInputInfo).
/// Start één keer per idle-periode; mocht starten toen niet (volledig scherm), dan volgende meting opnieuw.
/// </summary>
public sealed class SchermbeveiligingIdle
{
    private TimeSpan _vorige;
    private bool _gedaan;

    /// <summary>True = nu starten. <paramref name="loopt"/>: de screensaver draait al.</summary>
    public bool Stap(TimeSpan idle, int minuten, bool loopt)
    {
        if (idle < _vorige) _gedaan = false; // er is invoer geweest: nieuwe idle-periode
        _vorige = idle;
        if (loopt || _gedaan || minuten <= 0) return false;
        return idle >= TimeSpan.FromMinutes(minuten);
    }

    /// <summary>Gestart (of handmatig gestopt zonder invoer): pas na nieuwe invoer weer starten.</summary>
    public void Gestart() => _gedaan = true;
}

/// <summary>
/// Beslist of invoer de screensaver stopt. Toets of klik altijd; muisbeweging pas boven de drempel.
/// Gedurende een korte aanlooptijd na de start telt niets (de cursor kan dan nog natrillen).
/// </summary>
public sealed class StopDetector
{
    private readonly int _drempel;
    private readonly TimeSpan _aanloop;
    private TimeSpan _begin;
    private Punt? _start;

    public StopDetector(int drempel, TimeSpan aanloop)
    {
        _drempel = Math.Max(0, drempel);
        _aanloop = aanloop;
    }

    public void Begin(TimeSpan nu, Punt? cursor = null)
    {
        _begin = nu;
        _start = cursor;
    }

    private bool InAanloop(TimeSpan nu) => nu - _begin < _aanloop;

    /// <summary>Muis bewogen naar <paramref name="p"/>; true = stoppen.</summary>
    public bool Muis(Punt p, TimeSpan nu)
    {
        if (InAanloop(nu) || _start is null) { _start = p; return false; }
        var s = _start.Value;
        return Math.Abs(p.X - s.X) > _drempel || Math.Abs(p.Y - s.Y) > _drempel;
    }

    /// <summary>Toets of muisknop; true = stoppen.</summary>
    public bool Knop(TimeSpan nu) => !InAanloop(nu);
}
