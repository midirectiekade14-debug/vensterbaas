using System.Runtime.InteropServices;
using Vensterbaas.Kern;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>
/// Triggers: luistert naar venster gemaakt/focus (WinEvent), ontgrendelen (WTS-sessiemelding),
/// idle en weer actief (GetLastInputInfo) en de start van Vensterbaas, en voert dan de acties uit.
/// </summary>
internal sealed class TriggerModule : IDisposable
{
    private const uint EVENT_OBJECT_CREATE = 0x8000, EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002;
    private const uint EVENT_OBJECT_NAMECHANGE = 0x800C, EVENT_OBJECT_UNCLOAKED = 0x8018;

    private readonly Func<List<Trigger>> _triggers;
    private readonly Func<Venster?> _actiefVenster;
    private readonly NieuweVensters _nieuw = new();
    private readonly IdleVolger _idle = new();
    private readonly List<WinEventHook> _hooks = new();
    private readonly SessieVenster _sessie;
    private readonly System.Windows.Forms.Timer _idleKlok = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer _startKlok = new() { Interval = 500 };

    public TriggerModule(Func<List<Trigger>> triggers, Func<Venster?> actiefVenster)
    {
        _triggers = triggers;
        _actiefVenster = actiefVenster;
        _hooks.Add(new WinEventHook(EVENT_OBJECT_CREATE, EVENT_OBJECT_SHOW, OpObjectEvent));
        _hooks.Add(new WinEventHook(EVENT_OBJECT_NAMECHANGE, EVENT_OBJECT_NAMECHANGE, OpObjectEvent));
        _hooks.Add(new WinEventHook(EVENT_OBJECT_UNCLOAKED, EVENT_OBJECT_UNCLOAKED, OpObjectEvent));
        _hooks.Add(new WinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, OpVoorgrond));
        _sessie = new SessieVenster(() => GeenVenster(TriggerGebeurtenis.Ontgrendeld));
        _idleKlok.Tick += (_, _) => MeetIdle();
        // Gestart pas uitvoeren als de berichtenlus draait.
        _startKlok.Tick += (_, _) => { _startKlok.Stop(); GeenVenster(TriggerGebeurtenis.Gestart); };
        _startKlok.Start();
        Herlaad();
    }

    /// <summary>Na "Instellingen herladen": idle-klok alleen laten lopen als er idle-triggers zijn.</summary>
    public void Herlaad()
    {
        bool idleNodig = TriggerKeuze.IdleDrempels(Lijst()).Count > 0;
        if (idleNodig && !_idleKlok.Enabled) _idleKlok.Start();
        if (!idleNodig) _idleKlok.Stop();
        Log.Schrijf($"Triggers: {Lijst().Count(t => t.Aan)} actief");
    }

    private List<Trigger> Lijst() => _triggers() ?? new List<Trigger>();

    private void OpObjectEvent(uint e, IntPtr hwnd, int obj, int child)
    {
        if (obj != OBJID_WINDOW || child != 0 || hwnd == IntPtr.Zero) return;
        switch (e)
        {
            case EVENT_OBJECT_CREATE:
                if (GetAncestor(hwnd, GA_ROOT) == hwnd) _nieuw.Gemaakt(hwnd);
                break;
            case EVENT_OBJECT_DESTROY:
                _nieuw.Weg(hwnd);
                break;
            default: // SHOW, NAMECHANGE, UNCLOAKED: misschien is het nieuwe venster nu klaar
                var v = new Venster(hwnd);
                if (_nieuw.IsNuKlaar(hwnd, () => v.IsAppVenster))
                    MetVenster(TriggerGebeurtenis.VensterGemaakt, v);
                break;
        }
    }

    private void OpVoorgrond(uint e, IntPtr hwnd, int obj, int child)
    {
        var v = new Venster(GetAncestor(hwnd, GA_ROOT));
        if (v.IsAppVenster) MetVenster(TriggerGebeurtenis.VensterFocus, v);
    }

    private void MetVenster(TriggerGebeurtenis g, Venster v)
    {
        var lijst = Lijst();
        if (!lijst.Any(t => t.Aan && t.Gebeurtenis == g)) return; // geen werk: venstergegevens niet ophalen
        Voer(TriggerKeuze.Passend(lijst, g, VensterGegevens.Van(v)), g, v);
    }

    /// <summary>Gebeurtenis zonder eigen venster: de voorwaarden gelden voor het actieve venster.</summary>
    private void GeenVenster(TriggerGebeurtenis g, int? minuten = null)
    {
        var lijst = Lijst();
        if (!lijst.Any(t => t.Aan && t.Gebeurtenis == g)) return;
        var v = _actiefVenster();
        Voer(TriggerKeuze.Passend(lijst, g, v is null ? null : VensterGegevens.Van(v), minuten), g, v);
    }

    private static void Voer(IEnumerable<Trigger> triggers, TriggerGebeurtenis g, Venster? v)
    {
        foreach (var t in triggers.ToList())
        {
            Log.Schrijf($"Trigger '{t}' ({g}){(v is null ? "" : $" op \"{v.Titel}\"")}");
            var ctx = new TriggerContext(t, g, v);
            foreach (var a in t.Acties)
            {
                try { TriggerActies.VoerUit(a, ctx); }
                catch (Exception ex) { Log.Schrijf($"Trigger '{t}', {a}: {ex.Message}"); }
            }
        }
    }

    private void MeetIdle()
    {
        var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref lii)) return;
        uint ms = unchecked((uint)Environment.TickCount - lii.dwTime);
        foreach (var o in _idle.Stap(TimeSpan.FromMilliseconds(ms), TriggerKeuze.IdleDrempels(Lijst())))
            GeenVenster(o.Gebeurtenis, o.Minuten);
    }

    public void Dispose()
    {
        foreach (var h in _hooks) h.Dispose();
        _hooks.Clear();
        _idleKlok.Dispose();
        _startKlok.Dispose();
        _sessie.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO lii);

    /// <summary>Verborgen venster dat WM_WTSSESSION_CHANGE ontvangt.</summary>
    private sealed class SessieVenster : NativeWindow, IDisposable
    {
        private const int WM_WTSSESSION_CHANGE = 0x02B1, WTS_SESSION_UNLOCK = 0x8;
        private const int NOTIFY_FOR_THIS_SESSION = 0;
        private readonly Action _ontgrendeld;
        private readonly bool _aangemeld;

        public SessieVenster(Action ontgrendeld)
        {
            _ontgrendeld = ontgrendeld;
            CreateHandle(new CreateParams());
            _aangemeld = WTSRegisterSessionNotification(Handle, NOTIFY_FOR_THIS_SESSION);
            if (!_aangemeld) Log.Schrijf("Triggers: sessiemeldingen niet beschikbaar (" + Marshal.GetLastWin32Error() + ")");
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_WTSSESSION_CHANGE && m.WParam.ToInt32() == WTS_SESSION_UNLOCK)
            {
                try { _ontgrendeld(); }
                catch (Exception ex) { Log.Schrijf("FOUT in ontgrendel-trigger: " + ex.Message); }
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (_aangemeld) WTSUnRegisterSessionNotification(Handle);
            DestroyHandle();
        }

        [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSRegisterSessionNotification(IntPtr hwnd, int flags);
        [DllImport("wtsapi32.dll")] private static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);
    }
}
