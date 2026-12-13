using Vensterbaas.Kern;

namespace Vensterbaas.App;

/// <summary>
/// Scripted Functions: elk .cs-bestand in &lt;gegevensmap&gt;/scripts wordt functie "script:&lt;naam&gt;" (menu, sneltoets, trigger).
/// Scripts draaien op een achtergrondthread met tijdslimiet; fouten gaan naar het logboek en als ballon naar de tray.
/// </summary>
internal sealed class ScriptModule : IDisposable
{
    private readonly ScriptMotor _motor = ScriptMotor.Standaard;
    private readonly Control _ui = new();
    private readonly Action<string, string> _ballon;

    /// <param name="ballon">Toont (titel, tekst) als waarschuwingsballon; wordt op de UI-thread aangeroepen.</param>
    public ScriptModule(Action<string, string> ballon)
    {
        _ballon = ballon;
        _ = _ui.Handle; // handle op de UI-thread maken, zodat BeginInvoke vanaf scriptthreads werkt
        try { Directory.CreateDirectory(_motor.Map); }
        catch (Exception ex) { Log.Schrijf("Scriptmap niet aan te maken: " + ex.Message); }
        _motor.Mislukt += Mislukt;
        Scripts.Koppel(_motor);
    }

    public string Map => _motor.Map;

    /// <summary>Start het script als <paramref name="functieId"/> een script-id is; doel mag null zijn.</summary>
    public bool VoerUit(string functieId, Venster? doel)
    {
        if (!ScriptMotor.IsScriptId(functieId)) return false;
        _motor.Start(functieId, doel);
        return true;
    }

    private void Mislukt(ScriptUitkomst u)
    {
        if (_ui.IsDisposed) return;
        try { _ui.BeginInvoke(() => _ballon("Vensterbaas: script mislukt", u.Melding)); }
        catch (InvalidOperationException) { /* app sluit af */ }
    }

    public void Dispose()
    {
        _motor.Mislukt -= Mislukt;
        _ui.Dispose();
    }
}
