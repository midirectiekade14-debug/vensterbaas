using System.Text.Json;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public class SchermbeveiligingTests
{
    // Twee schermen naast elkaar, ongelijke hoogte, plus een derde links erboven (fysieke pixels).
    private static readonly List<Rechthoek> Drie = new() { new(-1280, -200, 1280, 1024), new(0, 0, 1920, 1080), new(1920, 0, 2560, 1440) };

    [Theory]
    [InlineData("zwart", BronSoort.Zwart, "")]
    [InlineData("", BronSoort.Zwart, "")]
    [InlineData(null, BronSoort.Zwart, "")]
    [InlineData("onzin", BronSoort.Zwart, "")]
    [InlineData("Diashow: D:\\Foto's ", BronSoort.Diashow, "D:\\Foto's")]
    [InlineData("Mystify.scr", BronSoort.Scr, "Mystify.scr")]
    [InlineData("C:\\Eigen\\Mijn.SCR", BronSoort.Scr, "C:\\Eigen\\Mijn.SCR")]
    public void BronLezen(string? tekst, BronSoort soort, string pad)
    {
        var b = SchermbeveiligingBron.Lees(tekst);
        Assert.Equal(soort, b.Soort);
        Assert.Equal(pad, b.Pad);
        Assert.Equal(b, SchermbeveiligingBron.Lees(b.AlsTekst())); // heen en terug
    }

    [Fact]
    public void ScrPadEnArgumenten()
    {
        Assert.Equal(Path.Combine("C:\\Windows\\System32", "ssText3d.scr"), SchermbeveiligingBron.ScrPad("ssText3d.scr", "C:\\Windows\\System32"));
        Assert.Equal("D:\\x\\a.scr", SchermbeveiligingBron.ScrPad("D:\\x\\a.scr", "C:\\Windows\\System32"));
        Assert.Equal("/p 132456", SchermbeveiligingBron.PreviewArgumenten((IntPtr)132456));
    }

    [Fact]
    public void GespreidIsEenVlakOverAlleSchermen()
    {
        var inst = new SchermbeveiligingInstellingen { Modus = SchermbeveiligingModus.Gespreid, Bron = "Ribbons.scr",
            Schermen = { new() { Scherm = 2, Bron = "zwart" } } };
        var plan = Schermbeveiliging.Plan(inst, Drie);
        var v = Assert.Single(plan);
        Assert.Equal(0, v.Scherm);
        Assert.Equal(Rechthoek.VanRanden(-1280, -200, 4480, 1440), v.Grenzen);
        Assert.Equal(new SchermbeveiligingBron(BronSoort.Scr, "Ribbons.scr"), v.Bron);
    }

    [Fact]
    public void PerSchermEigenBronAndersStandaard()
    {
        var inst = new SchermbeveiligingInstellingen
        {
            Modus = SchermbeveiligingModus.PerScherm, Bron = "diashow:C:\\Foto",
            Schermen = { new() { Scherm = 1, Bron = "Mystify.scr" }, new() { Scherm = 3, Bron = "zwart" }, new() { Scherm = 9, Bron = "Bubbles.scr" } },
        };
        var plan = Schermbeveiliging.Plan(inst, Drie);
        Assert.Equal(new[] { 1, 2, 3 }, plan.Select(p => p.Scherm));
        Assert.Equal(Drie, plan.Select(p => p.Grenzen));
        Assert.Equal(BronSoort.Scr, plan[0].Bron.Soort);
        Assert.Equal(new SchermbeveiligingBron(BronSoort.Diashow, "C:\\Foto"), plan[1].Bron);
        Assert.Equal(BronSoort.Zwart, plan[2].Bron.Soort);
        Assert.Empty(Schermbeveiliging.Plan(inst, new List<Rechthoek>()));
    }

    [Fact]
    public void StandaardUitEnJsonHeenEnTerug()
    {
        var inst = new Instellingen();
        Assert.False(inst.Schermbeveiliging.Aan);
        inst.Schermbeveiliging.Modus = SchermbeveiligingModus.Gespreid;
        inst.Schermbeveiliging.Schermen.Add(new() { Scherm = 2, Bron = "ssText3d.scr" });
        var terug = JsonSerializer.Deserialize<Instellingen>(JsonSerializer.Serialize(inst, Instellingen.Json), Instellingen.Json)!;
        Assert.Equal(SchermbeveiligingModus.Gespreid, terug.Schermbeveiliging.Modus);
        Assert.Equal("ssText3d.scr", terug.Schermbeveiliging.Schermen.Single().Bron);
        Assert.Contains("\"Modus\": \"Gespreid\"", JsonSerializer.Serialize(inst, Instellingen.Json));
        var tekst = JsonSerializer.Deserialize<Instellingen>("{\"Schermbeveiliging\": {\"Aan\": true, \"Modus\": \"PerScherm\"}}", Instellingen.Json)!;
        Assert.True(tekst.Schermbeveiliging.Aan);
        Assert.Equal(SchermbeveiligingModus.PerScherm, tekst.Schermbeveiliging.Modus);
        // Oude instellingen zonder het blok: standaard uit.
        Assert.False(JsonSerializer.Deserialize<Instellingen>("{}", Instellingen.Json)!.Schermbeveiliging.Aan);
    }

    [Theory]
    [InlineData(Schermbeveiliging.QUNS_ACCEPTS_NOTIFICATIONS, true)]
    [InlineData(Schermbeveiliging.QUNS_QUIET_TIME, true)]
    [InlineData(Schermbeveiliging.QUNS_BUSY, false)]
    [InlineData(Schermbeveiliging.QUNS_RUNNING_D3D_FULL_SCREEN, false)]
    [InlineData(Schermbeveiliging.QUNS_PRESENTATION_MODE, false)]
    [InlineData(Schermbeveiliging.QUNS_APP, false)]
    [InlineData(Schermbeveiliging.QUNS_NOT_PRESENT, false)]
    public void VolledigSchermEnPresentatieBlokkeren(int stand, bool mag) =>
        Assert.Equal(mag, Schermbeveiliging.MagStarten(stand, new[] { "explorer" }, Array.Empty<string>()));

    [Fact]
    public void UitsluitlijstMetOfZonderExe()
    {
        var lopend = new[] { "explorer", "VLC", "notepad" };
        Assert.False(Schermbeveiliging.MagStarten(5, lopend, new[] { "vlc.exe" }));
        Assert.False(Schermbeveiliging.MagStarten(5, lopend, new[] { " Notepad " }));
        Assert.True(Schermbeveiliging.MagStarten(5, lopend, new[] { "mpc-hc64.exe", "" }));
    }

    [Fact]
    public void IdleStartEenKeerPerPeriode()
    {
        var idle = new SchermbeveiligingIdle();
        Assert.False(idle.Stap(TimeSpan.FromMinutes(4), 5, loopt: false));
        Assert.True(idle.Stap(TimeSpan.FromMinutes(5), 5, loopt: false));
        // Geblokkeerd (volledig scherm): niet Gestart() gemeld, dus volgende meting opnieuw.
        Assert.True(idle.Stap(TimeSpan.FromMinutes(5.1), 5, loopt: false));
        idle.Gestart();
        Assert.False(idle.Stap(TimeSpan.FromMinutes(6), 5, loopt: false)); // zelfde periode
        Assert.False(idle.Stap(TimeSpan.FromMinutes(7), 5, loopt: true));
        // Invoer: idle zakt, nieuwe periode.
        Assert.False(idle.Stap(TimeSpan.FromSeconds(1), 5, loopt: false));
        Assert.True(idle.Stap(TimeSpan.FromMinutes(5), 5, loopt: false));
        Assert.False(idle.Stap(TimeSpan.FromMinutes(50), 0, loopt: false)); // 0 minuten = nooit
    }

    [Fact]
    public void StopPasBovenDrempel()
    {
        var s = new StopDetector(10, TimeSpan.FromMilliseconds(500));
        s.Begin(TimeSpan.Zero, new Punt(100, 100));
        Assert.False(s.Knop(TimeSpan.FromMilliseconds(100)));          // aanloop
        Assert.False(s.Muis(new Punt(400, 400), TimeSpan.FromMilliseconds(200))); // aanloop: wordt het nieuwe startpunt
        Assert.False(s.Muis(new Punt(410, 390), TimeSpan.FromSeconds(1)));        // precies op de drempel
        Assert.False(s.Muis(new Punt(395, 405), TimeSpan.FromSeconds(1)));
        Assert.True(s.Muis(new Punt(411, 400), TimeSpan.FromSeconds(1)));
        Assert.True(s.Muis(new Punt(400, 389), TimeSpan.FromSeconds(1)));
        Assert.True(s.Knop(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void StopZonderBeginpuntNeemtEersteBeweging()
    {
        var s = new StopDetector(5, TimeSpan.Zero);
        s.Begin(TimeSpan.Zero);
        Assert.False(s.Muis(new Punt(0, 0), TimeSpan.FromSeconds(1)));
        Assert.False(s.Muis(new Punt(5, 5), TimeSpan.FromSeconds(1)));
        Assert.True(s.Muis(new Punt(-6, 0), TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void ScrBestandenZonderScrnsave()
    {
        var map = Path.Combine(Path.GetTempPath(), "vb-scr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(map);
        try
        {
            foreach (var n in new[] { "b.scr", "A.scr", "scrnsave.scr", "c.exe" }) File.WriteAllText(Path.Combine(map, n), "");
            Assert.Equal(new[] { "A.scr", "b.scr" }, Schermbeveiliging.ScrBestanden(map));
            Assert.Empty(Schermbeveiliging.ScrBestanden(Path.Combine(map, "bestaat-niet")));
        }
        finally { Directory.Delete(map, true); }
    }
}
