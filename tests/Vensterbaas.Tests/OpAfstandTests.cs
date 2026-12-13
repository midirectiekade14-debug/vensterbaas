using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public class OpAfstandTokenTests
{
    [Fact]
    public void Genereer_geeft_43_tekens_base64url_en_steeds_anders()
    {
        var a = OpAfstandToken.Genereer();
        var b = OpAfstandToken.Genereer();
        Assert.Equal(43, a.Length); // 32 bytes zonder opvulling
        Assert.Matches("^[A-Za-z0-9_-]{43}$", a);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Klopt_alleen_bij_exact_hetzelfde_token()
    {
        var t = OpAfstandToken.Genereer();
        Assert.True(OpAfstandToken.Klopt(t, t));
        Assert.True(OpAfstandToken.Klopt(new string(t.ToCharArray()), t)); // ander object, zelfde inhoud
        Assert.False(OpAfstandToken.Klopt((t[0] == 'A' ? "B" : "A") + t[1..], t)); // eerste teken anders
        Assert.False(OpAfstandToken.Klopt(t[..^1] + (t[^1] == 'A' ? "B" : "A"), t)); // laatste teken anders
        Assert.False(OpAfstandToken.Klopt(t[..^1], t)); // korter
        Assert.False(OpAfstandToken.Klopt(t + "x", t)); // langer
        Assert.False(OpAfstandToken.Klopt(t.ToUpperInvariant() == t ? t.ToLowerInvariant() : t.ToUpperInvariant(), t));
        Assert.False(OpAfstandToken.Klopt(null, t));
        Assert.False(OpAfstandToken.Klopt("", t));
        Assert.False(OpAfstandToken.Klopt("", "")); // leeg verwacht token laat nooit iets door
    }

    [Fact]
    public void LaadOfMaak_bewaart_en_Vernieuw_vervangt()
    {
        var map = Path.Combine(Path.GetTempPath(), "vb-token-" + Guid.NewGuid().ToString("N"));
        var pad = Path.Combine(map, "token.txt");
        try
        {
            var eerste = OpAfstandToken.LaadOfMaak(pad);
            Assert.Equal(eerste, OpAfstandToken.LaadOfMaak(pad));
            var nieuw = OpAfstandToken.Vernieuw(pad);
            Assert.NotEqual(eerste, nieuw);
            Assert.Equal(nieuw, File.ReadAllText(pad));
            File.WriteAllText(pad, "kort"); // kapot of te kort: nieuw token
            Assert.Equal(43, OpAfstandToken.LaadOfMaak(pad).Length);
        }
        finally { Directory.Delete(map, true); }
    }
}

public class KoppelCodeTests
{
    private static readonly DateTime T0 = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Code_werkt_een_keer()
    {
        var k = new KoppelCodes();
        var c = k.Maak(T0);
        Assert.True(k.Gebruik(c, T0.AddSeconds(5)));
        Assert.False(k.Gebruik(c, T0.AddSeconds(6)));
    }

    [Fact]
    public void Code_verloopt_en_fout_of_leeg_werkt_niet()
    {
        var k = new KoppelCodes(TimeSpan.FromMinutes(10));
        var c = k.Maak(T0);
        Assert.False(k.Gebruik("verkeerd", T0));
        Assert.False(k.Gebruik(null, T0));
        Assert.False(k.Gebruik(c, T0.AddMinutes(10)));
        var d = k.Maak(T0);
        k.WisAlles();
        Assert.False(k.Gebruik(d, T0));
    }
}

public class RateBegrenzerTests
{
    private static readonly DateTime T0 = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Blokkeert_na_max_fouten_en_laat_daarna_weer_toe()
    {
        var r = new RateBegrenzer(10, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));
        for (int i = 0; i < 9; i++) Assert.False(r.Fout("1.2.3.4", T0.AddSeconds(i)));
        Assert.False(r.IsGeblokkeerd("1.2.3.4", T0.AddSeconds(9)));
        Assert.True(r.Fout("1.2.3.4", T0.AddSeconds(9)));
        Assert.True(r.IsGeblokkeerd("1.2.3.4", T0.AddMinutes(4)));
        Assert.False(r.IsGeblokkeerd("5.6.7.8", T0.AddMinutes(4))); // per afzender
        Assert.False(r.IsGeblokkeerd("1.2.3.4", T0.AddSeconds(9).AddMinutes(5)));
    }

    [Fact]
    public void Oude_fouten_vallen_buiten_het_venster()
    {
        var r = new RateBegrenzer(3, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));
        r.Fout("a", T0);
        r.Fout("a", T0.AddSeconds(20));
        Assert.False(r.Fout("a", T0.AddSeconds(70))); // eerste fout is verlopen: pas 2 in het venster
        Assert.True(r.Fout("a", T0.AddSeconds(71)));
    }

    [Fact]
    public void Gelukt_wist_de_teller_maar_niet_een_blokkade()
    {
        var r = new RateBegrenzer(3);
        r.Fout("a", T0); r.Fout("a", T0);
        r.Gelukt("a");
        Assert.False(r.Fout("a", T0));
        Assert.False(r.Fout("a", T0));
        Assert.True(r.Fout("a", T0));
        r.Gelukt("a");
        Assert.True(r.IsGeblokkeerd("a", T0.AddSeconds(1)));
    }
}

public class OpAfstandRouterTests
{
    [Theory]
    [InlineData("GET", "/", OpAfstandActie.Pagina, null)]
    [InlineData("GET", "/koppel?code=abc", OpAfstandActie.Koppel, null)]
    [InlineData("GET", "/api/status", OpAfstandActie.Status, null)]
    [InlineData("get", "/api/status/", OpAfstandActie.Status, null)]
    [InlineData("GET", "/api/functies", OpAfstandActie.Functies, null)]
    [InlineData("POST", "/api/functie/links-helft", OpAfstandActie.Functie, "links-helft")]
    [InlineData("POST", "/api/functie/script:mijn%20script", OpAfstandActie.Functie, "script:mijn script")]
    [InlineData("POST", "/api/profiel/Werk%20thuis", OpAfstandActie.Profiel, "Werk thuis")]
    [InlineData("POST", "/api/wallpaper/volgende", OpAfstandActie.WallpaperVolgende, null)]
    [InlineData("POST", "/api/monitor/dim?aan=1", OpAfstandActie.MonitorDim, null)]
    public void Bekende_routes(string methode, string pad, OpAfstandActie actie, string? arg)
    {
        var (route, fout) = OpAfstandRouter.Zoek(methode, pad);
        Assert.Equal(0, fout);
        Assert.Equal(actie, route!.Actie);
        Assert.Equal(arg, route.Argument);
    }

    [Theory]
    [InlineData("GET", "/api/onbekend", 404)]
    [InlineData("POST", "/api/afsluiten", 404)]
    [InlineData("GET", "/../instellingen.json", 404)]
    [InlineData("POST", "/api/profiel/..%2F..%2Fgeheim", 404)]
    [InlineData("POST", "/api/profiel/a/b", 404)]
    [InlineData("POST", "/api/functie/", 404)]
    [InlineData("POST", "/api/functie/%00", 404)]
    [InlineData("GET", "/api/functie/links-helft", 405)]
    [InlineData("POST", "/api/status", 405)]
    [InlineData("DELETE", "/api/wallpaper/volgende", 405)]
    public void Onbekend_of_onveilig_of_verkeerde_methode(string methode, string pad, int verwacht)
    {
        var (route, fout) = OpAfstandRouter.Zoek(methode, pad);
        Assert.Null(route);
        Assert.Equal(verwacht, fout);
    }

    [Fact]
    public void Query_en_cookie_lezen()
    {
        var q = OpAfstandRouter.Query("/api/monitor/dim?aan=1&x=a%20b");
        Assert.Equal("1", q["aan"]);
        Assert.Equal("a b", q["x"]);
        Assert.Equal("abc", OpAfstandRouter.Cookie("x=1; vb_token=abc; y=2", "vb_token"));
        Assert.Null(OpAfstandRouter.Cookie("x=1", "vb_token"));
        Assert.Null(OpAfstandRouter.Cookie(null, "vb_token"));
    }
}

public class OpAfstandPoortTests
{
    private static readonly DateTime T0 = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _token = OpAfstandToken.Genereer();
    private readonly KoppelCodes _koppel = new();
    private readonly OpAfstandPoort _poort;

    public OpAfstandPoortTests() => _poort = new OpAfstandPoort(() => _token, new RateBegrenzer(10), _koppel);

    private OpAfstandBesluit Vraag(string methode, string pad, string afzender = "127.0.0.1", params (string, string)[] headers) =>
        _poort.Beoordeel(new OpAfstandAanvraag(methode, pad, headers.ToDictionary(h => h.Item1, h => h.Item2), afzender), T0,
            id => id is "links-helft" or "script:proef", naam => naam == "Werk");

    [Fact]
    public void Zonder_of_met_fout_token_401()
    {
        Assert.Equal(401, Vraag("GET", "/api/status").Status);
        Assert.Equal(401, Vraag("GET", "/api/status", "127.0.0.1", ("X-Vensterbaas-Token", "fout")).Status);
        Assert.Equal(401, Vraag("GET", "/", "127.0.0.1").Status);
        Assert.Equal(401, Vraag("GET", "/api/geheim").Status); // witte lijst niet af te tasten zonder token
    }

    [Fact]
    public void Header_bearer_en_cookie_worden_geaccepteerd()
    {
        var a = Vraag("GET", "/api/status", "127.0.0.1", ("x-vensterbaas-token", _token));
        Assert.Equal(0, a.Status);
        Assert.Equal(OpAfstandActie.Status, a.Route!.Actie);
        Assert.Equal(0, Vraag("GET", "/api/functies", "127.0.0.1", ("Authorization", "Bearer " + _token)).Status);
        Assert.Equal(0, Vraag("GET", "/", "127.0.0.1", ("Cookie", "vb_token=" + _token)).Status);
    }

    [Fact]
    public void Post_met_cookie_vraagt_eigen_header_tegen_csrf()
    {
        Assert.Equal(403, Vraag("POST", "/api/functie/links-helft", "127.0.0.1", ("Cookie", "vb_token=" + _token)).Status);
        var ok = Vraag("POST", "/api/functie/links-helft", "127.0.0.1", ("Cookie", "vb_token=" + _token), ("X-Vensterbaas", "1"));
        Assert.Equal(0, ok.Status);
        Assert.Equal("links-helft", ok.Route!.Argument);
    }

    [Fact]
    public void Witte_lijst_functies_en_profielen()
    {
        var t = ("X-Vensterbaas-Token", _token);
        Assert.Equal(0, Vraag("POST", "/api/functie/script:proef", "127.0.0.1", t).Status);
        Assert.Equal(404, Vraag("POST", "/api/functie/format-c", "127.0.0.1", t).Status);
        Assert.Equal(0, Vraag("POST", "/api/profiel/Werk", "127.0.0.1", t).Status);
        Assert.Equal(404, Vraag("POST", "/api/profiel/Onbekend", "127.0.0.1", t).Status);
        Assert.Equal(404, Vraag("POST", "/api/afsluiten", "127.0.0.1", t).Status);
        Assert.Equal(405, Vraag("GET", "/api/functie/links-helft", "127.0.0.1", t).Status);
    }

    [Fact]
    public void Twintig_foute_tokens_geven_rate_limit_ook_daarna_met_goed_token()
    {
        var uitslagen = Enumerable.Range(0, 20).Select(i => Vraag("GET", "/api/status", "10.0.0.5", ("X-Vensterbaas-Token", "fout" + i)).Status).ToList();
        Assert.All(uitslagen.Take(9), s => Assert.Equal(401, s));
        Assert.All(uitslagen.Skip(9), s => Assert.Equal(429, s));
        Assert.Equal(429, Vraag("GET", "/api/status", "10.0.0.5", ("X-Vensterbaas-Token", _token)).Status);
        Assert.Equal(0, Vraag("GET", "/api/status", "10.0.0.6", ("X-Vensterbaas-Token", _token)).Status); // andere afzender
    }

    [Fact]
    public void Koppelcode_zet_cookie_een_keer()
    {
        var code = _koppel.Maak(T0);
        var b = Vraag("GET", "/koppel?code=" + code);
        Assert.Equal(303, b.Status);
        Assert.Equal(_token, b.ZetCookie);
        Assert.Equal("/", b.Doorsturen);
        Assert.Equal(401, Vraag("GET", "/koppel?code=" + code).Status);
        Assert.Equal(401, Vraag("GET", "/koppel").Status);
    }

    [Fact]
    public void Instellingen_standaard_uit_en_poort_boven_1024()
    {
        var r = new RemoteInstellingen();
        Assert.False(r.Aan);
        Assert.False(r.LanToestaan);
        Assert.True(r.PoortGeldig);
        Assert.False(new RemoteInstellingen { Poort = 80 }.PoortGeldig);
        Assert.False(new RemoteInstellingen { Poort = 1024 }.PoortGeldig);
        Assert.False(new RemoteInstellingen { Poort = 70000 }.PoortGeldig);
        Assert.False(new Instellingen().Remote.Aan);
    }
}

public class QrCodeTests
{
    [Fact]
    public void Reed_solomon_bekend_voorbeeld()
    {
        // HELLO WORLD in 1-M (bekend voorbeeld uit de QR-norm-literatuur): 16 datawoorden -> 10 EC-woorden.
        byte[] data = { 32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17 };
        byte[] ec = QrCode.RsRest(data, QrCode.RsDeler(10));
        Assert.Equal(new byte[] { 196, 35, 39, 119, 235, 215, 231, 226, 93, 23 }, ec);
    }

    [Theory]
    [InlineData(10, 1)]
    [InlineData(40, 3)]
    [InlineData(70, 5)]
    [InlineData(200, 10)]
    public void Kiest_kleinste_versie(int lengte, int versie)
    {
        var q = QrCode.Maak(new string('a', lengte));
        Assert.Equal(versie, q.Versie);
        Assert.Equal(17 + 4 * versie, q.Maat);
    }

    [Fact]
    public void Te_lang_geeft_fout()
    {
        Assert.Throws<ArgumentException>(() => QrCode.Maak(new string('a', 300)));
    }

    [Fact]
    public void Vinderpatronen_en_formaatinformatie_kloppen()
    {
        var q = QrCode.Maak("http://192.168.1.20:47800/koppel?code=AbCdEfGhIjKlMnOpQrStUv");
        int n = q.Maat;
        foreach (var (x0, y0) in new[] { (0, 0), (n - 7, 0), (0, n - 7) })
        {
            for (int i = 0; i < 7; i++)
            {
                Assert.True(q.Donker(x0 + i, y0)); Assert.True(q.Donker(x0 + i, y0 + 6));
                Assert.True(q.Donker(x0, y0 + i)); Assert.True(q.Donker(x0 + 6, y0 + i));
            }
            Assert.False(q.Donker(x0 + 1, y0 + 1));
            Assert.True(q.Donker(x0 + 3, y0 + 3));
        }
        // Formaatbits (eerste kopie, kolom 8 rij 0..5) teruglezen en BCH-ontmaskeren: niveau M (00) en het gekozen masker.
        int bits = 0;
        for (int i = 0; i <= 5; i++) bits |= (q.Donker(8, i) ? 1 : 0) << i;
        bits |= (q.Donker(8, 7) ? 1 : 0) << 6; bits |= (q.Donker(8, 8) ? 1 : 0) << 7; bits |= (q.Donker(7, 8) ? 1 : 0) << 8;
        for (int i = 9; i < 15; i++) bits |= (q.Donker(14 - i, 8) ? 1 : 0) << i;
        int data = (bits ^ 0x5412) >> 10;
        Assert.Equal(q.Masker, data & 7);
        Assert.Equal(0, data >> 3);
        Assert.True(q.Donker(8, n - 8)); // vaste donkere module
    }
}
