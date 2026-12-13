using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Vensterbaas.Kern;

public sealed record OphaalResultaat(int Nieuw, string? Melding = null, bool GeenSleutel = false);

/// <summary>Haalt een online bron op naar de cachemap. Eén poging per interval (ook over herstarts heen),
/// per aanvraag een time-out, en bij een netwerkfout stopt de hele ronde: de cache blijft dan gewoon in gebruik.</summary>
public sealed class OnlineOphaler : IDisposable
{
    private const long MaxBytes = 60_000_000;
    private const string PogingBestand = "laatste-poging.txt";

    private readonly HttpClient _http;
    private readonly string _gegevensMap;
    private readonly Func<string, string?>? _omgeving;
    private readonly Func<DateTime> _nu;

    public OnlineOphaler(string gegevensMap, HttpMessageHandler? handler = null,
        Func<string, string?>? omgeving = null, Func<DateTime>? nu = null)
    {
        _gegevensMap = gegevensMap;
        _omgeving = omgeving;
        _nu = nu ?? (() => DateTime.UtcNow);
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = MaxBytes,
        };
        // Algemene clientnaam, zonder persoonsgegevens (Wikimedia eist een User-Agent).
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Vensterbaas/1.0 (desktop wallpaper tool)");
    }

    public bool HeeftSleutel(OnlineBron bron) =>
        !bron.VraagtSleutel || OnlineWallpaper.Sleutel(bron.Soort, _gegevensMap, _omgeving) is not null;

    /// <summary>Melding bij een bron zonder sleutel; zonder taal Nederlands (logboek).</summary>
    public static string GeenSleutelMelding(OnlineBron bron, string taal = Kern.Tekst.Standaard)
    {
        var variabele = bron.Soort == OnlineSoort.Unsplash ? OnlineWallpaper.UnsplashVariabele : OnlineWallpaper.PexelsVariabele;
        return Kern.Tekst.TIn(taal, "online.geenSleutelBron", bron, variabele, bron.Soort.ToString().ToLowerInvariant(), OnlineWallpaper.SleutelBestand);
    }

    /// <summary>Is er sinds de laatste poging een heel interval voorbij?</summary>
    public bool AanDeBeurt(OnlineBron bron, TimeSpan interval)
    {
        var pad = Path.Combine(OnlineWallpaper.CacheMap(bron, _gegevensMap), PogingBestand);
        try
        {
            if (!File.Exists(pad)) return true;
            if (!DateTime.TryParse(File.ReadAllText(pad), null, System.Globalization.DateTimeStyles.RoundtripKind, out var laatst)) return true;
            var geleden = _nu() - laatst;
            return geleden >= interval || geleden < TimeSpan.Zero;
        }
        catch (IOException) { return false; }
    }

    public async Task<OphaalResultaat> Haal(OnlineBron bron, int schermBreedte, int schermHoogte, int maximum,
        IReadOnlyCollection<string>? bewaar = null, CancellationToken stop = default)
    {
        if (!HeeftSleutel(bron)) return new OphaalResultaat(0, GeenSleutelMelding(bron), GeenSleutel: true);
        maximum = Math.Clamp(maximum, 1, 500);
        var map = OnlineWallpaper.CacheMap(bron, _gegevensMap);
        int nieuw = 0;
        string? melding = null;
        try
        {
            Directory.CreateDirectory(map);
            // Vooraf noteren: ook een mislukte poging telt, dus geen herhaal-storm.
            File.WriteAllText(Path.Combine(map, PogingBestand), _nu().ToString("O"));
            var sleutel = OnlineWallpaper.Sleutel(bron.Soort, _gegevensMap, _omgeving);
            var auth = bron.Soort == OnlineSoort.Unsplash ? "Client-ID " + sleutel : sleutel;

            var lijst = await Lijst(bron, map, schermBreedte, schermHoogte, maximum, auth, stop).ConfigureAwait(false);
            // Oudste eerst opslaan, zodat het nieuwste beeld ook het jongste bestand is.
            foreach (var beeld in lijst.Take(maximum).Reverse())
            {
                if (Bestaand(map, beeld.Id)) continue;
                try
                {
                    await Download(bron, map, beeld, stop).ConfigureAwait(false);
                    nieuw++;
                    if (beeld.MeldUrl.Length > 0) // Unsplash vraagt een melding bij gebruik
                        await Tekst(beeld.MeldUrl, auth, stop).ConfigureAwait(false);
                }
                catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound) { melding = $"{beeld.Id}: niet gevonden"; }
                catch (InvalidDataException ex) { melding = $"{beeld.Id}: {ex.Message}"; }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException
                                       or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            melding = $"Ophalen van '{bron}' mislukt, de cache blijft in gebruik: {ex.Message}";
        }
        try { OnlineWallpaper.Opruimen(map, maximum, bewaar); }
        catch (IOException ex) { melding ??= ex.Message; }
        return new OphaalResultaat(nieuw, melding);
    }

    private async Task<List<OnlineBeeld>> Lijst(OnlineBron bron, string map, int b, int h, int maximum, string? auth, CancellationToken stop)
    {
        bool staand = h > b;
        switch (bron.Soort)
        {
            case OnlineSoort.Bing:
                return OnlineWallpaper.LeesBing(await Tekst(OnlineWallpaper.BingUrl, null, stop).ConfigureAwait(false), b, h);
            case OnlineSoort.Unsplash:
                return OnlineWallpaper.LeesUnsplash(await Tekst(OnlineWallpaper.UnsplashUrl(bron.Zoekterm, maximum, staand), auth, stop).ConfigureAwait(false), b, h);
            case OnlineSoort.Pexels:
                return OnlineWallpaper.LeesPexels(await Tekst(OnlineWallpaper.PexelsUrl(bron.Zoekterm, maximum, staand), auth, stop).ConfigureAwait(false), b, h);
            default:
                // Wikimedia: één beeld per dag; dagen die al in de cache staan niet opnieuw vragen.
                var uit = new List<OnlineBeeld>();
                var vandaag = DateOnly.FromDateTime(_nu());
                for (int i = 0; i < Math.Min(8, maximum); i++)
                {
                    var dag = vandaag.AddDays(-i);
                    if (Directory.EnumerateFiles(map, dag.ToString("yyyyMMdd") + "_*").Any()) continue;
                    try
                    {
                        var json = await Tekst(OnlineWallpaper.WikimediaUrl(dag), null, stop).ConfigureAwait(false);
                        if (OnlineWallpaper.LeesWikimedia(json, dag, b, h) is { } beeld) uit.Add(beeld);
                    }
                    catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound) { }
                }
                return uit;
        }
    }

    private static bool Bestaand(string map, string id) =>
        File.Exists(Path.Combine(map, id + ".jpg")) || File.Exists(Path.Combine(map, id + ".png"));

    private async Task<HttpResponseMessage> Vraag(string url, string? auth, CancellationToken stop)
    {
        if (!OnlineWallpaper.Toegestaan(url)) throw new InvalidDataException("adres niet toegestaan");
        using var verzoek = new HttpRequestMessage(HttpMethod.Get, url);
        // Pexels wil de kale sleutel, Unsplash "Client-ID <sleutel>".
        if (auth is not null) verzoek.Headers.TryAddWithoutValidation("Authorization", auth);
        var antwoord = await _http.SendAsync(verzoek, HttpCompletionOption.ResponseContentRead, stop).ConfigureAwait(false);
        if (!antwoord.IsSuccessStatusCode)
        {
            var status = antwoord.StatusCode;
            antwoord.Dispose();
            throw new HttpRequestException($"HTTP {(int)status} van {new Uri(url).Host}", null, status);
        }
        return antwoord;
    }

    private async Task<string> Tekst(string url, string? auth, CancellationToken stop)
    {
        using var antwoord = await Vraag(url, auth, stop).ConfigureAwait(false);
        return await antwoord.Content.ReadAsStringAsync(stop).ConfigureAwait(false);
    }

    private async Task Download(OnlineBron bron, string map, OnlineBeeld beeld, CancellationToken stop)
    {
        using var antwoord = await Vraag(beeld.Url, null, stop).ConfigureAwait(false);
        var data = await antwoord.Content.ReadAsByteArrayAsync(stop).ConfigureAwait(false);
        var extensie = data is [0xFF, 0xD8, 0xFF, ..] ? ".jpg" : data is [0x89, 0x50, 0x4E, 0x47, ..] ? ".png"
            : throw new InvalidDataException("geen jpg of png");
        var pad = Path.Combine(map, beeld.Id + extensie);
        var vermelding = new Bronvermelding(bron.ToString(), beeld.Id, beeld.Titel, beeld.Maker, beeld.Link, beeld.Licentie, _nu());
        File.WriteAllText(Path.ChangeExtension(pad, ".json"), JsonSerializer.Serialize(vermelding, Instellingen.Json));
        await File.WriteAllBytesAsync(pad + ".tmp", data, stop).ConfigureAwait(false);
        File.Move(pad + ".tmp", pad, overwrite: true);
    }

    public void Dispose() => _http.Dispose();
}
