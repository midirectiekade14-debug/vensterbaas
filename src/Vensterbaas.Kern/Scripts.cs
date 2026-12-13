using System.Diagnostics;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Scripting;

namespace Vensterbaas.Kern;

/// <summary>
/// Wat een script ziet als globale namen: <c>Venster</c>, <c>Schermen</c>, <c>Vensters</c>, <c>Functies</c>, <c>Log(...)</c> en <c>Stop</c>.
/// </summary>
public sealed class ScriptGlobals
{
    private readonly Action<string> _log;

    public ScriptGlobals(Venster? venster, CancellationToken stop, Action<string> log)
    {
        Venster = venster;
        Stop = stop;
        _log = log;
        Functies = new ScriptFuncties(venster);
    }

    /// <summary>Het doelvenster (actief venster of het venster van de trigger); kan null zijn.</summary>
    public Venster? Venster { get; }

    /// <summary>Alle schermen, van links naar rechts (fysieke pixels).</summary>
    public IReadOnlyList<Scherm> Schermen => Scherm.Alle();

    /// <summary>Alle zichtbare appvensters in Z-volgorde, bovenste eerst.</summary>
    public IReadOnlyList<Venster> Vensters => Kern.Venster.AlleAppVensters();

    /// <summary>Functies uitvoeren op id, zoals "centreren" of "script:ander-script".</summary>
    public ScriptFuncties Functies { get; }

    /// <summary>Wordt geannuleerd als de tijdslimiet om is.</summary>
    public CancellationToken Stop { get; }

    /// <summary>Schrijft een regel in het logboek van Vensterbaas.</summary>
    public void Log(string tekst) => _log(tekst);
}

/// <summary>Toegang tot de functiebibliotheek vanuit een script.</summary>
public sealed class ScriptFuncties
{
    private readonly Venster? _venster;
    public ScriptFuncties(Venster? venster) => _venster = venster;

    /// <summary>Voert functie <paramref name="id"/> uit op <paramref name="venster"/>, of anders op het doelvenster van het script.</summary>
    public void Uitvoeren(string id, Venster? venster = null)
    {
        var f = Kern.Functies.Zoek(id) ?? throw new MeldingFout("fout.onbekendeFunctie", id);
        var v = venster ?? _venster ?? throw new MeldingFout("fout.geenVensterVoorFunctie", id);
        f.Uitvoeren(v);
    }

    /// <summary>Alle bekende functie-id's.</summary>
    public IReadOnlyList<string> Ids => Kern.Functies.AlleMetExtra.Select(f => f.Id).ToList();
}

/// <summary>Uitkomst van één scriptrun.</summary>
public sealed record ScriptUitkomst(string Naam, bool Gelukt, string? Fout = null, int? Regel = null, bool TijdOp = false, bool Compileerfout = false,
    string? Sleutel = null, object?[]? Waarden = null)
{
    /// <summary>Nederlands, voor het logboek.</summary>
    public string Melding => Opmaak(Tekst.Standaard);

    /// <summary>In de gekozen taal, voor ballon of dialoog.</summary>
    public string Weergave => Opmaak(Tekst.Taal);

    private string Opmaak(string taal)
    {
        if (Gelukt) return Tekst.TIn(taal, "script.klaar", Naam);
        var kop = Regel is int r ? Tekst.TIn(taal, "script.kopRegel", Naam, r) : Tekst.TIn(taal, "script.kop", Naam);
        var soort = Compileerfout ? Tekst.TIn(taal, "script.compileerfout") + " " : TijdOp ? "" : Tekst.TIn(taal, "script.fout") + " ";
        var fout = Sleutel is null ? Fout : Tekst.TIn(taal, Sleutel, Waarden ?? Array.Empty<object?>());
        return $"{kop}: {soort}{fout}";
    }
}

/// <summary>Uitkomst met een vertaalbare foutmelding; Fout zelf blijft Nederlands.</summary>
internal static class ScriptFout
{
    public static ScriptUitkomst Maak(string naam, string sleutel, object?[] waarden, int? regel = null, bool tijdOp = false) =>
        new(naam, false, Tekst.TIn(Tekst.Standaard, sleutel, waarden), regel, tijdOp, Sleutel: sleutel, Waarden: waarden);
}

/// <summary>
/// Annuleringscontrole die in elke lus van een script wordt gezet (zie <see cref="ScriptMotor.Herschrijf"/>),
/// zodat een eindeloze lus stopt zodra de tijdslimiet om is. Statisch, zodat het ook werkt in klassen die het script declareert.
/// </summary>
public static class ScriptBewaking
{
    private static readonly AsyncLocal<CancellationToken> Huidig = new();

    internal static CancellationToken Token { get => Huidig.Value; set => Huidig.Value = value; }

    public static void Controle() => Huidig.Value.ThrowIfCancellationRequested();
}

/// <summary>
/// Compileert en draait C#-scripts (Roslyn). Elk .cs-bestand in <see cref="Map"/> is een functie "script:&lt;naam&gt;".
/// Compileren gebeurt één keer per bestand en opnieuw zodra de schrijftijd verandert. Een run krijgt een eigen achtergrondthread
/// en een tijdslimiet; fouten komen terug als <see cref="ScriptUitkomst"/> en via <see cref="Mislukt"/>, nooit als exceptie.
/// </summary>
public sealed class ScriptMotor
{
    public const string IdVoorvoegsel = "script:";
    public const string Groep = "Scripts";

    private sealed record Gecompileerd(DateTime Stempel, ScriptRunner<object>? Uitvoerder, Diagnostic? Fout);

    private readonly Dictionary<string, Gecompileerd> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _compileerSlot = new();

    public ScriptMotor(string map, TimeSpan? tijdslimiet = null)
    {
        Map = map;
        Tijdslimiet = tijdslimiet ?? TimeSpan.FromSeconds(10);
    }

    /// <summary>De motor van de app: scripts in &lt;gegevensmap&gt;/scripts.</summary>
    /// <summary>Verbiedt het beheerdersbeleid scripts? Geldt voor elke route: menu, sneltoets, trigger, losse code.</summary>
    public Func<bool> Verboden { get; set; } = () => Beleid.Huidig.ScriptsGeblokkeerd;

    public static ScriptMotor Standaard { get; } = new(Path.Combine(Instellingen.Map, "scripts"));

    public string Map { get; }
    public TimeSpan Tijdslimiet { get; set; }

    /// <summary>Waar <c>Log(...)</c> uit een script heen gaat (naam, tekst).</summary>
    public Action<string, string> Logger { get; set; } = (naam, tekst) => Kern.Log.Schrijf($"Script {naam}: {tekst}");

    /// <summary>Aantal keer dat er echt gecompileerd is (voor de cachetest).</summary>
    public int AantalCompilaties { get; private set; }

    /// <summary>Gaat af bij elke mislukte run (compileer-, runtimefout of tijd op), op de thread van de run.</summary>
    public event Action<ScriptUitkomst>? Mislukt;

    public static bool IsScriptId(string? id) => id is not null && id.StartsWith(IdVoorvoegsel, StringComparison.OrdinalIgnoreCase);

    /// <summary>Scriptnamen (bestandsnaam zonder .cs), gesorteerd.</summary>
    public IReadOnlyList<string> Namen()
    {
        try
        {
            if (!Directory.Exists(Map)) return Array.Empty<string>();
            return Directory.GetFiles(Map, "*.cs").Select(p => Path.GetFileNameWithoutExtension(p))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (IOException) { return Array.Empty<string>(); }
        catch (UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    /// <summary>Pad van het script bij "script:naam", "naam" of "naam.cs"; null als het niet bestaat.</summary>
    public string? PadVan(string? naamOfId)
    {
        if (string.IsNullOrWhiteSpace(naamOfId)) return null;
        var naam = naamOfId.Trim();
        if (IsScriptId(naam)) naam = naam[IdVoorvoegsel.Length..];
        if (naam.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) naam = naam[..^3];
        if (naam.Length == 0 || naam.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        var pad = Path.Combine(Map, naam + ".cs");
        return File.Exists(pad) ? pad : null;
    }

    /// <summary>De scripts als functies voor het menu, sneltoetsen en triggers.</summary>
    public IEnumerable<Functie> Functies() => Namen().Select(MaakFunctie);

    public Functie? ZoekFunctie(string id)
    {
        if (!IsScriptId(id) || PadVan(id) is not { } pad) return null;
        return MaakFunctie(Path.GetFileNameWithoutExtension(pad));
    }

    private Functie MaakFunctie(string naam) => new(IdVoorvoegsel + naam, naam, Groep, v => Start(IdVoorvoegsel + naam, v));

    /// <summary>
    /// Start een script op de achtergrond zonder te wachten: bestandsnaam/id uit de scriptmap, een pad naar een .cs/.csx-bestand,
    /// of anders letterlijke C#-code. Zo blijft de aanroeper (UI-thread) vrij en kunnen vensteracties op eigen vensters gewoon doorgaan.
    /// </summary>
    public Task<ScriptUitkomst> Start(string scriptOfCode, Venster? venster) =>
        Task.Factory.StartNew(() => Voer(scriptOfCode, venster), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>Als <see cref="Start"/>, maar wacht op de uitkomst. Niet aanroepen op een thread die vensters bezit die het script verplaatst.</summary>
    public ScriptUitkomst Voer(string scriptOfCode, Venster? venster)
    {
        if (PadVan(scriptOfCode) is { } pad) return VoerBestandUit(pad, venster);
        var los = Environment.ExpandEnvironmentVariables(scriptOfCode.Trim().Trim('"'));
        if ((los.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || los.EndsWith(".csx", StringComparison.OrdinalIgnoreCase))
            && !los.Contains('\n') && File.Exists(los))
            return VoerBestandUit(Path.GetFullPath(los), venster);
        if (IsScriptId(scriptOfCode))
            return Meld(ScriptFout.Maak(scriptOfCode, "script.nietGevonden", new object?[] { Map }));
        return VoerCodeUit(scriptOfCode, venster);
    }

    public ScriptUitkomst VoerBestandUit(string pad, Venster? venster)
    {
        var naam = Path.GetFileNameWithoutExtension(pad);
        string code;
        DateTime stempel;
        try
        {
            stempel = File.GetLastWriteTimeUtc(pad);
            code = File.ReadAllText(pad);
        }
        catch (Exception ex) { return Meld(new ScriptUitkomst(naam, false, ex.Message)); }
        return Draai(naam, pad, pad, stempel, code, venster);
    }

    /// <summary>Losse code (bijvoorbeeld uit een trigger); gecachet op de tekst zelf.</summary>
    public ScriptUitkomst VoerCodeUit(string code, Venster? venster, string naam = "inline") =>
        Draai(naam, "inline:" + code, naam + ".csx", DateTime.MinValue, code, venster);

    private ScriptUitkomst Draai(string naam, string sleutel, string pad, DateTime stempel, string code, Venster? venster)
    {
        if (Verboden()) return Meld(ScriptFout.Maak(naam, "script.verboden", Array.Empty<object?>()));
        Gecompileerd c;
        try { c = Compileer(sleutel, pad, stempel, code); }
        catch (Exception ex) { return Meld(new ScriptUitkomst(naam, false, ex.Message, Compileerfout: true)); }
        if (c.Fout is { } d)
            return Meld(new ScriptUitkomst(naam, false, d.GetMessage(), d.Location.GetMappedLineSpan().StartLinePosition.Line + 1, Compileerfout: true));

        using var cts = new CancellationTokenSource(Tijdslimiet);
        var globals = new ScriptGlobals(venster, cts.Token, tekst => Logger(naam, tekst));
        Exception? fout = null;
        var draad = new Thread(() =>
        {
            ScriptBewaking.Token = cts.Token;
            try { c.Uitvoerder!(globals, cts.Token).GetAwaiter().GetResult(); }
            catch (Exception ex) { fout = ex; }
        })
        { IsBackground = true, Name = "Vensterbaas-script " + naam };
        draad.Start();

        // Een lus stopt via ScriptBewaking; iets wat niet te annuleren is (Thread.Sleep, native wachten) laten we na een marge
        // los: de achtergrondthread houdt de app niet tegen.
        if (!draad.Join(Tijdslimiet + TimeSpan.FromSeconds(1)))
            return Meld(ScriptFout.Maak(naam, "script.tijdOpLos", new object?[] { Tijdslimiet.TotalSeconds.ToString("0.#") }, tijdOp: true));
        if (fout is null) return new ScriptUitkomst(naam, true);

        fout = Ontwikkel(fout);
        if (fout is OperationCanceledException && cts.IsCancellationRequested)
            return Meld(ScriptFout.Maak(naam, "script.tijdOpGestopt", new object?[] { Tijdslimiet.TotalSeconds.ToString("0.#") }, RegelVan(fout, pad), tijdOp: true));
        return Meld(fout is MeldingFout mf
            ? new ScriptUitkomst(naam, false, $"{fout.GetType().Name}: {fout.Message}", RegelVan(fout, pad), Sleutel: "script.uitzondering", Waarden: new object?[] { fout.GetType().Name, mf.Weergave })
            : new ScriptUitkomst(naam, false, $"{fout.GetType().Name}: {fout.Message}", RegelVan(fout, pad)));
    }

    private Gecompileerd Compileer(string sleutel, string pad, DateTime stempel, string code)
    {
        lock (_compileerSlot)
        {
            if (_cache.TryGetValue(sleutel, out var c) && c.Stempel == stempel) return c;

            var opties = ScriptOptions.Default
                .WithReferences(typeof(object).Assembly, typeof(Enumerable).Assembly, typeof(Venster).Assembly)
                .WithImports("System", "System.Linq", "Vensterbaas.Kern")
                .WithFilePath(pad)
                .WithFileEncoding(Encoding.UTF8)
                .WithEmitDebugInformation(true)
                .WithOptimizationLevel(OptimizationLevel.Debug);
            var script = CSharpScript.Create<object>(Herschrijf(code), opties, typeof(ScriptGlobals));
            AantalCompilaties++;
            var fout = script.Compile().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
            c = new Gecompileerd(stempel, fout is null ? script.CreateDelegate() : null, fout);
            _cache[sleutel] = c;
            return c;
        }
    }

    /// <summary>
    /// Zet <c>ScriptBewaking.Controle()</c> vooraan in elke lus. Er komen geen regeleinden bij, dus regelnummers blijven kloppen.
    /// </summary>
    public static string Herschrijf(string code)
    {
        var boom = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(kind: SourceCodeKind.Script));
        return new LusBewaker().Visit(boom.GetRoot()).ToFullString();
    }

    private sealed class LusBewaker : CSharpSyntaxRewriter
    {
        private static StatementSyntax Controle() =>
            SyntaxFactory.ParseStatement("global::Vensterbaas.Kern.ScriptBewaking.Controle();");

        private static BlockSyntax Bewaak(StatementSyntax romp) => SyntaxFactory.Block(Controle(), romp);

        public override SyntaxNode? VisitWhileStatement(WhileStatementSyntax n) =>
            ((WhileStatementSyntax)base.VisitWhileStatement(n)!) is var w ? w.WithStatement(Bewaak(w.Statement)) : null;
        public override SyntaxNode? VisitDoStatement(DoStatementSyntax n) =>
            ((DoStatementSyntax)base.VisitDoStatement(n)!) is var w ? w.WithStatement(Bewaak(w.Statement)) : null;
        public override SyntaxNode? VisitForStatement(ForStatementSyntax n) =>
            ((ForStatementSyntax)base.VisitForStatement(n)!) is var w ? w.WithStatement(Bewaak(w.Statement)) : null;
        public override SyntaxNode? VisitForEachStatement(ForEachStatementSyntax n) =>
            ((ForEachStatementSyntax)base.VisitForEachStatement(n)!) is var w ? w.WithStatement(Bewaak(w.Statement)) : null;
        public override SyntaxNode? VisitForEachVariableStatement(ForEachVariableStatementSyntax n) =>
            ((ForEachVariableStatementSyntax)base.VisitForEachVariableStatement(n)!) is var w ? w.WithStatement(Bewaak(w.Statement)) : null;
        public override SyntaxNode? VisitLabeledStatement(LabeledStatementSyntax n) =>
            ((LabeledStatementSyntax)base.VisitLabeledStatement(n)!) is var w ? w.WithStatement(Bewaak(w.Statement)) : null;
    }

    private static Exception Ontwikkel(Exception ex)
    {
        while (true)
        {
            if (ex is AggregateException { InnerExceptions.Count: 1 } a) ex = a.InnerException!;
            else if (ex is TargetInvocationException { InnerException: { } t }) ex = t;
            else return ex;
        }
    }

    /// <summary>Regelnummer in het script uit de stacktrace (debuginformatie staat aan).</summary>
    private static int? RegelVan(Exception ex, string pad)
    {
        var frames = new StackTrace(ex, true).GetFrames();
        var frame = frames.FirstOrDefault(f => f.GetFileLineNumber() > 0 && string.Equals(f.GetFileName(), pad, StringComparison.OrdinalIgnoreCase))
            ?? frames.FirstOrDefault(f => f.GetFileLineNumber() > 0 && f.GetMethod()?.DeclaringType?.Assembly.IsDynamic != false
                && f.GetMethod()?.DeclaringType?.Assembly != typeof(ScriptMotor).Assembly);
        return frame?.GetFileLineNumber() is int r and > 0 ? r : null;
    }

    private ScriptUitkomst Meld(ScriptUitkomst u)
    {
        Kern.Log.Schrijf(u.Melding);
        try { Mislukt?.Invoke(u); } catch { /* melden mag de run niet laten vallen */ }
        return u;
    }
}

/// <summary>Koppelt een motor aan de functiebibliotheek (groep "Scripts") en aan triggers (actiesoort "script").</summary>
public static class Scripts
{
    private static ScriptMotor? _gekoppeld;

    public static void Koppel(ScriptMotor motor)
    {
        if (Interlocked.Exchange(ref _gekoppeld, motor) is not null) return; // bronnen één keer registreren
        Functies.RegistreerBron(() => _gekoppeld!.Functies(), id => _gekoppeld!.ZoekFunctie(id));
        TriggerActies.Registreer("script", (actie, ctx) =>
        {
            if (string.IsNullOrWhiteSpace(actie.Script)) throw new InvalidOperationException("geen script opgegeven");
            _gekoppeld!.Start(actie.Script, ctx.Venster);
        });
    }
}
