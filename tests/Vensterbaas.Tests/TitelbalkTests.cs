using System.Text.Json;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public class TitelbalkTests
{
    private static readonly Rechthoek Venster = new(100, 100, 1000, 600);
    private static readonly Rechthoek Monitor = new(0, 0, 1920, 1080);
    // DWM-knoprechthoek van een gewoon venster op 100%: 3 x 46 breed, 30 hoog, rechtsboven.
    private static readonly Rechthoek Dwm = new(1100 - 138, 100, 138, 30);

    private static TitelbalkStaat Staat(Rechthoek? dwm = null, bool titel = true, bool zichtbaar = true,
        Toestand t = Toestand.Normaal, bool uit = false, Rechthoek? venster = null, double schaal = 1.0) =>
        new(venster ?? Venster, dwm, Monitor, titel, zichtbaar, t, uit, schaal);

    [Fact]
    public void Balk_staat_direct_links_van_de_DWM_knoppen()
    {
        var r = Titelbalk.Bepaal(Staat(Dwm), 3);
        Assert.NotNull(r);
        int kb = Titelbalk.KnopBreedte(30);
        Assert.Equal(new Rechthoek(Dwm.Links - Titelbalk.Marge - 3 * kb, 100, 3 * kb, 30), r);
        Assert.True(r.Value.Rechts <= Dwm.Links);
    }

    [Fact]
    public void Terugval_zonder_DWM_gebruikt_vaste_breedte_geschaald()
    {
        var sys = Titelbalk.Systeemknoppen(Venster, null, 1.5);
        Assert.Equal(new Rechthoek(1100 - 207, 100, 207, 45), sys);
        var r = Titelbalk.Bepaal(Staat(null, schaal: 1.5), 2)!.Value;
        Assert.Equal(45, r.Hoogte);
        Assert.Equal(sys.Links - 6, r.Rechts); // marge 4 x 1,5
    }

    [Fact]
    public void Ongeloofwaardige_DWM_rechthoek_valt_terug()
    {
        // buiten het venster (bijv. logische pixels van een niet-DPI-bewuste app)
        var buiten = new Rechthoek(5000, 100, 138, 30);
        Assert.Equal(Titelbalk.Systeemknoppen(Venster, null, 1.0), Titelbalk.Systeemknoppen(Venster, buiten, 1.0));
        // leeg
        Assert.Equal(Titelbalk.Systeemknoppen(Venster, null, 1.0), Titelbalk.Systeemknoppen(Venster, new Rechthoek(900, 100, 0, 0), 1.0));
        // onderaan het venster
        Assert.Equal(Titelbalk.Systeemknoppen(Venster, null, 1.0), Titelbalk.Systeemknoppen(Venster, new Rechthoek(962, 650, 138, 30), 1.0));
    }

    [Theory]
    [InlineData(false, true, Toestand.Normaal, false, "geen titelbalk")]
    [InlineData(true, false, Toestand.Normaal, false, "onzichtbaar")]
    [InlineData(true, true, Toestand.Minimaal, false, "geminimaliseerd")]
    [InlineData(true, true, Toestand.Normaal, true, "uitgesloten")]
    public void Verbergen_bij(bool titel, bool zichtbaar, Toestand t, bool uit, string reden)
    {
        var s = Staat(Dwm, titel, zichtbaar, t, uit);
        Assert.Equal(reden, Titelbalk.RedenVerbergen(s));
        Assert.Null(Titelbalk.Bepaal(s, 3));
    }

    [Fact]
    public void Volledig_scherm_verbergt_maar_gemaximaliseerd_niet()
    {
        var groot = new Rechthoek(0, 0, 1920, 1080);
        Assert.Equal("volledig scherm", Titelbalk.RedenVerbergen(Staat(null, venster: groot)));
        // gemaximaliseerd valt ook over de monitor, maar heeft een titelbalk die we willen gebruiken
        var max = Staat(new Rechthoek(1920 - 138, 0, 138, 30), t: Toestand.Maximaal, venster: groot);
        Assert.Null(Titelbalk.RedenVerbergen(max));
        Assert.NotNull(Titelbalk.Bepaal(max, 3));
    }

    [Fact]
    public void Te_smal_venster_krijgt_geen_balk()
    {
        var smal = new Rechthoek(100, 100, 300, 200);
        Assert.Null(Titelbalk.Bepaal(Staat(null, venster: smal), 3));
        Assert.NotNull(Titelbalk.Bepaal(Staat(null, venster: smal), 1));
        Assert.Null(Titelbalk.Bepaal(Staat(Dwm), 0));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(35, 0)]
    [InlineData(36, 1)]
    [InlineData(107, 2)]
    [InlineData(108, -1)]
    [InlineData(-1, -1)]
    public void KnopOp_vindt_index(int x, int verwacht) => Assert.Equal(verwacht, Titelbalk.KnopOp(x, 108, 3));

    [Fact]
    public void Weergave_tekst_pictogram_of_afkorting()
    {
        Assert.Equal((KnopWeergave.Tekst, "M"), Titelbalk.Weergave(new TitelbalkKnop { Functie = "maximaal", Tekst = " M ", Pictogram = "max" }));
        Assert.Equal((KnopWeergave.Pictogram, "punaise"), Titelbalk.Weergave(new TitelbalkKnop { Functie = "altijd-bovenop", Pictogram = "Punaise" }));
        Assert.Equal((KnopWeergave.Tekst, "CE"), Titelbalk.Weergave(new TitelbalkKnop { Functie = "centreren", Pictogram = "bestaatniet" }));
        Assert.Equal((KnopWeergave.Tekst, "?"), Titelbalk.Weergave(new TitelbalkKnop()));
    }

    [Fact]
    public void Standaard_uit_met_drie_bestaande_functies()
    {
        var inst = new Instellingen();
        Assert.False(inst.Titelbalk.Aan);
        Assert.Equal(new[] { "volgend-scherm", "altijd-bovenop", "over-alle-schermen" }, inst.Titelbalk.Knoppen.Select(k => k.Functie));
        Assert.All(inst.Titelbalk.Knoppen, k => Assert.NotNull(Functies.Zoek(k.Functie)));
        Assert.All(inst.Titelbalk.Knoppen, k => Assert.Equal(KnopWeergave.Pictogram, Titelbalk.Weergave(k).soort));
    }

    [Fact]
    public void Json_rondreis_vervangt_knoppen_en_vult_niet_aan()
    {
        var inst = new Instellingen();
        inst.Titelbalk.Aan = true;
        inst.Titelbalk.Knoppen = new() { new TitelbalkKnop { Functie = "centreren", Tekst = "C" } };
        inst.Titelbalk.NegeerProcessen.Add("notepad.exe");
        var terug = JsonSerializer.Deserialize<Instellingen>(JsonSerializer.Serialize(inst, Instellingen.Json), Instellingen.Json)!;
        Assert.True(terug.Titelbalk.Aan);
        Assert.Single(terug.Titelbalk.Knoppen);
        Assert.Equal("C", terug.Titelbalk.Knoppen[0].Tekst);
        // oud bestand zonder Titelbalk-sectie: standaard (uit, drie knoppen)
        var oud = JsonSerializer.Deserialize<Instellingen>("{\"Sneltoetsen\":[]}", Instellingen.Json)!;
        Assert.False(oud.Titelbalk.Aan);
        Assert.Equal(3, oud.Titelbalk.Knoppen.Count);
    }

    [Fact]
    public void Uitsluitlijst_negeert_hoofdletters_en_exe()
    {
        Assert.True(Titelbalk.IsUitgesloten("Notepad", new[] { "notepad.exe" }));
        Assert.True(Titelbalk.IsUitgesloten("notepad", new[] { " NOTEPAD " }));
        Assert.False(Titelbalk.IsUitgesloten("notepad2", new[] { "notepad" }));
    }

    [Fact]
    public void Ingedrukt_alleen_voor_altijd_bovenop()
    {
        var k = new TitelbalkKnop { Functie = "altijd-bovenop" };
        Assert.True(Titelbalk.IsIngedrukt(k, true));
        Assert.False(Titelbalk.IsIngedrukt(k, false));
        Assert.False(Titelbalk.IsIngedrukt(new TitelbalkKnop { Functie = "volgend-scherm" }, true));
    }

    [Fact]
    public void Drossel_laat_eens_per_interval_door()
    {
        var d = new Drossel(16);
        Assert.Equal(0, d.Wacht(1000));
        d.Gedaan(1000);
        Assert.Equal(16, d.Wacht(1000));
        Assert.Equal(6, d.Wacht(1010));
        Assert.Equal(0, d.Wacht(1016));
    }
}
