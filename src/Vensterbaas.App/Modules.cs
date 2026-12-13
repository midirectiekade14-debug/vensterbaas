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

    public WallpaperModule(Func<WallpaperInstellingen> instellingen)
    {
        _instellingen = instellingen;
        _klok.Tick += (_, _) => Volgende();
        Herlaad();
    }

    public void Herlaad()
    {
        var inst = _instellingen();
        _klok.Stop();
        if (!inst.Aan || inst.Schermen.Count == 0) return;
        if (Enum.TryParse<WallpaperPositie>(inst.Positie, true, out var pos))
            Probeer(() => Wallpaper.ZetPositie(pos));
        Volgende();
        _klok.Interval = Math.Max(1, inst.WisselMinuten) * 60_000;
        _klok.Start();
    }

    public void Volgende()
    {
        var inst = _instellingen();
        if (!inst.Aan) return;
        Probeer(() =>
        {
            var ids = Wallpaper.MonitorIds(Scherm.Alle());
            foreach (var s in inst.Schermen)
            {
                if (!ids.TryGetValue(s.Scherm, out var id)) continue;
                var lijst = Wallpaper.AfbeeldingenIn(Environment.ExpandEnvironmentVariables(s.Bron));
                _huidig.TryGetValue(s.Scherm, out var nu);
                var volgende = Wallpaper.Volgende(lijst, nu, inst.Willekeurig, _rnd);
                if (volgende is null || volgende == nu) continue;
                Wallpaper.Zet(id, volgende);
                _huidig[s.Scherm] = volgende;
            }
        });
    }

    private static void Probeer(Action a)
    {
        try { a(); } catch (Exception ex) { Log.Schrijf("Wallpaper: " + ex.Message); }
    }

    public void Dispose() => _klok.Dispose();
}
