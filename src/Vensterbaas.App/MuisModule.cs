using System.Runtime.InteropServices;
using Microsoft.Win32;
using Vensterbaas.Kern;
using Vensterbaas.Kern.Interop;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>
/// Mouse Management: cursor laten doorlopen langs de buitenrand en niet blijven haken op ongelijke schermranden.
/// Werkt met een WH_MOUSE_LL-hook op de UI-thread. De hook doet alleen rekenwerk op een vooraf
/// opgehaalde schermlijst (geen Win32-opvragingen per beweging) en geeft snel terug.
/// Alles in fysieke pixels: het proces is PerMonitorV2, dus hookcoördinaten, monitorgrenzen en SetCursorPos zijn fysiek.
/// </summary>
internal sealed class MuisModule : IDisposable
{
    private const int WH_MOUSE_LL = 14, WM_MOUSEMOVE = 0x0200;

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc proc, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);

    private readonly Func<MuisInstellingen> _instellingen;
    private readonly LowLevelMouseProc _proc; // veld: houdt de delegate in leven zolang de hook bestaat
    private IntPtr _hook;
    private volatile Rechthoek[] _schermen = Array.Empty<Rechthoek>();
    private MuisOpties _opties;
    private Punt _vorige;

    public MuisModule(Func<MuisInstellingen> instellingen)
    {
        _instellingen = instellingen;
        _proc = HookProc;
        SystemEvents.DisplaySettingsChanged += SchermenGewijzigd;
        Herlaad();
    }

    /// <summary>Zet de hook aan of uit volgens de instellingen en haalt de schermlijst opnieuw op.</summary>
    public void Herlaad()
    {
        _opties = Muis.Opties(_instellingen());
        _schermen = Scherm.Alle().Select(s => s.Grenzen).ToArray();
        if (_opties.IetsAan && _hook == IntPtr.Zero)
        {
            if (GetCursorPos(out var p)) _vorige = new Punt(p.X, p.Y);
            _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) Log.Schrijf("Muisbeheer: hook niet gezet, fout " + Marshal.GetLastWin32Error());
            else Log.Schrijf($"Muisbeheer aan ({_opties}), {_schermen.Length} scherm(en)");
        }
        else if (!_opties.IetsAan && _hook != IntPtr.Zero)
        {
            Ontkoppel();
            Log.Schrijf("Muisbeheer uit");
        }
    }

    /// <summary>Of de hook op dit moment actief is (voor de proefbank en het logboek).</summary>
    public bool Actief => _hook != IntPtr.Zero;

    private void SchermenGewijzigd(object? sender, EventArgs e) =>
        _schermen = Scherm.Alle().Select(s => s.Grenzen).ToArray();

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == WM_MOUSEMOVE)
        {
            try
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                var nieuwe = new Punt(info.pt.X, info.pt.Y);
                var doel = Muis.NieuwePositie(_schermen, _vorige, nieuwe, _opties);
                if (doel is { } d && SetCursorPos(d.X, d.Y))
                {
                    _vorige = d;
                    return 1; // deze beweging vervangen door de sprong
                }
                _vorige = nieuwe;
            }
            catch (Exception ex) { Log.Schrijf("FOUT in muishook: " + ex.Message); }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private void Ontkoppel()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= SchermenGewijzigd;
        Ontkoppel();
    }
}
