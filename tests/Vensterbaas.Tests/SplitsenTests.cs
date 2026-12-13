using System.Text.Json;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public class SplitsenTests
{
    // Twee nepschermen: links 1920x1080 met taakbalk (hoofdscherm), rechts 2560x1440 op 150% zonder taakbalk.
    private static readonly IReadOnlyList<Scherm> Fysiek = new[]
    {
        new Scherm(1, (IntPtr)11, @"\\.\DISPLAY1", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true),
        new Scherm(2, (IntPtr)22, @"\\.\DISPLAY2", new(1920, 0, 2560, 1440), new(1920, 0, 2560, 1440), false),
    };

    private static SplitsInstellingen Met(string apparaat, List<SplitsDeel> delen) =>
        new() { Schermen = { [apparaat] = delen } };

    [Fact]
    public void TweeKolommen_HelftenZonderGat()
    {
        var d = Splitsen.Delen(new Rechthoek(0, 0, 1920, 1040), Splitsen.Kolommen(2));
        Assert.Equal(new[] { new Rechthoek(0, 0, 960, 1040), new Rechthoek(960, 0, 960, 1040) }, d);
    }

    [Fact]
    public void DrieKolommen_OnevenBreedte_SluitenPreciesAan()
    {
        var d = Splitsen.Delen(new Rechthoek(0, 0, 1000, 800), Splitsen.Kolommen(3));
        Assert.Equal(3, d.Count);
        Assert.Equal(0, d[0].Links);
        Assert.Equal(d[0].Rechts, d[1].Links);
        Assert.Equal(d[1].Rechts, d[2].Links);
        Assert.Equal(1000, d[2].Rechts);
        Assert.All(d, r => Assert.InRange(r.Breedte, 333, 334));
    }

    [Fact]
    public void DrieKolommen_1920_Elk640()
    {
        var d = Splitsen.Delen(new Rechthoek(0, 0, 1920, 1080), Splitsen.Kolommen(3));
        Assert.All(d, r => Assert.Equal(640, r.Breedte));
    }

    [Fact]
    public void Raster2x2_InLeesvolgorde()
    {
        var d = Splitsen.Delen(new Rechthoek(0, 0, 1920, 1080), Splitsen.Raster(2, 2));
        Assert.Equal(new[]
        {
            new Rechthoek(0, 0, 960, 540), new Rechthoek(960, 0, 960, 540),
            new Rechthoek(0, 540, 960, 540), new Rechthoek(960, 540, 960, 540),
        }, d);
    }

    [Fact]
    public void Percentages_WordenGenormaliseerd()
    {
        var d = Splitsen.Delen(new Rechthoek(0, 0, 2000, 1000), Splitsen.Percentages(25, 50, 25));
        Assert.Equal(new[] { 500, 1000, 500 }, d.Select(r => r.Breedte));
        var d2 = Splitsen.Delen(new Rechthoek(0, 0, 2000, 1000), Splitsen.Percentages(1, 3)); // som niet 100
        Assert.Equal(new[] { 500, 1500 }, d2.Select(r => r.Breedte));
    }

    [Fact]
    public void Dpi150_NegatieveCoordinaten_GeenGatenEnTotaalKlopt()
    {
        // Scherm links van het hoofdscherm op 150%: fysieke 2560x1392 werkgebied vanaf x = -2560.
        var werk = new Rechthoek(-2560, -100, 2560, 1392);
        var d = Splitsen.Delen(werk, Splitsen.Percentages(33.3, 33.3, 33.4));
        Assert.Equal(werk.Links, d[0].Links);
        Assert.Equal(d[0].Rechts, d[1].Links);
        Assert.Equal(d[1].Rechts, d[2].Links);
        Assert.Equal(werk.Rechts, d[2].Rechts);
        Assert.Equal(werk.Breedte, d.Sum(r => r.Breedte));
        Assert.All(d, r => { Assert.Equal(-100, r.Boven); Assert.Equal(1392, r.Hoogte); });
    }

    [Fact]
    public void OngeldigeOfTeWeinigDelen_GevenHeelGebied()
    {
        var werk = new Rechthoek(0, 0, 1920, 1080);
        Assert.Equal(new[] { werk }, Splitsen.Delen(werk, null));
        Assert.Equal(new[] { werk }, Splitsen.Delen(werk, new List<SplitsDeel>()));
        Assert.Equal(new[] { werk }, Splitsen.Delen(werk, new List<SplitsDeel> { new(0, 0, 1, 1) }));
        // Leeg en NaN vallen weg, buiten 0..1 wordt geklemd.
        var d = Splitsen.Delen(werk, new List<SplitsDeel> { new(0, 0, 0, 1), new(double.NaN, 0, 0.5, 1), new(-0.5, 0, 1, 1), new(0.5, 0, 0.9, 1) });
        Assert.Equal(new[] { new Rechthoek(0, 0, 960, 1080), new Rechthoek(960, 0, 960, 1080) }, d);
    }

    [Fact]
    public void Virtueel_ZonderSplitsing_GelijkAanFysiek()
    {
        Assert.Equal(Fysiek, Splitsen.Virtueel(Fysiek, null));
        Assert.Equal(Fysiek, Splitsen.Virtueel(Fysiek, new SplitsInstellingen()));
    }

    [Fact]
    public void Virtueel_NummeringDoorlopend()
    {
        var v = Splitsen.Virtueel(Fysiek, Met(@"\\.\DISPLAY1", Splitsen.Kolommen(2)));
        Assert.Equal(new[] { 1, 2, 3 }, v.Select(s => s.Nummer));
        Assert.Equal(new[] { 1, 2, 0 }, v.Select(s => s.Deel));
        Assert.Equal(new Rechthoek(0, 0, 960, 1040), v[0].Werkgebied);
        Assert.Equal(new Rechthoek(960, 0, 960, 1080), v[1].Grenzen); // grenzen volgen het hele scherm
        Assert.Equal((IntPtr)11, v[1].Handle);
        Assert.Equal(Fysiek[1].Werkgebied, v[2].Werkgebied);
    }

    [Fact]
    public void Virtueel_2x2_LinksBovenNaarRechtsOnder()
    {
        var v = Splitsen.Virtueel(Fysiek, Met(@"\\.\DISPLAY2", Splitsen.Raster(2, 2)));
        Assert.Equal(5, v.Count);
        Assert.Equal(new Rechthoek(1920, 0, 1280, 720), v[1].Werkgebied);
        Assert.Equal(new Rechthoek(3200, 0, 1280, 720), v[2].Werkgebied);
        Assert.Equal(new Rechthoek(1920, 720, 1280, 720), v[3].Werkgebied);
        Assert.Equal(new Rechthoek(3200, 720, 1280, 720), v[4].Werkgebied);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, v.Select(s => s.Nummer));
    }

    [Fact]
    public void Virtueel_OngeordendeDelen_TochLeesvolgorde()
    {
        // Rechterkolom eerst opgegeven, en in twee rijen: leesvolgorde = links, rechtsboven, rechtsonder.
        var delen = new List<SplitsDeel> { new(0.5, 0.5, 0.5, 0.5), new(0.5, 0, 0.5, 0.5), new(0, 0, 0.5, 1) };
        var v = Splitsen.Virtueel(Fysiek, Met(@"\\.\DISPLAY2", delen));
        Assert.Equal(new[] { 1920, 3200, 3200 }, v.Skip(1).Select(s => s.Werkgebied.Links));
        Assert.Equal(new[] { 0, 0, 720 }, v.Skip(1).Select(s => s.Werkgebied.Boven));
    }

    [Fact]
    public void PuntNaarDeel_BinnenRandEnBuiten()
    {
        var d = Splitsen.Delen(new Rechthoek(0, 0, 1920, 1080), Splitsen.Kolommen(2));
        Assert.Equal(0, Splitsen.PuntNaarDeel(new Punt(959, 500), d));
        Assert.Equal(1, Splitsen.PuntNaarDeel(new Punt(960, 500), d)); // rechterrand hoort bij het volgende deel
        Assert.Equal(0, Splitsen.PuntNaarDeel(new Punt(-50, 2000), d)); // buiten: dichtstbijzijnde
        Assert.Equal(1, Splitsen.PuntNaarDeel(new Punt(5000, 10), d));
        Assert.Equal(-1, Splitsen.PuntNaarDeel(new Punt(0, 0), new List<Rechthoek>()));
    }

    [Fact]
    public void Scheidingslijnen_AlleenInterneRanden()
    {
        var v = Splitsen.Virtueel(Fysiek, Met(@"\\.\DISPLAY2", Splitsen.Raster(2, 2)));
        var lijnen = Splitsen.Scheidingslijnen(v, 2);
        Assert.Equal(4, lijnen.Count); // twee halve verticale + twee halve horizontale stroken
        Assert.All(lijnen.Where(l => l.Breedte == 2), l => Assert.Equal(3199, l.Links));
        Assert.All(lijnen.Where(l => l.Hoogte == 2), l => Assert.Equal(719, l.Boven));
        Assert.Empty(Splitsen.Scheidingslijnen(Fysiek, 2));
    }

    [Fact]
    public void Instellingen_JsonHeenEnTerug()
    {
        var inst = new Instellingen { Splitsen = Met(@"\\.\DISPLAY1", Splitsen.Kolommen(3)) };
        inst.Splitsen.MaximaliserenInDeel = true;
        var terug = JsonSerializer.Deserialize<Instellingen>(JsonSerializer.Serialize(inst, Instellingen.Json), Instellingen.Json)!;
        Assert.True(terug.Splitsen.MaximaliserenInDeel);
        Assert.False(terug.Splitsen.Scheidingslijnen);
        var d = Splitsen.Delen(new Rechthoek(0, 0, 1920, 1080), terug.Splitsen.Schermen[@"\\.\DISPLAY1"]);
        Assert.Equal(3, d.Count);
        Assert.False(new Instellingen().Splitsen.MaximaliserenInDeel); // standaard uit
    }
}
