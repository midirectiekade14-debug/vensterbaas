using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vensterbaas.Kern;

public enum OnlineSoort { Bing, Wikimedia, Unsplash, Pexels }

/// <summary>Een online bron zoals die in instellingen.json staat: "bing", "wikimedia", "unsplash:zoekterm" of "pexels:zoekterm".</summary>
public sealed record OnlineBron(OnlineSoort Soort, string Zoekterm = "")
{
    public bool VraagtSleutel => Soort is OnlineSoort.Unsplash or OnlineSoort.Pexels;

    public override string ToString() =>
        Soort.ToString().ToLowerInvariant() + (VraagtSleutel ? ":" + Zoekterm : "");

    /// <summary>Naam van de cachemap onder online\; verschillende zoektermen krijgen elk een eigen map.</summary>
    public string MapNaam
    {
        get
        {
            var soort = Soort.ToString().ToLowerInvariant();
            if (!VraagtSleutel) return soort;
            var term = Zoekterm.ToLowerInvariant();
            var schoon = OnlineWallpaper.VeiligeNaam(term, 40);
            if (schoon == term) return soort + "-" + schoon;
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(term)))[..8].ToLowerInvariant();
            return $"{soort}-{schoon}-{hash}";
        }
    }
}

/// <summary>Eén beeld zoals een bron het aanbiedt.</summary>
public sealed record OnlineBeeld(string Id, string Url, string Titel, string Maker, string Link,
    string Licentie = "", string MeldUrl = "");

/// <summary>Bronvermelding die als .json naast elk gedownload bestand staat.</summary>
public sealed record Bronvermelding(string Bron, string Id, string Titel, string Maker, string Link, string Licentie, DateTime Opgehaald)
{
    public string Tekst =>
        string.Join(Environment.NewLine, new[]
        {
            Titel,
            Maker.Length > 0 ? Kern.Tekst.T("bron.maker", Maker) : "",
            Licentie.Length > 0 ? Kern.Tekst.T("bron.licentie", Licentie) : "",
            Kern.Tekst.T("bron.bron", Bron),
            Link,
        }.Where(r => r.Length > 0));
}

/// <summary>Pure logica voor online achtergrondbronnen: bronstring, URL's, JSON per bron, sleutels en cache.</summary>
public static class OnlineWallpaper
{
    public const string UnsplashVariabele = "VENSTERBAAS_UNSPLASH_KEY";
    public const string PexelsVariabele = "VENSTERBAAS_PEXELS_KEY";
    public const string SleutelBestand = "sleutels.json";
    private const string Utm = "utm_source=vensterbaas&utm_medium=referral";

    public static OnlineBron? Lees(string? bron)
    {
        var tekst = (bron ?? "").Trim();
        int i = tekst.IndexOf(':');
        var soort = (i < 0 ? tekst : tekst[..i]).ToLowerInvariant();
        var term = i < 0 ? "" : tekst[(i + 1)..].Trim();
        return soort switch
        {
            "bing" when i < 0 => new OnlineBron(OnlineSoort.Bing),
            "wikimedia" when i < 0 => new OnlineBron(OnlineSoort.Wikimedia),
            "unsplash" when term.Length > 0 => new OnlineBron(OnlineSoort.Unsplash, term),
            "pexels" when term.Length > 0 => new OnlineBron(OnlineSoort.Pexels, term),
            _ => null,
        };
    }

    public static string CacheMap(OnlineBron bron, string gegevensMap) => Path.Combine(gegevensMap, "online", bron.MapNaam);

    /// <summary>De map of het bestand waaruit de diashow leest: de cache voor een online bron, anders het pad zelf.</summary>
    public static string LokaleBron(string bron, string gegevensMap) =>
        Lees(bron) is { } online ? CacheMap(online, gegevensMap) : Environment.ExpandEnvironmentVariables(bron);

    public static string VeiligeNaam(string tekst, int max = 100)
    {
        var schoon = Regex.Replace(tekst, "[^A-Za-z0-9_-]+", "_").Trim('_');
        return schoon.Length > max ? schoon[..max] : schoon.Length == 0 ? "beeld" : schoon;
    }

    // ---- sleutels ----

    /// <summary>Eerst de omgevingsvariabele, dan sleutels.json ({"unsplash":"…","pexels":"…"}). Null = geen sleutel.</summary>
    public static string? Sleutel(OnlineSoort soort, Func<string, string?> omgeving, string? sleutelsJson)
    {
        var (variabele, naam) = soort switch
        {
            OnlineSoort.Unsplash => (UnsplashVariabele, "unsplash"),
            OnlineSoort.Pexels => (PexelsVariabele, "pexels"),
            _ => ("", ""),
        };
        if (naam.Length == 0) return null;
        if (omgeving(variabele)?.Trim() is { Length: > 0 } uitOmgeving) return uitOmgeving;
        if (string.IsNullOrWhiteSpace(sleutelsJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(sleutelsJson);
            foreach (var p in doc.RootElement.EnumerateObject())
                if ((p.Name.Equals(naam, StringComparison.OrdinalIgnoreCase) || p.Name == variabele)
                    && p.Value.ValueKind == JsonValueKind.String && p.Value.GetString()!.Trim() is { Length: > 0 } s)
                    return s;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
        return null;
    }

    public static string? Sleutel(OnlineSoort soort, string gegevensMap, Func<string, string?>? omgeving = null)
    {
        var pad = Path.Combine(gegevensMap, SleutelBestand);
        string? json = null;
        try { if (File.Exists(pad)) json = File.ReadAllText(pad); }
        catch (IOException) { }
        return Sleutel(soort, omgeving ?? Environment.GetEnvironmentVariable, json);
    }

    // ---- URL's ----

    public const string BingUrl = "https://www.bing.com/HPImageArchive.aspx?format=js&idx=0&n=8&mkt=nl-NL";

    public static string WikimediaUrl(DateOnly dag) =>
        FormattableString.Invariant($"https://en.wikipedia.org/api/rest_v1/feed/featured/{dag.Year:0000}/{dag.Month:00}/{dag.Day:00}");

    public static string UnsplashUrl(string term, int aantal, bool staand) =>
        $"https://api.unsplash.com/search/photos?query={Uri.EscapeDataString(term)}&per_page={Math.Clamp(aantal, 1, 30)}&orientation={(staand ? "portrait" : "landscape")}";

    public static string PexelsUrl(string term, int aantal, bool staand) =>
        $"https://api.pexels.com/v1/search?query={Uri.EscapeDataString(term)}&per_page={Math.Clamp(aantal, 1, 80)}&orientation={(staand ? "portrait" : "landscape")}";

    /// <summary>Alleen https naar de openbare API's en hun beeldservers.</summary>
    public static bool Toegestaan(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host is
            "www.bing.com" or "en.wikipedia.org" or "upload.wikimedia.org" or "thumb.wikimedia.org"
            or "api.unsplash.com" or "images.unsplash.com" or "api.pexels.com" or "images.pexels.com";

    /// <summary>Breedte waarbij het beeld het scherm nog helemaal vult, nooit groter dan het origineel.</summary>
    public static int BenodigdeBreedte(int breedte, int hoogte, int schermBreedte, int schermHoogte)
    {
        if (breedte <= 0 || hoogte <= 0) return schermBreedte;
        int nodig = Math.Max(schermBreedte, (int)Math.Ceiling(schermHoogte * (double)breedte / hoogte));
        return Math.Min(breedte, nodig);
    }

    // ---- JSON per bron ----

    public static List<OnlineBeeld> LeesBing(string json, int schermBreedte, int schermHoogte)
    {
        var maat = schermBreedte <= 1920 && schermHoogte <= 1080 ? "1920x1080"
            : schermBreedte <= 1920 && schermHoogte <= 1200 ? "1920x1200" : "UHD";
        var uit = new List<OnlineBeeld>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("images", out var lijst) || lijst.ValueKind != JsonValueKind.Array) return uit;
        foreach (var e in lijst.EnumerateArray())
        {
            var basis = Str(e, "urlbase");
            int id = basis.IndexOf("id=", StringComparison.Ordinal);
            if (!basis.StartsWith('/') || id < 0) continue;
            // wp=false: Bing staat gebruik als achtergrond niet toe.
            if (e.TryGetProperty("wp", out var wp) && wp.ValueKind == JsonValueKind.False) continue;
            var recht = Str(e, "copyright");
            var m = Regex.Match(recht, @"^(.*?)\s*\(©\s*(.*)\)\s*$");
            var titel = Str(e, "title");
            if (titel is "" or "Info") titel = m.Success ? m.Groups[1].Value : recht;
            uit.Add(new OnlineBeeld(VeiligeNaam(Str(e, "startdate") + "_" + basis[(id + 3)..]),
                $"https://www.bing.com{basis}_{maat}.jpg", titel, m.Success ? m.Groups[2].Value : recht, Str(e, "copyrightlink")));
        }
        return uit;
    }

    /// <summary>De Picture of the Day uit de dagfeed; null als er geen afbeelding (jpg/png) in zit, bijvoorbeeld bij video.</summary>
    public static OnlineBeeld? LeesWikimedia(string json, DateOnly dag, int schermBreedte, int schermHoogte)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("image", out var beeld) || beeld.ValueKind != JsonValueKind.Object) return null;
        if (!beeld.TryGetProperty("image", out var origineel)) return null;
        var url = Str(origineel, "source");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        if (Path.GetExtension(u.AbsolutePath).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png")) return null;

        int b = Getal(origineel, "width"), h = Getal(origineel, "height");
        int nodig = BenodigdeBreedte(b, h, schermBreedte, schermHoogte);
        // Wikimedia levert verkleiningen alleen in vaste breedtes.
        int stap = new[] { 1280, 1920, 3840 }.FirstOrDefault(s => s >= nodig, 3840);
        if (stap < b && beeld.TryGetProperty("thumbnail", out var klein))
        {
            var verkleind = Regex.Replace(Str(klein, "source"), @"\d+px-(?=[^/]*$)", stap + "px-");
            if (verkleind.Contains(stap + "px-")) url = verkleind;
        }

        var titel = Str(beeld, "title");
        if (titel.StartsWith("File:", StringComparison.Ordinal)) titel = titel[5..];
        titel = Path.GetFileNameWithoutExtension(titel);
        var maker = beeld.TryGetProperty("artist", out var a) ? Str(a, "text") : "";
        var licentie = beeld.TryGetProperty("license", out var l) ? Str(l, "type") : "";
        return new OnlineBeeld(dag.ToString("yyyyMMdd") + "_" + VeiligeNaam(titel, 80), url, titel, maker.Trim(),
            Str(beeld, "file_page"), licentie);
    }

    public static List<OnlineBeeld> LeesUnsplash(string json, int schermBreedte, int schermHoogte)
    {
        var uit = new List<OnlineBeeld>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var lijst) || lijst.ValueKind != JsonValueKind.Array) return uit;
        foreach (var e in lijst.EnumerateArray())
        {
            if (Str(e, "id") is not { Length: > 0 } id || !e.TryGetProperty("urls", out var urls) || Str(urls, "raw") is not { Length: > 0 } ruw) continue;
            int w = BenodigdeBreedte(Getal(e, "width"), Getal(e, "height"), schermBreedte, schermHoogte);
            var titel = Str(e, "description") is { Length: > 0 } d ? d : Str(e, "alt_description");
            var maker = e.TryGetProperty("user", out var user) ? Str(user, "name") : "";
            string link = "", meld = "";
            if (e.TryGetProperty("links", out var links)) { link = Str(links, "html"); meld = Str(links, "download_location"); }
            uit.Add(new OnlineBeeld(VeiligeNaam(id), $"{ruw}{(ruw.Contains('?') ? '&' : '?')}w={w}&fit=max&fm=jpg&q=85",
                titel, maker.Length > 0 ? maker + " (Unsplash)" : "Unsplash",
                link.Length > 0 ? link + "?" + Utm : "", "Unsplash License", meld));
        }
        return uit;
    }

    public static List<OnlineBeeld> LeesPexels(string json, int schermBreedte, int schermHoogte)
    {
        var uit = new List<OnlineBeeld>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("photos", out var lijst) || lijst.ValueKind != JsonValueKind.Array) return uit;
        foreach (var e in lijst.EnumerateArray())
        {
            int id = Getal(e, "id");
            if (id <= 0 || !e.TryGetProperty("src", out var src) || Str(src, "original") is not { Length: > 0 } ruw) continue;
            int w = BenodigdeBreedte(Getal(e, "width"), Getal(e, "height"), schermBreedte, schermHoogte);
            var maker = Str(e, "photographer");
            uit.Add(new OnlineBeeld(id.ToString(), $"{ruw}?auto=compress&cs=tinysrgb&w={w}", Str(e, "alt"),
                maker.Length > 0 ? maker + " (Pexels)" : "Pexels", Str(e, "url"), "Pexels License"));
        }
        return uit;
    }

    private static string Str(JsonElement e, string naam) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(naam, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : "";

    private static int Getal(JsonElement e, string naam) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(naam, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n) ? n : 0;

    // ---- cache ----

    public static Bronvermelding? Vermelding(string afbeelding)
    {
        try
        {
            var pad = Path.ChangeExtension(afbeelding, ".json");
            return File.Exists(pad) && JsonSerializer.Deserialize<Bronvermelding>(File.ReadAllText(pad)) is { Titel: not null, Maker: not null, Link: not null, Licentie: not null } v
                ? v : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
    }

    /// <summary>Houdt hoogstens <paramref name="maximum"/> beelden over (oudste eruit, met hun .json).
    /// Beelden in <paramref name="bewaar"/> (nu op een scherm) blijven staan.</summary>
    public static int Opruimen(string map, int maximum, IReadOnlyCollection<string>? bewaar = null)
    {
        if (!Directory.Exists(map)) return 0;
        var beelden = new DirectoryInfo(map).EnumerateFiles()
            .Where(f => Wallpaper.Extensies.Contains(f.Extension.ToLowerInvariant()))
            .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        int teVeel = beelden.Count - Math.Max(1, maximum), weg = 0;
        for (int i = beelden.Count - 1; i >= 0 && weg < teVeel; i--)
        {
            var f = beelden[i];
            if (bewaar?.Contains(f.FullName, StringComparer.OrdinalIgnoreCase) == true) continue;
            try
            {
                f.Delete();
                File.Delete(Path.ChangeExtension(f.FullName, ".json"));
                weg++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return weg;
    }
}
