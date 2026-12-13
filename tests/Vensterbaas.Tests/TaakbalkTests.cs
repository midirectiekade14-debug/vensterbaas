using System.Text.Json;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public class TaakbalkTests
{
    // Drie nepschermen: links 1920x1080 (hoofdscherm), midden 2560x1440 op 150%, rechts staand 1080x1920.
    private static readonly IReadOnlyList<Scherm> Schermen = new[]
    {
        new Scherm(1, IntPtr.Zero, "A", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true),
        new Scherm(2, IntPtr.Zero, "B", new(1920, 0, 2560, 1440), new(1920, 0, 2560, 1440), false),
        new Scherm(3, IntPtr.Zero, "C", new(4480, -200, 1080, 1920), new(4480, -200, 1080, 1920), false),
    };

    private static TaakbalkVenster V(int h, int x, int y, int b = 400, int hg = 300) => new(new IntPtr(h), "v" + h, new(x, y, b, hg));

    [Fact]
    public void Standaard_uit_onder_klok_aan()
    {
        var i = new TaakbalkInstellingen();
        Assert.False(i.Aan);
        Assert.Empty(i.Schermen);
        Assert.Equal(TaakbalkPositie.Onder, Taakbalk.LeesPositie(i.Positie));
        Assert.True(i.ToonKlok);
        Assert.False(Instellingen.Standaard().Taakbalk.Aan);
    }

    [Fact]
    public void Instellingen_overleven_json()
    {
        var inst = Instellingen.Standaard();
        inst.Taakbalk = new TaakbalkInstellingen { Aan = true, Schermen = { 1, 3 }, Positie = "Boven", KnopBreedte = 150, ToonKlok = false };
        var terug = JsonSerializer.Deserialize<Instellingen>(JsonSerializer.Serialize(inst, Instellingen.Json), Instellingen.Json)!;
        Assert.True(terug.Taakbalk.Aan);
        Assert.Equal(new[] { 1, 3 }, terug.Taakbalk.Schermen);
        Assert.Equal(TaakbalkPositie.Boven, Taakbalk.LeesPositie(terug.Taakbalk.Positie));
        Assert.Equal(150, terug.Taakbalk.KnopBreedte);
        Assert.False(terug.Taakbalk.ToonKlok);
    }

    [Theory]
    [InlineData("onder", TaakbalkPositie.Onder)]
    [InlineData("BOVEN", TaakbalkPositie.Boven)]
    [InlineData("zijkant", TaakbalkPositie.Onder)]
    [InlineData(null, TaakbalkPositie.Onder)]
    public void Positie_lezen_met_terugval(string? tekst, TaakbalkPositie verwacht) =>
        Assert.Equal(verwacht, Taakbalk.LeesPositie(tekst));

    [Fact]
    public void Leeg_betekent_alle_behalve_hoofdscherm()
    {
        var s = Taakbalk.SchermenMetBalk(Schermen, new TaakbalkInstellingen());
        Assert.Equal(new[] { 2, 3 }, s.Select(x => x.Nummer));
    }

    [Fact]
    public void Gekozen_schermen_ook_het_hoofdscherm_en_onbekende_nummers_vallen_weg()
    {
        var s = Taakbalk.SchermenMetBalk(Schermen, new TaakbalkInstellingen { Schermen = { 1, 3, 7 } });
        Assert.Equal(new[] { 1, 3 }, s.Select(x => x.Nummer));
    }

    [Fact]
    public void Een_scherm_standaard_geen_balk()
    {
        var s = Taakbalk.SchermenMetBalk(Schermen.Take(1).ToList(), new TaakbalkInstellingen());
        Assert.Empty(s);
    }

    [Theory]
    [InlineData(1.0, 40)]
    [InlineData(1.25, 50)]
    [InlineData(1.5, 60)]
    [InlineData(1.75, 70)]
    public void Hoogte_dpi_bewust(double schaal, int px) => Assert.Equal(px, Taakbalk.Px(Taakbalk.LogischeHoogte, schaal));

    [Fact]
    public void Voorstel_onderrand_en_bovenrand_volle_breedte()
    {
        var g = Schermen[1].Grenzen;
        Assert.Equal(new Rechthoek(1920, 1380, 2560, 60), Taakbalk.Voorstel(g, TaakbalkPositie.Onder, 60));
        Assert.Equal(new Rechthoek(1920, 0, 2560, 60), Taakbalk.Voorstel(g, TaakbalkPositie.Boven, 60));
        // Scherm met negatieve y-coördinaat.
        Assert.Equal(new Rechthoek(4480, 1680, 1080, 40), Taakbalk.Voorstel(Schermen[2].Grenzen, TaakbalkPositie.Onder, 40));
    }

    [Fact]
    public void Na_query_hoogte_vanaf_verschoven_rand()
    {
        // Een andere appbar ligt al onderaan (48 px): de shell schuift de onderrand omhoog.
        var aangepast = new Rechthoek(1920, 1332, 2560, 60);
        Assert.Equal(new Rechthoek(1920, 1332, 2560, 60), Taakbalk.NaQuery(aangepast, TaakbalkPositie.Onder, 60));
        var gekrompen = Rechthoek.VanRanden(1920, 1380, 4480, 1392); // shell liet maar 12 px over
        Assert.Equal(new Rechthoek(1920, 1332, 2560, 60), Taakbalk.NaQuery(gekrompen, TaakbalkPositie.Onder, 60));
        var boven = new Rechthoek(1920, 30, 2560, 10);
        Assert.Equal(new Rechthoek(1920, 30, 2560, 60), Taakbalk.NaQuery(boven, TaakbalkPositie.Boven, 60));
    }

    [Fact]
    public void Werkgebied_krimpt_met_balk()
    {
        var werk = Schermen[1].Werkgebied;
        var balk = Taakbalk.Voorstel(Schermen[1].Grenzen, TaakbalkPositie.Onder, 60);
        Assert.Equal(new Rechthoek(1920, 0, 2560, 1380), Taakbalk.WerkgebiedMetBalk(werk, balk, TaakbalkPositie.Onder));
        var bovenBalk = Taakbalk.Voorstel(Schermen[1].Grenzen, TaakbalkPositie.Boven, 60);
        Assert.Equal(new Rechthoek(1920, 60, 2560, 1380), Taakbalk.WerkgebiedMetBalk(werk, bovenBalk, TaakbalkPositie.Boven));
        // Balk op een ander scherm laat dit werkgebied heel.
        Assert.Equal(Schermen[0].Werkgebied, Taakbalk.WerkgebiedMetBalk(Schermen[0].Werkgebied, balk, TaakbalkPositie.Onder));
    }

    [Fact]
    public void Venster_hoort_bij_scherm_met_meeste_overlap()
    {
        Assert.Equal(1, Taakbalk.SchermVan(new(100, 100, 400, 300), Schermen));
        Assert.Equal(2, Taakbalk.SchermVan(new(1800, 100, 800, 300), Schermen)); // grotendeels op 2
        Assert.Equal(3, Taakbalk.SchermVan(new(6000, 100, 200, 200), Schermen)); // buiten alles: dichtstbij
        Assert.Equal(0, Taakbalk.SchermVan(new(0, 0, 10, 10), Array.Empty<Scherm>()));
    }

    [Fact]
    public void Verdeel_alleen_vensters_van_dat_scherm()
    {
        var vensters = new[] { V(1, 100, 100), V(2, 2000, 100), V(3, 4500, 300), V(4, 2500, 500) };
        var d = Taakbalk.Verdeel(vensters, Schermen, new[] { 2, 3 });
        Assert.Equal(new[] { 2, 3 }, d.Keys.OrderBy(k => k));
        Assert.Equal(new[] { 2, 4 }, d[2].Select(v => (int)v.Handle));
        Assert.Equal(new[] { 3 }, d[3].Select(v => (int)v.Handle));
    }

    [Fact]
    public void Verdeel_lege_balk_bestaat_wel()
    {
        var d = Taakbalk.Verdeel(new[] { V(1, 100, 100) }, Schermen, new[] { 2 });
        Assert.Empty(d[2]);
    }

    [Fact]
    public void Volgorde_bestaande_blijven_nieuwe_achteraan_weg_is_weg()
    {
        var p = (int i) => new IntPtr(i);
        var vorige = new[] { p(5), p(3), p(9) };
        var nu = new[] { p(9), p(7), p(5), p(8) }; // 3 weg, 7 en 8 nieuw (Z-volgorde)
        Assert.Equal(new[] { p(5), p(9), p(7), p(8) }, Taakbalk.Volgorde(vorige, nu));
        Assert.Equal(new[] { p(1), p(2) }, Taakbalk.Volgorde(Array.Empty<IntPtr>(), new[] { p(1), p(2), p(1) }));
        Assert.Empty(Taakbalk.Volgorde(vorige, Array.Empty<IntPtr>()));
    }

    [Fact]
    public void Indeling_gewenste_breedte_als_het_past()
    {
        var r = Taakbalk.Indeling(3, new(2, 2, 1000, 36), 200, 48, 2);
        Assert.Equal(0, r.Verborgen);
        Assert.Equal(new Rechthoek(2, 2, 200, 36), r.Knoppen[0]);
        Assert.Equal(new Rechthoek(204, 2, 200, 36), r.Knoppen[1]);
        Assert.Equal(new Rechthoek(406, 2, 200, 36), r.Knoppen[2]);
    }

    [Fact]
    public void Indeling_krimpt_bij_veel_vensters_binnen_het_gebied()
    {
        var gebied = new Rechthoek(0, 0, 1000, 36);
        var r = Taakbalk.Indeling(10, gebied, 200, 48, 2);
        Assert.Equal(10, r.Knoppen.Count);
        Assert.Equal(98, r.Knoppen[0].Breedte); // (1000 - 9*2) / 10
        Assert.True(r.Knoppen[^1].Rechts <= gebied.Rechts);
    }

    [Fact]
    public void Indeling_niet_smaller_dan_minimum_rest_verborgen()
    {
        var gebied = new Rechthoek(0, 0, 500, 36);
        var r = Taakbalk.Indeling(30, gebied, 200, 48, 2);
        Assert.Equal(10, r.Knoppen.Count); // (500+2)/(48+2) = 10
        Assert.Equal(20, r.Verborgen);
        Assert.All(r.Knoppen, k => Assert.True(k.Breedte >= 48));
        Assert.True(r.Knoppen[^1].Rechts <= gebied.Rechts);
    }

    [Fact]
    public void Indeling_randgevallen()
    {
        Assert.Empty(Taakbalk.Indeling(0, new(0, 0, 500, 36), 200, 48, 2).Knoppen);
        var smal = Taakbalk.Indeling(2, new(0, 0, 20, 36), 200, 48, 2);
        Assert.Empty(smal.Knoppen);
        Assert.Equal(2, smal.Verborgen);
        // Voorkeur kleiner dan minimum: voorkeur wint.
        var klein = Taakbalk.Indeling(2, new(0, 0, 500, 36), 30, 48, 2);
        Assert.Equal(30, klein.Knoppen[0].Breedte);
    }

    [Fact]
    public void Knopgebied_laat_ruimte_voor_klok()
    {
        var met = Taakbalk.KnopGebied(2560, 60, klok: true, 1.5);
        var zonder = Taakbalk.KnopGebied(2560, 60, klok: false, 1.5);
        Assert.Equal(Rechthoek.VanRanden(3, 3, 2560 - 3 - 120, 57), met);
        Assert.Equal(Rechthoek.VanRanden(3, 3, 2557, 57), zonder);
    }

    [Theory]
    [InlineData(TaakbalkMuisknop.Links, false, false, TaakbalkActie.Activeren)]
    [InlineData(TaakbalkMuisknop.Links, true, false, TaakbalkActie.Minimaliseren)]
    [InlineData(TaakbalkMuisknop.Links, true, true, TaakbalkActie.Activeren)]
    [InlineData(TaakbalkMuisknop.Links, false, true, TaakbalkActie.Activeren)]
    [InlineData(TaakbalkMuisknop.Midden, true, false, TaakbalkActie.Sluiten)]
    [InlineData(TaakbalkMuisknop.Rechts, false, false, TaakbalkActie.Menu)]
    public void Klik_beslissing(TaakbalkMuisknop knop, bool actief, bool minimaal, TaakbalkActie verwacht) =>
        Assert.Equal(verwacht, Taakbalk.BijKlik(knop, actief, minimaal));

    [Fact]
    public void Menu_naar_andere_schermen_en_bovenop_alle_ids_bestaan()
    {
        var m = Taakbalk.MenuFuncties(2, 3);
        Assert.Equal(new[] { "naar-scherm-1", "naar-scherm-3", "altijd-bovenop" }, m);
        Assert.All(m, id => Assert.NotNull(Functies.Zoek(id)));
        Assert.Equal(new[] { "altijd-bovenop" }, Taakbalk.MenuFuncties(1, 1));
    }
}
