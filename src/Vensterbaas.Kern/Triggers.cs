using System.Diagnostics;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Vensterbaas.Kern;

/// <summary>Waar een trigger op wacht.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TriggerGebeurtenis
{
    /// <summary>Een nieuw appvenster verschijnt (eenmalig per venster).</summary>
    VensterGemaakt,
    /// <summary>Een appvenster komt op de voorgrond.</summary>
    VensterFocus,
    /// <summary>Het bureaublad is ontgrendeld.</summary>
    Ontgrendeld,
    /// <summary>Geen invoer gedurende <see cref="Trigger.Minuten"/> minuten.</summary>
    Idle,
    /// <summary>Weer invoer na minstens <see cref="Trigger.Minuten"/> minuten idle.</summary>
    WeerActief,
    /// <summary>Vensterbaas is net gestart.</summary>
    Gestart,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TekstVergelijking { Bevat, IsGelijk, Regex }

/// <summary>Voorwaarde op een tekst (proces, titel, klasse). Hoofdletters tellen niet mee.</summary>
public sealed class TekstVoorwaarde
{
    public string Tekst { get; set; } = "";
    public TekstVergelijking Hoe { get; set; } = TekstVergelijking.Bevat;

    public bool Past(string? waarde)
    {
        waarde ??= "";
        return Hoe switch
        {
            TekstVergelijking.IsGelijk => string.Equals(waarde, Tekst, StringComparison.OrdinalIgnoreCase),
            TekstVergelijking.Regex => PastRegex(waarde),
            _ => waarde.Contains(Tekst, StringComparison.OrdinalIgnoreCase),
        };
    }

    private bool PastRegex(string waarde)
    {
        try { return Regex.IsMatch(waarde, Tekst, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)); }
        catch (ArgumentException) { return false; } // ongeldige regex matcht nooit
        catch (RegexMatchTimeoutException) { return false; }
    }
}

/// <summary>Wat er van een venster bekend is op het moment van de gebeurtenis.</summary>
public sealed record VensterGegevens(string Proces, string Titel, string Klasse, int Scherm)
{
    public static VensterGegevens Van(Venster v) =>
        new(v.Proces, v.Titel, v.Klasse, Kern.Scherm.VanVenster(v.Handle).Nummer);
}

/// <summary>
/// Eén stap die een trigger uitvoert. <see cref="Soort"/> kiest de uitvoerder uit <see cref="TriggerActies"/>;
/// nieuwe soorten (zoals "script") registreren zich daar zonder dat dit model verandert.
/// </summary>
public sealed class TriggerActie
{
    /// <summary>"functie", "programma" of een later geregistreerde soort zoals "script".</summary>
    public string Soort { get; set; } = "functie";
    /// <summary>Id uit <see cref="Functies"/> (soort "functie").</summary>
    public string? Functie { get; set; }
    /// <summary>Pad of opdracht om te starten (soort "programma").</summary>
    public string? Programma { get; set; }
    public string? Argumenten { get; set; }
    /// <summary>C#-code of pad naar een .csx-bestand, voor de script-actie uit de Scripted Functions-module.</summary>
    public string? Script { get; set; }

    public override string ToString() => Soort switch
    {
        "functie" => $"functie {Functie}",
        "programma" => $"programma {Programma} {Argumenten}".TrimEnd(),
        _ => Soort,
    };
}

/// <summary>Gebeurtenis + voorwaarden op het venster + acties.</summary>
public sealed class Trigger
{
    public string Naam { get; set; } = "";
    public bool Aan { get; set; } = true;
    public TriggerGebeurtenis Gebeurtenis { get; set; } = TriggerGebeurtenis.VensterGemaakt;
    /// <summary>Alleen voor Idle en WeerActief.</summary>
    public int Minuten { get; set; } = 5;
    public TekstVoorwaarde? Proces { get; set; }
    public TekstVoorwaarde? Titel { get; set; }
    public TekstVoorwaarde? Klasse { get; set; }
    /// <summary>Scherm 1, 2, ... van links naar rechts; leeg = elk scherm.</summary>
    public int? Scherm { get; set; }
    public List<TriggerActie> Acties { get; set; } = new();

    [JsonIgnore]
    public bool HeeftVensterVoorwaarden => Proces is not null || Titel is not null || Klasse is not null || Scherm is not null;

    /// <summary>Past het venster bij alle ingevulde voorwaarden? Zonder venster past alleen een trigger zonder voorwaarden.</summary>
    public bool Past(VensterGegevens? v)
    {
        if (v is null) return !HeeftVensterVoorwaarden;
        if (Proces is not null && !PastProces(Proces, v.Proces)) return false;
        if (Titel is not null && !Titel.Past(v.Titel)) return false;
        if (Klasse is not null && !Klasse.Past(v.Klasse)) return false;
        if (Scherm is int s && s != v.Scherm) return false;
        return true;
    }

    /// <summary>"notepad.exe" en "notepad" betekenen hetzelfde proces.</summary>
    private static bool PastProces(TekstVoorwaarde vw, string proces)
    {
        if (vw.Hoe == TekstVergelijking.Regex) return vw.Past(proces) || vw.Past(proces + ".exe");
        var zonder = vw.Tekst.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? vw.Tekst[..^4] : vw.Tekst;
        return new TekstVoorwaarde { Tekst = zonder, Hoe = vw.Hoe }.Past(proces);
    }

    public override string ToString() => string.IsNullOrWhiteSpace(Naam) ? Gebeurtenis.ToString() : Naam;
}

public static class TriggerKeuze
{
    /// <summary>De triggers die op deze gebeurtenis (en bij Idle/WeerActief: dit aantal minuten) en dit venster afgaan.</summary>
    public static IEnumerable<Trigger> Passend(IEnumerable<Trigger> triggers, TriggerGebeurtenis g, VensterGegevens? venster, int? minuten = null) =>
        triggers.Where(t => t.Aan && t.Gebeurtenis == g
            && (minuten is null || t.Minuten == minuten)
            && t.Past(venster));

    /// <summary>De verschillende idle-drempels (minuten) die de triggers gebruiken.</summary>
    public static IReadOnlyList<int> IdleDrempels(IEnumerable<Trigger> triggers) =>
        triggers.Where(t => t.Aan && t.Gebeurtenis is TriggerGebeurtenis.Idle or TriggerGebeurtenis.WeerActief)
            .Select(t => Math.Max(1, t.Minuten)).Distinct().OrderBy(m => m).ToList();
}

/// <summary>Context die een actie meekrijgt.</summary>
public sealed record TriggerContext(Trigger Trigger, TriggerGebeurtenis Gebeurtenis, Venster? Venster);

/// <summary>Register van actiesoorten. Ingebouwd: "functie" en "programma"; andere modules voegen soorten toe met <see cref="Registreer"/>.</summary>
public static class TriggerActies
{
    private static readonly Dictionary<string, Action<TriggerActie, TriggerContext>> Soorten = new(StringComparer.OrdinalIgnoreCase)
    {
        ["functie"] = VoerFunctieUit,
        ["programma"] = StartProgramma,
    };

    public static void Registreer(string soort, Action<TriggerActie, TriggerContext> uitvoerder)
    {
        lock (Soorten) Soorten[soort] = uitvoerder;
    }

    public static bool Bekend(string soort)
    {
        lock (Soorten) return Soorten.ContainsKey(soort);
    }

    /// <summary>Voert de actie uit; gooit bij een onbekende soort of een fout in de actie.</summary>
    public static void VoerUit(TriggerActie actie, TriggerContext ctx)
    {
        Action<TriggerActie, TriggerContext>? u;
        lock (Soorten) Soorten.TryGetValue(actie.Soort ?? "", out u);
        if (u is null) throw new InvalidOperationException($"onbekende actiesoort '{actie.Soort}'");
        u(actie, ctx);
    }

    private static void VoerFunctieUit(TriggerActie a, TriggerContext ctx)
    {
        var f = Functies.Zoek(a.Functie ?? "") ?? throw new InvalidOperationException($"onbekende functie '{a.Functie}'");
        if (ctx.Venster is null || !ctx.Venster.Bestaat) throw new InvalidOperationException($"geen venster voor functie '{a.Functie}'");
        f.Uitvoeren(ctx.Venster);
    }

    private static void StartProgramma(TriggerActie a, TriggerContext ctx)
    {
        if (string.IsNullOrWhiteSpace(a.Programma)) throw new InvalidOperationException("geen programma opgegeven");
        var pad = Environment.ExpandEnvironmentVariables(a.Programma.Trim().Trim('"'));
        var args = Environment.ExpandEnvironmentVariables(a.Argumenten ?? "");
        // Een echt .exe-bestand rechtstreeks starten; al het andere (document, map, url, app-naam) via de shell.
        bool exe = pad.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(pad);
        var psi = new ProcessStartInfo(pad, args) { UseShellExecute = !exe };
        if (exe) psi.WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(pad))!;
        Process.Start(psi)?.Dispose();
    }
}

/// <summary>
/// Houdt bij welke topvensters nieuw zijn, zodat "venster gemaakt" precies één keer per venster afgaat.
/// Een venster telt pas als het klaar is (zichtbaar appvenster met titel); vensters van vóór de start tellen nooit.
/// </summary>
public sealed class NieuweVensters
{
    private readonly HashSet<IntPtr> _wachtend = new();

    /// <summary>EVENT_OBJECT_CREATE op een topvenster.</summary>
    public void Gemaakt(IntPtr h) => _wachtend.Add(h);

    /// <summary>EVENT_OBJECT_DESTROY: handle kan later hergebruikt worden.</summary>
    public void Weg(IntPtr h) => _wachtend.Remove(h);

    /// <summary>Bij SHOW/naamwijziging/uncloak: true als dit venster nieuw is én nu klaar; daarna nooit meer voor dit venster.</summary>
    public bool IsNuKlaar(IntPtr h, Func<bool> klaar)
    {
        if (!_wachtend.Contains(h) || !klaar()) return false;
        _wachtend.Remove(h);
        return true;
    }

    public int AantalWachtend => _wachtend.Count;
}

/// <summary>Overgang bij idle: drempel bereikt of weer actief na die drempel.</summary>
public readonly record struct IdleOvergang(TriggerGebeurtenis Gebeurtenis, int Minuten);

/// <summary>Zet periodiek gemeten idle-tijd (GetLastInputInfo) om in overgangen per drempel.</summary>
public sealed class IdleVolger
{
    private readonly SortedSet<int> _bereikt = new();
    private TimeSpan _vorige = TimeSpan.Zero;

    /// <param name="idle">Tijd sinds de laatste invoer.</param>
    /// <param name="drempels">Drempels in minuten.</param>
    public List<IdleOvergang> Stap(TimeSpan idle, IEnumerable<int> drempels)
    {
        var uit = new List<IdleOvergang>();
        // Kortere idle dan bij de vorige meting = er is invoer geweest.
        if (idle < _vorige && _bereikt.Count > 0)
        {
            foreach (var m in _bereikt) uit.Add(new(TriggerGebeurtenis.WeerActief, m));
            _bereikt.Clear();
        }
        _vorige = idle;
        foreach (var m in drempels.Distinct().OrderBy(m => m))
            if (idle >= TimeSpan.FromMinutes(m) && _bereikt.Add(m))
                uit.Add(new(TriggerGebeurtenis.Idle, m));
        return uit;
    }
}
