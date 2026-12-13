using System.Text.RegularExpressions;
using System.Xml.Linq;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public sealed class BeleidTests : IDisposable
{
    private sealed class NepRegister : IBeleidRegister
    {
        private readonly Dictionary<(BeleidHive, string), object> _waarden = new();
        public object? Lees(BeleidHive hive, string naam) => _waarden.GetValueOrDefault((hive, naam));
        public NepRegister Lm(string naam, object w) { _waarden[(BeleidHive.Machine, naam)] = w; return this; }
        public NepRegister Cu(string naam, object w) { _waarden[(BeleidHive.Gebruiker, naam)] = w; return this; }
    }

    private readonly string _map = Directory.CreateTempSubdirectory("vb-beleid").FullName;
    private string Pad => Path.Combine(_map, "instellingen.json");
    public void Dispose() => Directory.Delete(_map, true);

    private static Instellingen AllesAan()
    {
        var i = Instellingen.Standaard();
        i.Snappen.Aan = true;
        i.Muis.Wrap = i.Muis.AntiHaken = true;
        i.Dimmen.Stand = DimStand.InactieveSchermen;
        i.Triggers.Add(new Trigger { Naam = "T" });
        i.Taakbalk.Aan = i.AltTab.Aan = i.Schermbeveiliging.Aan = true;
        i.Wallpaper.Schermen.Add(new WallpaperScherm { Scherm = 2, Bron = "eigen" });
        return i;
    }

    private static bool Aan(Instellingen i, BeleidFunctie f) => f switch
    {
        BeleidFunctie.Snappen => i.Snappen.Aan,
        BeleidFunctie.Muisbeheer => i.Muis.Wrap || i.Muis.AntiHaken,
        BeleidFunctie.Dimmen => i.Dimmen.Stand != DimStand.Uit,
        BeleidFunctie.Triggers => i.Triggers.Count > 0,
        BeleidFunctie.Taakbalk => i.Taakbalk.Aan,
        BeleidFunctie.AltTab => i.AltTab.Aan,
        BeleidFunctie.Schermbeveiliging => i.Schermbeveiliging.Aan,
        _ => throw new ArgumentOutOfRangeException(nameof(f)),
    };

    public static IEnumerable<object[]> Functies() => Enum.GetValues<BeleidFunctie>().Select(f => new object[] { f });

    [Theory, MemberData(nameof(Functies))]
    public void ElkeFunctie_HklmWintVanHkcu(BeleidFunctie f)
    {
        var n = Beleid.WaardeNaam(f);
        Assert.False(Beleid.Lees(new NepRegister()).Uit(f));
        Assert.True(Beleid.Lees(new NepRegister().Cu(n, 1)).Uit(f));
        Assert.True(Beleid.Lees(new NepRegister().Lm(n, 1).Cu(n, 0)).Uit(f));
        Assert.False(Beleid.Lees(new NepRegister().Lm(n, 0).Cu(n, 1)).Uit(f));
        Assert.All(Enum.GetValues<BeleidFunctie>().Where(a => a != f), a => Assert.False(Beleid.Lees(new NepRegister().Lm(n, 1)).Uit(a)));
    }

    [Theory]
    [InlineData(BeleidFunctie.Snappen)]
    [InlineData(BeleidFunctie.Muisbeheer)]
    [InlineData(BeleidFunctie.Dimmen)]
    [InlineData(BeleidFunctie.Triggers)]
    [InlineData(BeleidFunctie.Taakbalk)]
    [InlineData(BeleidFunctie.AltTab)]
    [InlineData(BeleidFunctie.Schermbeveiliging)]
    public void Beleid_WintVanJson_EnWordtNietBewaard(BeleidFunctie f)
    {
        AllesAan().Bewaar(Pad);
        var i = Instellingen.Laad(Pad, new NepRegister().Lm(Beleid.WaardeNaam(f), 1));
        Assert.False(Aan(i, f));
        i.Titelbalk.Aan = true; // eigen wijziging naast het beleid
        i.Bewaar(Pad);
        var zonder = Instellingen.Laad(Pad, new NepRegister());
        Assert.True(Aan(zonder, f));
        Assert.True(zonder.Titelbalk.Aan);
    }

    [Fact]
    public void WallpaperMap_HklmWintVanHkcuWintVanJson_EnWordtNietBewaard()
    {
        AllesAan().Bewaar(Pad);
        var cu = Instellingen.Laad(Pad, new NepRegister().Cu("WallpaperMap", "cu"));
        Assert.True(cu.Wallpaper.Aan);
        Assert.All(cu.Wallpaper.Schermen, s => Assert.Equal("cu", s.Bron));
        var lm = Instellingen.Laad(Pad, new NepRegister().Lm("WallpaperMap", "lm").Cu("WallpaperMap", "cu"));
        Assert.All(lm.Wallpaper.Schermen, s => Assert.Equal("lm", s.Bron));
        lm.Bewaar(Pad);
        var zonder = Instellingen.Laad(Pad, new NepRegister());
        Assert.False(zonder.Wallpaper.Aan);
        Assert.Equal("eigen", Assert.Single(zonder.Wallpaper.Schermen).Bron);
    }

    [Fact]
    public void Vergrendelen_SchrijftNiets_EnMaaktMenuGrijs()
    {
        AllesAan().Bewaar(Pad);
        var voor = File.ReadAllText(Pad);
        var i = Instellingen.Laad(Pad, new NepRegister().Lm(Beleid.VergrendelenWaarde, 1).Cu(Beleid.VergrendelenWaarde, 0));
        Assert.True(i.Beleid.Vergrendeld);
        i.Snappen.Aan = false;
        i.Bewaar(Pad);
        Assert.Equal(voor, File.ReadAllText(Pad));
        foreach (var t in new[] { "Window snapping", "Muisbeheer", "Schermen dimmen", "Titelbalkknoppen", "Alt+Tab-wisselaar",
                     "Taakbalk per scherm", "Diashow aan", "Kies map voor scherm 1 (1x1)…", "Instellingen openen (JSON)" })
        {
            Assert.True(i.Beleid.Vast(t), t);
            Assert.False(Beleid.Geen.Vast(t), t);
        }
        Assert.False(i.Beleid.Vast("Instellingen herladen"));
    }

    [Fact]
    public void WallpaperMap_LegtOokOnlineBronVast()
    {
        var i = Instellingen.Laad(Pad, new NepRegister().Cu("WallpaperMap", "x"));
        Assert.True(i.Beleid.Vast("Online bron voor scherm 2…"));
        Assert.False(Beleid.Geen.Vast("Online bron voor scherm 2…"));
    }

    [Fact]
    public void Tweaks_UitEnVergrendelen_LeggenTweakmenusVast()
    {
        var uit = Beleid.Lees(new NepRegister().Lm("UitTweaks", 1));
        Assert.True(uit.Vast("Windows-tweaks"));
        Assert.False(uit.Vast("Vergrendelscherm"));
        var slot = Beleid.Lees(new NepRegister().Cu(Beleid.VergrendelenWaarde, 1));
        Assert.True(slot.Vast("Windows-tweaks"));
        Assert.True(slot.Vast("Vergrendelscherm"));
        Assert.True(slot.Vast("Scherm splitsen"));
        Assert.True(slot.Vast("Bediening op afstand"));
    }

    [Theory]
    [InlineData("ScriptsVerbieden")]
    [InlineData("UitScripts")]
    public void Scripts_GeblokkeerdOpElkeRoute(string waarde)
    {
        var beleid = Beleid.Lees(new NepRegister().Lm(waarde, 1));
        Assert.True(beleid.ScriptsGeblokkeerd);
        Assert.True(beleid.Vast("Scripts"));
        var motor = new ScriptMotor(_map) { Verboden = () => beleid.ScriptsGeblokkeerd };
        var uit = motor.VoerCodeUit("1", null);
        Assert.False(uit.Gelukt);
        Assert.Contains("beheerder", uit.Melding);
        Assert.Equal(0, motor.AantalCompilaties);
    }

    [Fact]
    public void Menu_VastgelegdIsGrijsMetTooltip_NuStartenBlijft()
    {
        using var menu = new System.Windows.Forms.ContextMenuStrip();
        System.Windows.Forms.ToolStripMenuItem Item(System.Windows.Forms.ToolStripItemCollection bij, string tekst)
        {
            var item = new System.Windows.Forms.ToolStripMenuItem(tekst);
            bij.Add(item);
            return item;
        }
        var snappen = Item(menu.Items, "Window snapping");
        var beveiliging = Item(menu.Items, "Schermbeveiliging");
        var nu = Item(beveiliging.DropDownItems, "Nu starten");
        var aan = Item(beveiliging.DropDownItems, "Aan na 10 min zonder invoer");
        var herladen = Item(menu.Items, "Instellingen herladen");
        var functie = Item(Item(Item(menu.Items, "Functies (actief venster)").DropDownItems, "Schermbeveiliging").DropDownItems, "Schermbeveiliging nu starten");

        BeleidMenu.Pas(menu.Items, Beleid.Lees(new NepRegister().Lm(Beleid.VergrendelenWaarde, 1)));

        Assert.All(new[] { snappen, aan }, i => { Assert.False(i.Enabled); Assert.Equal("Vastgelegd door beheerder", i.ToolTipText); });
        Assert.All(new[] { beveiliging, nu, herladen, functie }, i => Assert.True(i.Enabled, i.Text));
    }

    /// <summary>Grijs maken gaat op menutekst: hernoemt iemand een item, dan moet dat hier opvallen.</summary>
    [Theory]
    [InlineData("\"Window snapping\"")]
    [InlineData("\"Muisbeheer\"")]
    [InlineData("\"Schermen dimmen\"")]
    [InlineData("\"Titelbalkknoppen\"")]
    [InlineData("\"Alt+Tab-wisselaar\"")]
    [InlineData("\"Taakbalk per scherm\"")]
    [InlineData("\"Schermbeveiliging\"")]
    [InlineData("\"Diashow aan\"")]
    [InlineData("\"Instellingen openen (JSON)\"")]
    [InlineData("\"Scripts\"")]
    [InlineData("\"Nu starten\"")]
    [InlineData("$\"Kies map voor scherm ")]
    public void MenuTekst_BestaatInDeApp(string tekst)
    {
        var src = Path.Combine(Beleidmap(), "..", "src");
        var code = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetFileName(f).StartsWith("Beleid", StringComparison.Ordinal)).Select(File.ReadAllText);
        Assert.Contains(code, c => c.Contains(tekst, StringComparison.Ordinal));
    }

    private static string Beleidmap()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Vensterbaas.sln"))) d = d.Parent;
        return Path.Combine(d!.FullName, "beleid");
    }

    private static readonly XNamespace Ns = "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions";

    [Theory]
    [InlineData("nl-NL")]
    [InlineData("en-US")]
    public void Adml_BevatElkeVerwijzingUitAdmx(string taal)
    {
        var admx = XDocument.Load(Path.Combine(Beleidmap(), "Vensterbaas.admx"));
        var adml = XDocument.Load(Path.Combine(Beleidmap(), taal, "Vensterbaas.adml"));
        var verwijzingen = admx.Descendants().Attributes()
            .Select(a => Regex.Match(a.Value, @"^\$\((string|presentation)\.(\w+)\)$")).Where(m => m.Success).ToList();
        Assert.NotEmpty(verwijzingen);
        foreach (var m in verwijzingen)
            Assert.Single(adml.Descendants(Ns + m.Groups[1].Value), e => (string?)e.Attribute("id") == m.Groups[2].Value);
        foreach (var tekstveld in admx.Descendants(Ns + "text"))
            Assert.Single(adml.Descendants(Ns + "textBox"), e => (string?)e.Attribute("refId") == (string?)tekstveld.Attribute("id"));
    }

    [Fact]
    public void Admx_KloptMetBeleid()
    {
        var admx = XDocument.Load(Path.Combine(Beleidmap(), "Vensterbaas.admx")).Root!;
        Assert.Equal(Ns + "policyDefinitions", admx.Name);
        Assert.NotNull(admx.Attribute("revision"));
        Assert.NotNull(admx.Attribute("schemaVersion"));
        Assert.NotNull(admx.Element(Ns + "policyNamespaces")!.Element(Ns + "target"));
        var policies = admx.Descendants(Ns + "policy").ToList();
        Assert.All(policies, p =>
        {
            Assert.Equal("Both", (string?)p.Attribute("class"));
            Assert.Equal(Beleid.Sleutel, (string?)p.Attribute("key"));
        });
        var inAdmx = policies.Select(p => (string?)p.Attribute("valueName") ?? (string)p.Descendants(Ns + "text").Single().Attribute("valueName")!);
        var inCode = Enum.GetValues<BeleidFunctie>().Select(Beleid.WaardeNaam)
            .Append(Beleid.ScriptsVerbiedenWaarde).Append(Beleid.WallpaperMapWaarde).Append(Beleid.VergrendelenWaarde);
        Assert.Equal(inCode.Order(), inAdmx.Order());
    }
}
