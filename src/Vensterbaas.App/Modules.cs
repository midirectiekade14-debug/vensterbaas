using Vensterbaas.Kern;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>Onthoudt het laatste echte appvenster op de voorgrond, zodat functies uit het traymenu het goede venster raken.</summary>
internal sealed class VoorgrondVolger : IDisposable
{
    private readonly WinEventHook _hook;
    public IntPtr Laatste { get; private set; }

    public VoorgrondVolger()
    {
        var v = Venster.Actief();
        if (v is not null && v.IsAppVenster) Laatste = v.Handle;
        _hook = new WinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, (_, hwnd, _, _) =>
        {
            var w = new Venster(GetAncestor(hwnd, GA_ROOT));
            if (w.IsAppVenster) Laatste = w.Handle;
        });
    }

    public Venster? Doel()
    {
        var actief = Venster.Actief();
        if (actief is not null && actief.IsAppVenster) return actief;
        return Laatste != IntPtr.Zero && IsWindow(Laatste) ? new Venster(Laatste) : null;
    }

    public void Dispose() => _hook.Dispose();
}

/// <summary>Window Snapping: bij loslaten na slepen schuift het venster tegen een schermrand of buurvenster.</summary>
internal sealed class SnapModule : IDisposable
{
    private readonly Func<SnapInstellingen> _instellingen;
    private readonly WinEventHook _hook;
    private IntPtr _venster;
    private Rechthoek _start;

    public SnapModule(Func<SnapInstellingen> instellingen)
    {
        _instellingen = instellingen;
        _hook = new WinEventHook(EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND, OpEvent);
    }

    private void OpEvent(uint e, IntPtr hwnd, int obj, int child)
    {
        if (obj != OBJID_WINDOW) return;
        var v = new Venster(hwnd);
        if (e == EVENT_SYSTEM_MOVESIZESTART) { _venster = hwnd; _start = v.Rechthoek; return; }
        if (e != EVENT_SYSTEM_MOVESIZEEND || hwnd != _venster) return;
        _venster = IntPtr.Zero;

        var inst = _instellingen();
        if (!inst.Aan || v.Toestand != Toestand.Normaal) return;
        if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0) return; // Shift ingedrukt = niet snappen
        if (inst.NegeerProcessen.Contains(v.Proces, StringComparer.OrdinalIgnoreCase)) return;

        var nu = v.Rechthoek;
        if (nu.Breedte != _start.Breedte || nu.Hoogte != _start.Hoogte) return; // was formaat wijzigen, geen verplaatsing

        var werk = Scherm.AlleVirtueel().Select(s => s.Werkgebied).ToList(); // gesplitst: ook de randen van de delen
        var buren = inst.NaarVensters
            ? Venster.AlleAppVensters().Where(b => b.Handle != hwnd && b.Toestand == Toestand.Normaal).Select(b => b.Rechthoek).ToList()
            : new List<Rechthoek>();
        var doel = Geometrie.Snap(nu, werk, buren, inst.Drempel);
        if (doel == nu) return;
        v.ZetRechthoek(doel);
        Log.Schrijf($"Snap {v.Proces}: {nu} -> {doel}");
    }

    public void Dispose() => _hook.Dispose();
}

/// <summary>Achtergrond per scherm, met diashow uit een map.</summary>
internal sealed class WallpaperModule : IDisposable
{
    private readonly Func<WallpaperInstellingen> _instellingen;
    private readonly System.Windows.Forms.Timer _klok = new();
    private readonly Random _rnd = new();
    private readonly Dictionary<int, string> _huidig = new();

    // Online bronnen: ophalen gebeurt op de achtergrond, het resultaat komt via _ui terug op de UI-thread.
    private readonly OnlineOphaler _online = new(Instellingen.Map);
    private readonly CancellationTokenSource _stop = new();
    private readonly Control _ui = new();
    private readonly HashSet<string> _bezig = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _zonderSleutel = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<string>? _melden;

    public WallpaperModule(Func<WallpaperInstellingen> instellingen, Action<string>? melden = null)
    {
        _instellingen = instellingen;
        _melden = melden;
        _ = _ui.Handle;
        _klok.Tick += (_, _) => Volgende();
        Herlaad();
    }

    public void Herlaad()
    {
        var inst = _instellingen();
        _klok.Stop();
        _zonderSleutel.Clear(); // na een wijziging opnieuw melden
        if (!inst.Aan || inst.Schermen.Count == 0) return;
        if (Enum.TryParse<WallpaperPositie>(inst.Positie, true, out var pos))
            Probeer(() => Wallpaper.ZetPositie(pos));
        Volgende();
        _klok.Interval = Math.Max(1, inst.WisselMinuten) * 60_000;
        _klok.Start();
    }

    public void Volgende() => Wissel(_ => true);

    private void Wissel(Func<WallpaperScherm, bool> welke)
    {
        var inst = _instellingen();
        if (!inst.Aan) return;
        Probeer(() =>
        {
            var schermen = Scherm.Alle();
            var ids = Wallpaper.MonitorIds(schermen);
            foreach (var s in inst.Schermen.Where(welke))
            {
                if (!ids.TryGetValue(s.Scherm, out var id)) continue;
                var online = OnlineWallpaper.Lees(s.Bron);
                if (online is not null && !HaalOnline(online, schermen)) continue;
                var lijst = Wallpaper.AfbeeldingenIn(OnlineWallpaper.LokaleBron(s.Bron, Instellingen.Map));
                _huidig.TryGetValue(s.Scherm, out var nu);
                var volgende = Wallpaper.Volgende(lijst, nu, inst.Willekeurig, _rnd);
                if (volgende is null || volgende == nu) continue;
                Wallpaper.Zet(id, volgende);
                _huidig[s.Scherm] = volgende;
            }
        });
    }

    /// <summary>Start zo nodig het ophalen. False: de bron wordt overgeslagen (geen sleutel).</summary>
    private bool HaalOnline(OnlineBron bron, IReadOnlyList<Scherm> schermen)
    {
        if (!_online.HeeftSleutel(bron))
        {
            if (_zonderSleutel.Add(bron.ToString())) // één keer melden, niet bij elke wissel
            {
                Log.Schrijf("Wallpaper: " + OnlineOphaler.GeenSleutelMelding(bron));
                var tekst = OnlineOphaler.GeenSleutelMelding(bron, Tekst.Taal);
                // Uitgesteld: bij het opstarten bestaat het trayicoon nog niet.
                _ui.BeginInvoke(() => _melden?.Invoke(tekst));
            }
            return false;
        }
        var inst = _instellingen();
        if (_bezig.Contains(bron.MapNaam) || !_online.AanDeBeurt(bron, TimeSpan.FromMinutes(Math.Max(5, inst.OnlineVerversMinuten))))
            return true;
        _bezig.Add(bron.MapNaam);
        var grootste = schermen.MaxBy(s => (long)s.Grenzen.Breedte * s.Grenzen.Hoogte)!.Grenzen;
        var inGebruik = _huidig.Values.ToList();
        int maximum = inst.OnlineMaximum;
        var stop = _stop.Token;
        _ = Task.Run(async () =>
        {
            OphaalResultaat r;
            try { r = await _online.Haal(bron, grootste.Breedte, grootste.Hoogte, maximum, inGebruik, stop); }
            catch (Exception ex) { r = new OphaalResultaat(0, ex.Message); }
            if (r.Melding is not null) Log.Schrijf("Wallpaper: " + r.Melding);
            if (r.Nieuw > 0) Log.Schrijf($"Wallpaper: {r.Nieuw} nieuwe beelden van {bron}");
            if (stop.IsCancellationRequested) return;
            try { _ui.BeginInvoke(() => NaOphalen(bron)); }
            catch (InvalidOperationException) { } // app sluit net af
        });
        return true;
    }

    /// <summary>Schermen die nog niets uit deze bron tonen (lege cache bij de start) meteen vullen.</summary>
    private void NaOphalen(OnlineBron bron)
    {
        _bezig.Remove(bron.MapNaam);
        var map = OnlineWallpaper.CacheMap(bron, Instellingen.Map);
        if (Wallpaper.AfbeeldingenIn(map).Count == 0) return;
        Wissel(s => OnlineWallpaper.Lees(s.Bron)?.MapNaam == bron.MapNaam
                    && !(_huidig.TryGetValue(s.Scherm, out var nu) && nu.StartsWith(map + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Per scherm het huidige beeld met de bronvermelding (null bij een eigen bestand).</summary>
    public IReadOnlyList<(int Scherm, string Bestand, Bronvermelding? Vermelding)> Huidige() =>
        _huidig.OrderBy(p => p.Key).Select(p => (p.Key, p.Value, OnlineWallpaper.Vermelding(p.Value))).ToList();

    private static void Probeer(Action a)
    {
        try { a(); } catch (Exception ex) { Log.Schrijf("Wallpaper: " + ex.Message); }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _klok.Dispose();
        _online.Dispose();
        _ui.Dispose();
    }
}
