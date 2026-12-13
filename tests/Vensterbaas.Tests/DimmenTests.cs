using System.Text.Json;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public class DimmenTests
{
    // Twee schermen: 1920x1080 links, 2560x1440 rechts ervan.
    private static readonly Rechthoek S1 = new(0, 0, 1920, 1080);
    private static readonly Rechthoek S2 = new(1920, 0, 2560, 1440);
    private static readonly Rechthoek[] Schermen = { S1, S2 };

    [Theory]
    [InlineData(0, 0)]
    [InlineData(50, 128)]
    [InlineData(90, 230)]
    [InlineData(100, 230)] // begrensd op 90%
    [InlineData(-5, 0)]
    public void AlphaUitProcent(int procent, byte verwacht) => Assert.Equal(verwacht, Dimmen.Alpha(procent));

    [Theory]
    [InlineData("#000000", 0, 0, 0)]
    [InlineData("#FF8000", 255, 128, 0)]
    [InlineData("102030", 16, 32, 48)]
    [InlineData("rood", 0, 0, 0)]
    [InlineData(null, 0, 0, 0)]
    public void KleurLezen(string? tekst, byte r, byte g, byte b) => Assert.Equal((r, g, b), Dimmen.Kleur(tekst));

    [Fact]
    public void UitDimtNiets() =>
        Assert.Empty(Dimmen.Plan(DimStand.Uit, Schermen, 1, new Rechthoek(100, 100, 500, 400)));

    [Fact]
    public void ZonderActiefVensterNiets() =>
        Assert.Empty(Dimmen.Plan(DimStand.AllesBehalveActief, Schermen, null, null));

    [Fact]
    public void InactieveSchermenDimtAlleenAnderScherm()
    {
        var plan = Dimmen.Plan(DimStand.InactieveSchermen, Schermen, 2, new Rechthoek(2000, 100, 800, 600));
        var vlak = Assert.Single(plan);
        Assert.Equal(new DimVlak(1, S1, null), vlak);
    }

    [Fact]
    public void InactieveSchermenMetEenSchermDimtNiets() =>
        Assert.Empty(Dimmen.Plan(DimStand.InactieveSchermen, new[] { S1 }, 1, new Rechthoek(10, 10, 100, 100)));

    [Fact]
    public void AllesBehalveActiefMaaktGatInEigenCoordinaten()
    {
        var plan = Dimmen.Plan(DimStand.AllesBehalveActief, Schermen, 2, new Rechthoek(2000, 100, 800, 600));
        Assert.Equal(2, plan.Count);
        Assert.Equal(new DimVlak(1, S1, null), plan[0]);
        Assert.Equal(new DimVlak(2, S2, new Rechthoek(80, 100, 800, 600)), plan[1]);
    }

    [Fact]
    public void VensterOverTweeSchermenGeeftTweeGaten()
    {
        var plan = Dimmen.Plan(DimStand.AllesBehalveActief, Schermen, 1, new Rechthoek(1700, 200, 500, 300));
        Assert.Equal(new Rechthoek(1700, 200, 220, 300), plan[0].Gat);
        Assert.Equal(new Rechthoek(0, 200, 280, 300), plan[1].Gat);
    }

    [Fact]
    public void GatWordtAanSchermrandGeknipt()
    {
        // Venster dat links en boven buiten beeld valt en 8 px over de rand naar scherm 2 steekt.
        var plan = Dimmen.Plan(DimStand.AllesBehalveActief, Schermen, 1, new Rechthoek(-8, -8, 1936, 1056));
        Assert.Equal(new Rechthoek(0, 0, 1920, 1048), plan[0].Gat);
        Assert.Equal(new Rechthoek(0, 0, 8, 1048), plan[1].Gat);
    }

    [Fact]
    public void Doorsnede()
    {
        Assert.Equal(new Rechthoek(50, 50, 50, 50), Dimmen.Doorsnede(new(0, 0, 100, 100), new(50, 50, 100, 100)));
        Assert.Null(Dimmen.Doorsnede(new(0, 0, 100, 100), new(100, 0, 50, 50))); // raken alleen aan de rand
    }

    [Fact]
    public void VormZonderGatIsHeleVlak()
    {
        var vlak = new Rechthoek(0, 0, 1920, 1080);
        Assert.Equal(new[] { vlak }, Dimmen.VormMetGat(vlak, null));
    }

    [Fact]
    public void VormMetGatDektPreciesVlakMinGat()
    {
        var vlak = new Rechthoek(0, 0, 200, 100);
        var gat = new Rechthoek(50, 20, 80, 30);
        var stukken = Dimmen.VormMetGat(vlak, gat);
        Assert.Equal(4, stukken.Count);
        Assert.Equal(200L * 100 - 80 * 30, stukken.Sum(s => (long)s.Breedte * s.Hoogte));
        for (int i = 0; i < stukken.Count; i++)
            for (int j = i + 1; j < stukken.Count; j++)
                Assert.Equal(0, stukken[i].Overlap(stukken[j]));
        Assert.All(stukken, s => Assert.Equal(0, s.Overlap(gat)));
        // Steekproef: punten in het gat vallen buiten de vorm, punten erbuiten erin.
        Assert.DoesNotContain(stukken, s => s.Bevat(60, 30));
        Assert.Contains(stukken, s => s.Bevat(10, 10));
        Assert.Contains(stukken, s => s.Bevat(199, 99));
    }

    [Fact]
    public void GatTegenDeRandGeeftMinderStukken()
    {
        var vlak = new Rechthoek(0, 0, 200, 100);
        var stukken = Dimmen.VormMetGat(vlak, new Rechthoek(0, 0, 100, 100)); // linkerhelft open
        Assert.Equal(new[] { new Rechthoek(100, 0, 100, 100) }, stukken);
    }

    [Fact]
    public void GatOverHeleVlakLaatNietsOver() =>
        Assert.Empty(Dimmen.VormMetGat(new(0, 0, 200, 100), new Rechthoek(-10, -10, 300, 300)));

    [Fact]
    public void InstellingenStandaardUitEnLeesbaar()
    {
        var std = Instellingen.Standaard();
        Assert.Equal(DimStand.Uit, std.Dimmen.Stand);
        Assert.Equal("#000000", std.Dimmen.Kleur);
        std.Dimmen.Stand = DimStand.InactieveSchermen;
        var json = JsonSerializer.Serialize(std, Instellingen.Json);
        Assert.Contains("\"InactieveSchermen\"", json);
        var terug = JsonSerializer.Deserialize<Instellingen>(json, Instellingen.Json)!;
        Assert.Equal(DimStand.InactieveSchermen, terug.Dimmen.Stand);
    }
}
