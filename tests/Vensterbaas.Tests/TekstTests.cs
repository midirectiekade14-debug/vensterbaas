using System.Globalization;
using System.Text.RegularExpressions;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

/// <summary>Tests die Tekst.Taal veranderen, draaien niet tegelijk met andere tests.</summary>
[CollectionDefinition("Taal", DisableParallelization = true)]
public sealed class TaalCollectie { }

[Collection("Taal")]
public sealed class TekstTests
{
    private static string Repo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "Vensterbaas.sln"))) d = d.Parent;
        return d!.FullName;
    }

    private static readonly Regex Aanroep = new(
        @"Tekst\.(?:T|TOf|Item)\(\s*""([^""]+)""|Tekst\.TIn\(\s*[\w.]+\s*,\s*""([^""]+)""|MeldingFout\(\s*""([^""]+)""|ScriptFout\.Maak\(\s*\w+\s*,\s*""([^""]+)""|Sleutel:\s*""([^""]+)""",
        RegexOptions.Compiled);

    /// <summary>Alle letterlijke sleutels in Tekst.T/TOf/Item-aanroepen, plus {{sleutels}} uit de telefoonpagina.</summary>
    public static IEnumerable<object[]> GebruikteSleutels()
    {
        var src = Path.Combine(Repo(), "src");
        var sleutels = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var f in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
            foreach (Match m in Aanroep.Matches(File.ReadAllText(f))) sleutels.Add(m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value);
        foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(src, "Vensterbaas.App", "OpAfstandPagina.html")), @"\{\{([a-zA-Z0-9_.\-]+)\}\}"))
            sleutels.Add(m.Groups[1].Value);
        // Sleutels die als tekst in een tabel staan (bijv. ("dimmen.uit", ...)) worden door Item(sleutel) gebruikt.
        foreach (var f in Directory.EnumerateFiles(Path.Combine(src, "Vensterbaas.App"), "*.cs"))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"""((?:dimmen|alttab|taal|online)\.[a-zA-Z]+)""")) sleutels.Add(m.Groups[1].Value);
        // "functie." + id e.d. zijn voorvoegsels; die toetst AlleFunctiesEnTweaks_HebbenEenVertaling.
        return sleutels.Where(s => !s.EndsWith('.')).Select(s => new object[] { s });
    }

    [Theory]
    [MemberData(nameof(GebruikteSleutels))]
    public void ElkeGebruikteSleutel_BestaatInBeideTalen(string sleutel)
    {
        Assert.True(Tekst.Bron("nl").ContainsKey(sleutel), "nl mist " + sleutel);
        Assert.True(Tekst.Bron("en").ContainsKey(sleutel), "en mist " + sleutel);
    }

    [Fact]
    public void AlleFunctiesEnTweaks_HebbenEenVertaling()
    {
        var sleutels = Functies.Alle.Where(f => !f.Id.StartsWith("naar-scherm-")).SelectMany(f => new[] { "functie." + f.Id, "groep." + f.Groep })
            .Concat(new[] { "functie.schermbeveiliging-starten", "groep.Schermbeveiliging", "groep." + ScriptMotor.Groep })
            .Concat(Tweaks.Alle.SelectMany(t => new[] { "tweak." + t.Id, "tweak." + t.Id + ".uitleg" }));
        foreach (var k in sleutels)
            foreach (var taal in Tekst.Talen) Assert.True(Tekst.Bron(taal).ContainsKey(k), $"{taal} mist {k}");
        try
        {
            Tekst.Zet("en");
            Assert.Equal("Move to monitor 3", Tekst.FunctieNaam("naar-scherm-3", "Naar scherm 3"));
            Assert.Equal("Left half", Tekst.FunctieNaam("links-helft", "Linkerhelft"));
            Assert.Equal("mijn-script", Tekst.FunctieNaam("script:mijn-script", "mijn-script"));
        }
        finally { Tekst.Zet("nl"); }
        Assert.Equal("Naar scherm 3", Tekst.FunctieNaam("naar-scherm-3", "x"));
    }

    [Fact]
    public void KernTeksten_FunctiesWinXScriptsEnFoutenVolgenDeTaal()
    {
        try
        {
            Tekst.Zet("en");
            var links = Functies.Zoek("links-helft")!;
            Assert.Equal("Left half", links.Weergave);
            Assert.Equal("Position", links.GroepWeergave);
            Assert.Equal("Linkerhelft", links.Naam); // Nederlandse bron blijft voor het logboek
            Assert.Equal("Move to monitor 2", Functies.Zoek("naar-scherm-2")?.Weergave ?? Tekst.FunctieNaam("naar-scherm-2", ""));

            foreach (var i in Tweaks.WinXMenu.Where(i => i.Tekst != "-"))
                foreach (var taal in Tekst.Talen) Assert.True(Tekst.Bron(taal).ContainsKey("winx." + i.Tekst), $"{taal} mist winx.{i.Tekst}");
            Assert.Contains(Tweaks.WinXMenu, i => i.Weergave == "Task Manager");

            var map = Path.Combine(Path.GetTempPath(), "vb-tekst-" + Guid.NewGuid().ToString("N"));
            var uit = new ScriptMotor(map) { Verboden = () => true }.VoerCodeUit("1", null, "proef");
            Assert.Contains("beheerder", uit.Melding);
            Assert.Equal("Script proef: error: scripts have been disabled by your administrator", uit.Weergave);
            var tijd = new ScriptUitkomst("lus", false, "x", 4, TijdOp: true, Sleutel: "script.tijdOpGestopt", Waarden: new object?[] { "2" });
            Assert.Equal("Script lus, line 4: timed out after 2 s, stopped", tijd.Weergave);
            Assert.Equal("Script lus, regel 4: tijd op na 2 s, gestopt", tijd.Melding);
            Assert.Equal("Script a, line 1: compile error: CS1002", new ScriptUitkomst("a", false, "CS1002", 1, Compileerfout: true).Weergave);

            var fout = new MeldingFout("fout.geenSchermAangesloten");
            Assert.Equal("Geen enkel scherm uit het profiel is aangesloten.", fout.Message);
            Assert.Equal("None of the monitors in the profile are connected.", MeldingFout.Van(fout));
            Assert.Equal("gewoon", MeldingFout.Van(new IOException("gewoon")));

            var stand = new MonitorStand("id", "DELL", true, 2560, 1440, 0, 0, 60, 1, 0, true);
            Assert.Equal("DELL: 2560x1440 @ 60 Hz at (0,0) main display", stand.Weergave);
            Assert.Contains("hoofdscherm", stand.ToString());

            var bron = new OnlineBron(OnlineSoort.Pexels, "zee");
            Assert.StartsWith("Bron '", OnlineOphaler.GeenSleutelMelding(bron));
            Assert.StartsWith("Source '", OnlineOphaler.GeenSleutelMelding(bron, Tekst.Taal));
            var v = new Bronvermelding("Pexels", "1", "Zee", "Jan", "https://x", "Pexels License", DateTime.Now);
            Assert.Contains("Creator: Jan", v.Tekst);
            Assert.Contains("License: Pexels License", v.Tekst);
        }
        finally { Tekst.Zet("nl"); }
        Assert.Equal("Linkerhelft", Functies.Zoek("links-helft")!.Weergave);
        Assert.Equal("Left half", Tekst.FunctieNaam("links-helft", "Linkerhelft", "en"));
        Assert.Equal("Monitors", Tekst.GroepNaam("Schermen", "en"));
    }

    [Fact]
    public void ErZijnGenoegSleutelsGevonden() => Assert.True(GebruikteSleutels().Count() > 150);

    [Fact]
    public void BeideTalen_ZelfdeSleutels_GeenLegeTeksten_ZelfdeInvulplekken()
    {
        var nl = Tekst.Bron("nl");
        var en = Tekst.Bron("en");
        Assert.True(nl.Count > 150);
        Assert.Empty(nl.Keys.Except(en.Keys));
        Assert.Empty(en.Keys.Except(nl.Keys));
        var plek = new Regex(@"\{(\d+)[^}]*\}");
        foreach (var (k, v) in nl)
        {
            Assert.False(string.IsNullOrWhiteSpace(v), "nl leeg: " + k);
            Assert.False(string.IsNullOrWhiteSpace(en[k]), "en leeg: " + k);
            var a = plek.Matches(v).Select(m => m.Groups[1].Value).Distinct().Order();
            var b = plek.Matches(en[k]).Select(m => m.Groups[1].Value).Distinct().Order();
            Assert.True(a.SequenceEqual(b), "invulplekken verschillen: " + k);
        }
    }

    [Fact]
    public void PaginaTeksten_BrekenGeenHtmlOfJavascript()
    {
        foreach (var taal in Tekst.Talen)
            foreach (var (k, v) in Tekst.Bron(taal).Where(p => p.Key.StartsWith("pagina.", StringComparison.Ordinal)))
                Assert.True(v.IndexOfAny(new[] { '"', '<', '>', '&', '\\', '\n' }) < 0, $"{taal} {k}");
    }

    [Theory]
    [InlineData("nl", "nl-NL", "nl")]
    [InlineData("en", "nl-NL", "en")]
    [InlineData("EN", "nl-NL", "en")]
    [InlineData("auto", "en-US", "en")]
    [InlineData("auto", "nl-BE", "nl")]
    [InlineData("auto", "de-DE", "nl")]
    [InlineData("", "en-GB", "en")]
    [InlineData(null, "en-GB", "en")]
    [InlineData("fr", "en-US", "nl")]
    [InlineData("klingon", "nl-NL", "nl")]
    public void Kies_AutoVolgtWindows_OnbekendWordtNederlands(string? instelling, string ui, string verwacht) =>
        Assert.Equal(verwacht, Tekst.Kies(instelling, new CultureInfo(ui)));

    [Fact]
    public void T_GeeftVertaling_EnTerugvalOpNederlandsOfSleutel()
    {
        try
        {
            Tekst.Zet("en");
            Assert.Equal("en", Tekst.Taal);
            Assert.Equal("Exit", Tekst.T("menu.afsluiten"));
            Assert.Equal("Monitor 2: x", Tekst.T("achtergrond.overScherm", 2, "x"));
            Assert.Equal("eigen naam", Tekst.TOf("functie.script:bestaat-niet", "eigen naam"));
            Assert.Equal("geen.sleutel", Tekst.T("geen.sleutel"));
            var item = Tekst.Item(MenuSleutels.Dimmen);
            Assert.Equal(MenuSleutels.Dimmen, item.Name);
            Assert.Equal("Dim monitors", item.Text);
            Tekst.Zet("nl");
            Assert.Equal("Afsluiten", Tekst.T("menu.afsluiten"));
            Assert.Equal("Schermen dimmen", Tekst.Item(MenuSleutels.Dimmen).Text);
            Assert.Empty(Tekst.Bron("xx"));
        }
        finally { Tekst.Zet("nl"); }
    }

    [Theory]
    [InlineData("en", null, "en")]
    [InlineData("nl", "en-US,en;q=0.9", "nl")]
    [InlineData(null, "de-DE,en-US;q=0.8,nl;q=0.5", "en")]
    [InlineData(null, "nl-BE,nl;q=0.9", "nl")]
    [InlineData("fr", "fr-FR", "nl")]
    [InlineData(null, null, "nl")]
    public void PaginaTaal_QueryDanAcceptLanguageDanApp(string? query, string? accept, string verwacht)
    {
        Tekst.Zet("nl");
        Assert.Equal(verwacht, Tekst.PaginaTaal(query, accept));
    }

    [Fact]
    public void VulIn_VervangtSleutels_LaatOnbekendeStaan()
    {
        var html = "<html lang=\"{{pagina.lang}}\"><h2>{{pagina.snel}}</h2>{{bestaat.niet}}";
        Assert.Equal("<html lang=\"en\"><h2>Quick</h2>{{bestaat.niet}}", Tekst.VulIn(html, "en"));
        Assert.Equal("<html lang=\"nl\"><h2>Snel</h2>{{bestaat.niet}}", Tekst.VulIn(html, "nl"));
        var pagina = Tekst.VulIn(File.ReadAllText(Path.Combine(Repo(), "src", "Vensterbaas.App", "OpAfstandPagina.html")), "en");
        Assert.DoesNotContain("{{", pagina);
        Assert.Contains("Next wallpaper", pagina);
    }

    [Fact]
    public void Instellingen_TaalStandaardAuto_EnBewaard()
    {
        Assert.Equal("auto", new Instellingen().Taal);
        var json = System.Text.Json.JsonSerializer.Serialize(new Instellingen { Taal = "en" }, Instellingen.Json);
        Assert.Equal("en", System.Text.Json.JsonSerializer.Deserialize<Instellingen>(json, Instellingen.Json)!.Taal);
    }
}
