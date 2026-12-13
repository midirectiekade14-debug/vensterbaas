using System.Text.Json;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public class IconenTests
{
    private static readonly List<Rechthoek> Een = new() { new(0, 0, 1920, 1080) };
    private static readonly List<Rechthoek> Twee = new() { new(0, 0, 1920, 1080), new(1920, 0, 2560, 1440) };

    private static IconPositie Ic(string naam, int x, int y) => new(naam, new Punt(x, y));

    [Fact]
    public void Koppel_OpNaam_ZonderHoofdletters()
    {
        var plan = Iconen.Koppel(new[] { "Prullenbak", "deze pc" }, new[] { Ic("Deze PC", 10, 20), Ic("Prullenbak", 30, 40) });
        Assert.Equal(new[] { (0, new Punt(30, 40)), (1, new Punt(10, 20)) }, plan.Zetten.OrderBy(z => z.Index));
        Assert.Equal(0, plan.Nieuw);
        Assert.Equal(0, plan.Ontbrekend);
    }

    [Fact]
    public void Koppel_TeltNieuwEnOntbrekend()
    {
        var plan = Iconen.Koppel(new[] { "A", "Nieuw1", "B", "Nieuw2" }, new[] { Ic("A", 1, 1), Ic("B", 2, 2), Ic("Weg", 3, 3) });
        Assert.Equal(new[] { 0, 2 }, plan.Zetten.Select(z => z.Index));
        Assert.Equal(2, plan.Nieuw);
        Assert.Equal(1, plan.Ontbrekend);
    }

    [Fact]
    public void Koppel_DubbeleNamen_InVolgorde()
    {
        var plan = Iconen.Koppel(new[] { "Snelkoppeling", "Snelkoppeling", "Snelkoppeling" },
            new[] { Ic("Snelkoppeling", 1, 1), Ic("Snelkoppeling", 2, 2) });
        Assert.Equal(new[] { (0, new Punt(1, 1)), (1, new Punt(2, 2)) }, plan.Zetten);
        Assert.Equal(1, plan.Nieuw);
        Assert.Equal(0, plan.Ontbrekend);
    }

    [Fact]
    public void Koppel_LegeLijsten()
    {
        var plan = Iconen.Koppel(Array.Empty<string>(), Array.Empty<IconPositie>());
        Assert.Empty(plan.Zetten);
        Assert.Equal(0, plan.Nieuw + plan.Ontbrekend);
    }

    [Fact]
    public void Schaal_GelijkeIndeling_Ongewijzigd()
    {
        var p = new Punt(2500, 700);
        Assert.Equal(p, Iconen.Schaal(p, Twee, Twee.ToList()));
    }

    [Fact]
    public void Schaal_AnderFormaat_Relatief()
    {
        // Scherm 2 van 2560x1440 naar 1280x720: midden blijft midden.
        var oud = Twee;
        var nieuw = new List<Rechthoek> { new(0, 0, 1920, 1080), new(1920, 0, 1280, 720) };
        Assert.Equal(new Punt(1920 + 640, 360), Iconen.Schaal(new Punt(1920 + 1280, 720), oud, nieuw));
        // Op scherm 1 verandert niets aan het formaat: pixelgetrouw.
        Assert.Equal(new Punt(100, 200), Iconen.Schaal(new Punt(100, 200), oud, nieuw));
    }

    [Fact]
    public void Schaal_SchermVerschoven_SchuiftMee()
    {
        // Scherm 2 staat nu links van scherm 1 (volgorde blijft van links naar rechts).
        var nieuw = new List<Rechthoek> { new(-2560, 0, 2560, 1440), new(0, 0, 1920, 1080) };
        // Icoon op oud scherm 1 (index 0, 1920x1080) gaat naar nieuw index 0 (2560x1440): relatief.
        Assert.Equal(new Punt(-2560 + 1280, 720), Iconen.Schaal(new Punt(960, 540), Twee, nieuw));
        // Zelfde formaat, ander nummer: alleen verschuiven.
        var verschoven = new List<Rechthoek> { new(0, 0, 1920, 1080), new(1920, 360, 2560, 1440) };
        Assert.Equal(new Punt(2000, 360 + 50), Iconen.Schaal(new Punt(2000, 50), Twee, verschoven));
    }

    [Fact]
    public void Schaal_SchermWeg_NaarLaatsteScherm_BinnenGrenzen()
    {
        var p = Iconen.Schaal(new Punt(1920 + 2559, 1439), Twee, Een);
        Assert.InRange(p.X, 0, 1919);
        Assert.InRange(p.Y, 0, 1079);
        Assert.Equal(new Punt(1919, 1079), p);
    }

    [Fact]
    public void SchermVan_BuitenAlleSchermen_Dichtstbijzijnde()
    {
        Assert.Equal(1, Iconen.SchermVan(new Punt(5000, 100), Twee));
        Assert.Equal(0, Iconen.SchermVan(new Punt(-50, 2000), Twee));
        Assert.Equal(1, Iconen.SchermVan(new Punt(1920, 0), Twee)); // rand hoort bij het rechter scherm
    }

    [Fact]
    public void Plan_KoppeltEnSchaalt()
    {
        var profiel = new IconenProfiel("p", DateTime.Now, Twee, new List<IconPositie> { Ic("A", 1920 + 1280, 720), Ic("Weg", 0, 0) });
        var nieuw = new List<Rechthoek> { new(0, 0, 1920, 1080), new(1920, 0, 1280, 720) };
        var plan = Iconen.Plan(profiel, new[] { "B", "A" }, nieuw);
        Assert.Equal(new[] { (1, new Punt(1920 + 640, 360)) }, plan.Zetten);
        Assert.Equal(1, plan.Nieuw);
        Assert.Equal(1, plan.Ontbrekend);
    }

    [Fact]
    public void Profiel_JsonHeenEnTerug()
    {
        var p = new IconenProfiel("x", new DateTime(2026, 12, 13, 10, 0, 0), Twee, new List<IconPositie> { Ic("Prullenbak", 12, 34) });
        var terug = JsonSerializer.Deserialize<IconenProfiel>(JsonSerializer.Serialize(p, Instellingen.Json), Instellingen.Json)!;
        Assert.Equal(p.Schermen, terug.Schermen);
        Assert.Equal(p.Iconen, terug.Iconen);
    }

    [Fact]
    public void Bewaar_En_Laad_InIconenMap()
    {
        var map = Path.Combine(Path.GetTempPath(), "vb-iconen-" + Guid.NewGuid().ToString("N"));
        var oud = Environment.GetEnvironmentVariable("VENSTERBAAS_MAP");
        Environment.SetEnvironmentVariable("VENSTERBAAS_MAP", map);
        try
        {
            Iconen.Bewaar(new IconenProfiel("na/ontkoppelen", DateTime.Now, Een, new List<IconPositie> { Ic("A", 1, 2) }));
            Assert.True(File.Exists(Path.Combine(map, "iconen", "na_ontkoppelen.json")));
            Assert.Equal(new[] { "na_ontkoppelen" }, Iconen.Namen());
            Assert.Equal(new Punt(1, 2), Iconen.Laad("na_ontkoppelen")!.Iconen[0].Positie);
        }
        finally
        {
            Environment.SetEnvironmentVariable("VENSTERBAAS_MAP", oud);
            try { Directory.Delete(map, true); } catch { }
        }
    }
}
