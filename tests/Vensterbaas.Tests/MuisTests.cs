using System.Text.Json;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public class MuisTests
{
    private static readonly MuisOpties Alles = new(true, true, true);
    private static readonly MuisOpties AlleenAntiHaken = new(false, false, true);
    private static readonly MuisOpties AlleenWrap = new(true, true, false);
    private static readonly MuisOpties Niets = new(false, false, false);

    // Twee schermen naast elkaar, ongelijke hoogte: 1920x1080 links, 2560x1440 rechts (fysieke pixels).
    private static readonly List<Rechthoek> Twee = new() { new(0, 0, 1920, 1080), new(1920, 0, 2560, 1440) };

    // Drie schermen naast elkaar met verschoven randen: midden hoger en groter, rechts lager geplaatst.
    private static readonly List<Rechthoek> Drie = new()
    {
        new(0, 200, 1920, 1080),     // A: y 200..1279
        new(1920, 0, 2560, 1440),    // B: y 0..1439
        new(4480, 600, 1280, 1024),  // C: y 600..1623
    };

    // Verticaal gestapeld: smal scherm boven, breder scherm eronder dat links uitsteekt.
    private static readonly List<Rechthoek> Gestapeld = new() { new(0, 0, 1920, 1080), new(-320, 1080, 2560, 1440) };

    private static Punt? Reken(List<Rechthoek> s, int vx, int vy, int nx, int ny, MuisOpties o) =>
        Muis.NieuwePositie(s, new Punt(vx, vy), new Punt(nx, ny), o);

    [Fact]
    public void MiddenOpScherm_GeenIngreep()
    {
        Assert.Null(Reken(Twee, 900, 500, 905, 503, Alles));
        Assert.Null(Reken(Twee, 3000, 700, 2990, 710, Alles));
    }

    [Fact]
    public void OvergangWaarBuurDeHoogteDekt_LaatWindowsHetDoen()
    {
        // Van A naar B op y=500: B dekt die hoogte, dus geen ingreep.
        Assert.Null(Reken(Twee, 1915, 500, 1925, 500, Alles));
        // Op de laatste pixel van A naar rechts: ook geen ingreep.
        Assert.Null(Reken(Twee, 1915, 500, 1919, 500, Alles));
    }

    [Fact]
    public void OngelijkeHoogte_AntiHaken_SpringtNaarDichtstbijzijndPuntOpBuur()
    {
        // Op B onder de hoogte van A naar links duwen: anders blijft de cursor haken.
        // Landt op het punt van A dat het dichtst bij de voorgestelde positie ligt (de beweging loopt door).
        Assert.Equal(new Punt(1915, 1079), Reken(Twee, 1925, 1300, 1915, 1300, AlleenAntiHaken));
    }

    [Fact]
    public void OngelijkeHoogte_AlVastgezetOpRandpixel_WordtOokHerkend()
    {
        // Windows heeft de positie al op de rand van B gezet; de cursor bewoog wel naar links.
        Assert.Equal(new Punt(1919, 1079), Reken(Twee, 1925, 1300, 1920, 1300, AlleenAntiHaken));
        // Stilstaan op de rand is geen duwen.
        Assert.Null(Reken(Twee, 1920, 1300, 1920, 1302, AlleenAntiHaken));
    }

    [Fact]
    public void OngelijkeHoogte_AntiHakenUit_GeenIngreepEnGeenWrapOpBinnenrand()
    {
        Assert.Null(Reken(Twee, 1925, 1300, 1915, 1300, AlleenWrap));
        Assert.Null(Reken(Twee, 1925, 1300, 1915, 1300, Niets));
    }

    [Fact]
    public void Wrap_RechterBuitenrand_KomtLinksTerug()
    {
        Assert.Equal(new Punt(0, 500), Reken(Twee, 4475, 500, 4485, 500, AlleenWrap));
        // Ook als de positie al op de laatste pixel is vastgezet.
        Assert.Equal(new Punt(0, 500), Reken(Twee, 4475, 500, 4479, 500, AlleenWrap));
    }

    [Fact]
    public void Wrap_LinkerBuitenrand_KomtRechtsTerug()
    {
        Assert.Equal(new Punt(4479, 500), Reken(Twee, 3, 500, -4, 500, AlleenWrap));
    }

    [Fact]
    public void Wrap_NaarRijZonderScherm_LandtOpDichtstbijzijndPunt()
    {
        // Rechts op B, y=1300: links op die hoogte is geen scherm; dichtstbij is de onderhoek van A.
        Assert.Equal(new Punt(0, 1079), Reken(Twee, 4475, 1300, 4482, 1300, AlleenWrap));
    }

    [Fact]
    public void Wrap_PerRichtingLosAanUit()
    {
        var alleenHorizontaal = new MuisOpties(true, false, false);
        var alleenVerticaal = new MuisOpties(false, true, false);
        // Rechts duwen: alleen met horizontale wrap.
        Assert.NotNull(Reken(Twee, 4475, 500, 4485, 500, alleenHorizontaal));
        Assert.Null(Reken(Twee, 4475, 500, 4485, 500, alleenVerticaal));
        // Onderrand van B duwen: alleen met verticale wrap; komt boven terug.
        Assert.Null(Reken(Twee, 3000, 1435, 3000, 1445, alleenHorizontaal));
        Assert.Equal(new Punt(3000, 0), Reken(Twee, 3000, 1435, 3000, 1445, alleenVerticaal));
    }

    [Fact]
    public void Wrap_AlleenAntiHaken_NooitWrappen()
    {
        Assert.Null(Reken(Twee, 4475, 500, 4485, 500, AlleenAntiHaken));
        Assert.Null(Reken(Twee, 3000, 5, 3000, -5, AlleenAntiHaken));
    }

    [Fact]
    public void AllesUitOfGeenSchermen_NooitIngreep()
    {
        Assert.Null(Reken(Twee, 1925, 1300, 1915, 1300, Niets));
        Assert.Null(Reken(Twee, 4475, 500, 4485, 500, Niets));
        Assert.Null(Muis.NieuwePositie(new List<Rechthoek>(), new Punt(0, 0), new Punt(-5, 0), Alles));
    }

    [Fact]
    public void DrieSchermen_AntiHaken_VanMiddenNaarVerschovenBuren()
    {
        // Van B naar links boven A uit (A begint op y=200).
        Assert.Equal(new Punt(1910, 200), Reken(Drie, 1925, 50, 1910, 50, AlleenAntiHaken));
        // Van B naar rechts boven C uit (C begint op y=600).
        Assert.Equal(new Punt(4490, 600), Reken(Drie, 4475, 100, 4490, 100, AlleenAntiHaken));
        // Van C naar links onder B uit (B eindigt op y=1439).
        Assert.Equal(new Punt(4470, 1439), Reken(Drie, 4485, 1600, 4470, 1600, AlleenAntiHaken));
    }

    [Fact]
    public void DrieSchermen_Wrap_VanUitersteRechtsNaarUiterstLinks()
    {
        // Rechts van C, y=1000: A dekt die hoogte, dus aan de linkerrand van A.
        Assert.Equal(new Punt(0, 1000), Reken(Drie, 5755, 1000, 5765, 1000, AlleenWrap));
        // Links van A, y=1200: terug aan de rechterrand van C.
        Assert.Equal(new Punt(5759, 1200), Reken(Drie, 4, 1200, -3, 1200, AlleenWrap));
        // Midden op B is geen buitenrand: geen ingreep.
        Assert.Null(Reken(Drie, 3000, 700, 3010, 700, Alles));
    }

    [Fact]
    public void Gestapeld_AntiHaken_OmhoogVanUitstekendDeel()
    {
        // Onderste scherm steekt links uit (x<0); omhoog duwen daar haakt zonder ingreep.
        Assert.Equal(new Punt(0, 1075), Reken(Gestapeld, -200, 1085, -200, 1075, AlleenAntiHaken));
        // Omhoog binnen de breedte van het bovenste scherm: Windows doet het zelf.
        Assert.Null(Reken(Gestapeld, 500, 1085, 500, 1075, AlleenAntiHaken));
    }

    [Fact]
    public void Gestapeld_WrapVerticaal_OnderNaarBovenEnTerug()
    {
        Assert.Equal(new Punt(500, 0), Reken(Gestapeld, 500, 2515, 500, 2525, AlleenWrap));
        Assert.Equal(new Punt(500, 2519), Reken(Gestapeld, 500, 4, 500, -6, AlleenWrap));
        // Onderrand duwen onder het uitstekende deel: boven is daar geen scherm, dus dichtstbijzijnd punt (0,0).
        Assert.Equal(new Punt(0, 0), Reken(Gestapeld, -200, 2515, -200, 2525, AlleenWrap));
        // Omhoog tegen de binnenrand boven het uitstekende deel: geen buitenrand, dus zonder anti-haken geen ingreep.
        Assert.Null(Reken(Gestapeld, -200, 1085, -200, 1075, AlleenWrap));
    }

    [Fact]
    public void Gestapeld_WrapHorizontaal_BlijftInEigenRij()
    {
        // Linkerrand van het onderste scherm (x=-320) duwen: komt terug op zijn rechterrand (2239).
        Assert.Equal(new Punt(2239, 2000), Reken(Gestapeld, -316, 2000, -325, 2000, AlleenWrap));
        // Rechterrand van het bovenste scherm: geen scherm rechts, dus wrap naar de linkerrand van het geheel
        // op die hoogte = dichtstbijzijnde punt (0,500) op het bovenste scherm.
        Assert.Equal(new Punt(0, 500), Reken(Gestapeld, 1915, 500, 1925, 500, AlleenWrap));
    }

    [Fact]
    public void Dpi_FysiekePixels_4KMetNegatieveCoordinatenNaastFullHd()
    {
        // 4K-scherm (150% schaal) links van het hoofdscherm, 540 px hoger geplaatst. In fysieke pixels:
        var s = new List<Rechthoek> { new(-3840, -540, 3840, 2160), new(0, 0, 1920, 1080) };
        // Vanaf 4K naar rechts op y=1500 (onder het hoofdscherm uit): naar de onderhoek van het hoofdscherm.
        Assert.Equal(new Punt(3, 1079), Reken(s, -5, 1500, 3, 1500, AlleenAntiHaken));
        // Vanaf het hoofdscherm naar links op y=500: 4K dekt dat, geen ingreep.
        Assert.Null(Reken(s, 3, 500, -5, 500, AlleenAntiHaken));
        // Wrap vanaf de rechterrand van het hoofdscherm naar de linkerrand van het 4K-scherm (negatieve x).
        Assert.Equal(new Punt(-3840, 500), Reken(s, 1915, 500, 1925, 500, AlleenWrap));
        // Verticale wrap op het 4K-scherm: bovenrand -540 naar onderrand 1619.
        Assert.Equal(new Punt(-2000, 1619), Reken(s, -2000, -535, -2000, -545, AlleenWrap));
    }

    [Fact]
    public void Hoekbuur_AntiHaken_SpringtNaarHoek()
    {
        // Tweede scherm raakt alleen met een hoek: rechtsonder.
        var s = new List<Rechthoek> { new(0, 0, 1920, 1080), new(1920, 1080, 1920, 1080) };
        Assert.Equal(new Punt(1925, 1080), Reken(s, 1915, 300, 1925, 300, AlleenAntiHaken));
    }

    [Fact]
    public void Opties_HoofdschakelaarWrapEnRichtingen()
    {
        Assert.Equal(Niets, Muis.Opties(new MuisInstellingen()));
        Assert.Equal(new MuisOpties(false, false, false), Muis.Opties(new MuisInstellingen { WrapHorizontaal = true, WrapVerticaal = true }));
        Assert.Equal(new MuisOpties(true, false, true), Muis.Opties(new MuisInstellingen { Wrap = true, WrapVerticaal = false, AntiHaken = true }));
    }

    [Fact]
    public void Instellingen_StandaardUitEnBewaardInJson()
    {
        var std = Instellingen.Standaard();
        Assert.False(std.Muis.Wrap);
        Assert.False(std.Muis.AntiHaken);
        std.Muis.Wrap = true;
        std.Muis.WrapVerticaal = false;
        std.Muis.AntiHaken = true;
        var terug = JsonSerializer.Deserialize<Instellingen>(JsonSerializer.Serialize(std, Instellingen.Json), Instellingen.Json)!;
        Assert.True(terug.Muis.Wrap);
        Assert.True(terug.Muis.WrapHorizontaal);
        Assert.False(terug.Muis.WrapVerticaal);
        Assert.True(terug.Muis.AntiHaken);
        // Oud bestand zonder "Muis": muisbeheer staat uit.
        var oud = JsonSerializer.Deserialize<Instellingen>("{\"Sneltoetsen\":[]}", Instellingen.Json)!;
        Assert.False(oud.Muis.Wrap || oud.Muis.AntiHaken);
    }
}
