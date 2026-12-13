using Vensterbaas.Kern;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>Ontvangt WM_HOTKEY voor alle geregistreerde sneltoetsen.</summary>
internal sealed class SneltoetsVenster : NativeWindow, IDisposable
{
    private readonly Dictionary<int, string> _functies = new();
    private int _volgendeId = 1;
    public event Action<string>? Ingedrukt;

    public SneltoetsVenster() => CreateHandle(new CreateParams());

    public List<string> Registreer(IEnumerable<SneltoetsKoppeling> koppelingen)
    {
        WisAlles();
        var problemen = new List<string>();
        foreach (var k in koppelingen)
        {
            if (!Sneltoets.TryParse(k.Toetsen, out var s)) { problemen.Add($"onleesbaar: {k.Toetsen}"); continue; }
            if (Functies.Zoek(k.Functie) is null) { problemen.Add($"onbekende functie: {k.Functie}"); continue; }
            int id = _volgendeId++;
            if (RegisterHotKey(Handle, id, s.Modifiers | MOD_NOREPEAT, (uint)s.Toets))
                _functies[id] = k.Functie;
            else
                problemen.Add($"al in gebruik: {s}");
        }
        return problemen;
    }

    private void WisAlles()
    {
        foreach (var id in _functies.Keys) UnregisterHotKey(Handle, id);
        _functies.Clear();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && _functies.TryGetValue(m.WParam.ToInt32(), out var f)) Ingedrukt?.Invoke(f);
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        WisAlles();
        DestroyHandle();
    }
}

/// <summary>Een WinEvent-hook die zichzelf in leven houdt (delegate mag niet door de GC worden opgeruimd).</summary>
internal sealed class WinEventHook : IDisposable
{
    private readonly WinEventDelegate _proc;
    private IntPtr _hook;

    public WinEventHook(uint min, uint max, Action<uint, IntPtr, int, int> handler)
    {
        _proc = (_, e, hwnd, obj, child, _, _) =>
        {
            try { handler(e, hwnd, obj, child); }
            catch (Exception ex) { Log.Schrijf("FOUT in hook: " + ex); }
        };
        _hook = SetWinEventHook(min, max, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
    }
}
