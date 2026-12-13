using System.Net;
using System.Text;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public sealed class OnlineWallpaperTests : IDisposable
{
    private readonly string _map = Path.Combine(Path.GetTempPath(), "vb-online-" + Guid.NewGuid().ToString("N"));
    public OnlineWallpaperTests() => Directory.CreateDirectory(_map);
    public void Dispose() => Directory.Delete(_map, recursive: true);

    // Ingekorte antwoorden in het formaat van de API's (Bing en Wikimedia vastgelegd op 13-12-2026).
    private const string BingJson = """
    {"images":[
     {"startdate":"20261213","urlbase":"/th?id=OHR.FourGait_ROW7180202384","copyright":"Icelandic horses at sunset (© Jude Limage/Getty Images)",
      "copyrightlink":"https://www.bing.com/search?q=Icelandic+horses","title":"Info","wp":true},
     {"startdate":"20261212","urlbase":"/th?id=OHR.NietToegestaan_1","copyright":"x","title":"x","wp":false}
    ]}
    """;

    private const string WikimediaJson = """
    {"image":{"title":"File:Stargazer in flight.jpg",
     "thumbnail":{"source":"https://thumb.wikimedia.org/wikipedia/commons/thumb/5/58/Stargazer.jpg/960px-Stargazer.jpg?utm_source=commons.wikimedia.org","width":640,"height":427},
     "image":{"source":"https://upload.wikimedia.org/wikipedia/commons/5/58/Stargazer.jpg","width":7360,"height":4912},
     "file_page":"https://commons.wikimedia.org/wiki/File:Stargazer.jpg","artist":{"text":"NASA/Lori Losey"},"license":{"type":"Public domain"}}}
    """;

    private const string UnsplashJson = """
    {"results":[{"id":"abc_123","width":6000,"height":4000,"description":null,"alt_description":"bergen bij zonsopgang",
     "urls":{"raw":"https://images.unsplash.com/photo-1?ixid=1"},
     "links":{"html":"https://unsplash.com/photos/abc","download_location":"https://api.unsplash.com/photos/abc/download"},
     "user":{"name":"Jane Doe"}}]}
    """;

    private const string PexelsJson = """
    {"photos":[{"id":2014422,"width":3024,"height":4032,"alt":"Brown rocks","photographer":"Joey","url":"https://www.pexels.com/photo/2014422/",
     "src":{"original":"https://images.pexels.com/photos/2014422/pexels-photo-2014422.jpeg"}}]}
    """;

    [Theory]
    [InlineData("bing", OnlineSoort.Bing, "")]
    [InlineData(" Wikimedia ", OnlineSoort.Wikimedia, "")]
    [InlineData("unsplash: groene bergen ", OnlineSoort.Unsplash, "groene bergen")]
    [InlineData("PEXELS:zee", OnlineSoort.Pexels, "zee")]
    public void Bronstring_WordtHerkend(string tekst, OnlineSoort soort, string term) =>
        Assert.Equal(new OnlineBron(soort, term), OnlineWallpaper.Lees(tekst));

    [Theory]
    [InlineData("")]
    [InlineData(@"C:\Foto's")]
    [InlineData(@"D:\bing")]
    [InlineData("unsplash")]
    [InlineData("pexels:  ")]
    [InlineData("bing:x")]
    public void Bronstring_PadOfOnzin_IsGeenOnlineBron(string tekst) => Assert.Null(OnlineWallpaper.Lees(tekst));

    [Fact]
    public void CacheMap_PerBronEnZoekterm_ZonderPadtekens()
    {
        Assert.Equal(Path.Combine(_map, "online", "bing"), OnlineWallpaper.LokaleBron("bing", _map));
        var a = new OnlineBron(OnlineSoort.Unsplash, @"..\..\a b").MapNaam;
        Assert.DoesNotContain("..", a);
        Assert.DoesNotContain("\\", a);
        Assert.NotEqual(new OnlineBron(OnlineSoort.Unsplash, "a b").MapNaam, new OnlineBron(OnlineSoort.Unsplash, "a_b").MapNaam);
        Assert.Equal(@"C:\Foto's", OnlineWallpaper.LokaleBron(@"C:\Foto's", _map));
    }

    [Fact]
    public void Urls_BevattenZoektermEnOrientatie_AlleenToegestaneHosts()
    {
        Assert.Equal("https://en.wikipedia.org/api/rest_v1/feed/featured/2026/01/05", OnlineWallpaper.WikimediaUrl(new DateOnly(2026, 1, 5)));
        Assert.Contains("query=a%20%26%20b&per_page=30&orientation=landscape", OnlineWallpaper.UnsplashUrl("a & b", 99, false));
        Assert.Contains("per_page=5&orientation=portrait", OnlineWallpaper.PexelsUrl("zee", 5, true));
        Assert.True(OnlineWallpaper.Toegestaan(OnlineWallpaper.BingUrl));
        Assert.False(OnlineWallpaper.Toegestaan("http://www.bing.com/x"));
        Assert.False(OnlineWallpaper.Toegestaan("https://www.bing.com.example.org/x"));
    }

    [Fact]
    public void Bing_ParsetTitelMaker_SlaatWpFalseOver_MaatVolgtScherm()
    {
        var b = Assert.Single(OnlineWallpaper.LeesBing(BingJson, 1920, 1080));
        Assert.Equal("20261213_OHR_FourGait_ROW7180202384", b.Id);
        Assert.Equal("https://www.bing.com/th?id=OHR.FourGait_ROW7180202384_1920x1080.jpg", b.Url);
        Assert.Equal("Icelandic horses at sunset", b.Titel);
        Assert.Equal("Jude Limage/Getty Images", b.Maker);
        Assert.EndsWith("_UHD.jpg", OnlineWallpaper.LeesBing(BingJson, 2560, 1440)[0].Url);
    }

    [Fact]
    public void Wikimedia_KiestVasteBreedte_OfOrigineel()
    {
        var dag = new DateOnly(2026, 12, 12);
        var b = OnlineWallpaper.LeesWikimedia(WikimediaJson, dag, 1920, 1080)!;
        Assert.Equal("20261212_Stargazer_in_flight", b.Id);
        Assert.Contains("/1920px-Stargazer.jpg", b.Url);
        Assert.Equal("NASA/Lori Losey", b.Maker);
        Assert.Equal("Public domain", b.Licentie);
        Assert.Contains("/3840px-", OnlineWallpaper.LeesWikimedia(WikimediaJson, dag, 2560, 1440)!.Url);
        var klein = WikimediaJson.Replace("7360", "1500").Replace("4912", "1000");
        Assert.StartsWith("https://upload.wikimedia.org/", OnlineWallpaper.LeesWikimedia(klein, dag, 1920, 1080)!.Url);
    }

    [Theory]
    [InlineData("""{"tfa":{}}""")]
    [InlineData("""{"image":{"title":"File:Film.webm","image":{"source":"https://upload.wikimedia.org/a/Film.webm","width":10,"height":10}}}""")]
    public void Wikimedia_ZonderAfbeeldingOfVideo_GeeftNiets(string json) =>
        Assert.Null(OnlineWallpaper.LeesWikimedia(json, new DateOnly(2026, 1, 1), 1920, 1080));

    [Fact]
    public void Unsplash_ParsetBreedteMakerEnMeldadres()
    {
        var b = Assert.Single(OnlineWallpaper.LeesUnsplash(UnsplashJson, 2560, 1440));
        Assert.Equal("abc_123", b.Id);
        Assert.Equal("https://images.unsplash.com/photo-1?ixid=1&w=2560&fit=max&fm=jpg&q=85", b.Url);
        Assert.Equal("bergen bij zonsopgang", b.Titel);
        Assert.Equal("Jane Doe (Unsplash)", b.Maker);
        Assert.StartsWith("https://unsplash.com/photos/abc?utm_source=vensterbaas", b.Link);
        Assert.Equal("https://api.unsplash.com/photos/abc/download", b.MeldUrl);
    }

    [Fact]
    public void Pexels_StaandBeeld_VraagtGenoegBreedte()
    {
        var b = Assert.Single(OnlineWallpaper.LeesPexels(PexelsJson, 1920, 1080));
        Assert.Equal("2014422", b.Id);
        Assert.EndsWith("&w=1920", b.Url);
        Assert.Equal("Joey (Pexels)", b.Maker);
        Assert.Equal("Brown rocks", b.Titel);
    }

    [Fact]
    public void Sleutel_OmgevingGaatVoor_DanBestand_AndersNull()
    {
        const string bestand = """{"unsplash":"uit-bestand","pexels":""}""";
        Assert.Equal("uit-omgeving", OnlineWallpaper.Sleutel(OnlineSoort.Unsplash, _ => "uit-omgeving", bestand));
        Assert.Equal("uit-bestand", OnlineWallpaper.Sleutel(OnlineSoort.Unsplash, _ => null, bestand));
        Assert.Null(OnlineWallpaper.Sleutel(OnlineSoort.Pexels, _ => null, bestand));
        Assert.Null(OnlineWallpaper.Sleutel(OnlineSoort.Pexels, _ => null, "kapot["));
        Assert.Null(OnlineWallpaper.Sleutel(OnlineSoort.Bing, _ => "x", bestand));
    }

    [Fact]
    public async Task ZonderSleutel_WordtOvergeslagen_ZonderAanvraag()
    {
        var net = new NepNet(_ => throw new InvalidOperationException("mag niet"));
        using var o = new OnlineOphaler(_map, net, _ => null);
        var r = await o.Haal(OnlineWallpaper.Lees("pexels:zee")!, 1920, 1080, 5);
        Assert.True(r.GeenSleutel);
        Assert.Contains("VENSTERBAAS_PEXELS_KEY", r.Melding);
        Assert.Empty(net.Verzoeken);
    }

    [Fact]
    public async Task Ophalen_SchrijftBeeldEnVermelding_EenPogingPerInterval()
    {
        var nu = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
        var net = new NepNet(u => u.AbsolutePath.EndsWith(".aspx") ? Antwoord(Encoding.UTF8.GetBytes(BingJson)) : Antwoord(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }));
        using var o = new OnlineOphaler(_map, net, _ => null, () => nu);
        var bron = new OnlineBron(OnlineSoort.Bing);
        Assert.Equal(1, (await o.Haal(bron, 1920, 1080, 30)).Nieuw);
        var bestand = Assert.Single(Wallpaper.AfbeeldingenIn(OnlineWallpaper.CacheMap(bron, _map)));
        Assert.Equal("Jude Limage/Getty Images", OnlineWallpaper.Vermelding(bestand)!.Maker);
        Assert.False(o.AanDeBeurt(bron, TimeSpan.FromHours(3)));
        nu = nu.AddHours(4);
        Assert.True(o.AanDeBeurt(bron, TimeSpan.FromHours(3)));
        Assert.Equal(0, (await o.Haal(bron, 1920, 1080, 30)).Nieuw); // al in de cache: niet opnieuw downloaden
        Assert.Equal(3, net.Verzoeken.Count);
    }

    [Fact]
    public async Task ZonderNetwerk_CacheBlijft_EenAanvraag_EnGeenHerhaling()
    {
        var bron = new OnlineBron(OnlineSoort.Wikimedia);
        var map = OnlineWallpaper.CacheMap(bron, _map);
        Directory.CreateDirectory(map);
        File.WriteAllText(Path.Combine(map, "20260101_oud.jpg"), "x");
        var net = new NepNet(_ => throw new HttpRequestException("geen netwerk"));
        using var o = new OnlineOphaler(_map, net, _ => null);
        var r = await o.Haal(bron, 1920, 1080, 30);
        Assert.Contains("cache blijft in gebruik", r.Melding);
        Assert.Single(net.Verzoeken);
        Assert.Single(Wallpaper.AfbeeldingenIn(map));
        Assert.False(o.AanDeBeurt(bron, TimeSpan.FromHours(3)));
    }

    [Fact]
    public async Task Unsplash_StuurtSleutelAlsHeader_NietInDeUrl()
    {
        var net = new NepNet(u => u.Host == "api.unsplash.com" ? Antwoord(Encoding.UTF8.GetBytes(UnsplashJson)) : Antwoord(new byte[] { 0xFF, 0xD8, 0xFF }));
        using var o = new OnlineOphaler(_map, net, n => n == OnlineWallpaper.UnsplashVariabele ? "geheim" : null);
        Assert.Equal(1, (await o.Haal(OnlineWallpaper.Lees("unsplash:bergen")!, 1920, 1080, 5)).Nieuw);
        Assert.All(net.Verzoeken, v => Assert.DoesNotContain("geheim", v.url));
        Assert.All(net.Verzoeken, v => Assert.Equal(v.url.StartsWith("https://api.") ? "Client-ID geheim" : null, v.auth));
    }

    [Fact]
    public void Opruimen_OudsteEruit_MetJson_WatInGebruikIsBlijft()
    {
        for (int i = 1; i <= 5; i++)
        {
            var p = Path.Combine(_map, $"b{i}.jpg");
            File.WriteAllText(p, "x");
            File.WriteAllText(Path.ChangeExtension(p, ".json"), "{}");
            File.SetLastWriteTimeUtc(p, new DateTime(2026, 1, i, 0, 0, 0, DateTimeKind.Utc));
        }
        File.WriteAllText(Path.Combine(_map, "laatste-poging.txt"), "x");
        Assert.Equal(2, OnlineWallpaper.Opruimen(_map, 3, new[] { Path.Combine(_map, "b1.jpg") }));
        Assert.Equal(new[] { "b1.jpg", "b4.jpg", "b5.jpg" }, Directory.GetFiles(_map, "*.jpg").Select(Path.GetFileName).Order());
        Assert.Equal(3, Directory.GetFiles(_map, "*.json").Length);
        Assert.True(File.Exists(Path.Combine(_map, "laatste-poging.txt")));
    }

    private static HttpResponseMessage Antwoord(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };

    private sealed class NepNet(Func<Uri, HttpResponseMessage> antwoord) : HttpMessageHandler
    {
        public readonly List<(string url, string? auth)> Verzoeken = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken stop)
        {
            Verzoeken.Add((r.RequestUri!.AbsoluteUri, r.Headers.TryGetValues("Authorization", out var a) ? string.Join(" ", a) : null));
            return Task.FromResult(antwoord(r.RequestUri));
        }
    }
}
