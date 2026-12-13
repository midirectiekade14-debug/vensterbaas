using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Vensterbaas.Kern;

/// <summary>Bediening op afstand (telefoon in hetzelfde netwerk). Standaard uit en alleen op 127.0.0.1.</summary>
public sealed class RemoteInstellingen
{
    public bool Aan { get; set; }
    /// <summary>Alleen na expliciete keuze luisteren op alle netwerkadressen (LAN) in plaats van 127.0.0.1.</summary>
    public bool LanToestaan { get; set; }
    /// <summary>TCP-poort, altijd boven 1024 (geen beheerdersrechten nodig).</summary>
    public int Poort { get; set; } = 47800;

    public const int MinPoort = 1025;
    public bool PoortGeldig => Poort >= MinPoort && Poort <= 65535;
}

/// <summary>Toegangstoken: 32 willekeurige bytes als base64url, bewaard in de gegevensmap. Komt nooit in het logboek.</summary>
public static class OpAfstandToken
{
    public static string Bestand => Path.Combine(Instellingen.Map, "opafstand-token.txt");

    public static string Genereer() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Bestaand token lezen, of een nieuw maken en bewaren.</summary>
    public static string LaadOfMaak(string? pad = null)
    {
        pad ??= Bestand;
        if (File.Exists(pad))
        {
            var t = File.ReadAllText(pad).Trim();
            if (t.Length >= 43) return t;
        }
        return Vernieuw(pad);
    }

    /// <summary>Nieuw token: oude koppelingen (cookies op telefoons) werken daarna niet meer.</summary>
    public static string Vernieuw(string? pad = null)
    {
        pad ??= Bestand;
        Directory.CreateDirectory(Path.GetDirectoryName(pad)!);
        var t = Genereer();
        var tmp = pad + ".tmp";
        File.WriteAllText(tmp, t);
        File.Move(tmp, pad, overwrite: true);
        return t;
    }

    /// <summary>
    /// Constant-time vergelijking: beide kanten eerst door SHA-256 (vaste lengte), dan FixedTimeEquals.
    /// Zo lekt noch de positie van het eerste verschil, noch de lengte van het echte token via de rekentijd.
    /// </summary>
    public static bool Klopt(string? gegeven, string verwacht)
    {
        if (string.IsNullOrEmpty(verwacht)) return false;
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(gegeven ?? ""));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(verwacht));
        return CryptographicOperations.FixedTimeEquals(a, b) & !string.IsNullOrEmpty(gegeven);
    }
}

/// <summary>Eenmalige koppelcodes voor de QR-code: één keer bruikbaar en kort geldig; ruilt zich in voor een cookie met het token.</summary>
public sealed class KoppelCodes
{
    private readonly TimeSpan _geldig;
    private readonly List<(string Code, DateTime Tot)> _codes = new();
    private readonly object _slot = new();

    public KoppelCodes(TimeSpan? geldig = null) => _geldig = geldig ?? TimeSpan.FromMinutes(10);

    public string Maak(DateTime nu)
    {
        var code = OpAfstandToken.Base64Url(RandomNumberGenerator.GetBytes(16));
        lock (_slot)
        {
            _codes.RemoveAll(c => c.Tot <= nu);
            _codes.Add((code, nu + _geldig));
        }
        return code;
    }

    /// <summary>True als de code bestaat en nog geldig is; daarna is hij op.</summary>
    public bool Gebruik(string? code, DateTime nu)
    {
        if (string.IsNullOrEmpty(code)) return false;
        lock (_slot)
        {
            int raak = -1;
            for (int i = 0; i < _codes.Count; i++) // alle codes langs, constant-time per code
                if (OpAfstandToken.Klopt(code, _codes[i].Code) && _codes[i].Tot > nu) raak = i;
            if (raak < 0) return false;
            _codes.RemoveAt(raak);
            return true;
        }
    }

    public void WisAlles() { lock (_slot) _codes.Clear(); }
}

/// <summary>Rate-limit op mislukte pogingen per afzender: na MaxFouten binnen Venster volgt een blokkade.</summary>
public sealed class RateBegrenzer
{
    public int MaxFouten { get; }
    public TimeSpan Venster { get; }
    public TimeSpan Blokkade { get; }
    private readonly Dictionary<string, (List<DateTime> Fouten, DateTime GeblokkeerdTot)> _stand = new();
    private readonly object _slot = new();

    public RateBegrenzer(int maxFouten = 10, TimeSpan? venster = null, TimeSpan? blokkade = null)
    {
        MaxFouten = maxFouten;
        Venster = venster ?? TimeSpan.FromMinutes(1);
        Blokkade = blokkade ?? TimeSpan.FromMinutes(5);
    }

    public bool IsGeblokkeerd(string afzender, DateTime nu)
    {
        lock (_slot) return _stand.TryGetValue(afzender, out var s) && s.GeblokkeerdTot > nu;
    }

    /// <summary>Registreert een mislukte poging; geeft true als de afzender daarmee (of al) geblokkeerd is.</summary>
    public bool Fout(string afzender, DateTime nu)
    {
        lock (_slot)
        {
            if (!_stand.TryGetValue(afzender, out var s)) s = (new List<DateTime>(), DateTime.MinValue);
            s.Fouten.RemoveAll(t => t <= nu - Venster);
            s.Fouten.Add(nu);
            if (s.Fouten.Count >= MaxFouten) { s.GeblokkeerdTot = nu + Blokkade; s.Fouten.Clear(); }
            _stand[afzender] = s;
            if (_stand.Count > 1000) // geheugen begrenzen bij veel afzenders
                foreach (var k in _stand.Where(kv => kv.Value.GeblokkeerdTot <= nu && kv.Value.Fouten.Count == 0).Select(kv => kv.Key).ToList())
                    _stand.Remove(k);
            return s.GeblokkeerdTot > nu;
        }
    }

    public void Gelukt(string afzender)
    {
        lock (_slot)
            if (_stand.TryGetValue(afzender, out var s) && s.GeblokkeerdTot == DateTime.MinValue) _stand.Remove(afzender);
    }
}

/// <summary>De witte lijst: alleen deze acties bestaan. Alles daarbuiten is 404.</summary>
public enum OpAfstandActie { Pagina, Koppel, Status, Functies, Functie, Profiel, WallpaperVolgende, MonitorDim }

public sealed record OpAfstandRoute(OpAfstandActie Actie, string Methode, string? Argument = null);

public static class OpAfstandRouter
{
    /// <summary>Ids en profielnamen: geen schuine strepen, punten-reeksen of stuurtekens.</summary>
    private static readonly Regex VeiligId = new(@"^[\p{L}\p{N} _:\-\.\(\)]{1,100}$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Zoekt de route bij methode + pad. Geeft (route, 0) bij succes, (null, 404) bij onbekend pad
    /// of onveilig argument, (null, 405) als het pad bestaat maar de methode niet klopt.
    /// </summary>
    public static (OpAfstandRoute? Route, int Fout) Zoek(string methode, string pad)
    {
        methode = methode.ToUpperInvariant();
        int vraag = pad.IndexOf('?');
        if (vraag >= 0) pad = pad[..vraag];
        if (pad.Length > 1 && pad.EndsWith('/')) pad = pad.TrimEnd('/');

        (OpAfstandActie actie, string methodeNodig, string? arg)? gevonden = pad switch
        {
            "/" or "/index.html" => (OpAfstandActie.Pagina, "GET", null),
            "/koppel" => (OpAfstandActie.Koppel, "GET", null),
            "/api/status" => (OpAfstandActie.Status, "GET", null),
            "/api/functies" => (OpAfstandActie.Functies, "GET", null),
            "/api/wallpaper/volgende" => (OpAfstandActie.WallpaperVolgende, "POST", null),
            "/api/monitor/dim" => (OpAfstandActie.MonitorDim, "POST", null),
            _ when pad.StartsWith("/api/functie/", StringComparison.Ordinal) => (OpAfstandActie.Functie, "POST", pad["/api/functie/".Length..]),
            _ when pad.StartsWith("/api/profiel/", StringComparison.Ordinal) => (OpAfstandActie.Profiel, "POST", pad["/api/profiel/".Length..]),
            _ => null,
        };
        if (gevonden is not { } g) return (null, 404);
        string? argument = null;
        if (g.arg is not null)
        {
            try { argument = Uri.UnescapeDataString(g.arg); } catch { return (null, 404); }
            if (!VeiligId.IsMatch(argument) || argument.Contains("..")) return (null, 404);
        }
        if (methode != g.methodeNodig) return (null, 405);
        return (new OpAfstandRoute(g.actie, methode, argument), 0);
    }

    /// <summary>Query-tekst ("a=1&amp;b=2") naar een woordenboek.</summary>
    public static Dictionary<string, string> Query(string pad)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int vraag = pad.IndexOf('?');
        if (vraag < 0) return d;
        foreach (var deel in pad[(vraag + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = deel.Split('=', 2);
            try { d[Uri.UnescapeDataString(kv[0])] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : ""; }
            catch { /* kapotte escape: overslaan */ }
        }
        return d;
    }

    /// <summary>Waarde van één cookie uit een Cookie-header.</summary>
    public static string? Cookie(string? header, string naam)
    {
        if (string.IsNullOrEmpty(header)) return null;
        foreach (var deel in header.Split(';'))
        {
            var kv = deel.Trim().Split('=', 2);
            if (kv.Length == 2 && kv[0] == naam) return kv[1];
        }
        return null;
    }
}

/// <summary>Eén binnenkomende aanvraag, los van de server (zodat de poortwachter testbaar is).</summary>
public sealed record OpAfstandAanvraag(string Methode, string Pad, IReadOnlyDictionary<string, string> Headers, string Afzender);

/// <summary>Besluit van de poortwachter: Status 0 = doorgaan met Route; anders direct deze HTTP-status terugsturen.</summary>
public sealed record OpAfstandBesluit(int Status, OpAfstandRoute? Route = null, string? ZetCookie = null, string? Doorsturen = null);

/// <summary>
/// Poortwachter: rate-limit, routing (witte lijst), token (header of cookie) en koppelcode, in die volgorde.
/// Voert zelf niets uit; de module doet dat alleen bij Status 0.
/// </summary>
public sealed class OpAfstandPoort
{
    public const string CookieNaam = "vb_token";
    public const string TokenHeader = "X-Vensterbaas-Token";
    /// <summary>Verplicht bij POST met cookie: een eigen header dwingt een CORS-preflight af die wij nooit goedkeuren (tegen CSRF).</summary>
    public const string AanvraagHeader = "X-Vensterbaas";

    private readonly Func<string> _token;
    private readonly RateBegrenzer _rate;
    private readonly KoppelCodes _koppel;

    public OpAfstandPoort(Func<string> token, RateBegrenzer rate, KoppelCodes koppel)
    {
        _token = token; _rate = rate; _koppel = koppel;
    }

    public OpAfstandBesluit Beoordeel(OpAfstandAanvraag a, DateTime nu, Func<string, bool> functieBestaat, Func<string, bool> profielBestaat)
    {
        if (_rate.IsGeblokkeerd(a.Afzender, nu)) return new(429);

        var (route, fout) = OpAfstandRouter.Zoek(a.Methode, a.Pad);

        // Koppelen: eenmalige code uit de QR ruilen voor een cookie met het token.
        if (route?.Actie == OpAfstandActie.Koppel)
        {
            var code = OpAfstandRouter.Query(a.Pad).GetValueOrDefault("code");
            if (!_koppel.Gebruik(code, nu)) return new(_rate.Fout(a.Afzender, nu) ? 429 : 401);
            _rate.Gelukt(a.Afzender);
            return new(303, route, ZetCookie: _token(), Doorsturen: "/");
        }

        // Token eerst, zodat onbekende paden zonder token niets over de witte lijst verraden.
        string? headerToken = Header(a, TokenHeader);
        if (headerToken is null && Header(a, "Authorization") is { } auth && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            headerToken = auth[7..].Trim();
        string? cookieToken = OpAfstandRouter.Cookie(Header(a, "Cookie"), CookieNaam);
        string? gegeven = headerToken ?? cookieToken;
        if (!OpAfstandToken.Klopt(gegeven, _token()))
            return new(_rate.Fout(a.Afzender, nu) ? 429 : 401);
        _rate.Gelukt(a.Afzender);

        if (route is null) return new(fout);
        if (route.Methode == "POST" && headerToken is null && Header(a, AanvraagHeader) is null) return new(403);
        if (route.Actie == OpAfstandActie.Functie && !functieBestaat(route.Argument!)) return new(404);
        if (route.Actie == OpAfstandActie.Profiel && !profielBestaat(route.Argument!)) return new(404);
        return new(0, route);
    }

    private static string? Header(OpAfstandAanvraag a, string naam)
    {
        foreach (var kv in a.Headers)
            if (string.Equals(kv.Key, naam, StringComparison.OrdinalIgnoreCase)) return kv.Value;
        return null;
    }
}
