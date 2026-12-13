using System.Text.Json;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public class TriggerTests
{
    private static readonly VensterGegevens Kladblok = new("notepad", "Naamloos - Kladblok", "Notepad", 2);

    [Theory]
    [InlineData(TekstVergelijking.Bevat, "kladblok", true)]
    [InlineData(TekstVergelijking.Bevat, "Word", false)]
    [InlineData(TekstVergelijking.IsGelijk, "naamloos - kladblok", true)]
    [InlineData(TekstVergelijking.IsGelijk, "Kladblok", false)]
    [InlineData(TekstVergelijking.Regex, @"^Naamloos\s-", true)]
    [InlineData(TekstVergelijking.Regex, @"^Kladblok", false)]
    [InlineData(TekstVergelijking.Regex, @"([", false)] // ongeldige regex matcht nooit
    public void TitelVoorwaarde(TekstVergelijking hoe, string tekst, bool verwacht) =>
        Assert.Equal(verwacht, new Trigger { Titel = new() { Tekst = tekst, Hoe = hoe } }.Past(Kladblok));

    [Theory]
    [InlineData("notepad", TekstVergelijking.IsGelijk, true)]
    [InlineData("NOTEPAD.EXE", TekstVergelijking.IsGelijk, true)]
    [InlineData("note", TekstVergelijking.IsGelijk, false)]
    [InlineData("pad.exe", TekstVergelijking.Bevat, true)]
    [InlineData(@"^notepad\.exe$", TekstVergelijking.Regex, true)]
    [InlineData(@"^notepad$", TekstVergelijking.Regex, true)]
    public void ProcesMetOfZonderExe(string tekst, TekstVergelijking hoe, bool verwacht) =>
        Assert.Equal(verwacht, new Trigger { Proces = new() { Tekst = tekst, Hoe = hoe } }.Past(Kladblok));

    [Fact]
    public void AlleVoorwaardenMoetenPassen()
    {
        var t = new Trigger
        {
            Proces = new() { Tekst = "notepad", Hoe = TekstVergelijking.IsGelijk },
            Klasse = new() { Tekst = "Notepad", Hoe = TekstVergelijking.IsGelijk },
            Titel = new() { Tekst = "Kladblok" },
            Scherm = 2,
        };
        Assert.True(t.Past(Kladblok));
        Assert.False(t.Past(Kladblok with { Scherm = 1 }));
        Assert.False(t.Past(Kladblok with { Klasse = "Edit" }));
        Assert.False(t.Past(Kladblok with { Proces = "wordpad" }));
    }

    [Fact]
    public void ZonderVensterPastAlleenZonderVoorwaarden()
    {
        Assert.True(new Trigger().Past(null));
        Assert.False(new Trigger { Scherm = 1 }.Past(null));
        Assert.False(new Trigger { Titel = new() { Tekst = "x" } }.Past(null));
    }

    [Fact]
    public void KeuzeFiltertOpGebeurtenisAanEnMinuten()
    {
        var lijst = new List<Trigger>
        {
            new() { Naam = "a", Gebeurtenis = TriggerGebeurtenis.VensterGemaakt, Titel = new() { Tekst = "Kladblok" } },
            new() { Naam = "b", Gebeurtenis = TriggerGebeurtenis.VensterGemaakt, Titel = new() { Tekst = "Word" } },
            new() { Naam = "c", Gebeurtenis = TriggerGebeurtenis.VensterGemaakt, Aan = false },
            new() { Naam = "d", Gebeurtenis = TriggerGebeurtenis.VensterFocus },
            new() { Naam = "e", Gebeurtenis = TriggerGebeurtenis.Idle, Minuten = 5 },
            new() { Naam = "f", Gebeurtenis = TriggerGebeurtenis.Idle, Minuten = 10 },
            new() { Naam = "g", Gebeurtenis = TriggerGebeurtenis.WeerActief, Minuten = 5 },
        };
        Assert.Equal(new[] { "a" }, TriggerKeuze.Passend(lijst, TriggerGebeurtenis.VensterGemaakt, Kladblok).Select(t => t.Naam));
        Assert.Equal(new[] { "d" }, TriggerKeuze.Passend(lijst, TriggerGebeurtenis.VensterFocus, Kladblok).Select(t => t.Naam));
        Assert.Equal(new[] { "f" }, TriggerKeuze.Passend(lijst, TriggerGebeurtenis.Idle, null, 10).Select(t => t.Naam));
        Assert.Equal(new[] { 5, 10 }, TriggerKeuze.IdleDrempels(lijst));
    }

    [Fact]
    public void NieuwVensterGaatEenmaligAf()
    {
        var n = new NieuweVensters();
        var h = (IntPtr)0x1234;
        Assert.False(n.IsNuKlaar(h, () => true));          // nooit gemaakt gezien (bestond al voor de start)
        n.Gemaakt(h);
        Assert.False(n.IsNuKlaar(h, () => false));         // nog geen titel / onzichtbaar: blijft wachten
        Assert.True(n.IsNuKlaar(h, () => true));           // eerste keer klaar
        Assert.False(n.IsNuKlaar(h, () => true));          // daarna nooit meer (bijv. verbergen en weer tonen)
        Assert.Equal(0, n.AantalWachtend);
    }

    [Fact]
    public void VernietigdVensterWordtVergetenEnHandleMagTerugkomen()
    {
        var n = new NieuweVensters();
        var h = (IntPtr)0x42;
        n.Gemaakt(h);
        n.Weg(h);
        Assert.Equal(0, n.AantalWachtend);
        Assert.False(n.IsNuKlaar(h, () => true));
        n.Gemaakt(h);                                       // Windows hergebruikt de handle voor een nieuw venster
        Assert.True(n.IsNuKlaar(h, () => true));
    }

    [Fact]
    public void IdleOvergangen()
    {
        var v = new IdleVolger();
        var drempels = new[] { 5, 1 };
        Assert.Empty(v.Stap(TimeSpan.FromSeconds(30), drempels));
        Assert.Equal(new[] { new IdleOvergang(TriggerGebeurtenis.Idle, 1) }, v.Stap(TimeSpan.FromSeconds(61), drempels));
        Assert.Empty(v.Stap(TimeSpan.FromSeconds(120), drempels)); // drempel 1 niet nog eens
        Assert.Equal(new[] { new IdleOvergang(TriggerGebeurtenis.Idle, 5) }, v.Stap(TimeSpan.FromMinutes(5), drempels));
        // Invoer: idle valt terug -> weer actief voor elke bereikte drempel.
        Assert.Equal(new[] { new IdleOvergang(TriggerGebeurtenis.WeerActief, 1), new IdleOvergang(TriggerGebeurtenis.WeerActief, 5) },
            v.Stap(TimeSpan.FromSeconds(1), drempels));
        Assert.Empty(v.Stap(TimeSpan.FromSeconds(0.5), drempels)); // nog meer invoer: niets bereikt, dus niets
        Assert.Equal(new[] { new IdleOvergang(TriggerGebeurtenis.Idle, 1) }, v.Stap(TimeSpan.FromSeconds(65), drempels));
    }

    [Fact]
    public void SprongInEenKeerGeeftAlleDrempels()
    {
        var v = new IdleVolger(); // bijv. na slaapstand
        Assert.Equal(new[] { new IdleOvergang(TriggerGebeurtenis.Idle, 1), new IdleOvergang(TriggerGebeurtenis.Idle, 5) },
            v.Stap(TimeSpan.FromMinutes(30), new[] { 1, 5, 5 }));
    }

    [Fact]
    public void NieuweActiesoortRegistrerenZonderOmbouw()
    {
        TriggerContext? gezien = null;
        TriggerActie? actie = null;
        TriggerActies.Registreer("test-script", (a, c) => { actie = a; gezien = c; });
        var t = new Trigger { Naam = "x" };
        var a = new TriggerActie { Soort = "Test-Script", Script = "Venster.Centreer();" };
        TriggerActies.VoerUit(a, new TriggerContext(t, TriggerGebeurtenis.Gestart, null));
        Assert.Same(a, actie);
        Assert.Same(t, gezien!.Trigger);
        Assert.True(TriggerActies.Bekend("functie") && TriggerActies.Bekend("programma"));
        Assert.Throws<InvalidOperationException>(() => TriggerActies.VoerUit(new TriggerActie { Soort = "bestaat-niet" }, gezien));
    }

    [Fact]
    public void FunctieActieZonderVensterOfMetOnbekendeFunctieGooit()
    {
        var ctx = new TriggerContext(new Trigger(), TriggerGebeurtenis.Gestart, null);
        Assert.Throws<InvalidOperationException>(() => TriggerActies.VoerUit(new TriggerActie { Functie = "rechts-helft" }, ctx));
        Assert.Throws<InvalidOperationException>(() => TriggerActies.VoerUit(new TriggerActie { Functie = "bestaat-niet" }, ctx));
    }

    [Fact]
    public void JsonVoorbeeldUitReadmeLeest()
    {
        const string json = """
        {
          "Triggers": [
            {
              "Naam": "Kladblok rechts",
              "Gebeurtenis": "VensterGemaakt",
              "Proces": { "Tekst": "notepad.exe", "Hoe": "IsGelijk" },
              "Titel": { "Tekst": "Kladblok", "Hoe": "Bevat" },
              "Scherm": 2,
              "Acties": [ { "Soort": "functie", "Functie": "rechts-helft" } ]
            },
            {
              "Naam": "Na pauze mail openen",
              "Gebeurtenis": "WeerActief",
              "Minuten": 15,
              "Acties": [ { "Soort": "programma", "Programma": "%ProgramFiles%\\Mozilla Thunderbird\\thunderbird.exe" } ]
            }
          ]
        }
        """;
        var inst = JsonSerializer.Deserialize<Instellingen>(json, Instellingen.Json)!;
        Assert.Equal(2, inst.Triggers.Count);
        var t = inst.Triggers[0];
        Assert.Equal(TriggerGebeurtenis.VensterGemaakt, t.Gebeurtenis);
        Assert.Equal(TekstVergelijking.IsGelijk, t.Proces!.Hoe);
        Assert.Null(t.Klasse);
        Assert.True(t.Past(Kladblok));
        Assert.Equal("rechts-helft", t.Acties.Single().Functie);
        Assert.Equal(TriggerGebeurtenis.WeerActief, inst.Triggers[1].Gebeurtenis);
        Assert.Equal(15, inst.Triggers[1].Minuten);

        // Heen en terug: enums blijven als tekst leesbaar.
        var terug = JsonSerializer.Serialize(inst, Instellingen.Json);
        Assert.Contains("\"VensterGemaakt\"", terug);
        Assert.Equal(2, JsonSerializer.Deserialize<Instellingen>(terug, Instellingen.Json)!.Triggers.Count);
    }
}
