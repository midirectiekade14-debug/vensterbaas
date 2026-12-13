using System.Collections.Concurrent;
using System.Diagnostics;
using Vensterbaas.Kern;
using Xunit;

namespace Vensterbaas.Tests;

public class ScriptTests : IDisposable
{
    private readonly string _map = Path.Combine(Path.GetTempPath(), "vb-scripttest-" + Guid.NewGuid().ToString("N"));
    private readonly ScriptMotor _motor;
    private readonly ConcurrentQueue<string> _log = new();

    public ScriptTests()
    {
        // Logboek van Vensterbaas naar een tijdelijke map, nooit naar de echte gegevensmap.
        Environment.SetEnvironmentVariable("VENSTERBAAS_MAP", Path.Combine(Path.GetTempPath(), "vb-test-gegevens"));
        Directory.CreateDirectory(_map);
        _motor = new ScriptMotor(_map, TimeSpan.FromSeconds(5)) { Logger = (naam, tekst) => _log.Enqueue($"{naam}|{tekst}") };
    }

    public void Dispose()
    {
        try { Directory.Delete(_map, true); } catch { }
    }

    private string Schrijf(string naam, string code)
    {
        var pad = Path.Combine(_map, naam + ".cs");
        File.WriteAllText(pad, code);
        return pad;
    }

    [Fact]
    public void Compileert_en_draait_met_standaardimports()
    {
        var u = _motor.VoerCodeUit("var r = new Rechthoek(1, 2, 3, 4);\nLog(new[] { 3, 1, 2 }.Max() + \" \" + r.Breedte);", null);
        Assert.True(u.Gelukt, u.Melding);
        Assert.Contains("inline|3 3", _log);
    }

    [Fact]
    public void Globals_zijn_beschikbaar()
    {
        var code = """
            Log(Venster is null ? "geen venster" : "venster");
            Log("schermen " + (Schermen.Count > 0));
            Log("vensters " + (Vensters is not null));
            Log("functie " + Functies.Ids.Contains("centreren"));
            Log("stop " + Stop.CanBeCanceled);
            """;
        var u = _motor.VoerCodeUit(code, null);
        Assert.True(u.Gelukt, u.Melding);
        Assert.Equal(new[] { "geen venster", "schermen True", "vensters True", "functie True", "stop True" },
            _log.Select(r => r.Split('|')[1]));
    }

    [Fact]
    public void Functie_zonder_venster_geeft_nette_fout()
    {
        var u = _motor.VoerCodeUit("Log(\"a\");\nFuncties.Uitvoeren(\"centreren\");", null);
        Assert.False(u.Gelukt);
        Assert.Equal(2, u.Regel);
        Assert.Contains("geen venster", u.Fout);
    }

    [Fact]
    public void Compileerfout_met_regelnummer()
    {
        var pad = Schrijf("kapot", "Log(\"een\");\nLog(\"twee\");\nint x = \"geen getal\";\n");
        ScriptUitkomst? gemeld = null;
        _motor.Mislukt += u => gemeld = u;
        var u = _motor.VoerBestandUit(pad, null);
        Assert.False(u.Gelukt);
        Assert.True(u.Compileerfout);
        Assert.Equal(3, u.Regel);
        Assert.Contains("kapot, regel 3", u.Melding);
        Assert.Same(u, gemeld);
        Assert.Empty(_log); // niets uitgevoerd
    }

    [Fact]
    public void Runtimefout_met_regelnummer_ook_in_lus()
    {
        var pad = Schrijf("deling", "int a = 1;\nint b = 0;\nfor (int i = 0; i < 3; i++)\n{\n    if (i == 1) Log((a / b).ToString());\n}\n");
        var u = _motor.VoerBestandUit(pad, null);
        Assert.False(u.Gelukt);
        Assert.False(u.Compileerfout);
        Assert.Contains("DivideByZeroException", u.Fout);
        Assert.Equal(5, u.Regel);
    }

    [Theory]
    [InlineData("while (true) { }")]
    [InlineData("while (true);")]
    [InlineData("int n = 0;\nfor (;;) n++;")]
    [InlineData("class Bezig { public static void Draai() { do { } while (true); } }\nBezig.Draai();")]
    [InlineData("System.Threading.Thread.Sleep(60000);")] // niet te annuleren: wordt losgelaten
    public void Eindeloos_script_stopt_na_tijdslimiet(string code)
    {
        _motor.Tijdslimiet = TimeSpan.FromMilliseconds(400);
        var sw = Stopwatch.StartNew();
        var u = _motor.VoerCodeUit(code, null);
        Assert.False(u.Gelukt);
        Assert.True(u.TijdOp, u.Melding);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(6), $"duurde {sw.Elapsed}");
    }

    [Fact]
    public void Script_kan_Stop_zelf_gebruiken()
    {
        _motor.Tijdslimiet = TimeSpan.FromMilliseconds(300);
        var u = _motor.VoerCodeUit("await System.Threading.Tasks.Task.Delay(60000, Stop);", null);
        Assert.True(u.TijdOp, u.Melding);
    }

    [Fact]
    public void Cache_compileert_alleen_opnieuw_als_bestand_wijzigt()
    {
        var pad = Schrijf("cache", "Log(\"eerste\");");
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(pad, t0);
        Assert.True(_motor.VoerBestandUit(pad, null).Gelukt);
        Assert.True(_motor.VoerBestandUit(pad, null).Gelukt);
        Assert.Equal(1, _motor.AantalCompilaties);

        File.WriteAllText(pad, "Log(\"tweede\");");
        File.SetLastWriteTimeUtc(pad, t0.AddSeconds(5));
        Assert.True(_motor.VoerBestandUit(pad, null).Gelukt);
        Assert.Equal(2, _motor.AantalCompilaties);
        Assert.Equal(new[] { "cache|eerste", "cache|eerste", "cache|tweede" }, _log);
    }

    [Fact]
    public void Kapot_bestand_wordt_niet_steeds_opnieuw_gecompileerd()
    {
        var pad = Schrijf("kapot2", "dit is geen C#");
        _motor.VoerBestandUit(pad, null);
        _motor.VoerBestandUit(pad, null);
        Assert.Equal(1, _motor.AantalCompilaties);
    }

    [Fact]
    public void Namen_ids_en_paden()
    {
        Schrijf("b-script", "");
        Schrijf("a-script", "");
        File.WriteAllText(Path.Combine(_map, "geen-script.txt"), "");
        Assert.Equal(new[] { "a-script", "b-script" }, _motor.Namen());
        Assert.NotNull(_motor.PadVan("script:a-script"));
        Assert.NotNull(_motor.PadVan("a-script.cs"));
        Assert.Null(_motor.PadVan("script:bestaat-niet"));
        Assert.Null(_motor.PadVan("..\\..\\iets"));
        var f = _motor.ZoekFunctie("SCRIPT:b-script");
        Assert.NotNull(f);
        Assert.Equal("script:b-script", f!.Id);
        Assert.Equal("Scripts", f.Groep);
        Assert.Null(_motor.ZoekFunctie("b-script")); // functie-id's hebben altijd het voorvoegsel
        Assert.Equal(new[] { "script:a-script", "script:b-script" }, _motor.Functies().Select(x => x.Id));
    }

    [Fact]
    public void Herschrijven_houdt_regels_gelijk()
    {
        var code = "int i = 0;\nwhile (i < 3)\n    i++;\nforeach (var x in new[] { 1 }) { }\nLog(i.ToString());";
        var uit = ScriptMotor.Herschrijf(code);
        Assert.Equal(code.Split('\n').Length, uit.Split('\n').Length);
        Assert.Equal(2, uit.Split("ScriptBewaking.Controle()").Length - 1); // while en foreach
    }

    [Fact]
    public void Koppeling_met_functies_en_triggers()
    {
        Schrijf("gekoppeld", "Log(\"via functie\");");
        using var klaar = new CountdownEvent(2);
        _motor.Logger = (naam, tekst) => { _log.Enqueue($"{naam}|{tekst}"); klaar.Signal(); };
        Scripts.Koppel(_motor);

        Assert.True(TriggerActies.Bekend("script"));
        var f = Functies.Zoek("script:gekoppeld");
        Assert.NotNull(f);
        Assert.Contains(Functies.AlleMetExtra, x => x.Id == "script:gekoppeld" && x.Groep == "Scripts");

        // Triggeractie met losse code; Venster mag null zijn.
        var trigger = new Trigger { Naam = "t", Gebeurtenis = TriggerGebeurtenis.Gestart };
        TriggerActies.VoerUit(new TriggerActie { Soort = "script", Script = "Log(\"via trigger\");" },
            new TriggerContext(trigger, TriggerGebeurtenis.Gestart, null));
        // Functie via bibliotheek (hier zonder echt venster: het script gebruikt Venster niet).
        f!.Uitvoeren(new Venster(IntPtr.Zero));

        Assert.True(klaar.Wait(TimeSpan.FromSeconds(20)), string.Join(";", _log));
        Assert.Contains("inline|via trigger", _log);
        Assert.Contains("gekoppeld|via functie", _log);
    }
}

public class VoorbeeldscriptTests
{
    [Fact]
    public void Voorbeeldscripts_compileren_en_draaien_zonder_venster()
    {
        Environment.SetEnvironmentVariable("VENSTERBAAS_MAP", Path.Combine(Path.GetTempPath(), "vb-test-gegevens"));
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Vensterbaas.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var map = Path.Combine(dir!.FullName, "docs", "voorbeeldscripts");
        var log = new List<string>();
        var motor = new ScriptMotor(map) { Logger = (_, t) => { lock (log) log.Add(t); } };
        Assert.True(motor.Namen().Count >= 2);
        foreach (var naam in motor.Namen())
        {
            var u = motor.Voer("script:" + naam, null);
            Assert.True(u.Gelukt, u.Melding);
        }
        Assert.All(log, r => Assert.Equal("geen doelvenster", r));
    }
}
