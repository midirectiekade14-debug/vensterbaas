using System.Globalization;
using System.Text.Json;
using System.Windows.Forms;

namespace Vensterbaas.Kern;

/// <summary>
/// Vertaallaag voor alles wat de gebruiker ziet. Teksten staan per sleutel in ingebakken JSON
/// (Talen/nl.json = standaard, Talen/en.json); die zitten in Vensterbaas.Kern.dll, dus ook in de single-file exe.
/// Logregels en functie-id's blijven Nederlands en lopen hier niet doorheen.
/// </summary>
public static class Tekst
{
    public const string Standaard = "nl";
    public static readonly IReadOnlyList<string> Talen = new[] { "nl", "en" };

    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Bronnen = new();
    private static readonly object Slot = new();

    /// <summary>De taal die nu geldt ("nl" of "en").</summary>
    public static string Taal { get; private set; } = Standaard;

    /// <summary>Instelling ("auto", "nl", "en") naar een taal; "auto" volgt de Windows-UI-taal, alles onbekends wordt Nederlands.</summary>
    public static string Kies(string? instelling, CultureInfo? ui = null)
    {
        var t = (instelling ?? "auto").Trim().ToLowerInvariant();
        if (t is "" or "auto") t = (ui ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName.ToLowerInvariant();
        return Talen.Contains(t) ? t : Standaard;
    }

    /// <summary>Zet de taal volgens de instelling; true als die daardoor veranderde.</summary>
    public static bool Zet(string? instelling)
    {
        var nieuw = Kies(instelling);
        if (nieuw == Taal) return false;
        Taal = nieuw;
        return true;
    }

    /// <summary>Tekst bij een sleutel in de huidige taal; ontbreekt die, dan Nederlands, en anders de sleutel zelf.</summary>
    public static string T(string sleutel) => Zoek(Taal, sleutel) ?? Zoek(Standaard, sleutel) ?? sleutel;

    /// <summary>Tekst met invulplekken {0}, {1}, ...</summary>
    public static string T(string sleutel, params object?[] waarden) => string.Format(CultureInfo.CurrentCulture, T(sleutel), waarden);

    /// <summary>Tekst bij een sleutel, of de terugval als de huidige taal hem niet kent (bijv. namen van eigen scripts).</summary>
    public static string TOf(string sleutel, string terugval) => Zoek(Taal, sleutel) ?? terugval;

    /// <summary>Tekst in een bepaalde taal, los van de huidige (bijv. "nl" voor het logboek, of de taal van de telefoon).</summary>
    public static string TIn(string taal, string sleutel) => Zoek(taal, sleutel) ?? Zoek(Standaard, sleutel) ?? sleutel;

    public static string TIn(string taal, string sleutel, params object?[] waarden) =>
        string.Format(CultureInfo.CurrentCulture, TIn(taal, sleutel), waarden);

    /// <summary>Zichtbare naam van een functie: vertaald op id ("naar-scherm-N" met nummer), anders de eigen naam (scripts).</summary>
    public static string FunctieNaam(string id, string naam, string? taal = null)
    {
        taal ??= Taal;
        return id.StartsWith("naar-scherm-", StringComparison.Ordinal) && int.TryParse(id["naar-scherm-".Length..], out int n)
            ? TIn(taal, "functie.naar-scherm", n)
            : Zoek(taal, "functie." + id) ?? naam;
    }

    /// <summary>Zichtbare naam van een functiegroep (de groep zelf is een vaste Nederlandse sleutel).</summary>
    public static string GroepNaam(string groep, string? taal = null) => Zoek(taal ?? Taal, "groep." + groep) ?? groep;

    /// <summary>Menu-item met de vertaalde tekst; Name = de sleutel, zodat Beleid taalonafhankelijk kan grijs maken.</summary>
    public static ToolStripMenuItem Item(string sleutel, EventHandler? klik = null) => new(T(sleutel), null, klik) { Name = sleutel };

    public static ToolStripMenuItem Item(string sleutel, EventHandler? klik, params object?[] waarden) =>
        new(T(sleutel, waarden), null, klik) { Name = sleutel };

    /// <summary>Alle teksten van één taal (leeg als die taal niet bestaat).</summary>
    public static IReadOnlyDictionary<string, string> Bron(string taal)
    {
        lock (Slot)
        {
            if (Bronnen.TryGetValue(taal, out var b)) return b;
            var asm = typeof(Tekst).Assembly;
            using var s = asm.GetManifestResourceStream($"Vensterbaas.Kern.Talen.{taal}.json");
            b = s is null ? new Dictionary<string, string>() : JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? new();
            Bronnen[taal] = b;
            return b;
        }
    }

    /// <summary>
    /// Taal voor de telefoonpagina: ?taal=nl|en wint, dan de eerste bekende taal uit Accept-Language, anders de app-taal.
    /// </summary>
    public static string PaginaTaal(string? query, string? acceptLanguage)
    {
        var q = query?.Trim().ToLowerInvariant();
        if (q is not null && Talen.Contains(q)) return q;
        foreach (var deel in (acceptLanguage ?? "").Split(','))
        {
            var tag = deel.Split(';')[0].Trim().ToLowerInvariant();
            var hoofd = tag.Split('-')[0];
            if (Talen.Contains(hoofd)) return hoofd;
        }
        return Taal;
    }

    /// <summary>Vult elke {{sleutel}} in het sjabloon in met de tekst in de gegeven taal (terugval Nederlands).</summary>
    public static string VulIn(string sjabloon, string taal) =>
        System.Text.RegularExpressions.Regex.Replace(sjabloon, @"\{\{([a-zA-Z0-9_.\-]+)\}\}",
            m => Zoek(taal, m.Groups[1].Value) ?? Zoek(Standaard, m.Groups[1].Value) ?? m.Value);

    private static string? Zoek(string taal, string sleutel) => Bron(taal).TryGetValue(sleutel, out var t) ? t : null;
}

/// <summary>
/// Fout met een vertaalbare melding: Message is Nederlands (logboek), Weergave volgt de gekozen taal (ballon of dialoog).
/// Is een InvalidOperationException, zodat bestaande catch-blokken en tests hetzelfde blijven werken.
/// </summary>
public sealed class MeldingFout : InvalidOperationException
{
    public string Sleutel { get; }
    public object?[] Waarden { get; }

    public MeldingFout(string sleutel, params object?[] waarden) : base(Tekst.TIn(Tekst.Standaard, sleutel, waarden))
    {
        Sleutel = sleutel;
        Waarden = waarden;
    }

    public string Weergave => Tekst.T(Sleutel, Waarden);

    /// <summary>De melding van een willekeurige fout zoals de gebruiker hem moet zien.</summary>
    public static string Van(Exception ex) => ex is MeldingFout m ? m.Weergave : ex.Message;
}
