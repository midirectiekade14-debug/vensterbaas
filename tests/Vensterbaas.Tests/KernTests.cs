using Vensterbaas.Kern;
using Xunit;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.Tests;

public class GeometrieTests
{
    // Twee schermen naast elkaar: 1920x1080 (taakbalk 40 px) en 2560x1440 rechts ervan.
    private static readonly Rechthoek Werk1 = new(0, 0, 1920, 1040);
    private static readonly Rechthoek Werk2 = new(1920, 0, 2560, 1400);

    [Theory]
    [InlineData(Indeling.LinkerHelft, 0, 0, 960, 1040)]
    [InlineData(Indeling.RechterHelft, 960, 0, 960, 1040)]
    [InlineData(Indeling.OnderHelft, 0, 520, 1920, 520)]
    [InlineData(Indeling.RechtsOnder, 960, 520, 960, 520)]
    [InlineData(Indeling.LinkerDerde, 0, 0, 640, 1040)]
    [InlineData(Indeling.MiddenDerde, 640, 0, 640, 1040)]
    [InlineData(Indeling.RechterTweeDerde, 640, 0, 1280, 1040)]
    [InlineData(Indeling.Maximaal, 0, 0, 1920, 1040)]
    public void Indelen(Indeling i, int l, int b, int w, int h) =>
        Assert.Equal(new Rechthoek(l, b, w, h), Geometrie.Indeel(Werk1, i, new Rechthoek(10, 10, 100, 100)));

    [Fact]
    public void OnevenBreedteLaatGeenGatOver()
    {
        var werk = new Rechthoek(0, 0, 1001, 1000);
        var links = Geometrie.Indeel(werk, Indeling.LinkerHelft, default);
        var rechts = Geometrie.Indeel(werk, Indeling.RechterHelft, default);
        Assert.Equal(links.Rechts, rechts.Links);
        Assert.Equal(werk.Rechts, rechts.Rechts);

        var d1 = Geometrie.Indeel(werk, Indeling.LinkerDerde, default);
        var d2 = Geometrie.Indeel(werk, Indeling.MiddenDerde, default);
        var d3 = Geometrie.Indeel(werk, Indeling.RechterDerde, default);
        Assert.Equal(d1.Rechts, d2.Links);
        Assert.Equal(d2.Rechts, d3.Links);
        Assert.Equal(werk.Rechts, d3.Rechts);
    }

    [Fact]
    public void CentrerenHoudtGrootte() =>
        Assert.Equal(new Rechthoek(660, 320, 600, 400), Geometrie.Indeel(Werk1, Indeling.Centreren, new Rechthoek(5, 5, 600, 400)));

    [Fact]
    public void CentrerenKrimptTeGrootVenster() =>
        Assert.Equal(Werk1, Geometrie.Centreer(Werk1, new Rechthoek(0, 0, 5000, 5000)));

    [Fact]
    public void NaarAnderSchermSchaaltMee()
    {
        var venster = new Rechthoek(0, 0, 960, 520); // linkerbovenkwart
        var uit = Geometrie.NaarAnderWerkgebied(venster, Werk1, Werk2);
        Assert.Equal(new Rechthoek(1920, 0, 1280, 700), uit);
    }

    [Fact]
    public void NaarKleinerSchermBlijftBinnen()
    {
        var venster = new Rechthoek(2000, 100, 2400, 1200);
        var uit = Geometrie.NaarAnderWerkgebied(venster, Werk2, Werk1);
        Assert.True(uit.Links >= Werk1.Links && uit.Rechts <= Werk1.Rechts);
        Assert.True(uit.Boven >= Werk1.Boven && uit.Onder <= Werk1.Onder);
    }

    [Fact]
    public void OmhullendeVanTweeSchermen() =>
        Assert.Equal(new Rechthoek(0, 0, 4480, 1400), Geometrie.Omhullende(new[] { Werk1, Werk2 }));

    [Fact]
    public void MeesteOverlapKiestJuisteScherm()
    {
        var schermen = new[] { Werk1, Werk2 };
        Assert.Equal(1, Geometrie.MeesteOverlap(new Rechthoek(1800, 100, 800, 600), schermen));
        Assert.Equal(0, Geometrie.MeesteOverlap(new Rechthoek(1500, 100, 600, 600), schermen));
        Assert.Equal(1, Geometrie.MeesteOverlap(new Rechthoek(9000, 100, 10, 10), schermen)); // buiten beeld: dichtstbij
    }

    [Theory]
    [InlineData(0, 3, 1, 1)]
    [InlineData(2, 3, 1, 0)]
    [InlineData(0, 3, -1, 2)]
    [InlineData(0, 1, 1, 0)]
    public void RondTellen(int i, int n, int stap, int verwacht) => Assert.Equal(verwacht, Geometrie.Rond(i, n, stap));

    [Fact]
    public void SnaptNaarSchermrand()
    {
        var uit = Geometrie.Snap(new Rechthoek(12, 15, 500, 400), new[] { Werk1 }, Array.Empty<Rechthoek>(), 20);
        Assert.Equal(new Rechthoek(0, 0, 500, 400), uit);
    }

    [Fact]
    public void SnaptNaarRechterOnderrand()
    {
        var uit = Geometrie.Snap(new Rechthoek(1410, 630, 500, 400), new[] { Werk1 }, Array.Empty<Rechthoek>(), 20);
        Assert.Equal(new Rechthoek(1420, 640, 500, 400), uit);
    }

    [Fact]
    public void SnaptNietBuitenDrempel()
    {
        var r = new Rechthoek(100, 100, 500, 400);
        Assert.Equal(r, Geometrie.Snap(r, new[] { Werk1 }, Array.Empty<Rechthoek>(), 20));
    }

    [Fact]
    public void SnaptTegenBuurvenster()
    {
        var buur = new Rechthoek(100, 100, 400, 400);   // rechterrand op 500
        var uit = Geometrie.Snap(new Rechthoek(510, 200, 300, 300), new[] { Werk1 }, new[] { buur }, 20);
        Assert.Equal(500, uit.Links);
    }

    [Fact]
    public void SnaptNietTegenVerreBuur()
    {
        var buur = new Rechthoek(100, 100, 400, 400);
        var r = new Rechthoek(510, 800, 300, 200); // ver onder de buur
        Assert.Equal(510, Geometrie.Snap(r, new[] { Werk1 }, new[] { buur }, 20).Links);
    }
}

public class SneltoetsTests
{
    [Fact]
    public void LeestCombinatie()
    {
        Assert.True(Sneltoets.TryParse("Ctrl+Alt+Left", out var s));
        Assert.Equal(MOD_CONTROL | MOD_ALT, s.Modifiers);
        Assert.Equal(Keys.Left, s.Toets);
    }

    [Fact]
    public void LeestCijferEnWin()
    {
        Assert.True(Sneltoets.TryParse("win + shift + 3", out var s));
        Assert.Equal(MOD_WIN | MOD_SHIFT, s.Modifiers);
        Assert.Equal(Keys.D3, s.Toets);
        Assert.Equal("Shift+Win+3", s.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("Left")]               // geen modifier
    [InlineData("Ctrl+Alt")]           // geen toets
    [InlineData("Ctrl+A+B")]           // twee toetsen
    [InlineData("Ctrl+Bestaatniet")]
    public void WeigertOngeldig(string tekst) => Assert.False(Sneltoets.TryParse(tekst, out _));

    [Fact]
    public void StandaardSneltoetsenZijnGeldigEnUniek()
    {
        var std = Instellingen.Standaard();
        foreach (var k in std.Sneltoetsen)
        {
            Assert.True(Sneltoets.TryParse(k.Toetsen, out _), k.Toetsen);
            Assert.NotNull(Functies.Zoek(k.Functie));
        }
        Assert.Equal(std.Sneltoetsen.Count, std.Sneltoetsen.Select(k => k.Toetsen.ToLowerInvariant()).Distinct().Count());
    }
}

public class ProfielTests
{
    private static VensterPositie Pos(string p, string k, string t) => new(p, k, t, new Rechthoek(1, 2, 3, 4), Toestand.Normaal);

    [Fact]
    public void ExacteTitelWint()
    {
        var levend = new List<(string, string, string)> { ("notepad", "Notepad", "b.txt"), ("notepad", "Notepad", "a.txt") };
        var opgeslagen = new[] { Pos("notepad", "Notepad", "a.txt"), Pos("notepad", "Notepad", "b.txt") };
        var paren = Profielen.Koppel(levend, opgeslagen);
        Assert.Equal(2, paren.Count);
        Assert.Contains(paren, p => p.Levend == 1 && p.Positie.Titel == "a.txt");
        Assert.Contains(paren, p => p.Levend == 0 && p.Positie.Titel == "b.txt");
    }

    [Fact]
    public void ZonderProcesGeenKoppeling()
    {
        var levend = new List<(string, string, string)> { ("chrome", "Chrome_WidgetWin_1", "x") };
        Assert.Empty(Profielen.Koppel(levend, new[] { Pos("firefox", "MozillaWindowClass", "x") }));
    }

    [Fact]
    public void ElkVensterHooguitEenKeer()
    {
        var levend = new List<(string, string, string)> { ("code", "K", "t") };
        var paren = Profielen.Koppel(levend, new[] { Pos("code", "K", "t"), Pos("code", "K", "t") });
        Assert.Single(paren);
    }

    [Fact]
    public void BestandsnaamZonderVerbodenTekens() =>
        Assert.DoesNotContain(':', Path.GetFileName(Profielen.Bestand("werk: 2 schermen")));
}

public class WallpaperTests
{
    [Fact]
    public void VolgendeOpVolgorde()
    {
        var lijst = new[] { "a.jpg", "b.jpg", "c.jpg" };
        Assert.Equal("a.jpg", Wallpaper.Volgende(lijst, null, false, new Random(1)));
        Assert.Equal("c.jpg", Wallpaper.Volgende(lijst, "b.jpg", false, new Random(1)));
        Assert.Equal("a.jpg", Wallpaper.Volgende(lijst, "c.jpg", false, new Random(1)));
    }

    [Fact]
    public void WillekeurigNooitDezelfde()
    {
        var lijst = new[] { "a.jpg", "b.jpg" };
        var rnd = new Random(7);
        for (int i = 0; i < 50; i++) Assert.Equal("b.jpg", Wallpaper.Volgende(lijst, "a.jpg", true, rnd));
    }

    [Fact]
    public void LegeLijstGeeftNull() => Assert.Null(Wallpaper.Volgende(Array.Empty<string>(), null, true, new Random()));
}

public class InstellingenTests
{
    [Fact]
    public void HeenEnTerug()
    {
        var pad = Path.Combine(Path.GetTempPath(), "vb-test-" + Guid.NewGuid() + ".json");
        try
        {
            var a = Instellingen.Standaard();
            a.Snappen.Drempel = 33;
            a.Wallpaper.Schermen.Add(new WallpaperScherm { Scherm = 2, Bron = @"C:\x" });
            a.Bewaar(pad);
            var b = Instellingen.Laad(pad);
            Assert.Equal(33, b.Snappen.Drempel);
            Assert.Equal(@"C:\x", b.Wallpaper.Schermen.Single().Bron);
            Assert.Equal(a.Sneltoetsen.Count, b.Sneltoetsen.Count);
        }
        finally { File.Delete(pad); }
    }

    [Fact]
    public void FunctieIdsUniek() =>
        Assert.Equal(Functies.Alle.Count, Functies.Alle.Select(f => f.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
}
