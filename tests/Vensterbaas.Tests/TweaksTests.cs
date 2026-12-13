using System.Drawing;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

/// <summary>Register in het geheugen; raakt nooit het echte register.</summary>
internal sealed class NepRegister : IRegister
{
    public readonly Dictionary<string, Dictionary<string, (object Waarde, RegisterSoort Soort)>> Sleutels = new(StringComparer.OrdinalIgnoreCase);

    public void MaakSleutel(string pad)
    {
        for (string? p = pad; p is not null && p.Contains('\\'); p = p.LastIndexOf('\\') is var i && i > 0 ? p[..i] : null)
            if (!Sleutels.ContainsKey(p)) Sleutels[p] = new(StringComparer.OrdinalIgnoreCase);
    }

    public bool SleutelBestaat(string pad) => Sleutels.ContainsKey(pad);
    public object? Lees(string pad, string naam) => Sleutels.TryGetValue(pad, out var k) && k.TryGetValue(naam, out var w) ? w.Waarde : null;
    public void Zet(string pad, string naam, object waarde, RegisterSoort soort) { MaakSleutel(pad); Sleutels[pad][naam] = (waarde, soort); }
    public void WisWaarde(string pad, string naam) { if (Sleutels.TryGetValue(pad, out var k)) k.Remove(naam); }
    public bool WisSleutelAlsLeeg(string pad)
    {
        if (!Sleutels.TryGetValue(pad, out var k) || k.Count > 0) return false;
        if (Sleutels.Keys.Any(s => s.StartsWith(pad + "\\", StringComparison.OrdinalIgnoreCase))) return false;
        return Sleutels.Remove(pad);
    }

    /// <summary>Momentopname om "precies zoals vroeger" te kunnen toetsen.</summary>
    public string Foto() => string.Join("|", Sleutels.OrderBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
        .Select(s => s.Key.ToLowerInvariant() + "{" + string.Join(",", s.Value.OrderBy(v => v.Key).Select(v => $"{v.Key}={v.Value.Waarde}:{v.Value.Soort}")) + "}"));
}

public class TweaksTests
{
    private static NepRegister Basis()
    {
        var r = new NepRegister();
        r.MaakSleutel(@"HKCU\Software\Classes\CLSID\{00000000-bestaand}");
        r.MaakSleutel(@"HKLM\SOFTWARE\Policies\Microsoft\Windows");
        return r;
    }

    [Fact]
    public void KlassiekContextmenu_AanUitEnTerugzetten()
    {
        var reg = Basis();
        var voor = reg.Foto();
        var terug = new TerugzetBestand();
        var t = Tweaks.Contextmenu;

        Assert.False(t.Lees(reg));
        t.Zet(reg, true, terug);
        Assert.True(t.Lees(reg));
        Assert.Equal("", reg.Lees(KlassiekContextmenu.Clsid + @"\InprocServer32", ""));

        t.Zet(reg, false, terug);
        Assert.False(t.Lees(reg));
        Assert.Equal(voor, reg.Foto()); // uit ruimt de aangemaakte sleutels op

        t.Zet(reg, true, terug);
        var gedaan = terug.ZetTerug(reg);
        Assert.Single(gedaan);
        Assert.Equal(voor, reg.Foto());
        Assert.Empty(terug.Register);
    }

    [Fact]
    public void VergrendelschermOverslaan_AanUitEnTerugzetten()
    {
        var reg = Basis();
        var voor = reg.Foto();
        var terug = new TerugzetBestand();
        var t = Tweaks.GeenVergrendelscherm;
        Assert.True(t.VraagtBeheerder);
        Assert.False(Tweaks.Contextmenu.VraagtBeheerder);

        t.Zet(reg, true, terug);
        Assert.True(t.Lees(reg));
        Assert.Equal(1, reg.Lees(VergrendelschermOverslaan.Sleutel, "NoLockScreen"));
        t.Zet(reg, false, terug);
        Assert.False(t.Lees(reg));
        t.Zet(reg, true, terug);
        terug.ZetTerug(reg, t.Id);
        Assert.Equal(voor, reg.Foto());
    }

    [Fact]
    public void Terugzetten_HerstelOorspronkelijkeWaarde_NietDeTussenstand()
    {
        var reg = Basis();
        reg.Zet(VergrendelschermOverslaan.Sleutel, "NoLockScreen", 0, RegisterSoort.Dword);
        reg.Zet(VergrendelschermOverslaan.Sleutel, "Anders", "blijft", RegisterSoort.Tekst);
        var voor = reg.Foto();
        var terug = new TerugzetBestand();

        Tweaks.GeenVergrendelscherm.Zet(reg, true, terug);
        Tweaks.GeenVergrendelscherm.Zet(reg, false, terug); // tussenstand: waarde weg
        Tweaks.GeenVergrendelscherm.Zet(reg, true, terug);
        Assert.Single(terug.Register);
        terug.ZetTerug(reg);
        Assert.Equal(voor, reg.Foto());
        Assert.Equal(0, reg.Lees(VergrendelschermOverslaan.Sleutel, "NoLockScreen"));
    }

    [Fact]
    public void Uitzetten_WistGeenSleutelMetAndereWaarden()
    {
        var reg = Basis();
        reg.Zet(KlassiekContextmenu.Clsid, "IetsVanIemandAnders", "x", RegisterSoort.Tekst);
        var terug = new TerugzetBestand();
        Tweaks.Contextmenu.Zet(reg, true, terug);
        Tweaks.Contextmenu.Zet(reg, false, terug);
        Assert.True(reg.SleutelBestaat(KlassiekContextmenu.Clsid));
        Assert.False(reg.SleutelBestaat(KlassiekContextmenu.Clsid + @"\InprocServer32"));
        Assert.Equal("x", reg.Lees(KlassiekContextmenu.Clsid, "IetsVanIemandAnders"));
    }

    [Fact]
    public void WinX_AanUitEnTerugzetten()
    {
        var inst = new TweakInstellingen();
        var terug = new TerugzetBestand();
        Assert.False(WinXOpMuis.Lees(inst));
        Tweaks.WinX.Zet(inst, true, terug);
        Assert.True(WinXOpMuis.Lees(inst));
        Tweaks.WinX.Zet(inst, false, terug);
        Tweaks.WinX.Zet(inst, true, terug);
        Assert.False(terug.Eigen[Tweaks.WinX.Id]); // oorspronkelijke stand bewaard
        Assert.Empty(Tweaks.WinX.Raakt);
        Assert.True(Sneltoets.TryParse(inst.WinXSneltoets, out _));
        Assert.All(Tweaks.WinXMenu, i => Assert.True(i.Tekst == "-" || i.Programma.Length > 0));
    }

    [Fact]
    public void ElkeRegistertweak_NoemtPreciesZijnWaarden()
    {
        Assert.Equal(new[] { new RegisterPlek(KlassiekContextmenu.Clsid + @"\InprocServer32", "", RegisterSoort.Tekst) }, Tweaks.Contextmenu.Raakt);
        Assert.Equal(@"HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", Tweaks.Contextmenu.Raakt[0].Pad);
        Assert.Equal(new[] { new RegisterPlek(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization", "NoLockScreen", RegisterSoort.Dword) }, Tweaks.GeenVergrendelscherm.Raakt);
        Assert.True(Tweaks.Contextmenu.VraagtVerkennerHerstart);
    }

    [Fact]
    public void Terugzetbestand_OverleeftOpslaanEnLaden_EnVerhoogdHulpproces()
    {
        string map = Path.Combine(Path.GetTempPath(), "vb-tweaks-" + Guid.NewGuid().ToString("N"));
        string bestand = Path.Combine(map, "tweaks-terugzet.json");
        try
        {
            var reg = Basis();
            var voor = reg.Foto();
            Assert.Equal(0, Tweaks.VoerVerhoogdUit(reg, Tweaks.GeenVergrendelscherm.Id, "aan", bestand));
            Assert.True(Tweaks.GeenVergrendelscherm.Lees(reg));
            var geladen = TerugzetBestand.Laad(bestand);
            Assert.Single(geladen.Register);
            Assert.False(geladen.Register[0].Bestond);
            Assert.Contains(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization", geladen.Register[0].NieuweSleutels);

            Assert.Equal(0, Tweaks.VoerVerhoogdUit(reg, Tweaks.GeenVergrendelscherm.Id, "terug", bestand));
            Assert.Equal(voor, reg.Foto());
            Assert.Empty(TerugzetBestand.Laad(bestand).Register);
            Assert.Equal(2, Tweaks.VoerVerhoogdUit(reg, "bestaat-niet", "aan", bestand));
            Assert.Equal(2, Tweaks.VoerVerhoogdUit(reg, Tweaks.GeenVergrendelscherm.Id, "verkeerd", bestand));
            Assert.Contains("--verhoogd-tweak vergrendelscherm-overslaan aan", Tweaks.VerhoogdeArgumenten(Tweaks.GeenVergrendelscherm.Id, "aan", bestand));
        }
        finally { if (Directory.Exists(map)) Directory.Delete(map, true); }
    }

    [Fact]
    public void AlleenLezenRegister_WeigertSchrijven()
    {
        var r = new AlleenLezenRegister(Basis());
        Assert.False(Tweaks.Contextmenu.Lees(r));
        Assert.Throws<InvalidOperationException>(() => Tweaks.Contextmenu.Zet(r, true, new TerugzetBestand()));
    }
}

public class VergrendelschermTests
{
    /// <summary>8x4: linkerhelft rood, rechterhelft blauw.</summary>
    private static Bitmap Testbeeld()
    {
        var b = new Bitmap(8, 4);
        for (int x = 0; x < 8; x++) for (int y = 0; y < 4; y++) b.SetPixel(x, y, x < 4 ? Color.FromArgb(200, 40, 40) : Color.FromArgb(40, 40, 200));
        return b;
    }

    private static void Ongeveer(int verwacht, int echt, int marge = 3) => Assert.InRange(echt, verwacht - marge, verwacht + marge);

    [Fact]
    public void Plaatsing_VullenEnPassen()
    {
        Assert.Equal(new Rectangle(-2, 0, 8, 4), Vergrendelscherm.Plaatsing(new Size(8, 4), new Size(4, 4), VergrendelPositie.Vullen));
        Assert.Equal(new Rectangle(0, 1, 4, 2), Vergrendelscherm.Plaatsing(new Size(8, 4), new Size(4, 4), VergrendelPositie.Passen));
        Assert.Equal(new Rectangle(0, -270, 1920, 1620), Vergrendelscherm.Plaatsing(new Size(1600, 1350), new Size(1920, 1080), VergrendelPositie.Vullen));
    }

    [Fact]
    public void Vullen_SnijdtHetMiddenUit()
    {
        using var bron = Testbeeld();
        using var uit = Vergrendelscherm.Bewerk(bron, new Size(4, 4), VergrendelPositie.Vullen, VergrendelKleur.Geen);
        Assert.Equal(new Size(4, 4), uit.Size);
        for (int y = 0; y < 4; y++)
        {
            Ongeveer(200, uit.GetPixel(0, y).R); Ongeveer(40, uit.GetPixel(0, y).B);
            Ongeveer(40, uit.GetPixel(3, y).R); Ongeveer(200, uit.GetPixel(3, y).B);
        }
    }

    [Fact]
    public void Passen_LaatZwarteRandenBovenEnOnder()
    {
        using var bron = Testbeeld();
        using var uit = Vergrendelscherm.Bewerk(bron, new Size(4, 4), VergrendelPositie.Passen, VergrendelKleur.Geen);
        for (int x = 0; x < 4; x++)
        {
            Assert.Equal(Color.Black.ToArgb(), uit.GetPixel(x, 0).ToArgb());
            Assert.Equal(Color.Black.ToArgb(), uit.GetPixel(x, 3).ToArgb());
        }
        Assert.True(uit.GetPixel(0, 1).R > 150 && uit.GetPixel(3, 2).B > 150);
    }

    [Fact]
    public void Grijswaarden_MaaktRGBGelijk()
    {
        using var bron = Testbeeld();
        using var uit = Vergrendelscherm.Bewerk(bron, new Size(8, 4), VergrendelPositie.Vullen, VergrendelKleur.Grijswaarden);
        var rood = uit.GetPixel(1, 1); var blauw = uit.GetPixel(6, 2);
        Assert.Equal(rood.R, rood.G); Assert.Equal(rood.G, rood.B);
        Assert.Equal(blauw.R, blauw.G); Assert.Equal(blauw.G, blauw.B);
        Ongeveer((int)(0.299 * 200 + 0.587 * 40 + 0.114 * 40), rood.R);
        Ongeveer((int)(0.299 * 40 + 0.587 * 40 + 0.114 * 200), blauw.R);
    }

    [Fact]
    public void Sepia_GeeftWarmeTint()
    {
        using var bron = Testbeeld();
        using var uit = Vergrendelscherm.Bewerk(bron, new Size(8, 4), VergrendelPositie.Vullen, VergrendelKleur.Sepia);
        foreach (var p in new[] { uit.GetPixel(1, 1), uit.GetPixel(6, 2) })
            Assert.True(p.R >= p.G && p.G >= p.B && p.R > p.B, $"geen sepia: {p}");
        Ongeveer((int)(0.393 * 200 + 0.769 * 40 + 0.189 * 40), uit.GetPixel(1, 1).R);
    }

    [Fact]
    public void Voorbereid_SchrijftJpegInMap_EnRuimtOudeOp()
    {
        string map = Path.Combine(Path.GetTempPath(), "vb-vergrendel-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(map);
            string bron = Path.Combine(map, "bron.png");
            using (var b = Testbeeld()) b.Save(bron, System.Drawing.Imaging.ImageFormat.Png);
            string uit1 = Vergrendelscherm.Voorbereid(bron, new Size(16, 9), VergrendelPositie.Vullen, VergrendelKleur.Sepia, Path.Combine(map, "uit"));
            Thread.Sleep(5);
            string uit2 = Vergrendelscherm.Voorbereid(bron, new Size(16, 9), VergrendelPositie.Passen, VergrendelKleur.Grijswaarden, Path.Combine(map, "uit"));
            Assert.NotEqual(uit1, uit2);
            Assert.False(File.Exists(uit1));
            using var img = Image.FromFile(uit2);
            Assert.Equal(new Size(16, 9), img.Size);
        }
        finally { if (Directory.Exists(map)) Directory.Delete(map, true); }
    }

    [Fact]
    public void KiesVolgende_UitMapWisselt()
    {
        string map = Path.Combine(Path.GetTempPath(), "vb-vergrendel-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(map);
            foreach (var n in new[] { "a.jpg", "b.png", "c.txt" }) File.WriteAllText(Path.Combine(map, n), "");
            var inst = new VergrendelInstellingen { Bron = map, Willekeurig = false };
            var eerste = Vergrendelscherm.KiesVolgende(inst, new Random(1));
            Assert.EndsWith("a.jpg", eerste);
            inst.Huidig = eerste;
            Assert.EndsWith("b.png", Vergrendelscherm.KiesVolgende(inst, new Random(1)));
            inst.Bron = Path.Combine(map, "b.png");
            Assert.EndsWith("b.png", Vergrendelscherm.KiesVolgende(inst, new Random(1)));
        }
        finally { if (Directory.Exists(map)) Directory.Delete(map, true); }
    }
}

public class TweaksVolgordeTests
{
    /// <summary>Register dat bij het eerste schrijven faalt: de oude waarde moet dan al op schijf staan.</summary>
    private sealed class KapotBijSchrijven : IRegister
    {
        private readonly NepRegister _r = new();
        public bool SleutelBestaat(string pad) => _r.SleutelBestaat(pad);
        public object? Lees(string pad, string naam) => _r.Lees(pad, naam);
        public void Zet(string pad, string naam, object waarde, RegisterSoort soort) => throw new IOException("schijf vol");
        public void WisWaarde(string pad, string naam) => throw new IOException("schijf vol");
        public bool WisSleutelAlsLeeg(string pad) => false;
    }

    [Fact]
    public void VerhoogdHulpproces_BewaartOudeWaardeVoorHetSchrijven()
    {
        string map = Path.Combine(Path.GetTempPath(), "vb-tweaks-" + Guid.NewGuid().ToString("N"));
        string bestand = Path.Combine(map, "tweaks-terugzet.json");
        try
        {
            Assert.Throws<IOException>(() => Tweaks.VoerVerhoogdUit(new KapotBijSchrijven(), Tweaks.GeenVergrendelscherm.Id, "aan", bestand));
            var terug = TerugzetBestand.Laad(bestand);
            Assert.Single(terug.Register);
            Assert.Equal("NoLockScreen", terug.Register[0].Naam);
        }
        finally { if (Directory.Exists(map)) Directory.Delete(map, true); }
    }
}
