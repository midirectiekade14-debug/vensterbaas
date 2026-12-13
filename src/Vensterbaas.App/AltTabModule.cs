using System.Runtime.InteropServices;
using Vensterbaas.Kern;
using Vensterbaas.Kern.Interop;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>
/// Alt+Tab Handler: eigen vensterwisselaar met filter per scherm.
/// Een WH_KEYBOARD_LL-hook (alleen als de functie aan staat) slikt Tab bij ingedrukte Alt en Esc terwijl de wisselaar open is,
/// en post een opdracht naar het ontvangervenster. Alt zelf wordt nooit geslikt, zodat hij niet "vast" kan blijven staan.
/// Het proefbericht "Vensterbaas.AltTab.Proef" (wParam = AltTabOpdracht) komt bij hetzelfde ontvangervenster binnen
/// en volgt dus precies hetzelfde pad als de toetsen na de hook.
/// Faalt de hook of slaat Windows hem over (te traag), dan gaat de toets door en werkt Windows' eigen Alt+Tab.
/// </summary>
internal sealed class AltTabModule : IDisposable
{
    public const string OntvangerTitel = "Vensterbaas Alt+Tab ontvanger";

    /// <summary>Extra proefvragen (wParam) die alleen iets teruggeven: aantal, venster op plek lParam, selectie, aantal panelen.</summary>
    private const int VraagAantal = 10, VraagItem = 11, VraagSelectie = 12, VraagPanelen = 13;

    private const int WH_KEYBOARD_LL = 13, VK_TAB = 0x09, VK_ESCAPE = 0x1B, VK_MENU = 0x12, VK_LMENU = 0xA4, VK_RMENU = 0xA5,
        VK_CONTROL = 0x11, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    private const uint LLKHF_INJECTED = 0x10, LLKHF_ALTDOWN = 0x20, LLKHF_UP = 0x80;
    private const ushort MaskerToets = 0xE8; // niet toegewezen virtuele toets
    private static readonly IntPtr EigenMerk = new(0x56424154); // "VBAT": eigen geïnjecteerde toetsen herkennen

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InvoerUnie u; }
    [StructLayout(LayoutKind.Explicit)]
    private struct InvoerUnie { [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public MOUSEINPUT mi; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc proc, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string naam);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern uint SendInput(uint n, INPUT[] inputs, int grootte);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint van, uint naar, bool koppel);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr h);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);

    private readonly Func<AltTabInstellingen> _instellingen;
    private readonly LowLevelKeyboardProc _proc; // veld: houdt de delegate in leven zolang de hook bestaat
    private readonly Ontvanger _ontvanger;
    private readonly uint _bericht;
    private readonly System.Windows.Forms.Timer _altWacht = new() { Interval = 100 };
    private readonly List<AltTabVenster> _vensters = new();
    private IntPtr _hook;
    private bool _hookOpen;      // alleen door de hook gelezen/gezet (zelfde thread)
    private AltTabSessie? _sessie;
    private bool _doorHook;      // sessie door echte toetsen geopend: Alt-bewaking aan

    public AltTabModule(Func<AltTabInstellingen> instellingen)
    {
        _instellingen = instellingen;
        _proc = HookProc;
        _bericht = RegisterWindowMessage("Vensterbaas.AltTab.Proef");
        _ontvanger = new Ontvanger(this);
        _altWacht.Tick += (_, _) => BewaakAlt();
        Herlaad();
    }

    /// <summary>Of de hook op dit moment actief is.</summary>
    public bool Actief => _hook != IntPtr.Zero;

    public void Herlaad()
    {
        bool aan = _instellingen().Aan;
        if (aan && _hook == IntPtr.Zero)
        {
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) Log.Schrijf("Alt+Tab: hook niet gezet, fout " + Marshal.GetLastWin32Error() + "; Windows' eigen Alt+Tab blijft werken");
            else Log.Schrijf($"Alt+Tab aan: hook gezet, stand {_instellingen().Stand}");
        }
        else if (!aan && _hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
            _hookOpen = false;
            Sluit();
            Log.Schrijf("Alt+Tab uit");
        }
    }

    /// <summary>De hook: alleen vlaggen lezen, beslissen en posten. Nooit wachten, nooit Alt slikken.</summary>
    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                if ((k.flags & LLKHF_INJECTED) != 0 && k.dwExtraInfo == EigenMerk) return CallNextHookEx(_hook, nCode, wParam, lParam);
                var toets = k.vkCode switch
                {
                    VK_TAB => HookToets.Tab,
                    VK_ESCAPE => HookToets.Esc,
                    VK_MENU or VK_LMENU or VK_RMENU => HookToets.Alt,
                    _ => HookToets.Anders,
                };
                if (toets != HookToets.Anders)
                {
                    bool omlaag = (k.flags & LLKHF_UP) == 0;
                    bool shift = false, ctrlOfWin = false;
                    if (toets == HookToets.Tab && omlaag)
                    {
                        shift = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
                        ctrlOfWin = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0 || (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
                    }
                    var b = AltTab.Besluit(toets, omlaag, (k.flags & LLKHF_ALTDOWN) != 0, shift, ctrlOfWin, _hookOpen);
                    _hookOpen = b.Open;
                    if (b.Opdracht is { } o) PostMessage(_ontvanger.Handle, _bericht, (IntPtr)(int)o, (IntPtr)1);
                    if (b.Slikken) return (IntPtr)1;
                }
            }
        }
        catch { /* bij elke fout: doorgeven, dan werkt Windows' eigen afhandeling */ }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>Gemeenschappelijk pad voor hook en proefroute. lParam 1 = afkomstig van de hook.</summary>
    private IntPtr Verwerk(int wParam, IntPtr lParam)
    {
        try
        {
            switch (wParam)
            {
                case VraagAantal: return (IntPtr)(_sessie?.Volgorde.Count ?? -1);
                case VraagItem: return _sessie is { } s && (int)lParam >= 0 && (int)lParam < s.Volgorde.Count ? s.Volgorde[(int)lParam].Handle : IntPtr.Zero;
                case VraagSelectie: return _sessie?.Geselecteerd?.Handle ?? IntPtr.Zero;
                case VraagPanelen: return (IntPtr)_vensters.Count(v => v.Visible);
            }
            var opdracht = (AltTabOpdracht)wParam;
            bool doorHook = lParam == (IntPtr)1;
            switch (opdracht)
            {
                case AltTabOpdracht.Open or AltTabOpdracht.Volgende or AltTabOpdracht.Vorige when _sessie is null:
                    Open(opdracht, doorHook);
                    break;
                case AltTabOpdracht.Volgende:
                    _sessie!.Volgende(); Ververs();
                    break;
                case AltTabOpdracht.Vorige:
                    _sessie!.Vorige(); Ververs();
                    break;
                case AltTabOpdracht.Kies:
                    var gekozen = _sessie?.Geselecteerd;
                    Sluit();
                    if (gekozen is not null) Activeer(gekozen);
                    break;
                case AltTabOpdracht.Annuleer:
                    Sluit();
                    Log.Schrijf("Alt+Tab geannuleerd");
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Schrijf("Alt+Tab: " + ex.Message);
            Sluit();
        }
        return IntPtr.Zero;
    }

    private void Open(AltTabOpdracht opdracht, bool doorHook)
    {
        var inst = _instellingen();
        var schermen = Scherm.Alle();
        var items = Venster.AlleAppVensters()
            .Select(v => new AltTabItem(v.Handle, v.Titel, Scherm.VanVenster(v.Handle, schermen).Nummer))
            .ToList();
        int huidig = HuidigScherm(inst.SchermVan, schermen, items);
        _sessie = new AltTabSessie(items, inst.Stand, huidig, schermen.Select(s => s.Nummer).ToList());
        _sessie.Begin(opdracht);
        _doorHook = doorHook;

        var iconen = new Dictionary<IntPtr, Icon?>();
        foreach (var i in _sessie.Volgorde) iconen[i.Handle] = VensterIcoon.Van(i.Handle);
        foreach (var paneel in _sessie.Panelen)
        {
            var scherm = schermen.First(s => s.Nummer == paneel.Scherm);
            var venster = new AltTabVenster(paneel, scherm, iconen);
            _vensters.Add(venster);
            venster.Toon(_sessie.Geselecteerd?.Handle ?? IntPtr.Zero);
        }
        Log.Schrijf($"Alt+Tab open ({inst.Stand}, scherm {huidig}): {_sessie.Volgorde.Count} vensters, selectie {_sessie.Selectie}: "
            + string.Join(" | ", _sessie.Volgorde.Select(i => i.Titel)));

        if (doorHook)
        {
            // Zonder tussentoets ziet de voorgrondapp straks "Alt alleen" en opent zijn menu; een niet-toegewezen toets voorkomt dat.
            // Alleen bij echte toetsen van de gebruiker; de proefroute komt hier nooit.
            var masker = new[]
            {
                new INPUT { type = 1, u = new InvoerUnie { ki = new KEYBDINPUT { wVk = MaskerToets, dwExtraInfo = EigenMerk } } },
                new INPUT { type = 1, u = new InvoerUnie { ki = new KEYBDINPUT { wVk = MaskerToets, dwFlags = 2, dwExtraInfo = EigenMerk } } },
            };
            SendInput(2, masker, Marshal.SizeOf<INPUT>());
            _altWacht.Start();
        }
    }

    private static int HuidigScherm(AltTabSchermBron bron, IReadOnlyList<Scherm> schermen, IReadOnlyList<AltTabItem> items)
    {
        if (bron == AltTabSchermBron.Muis && GetCursorPos(out var p))
        {
            var m = MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST);
            var s = schermen.FirstOrDefault(x => x.Handle == m);
            if (s is not null) return s.Nummer;
        }
        // Actief venster; op een bureaublad zonder invoer (proefbank) is er geen voorgrond: dan het bovenste appvenster.
        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero) return Scherm.VanVenster(GetAncestor(fg, GA_ROOT), schermen).Nummer;
        return items.Count > 0 ? items[0].Scherm : schermen.FirstOrDefault(s => s.Hoofdscherm)?.Nummer ?? 1;
    }

    private void Ververs()
    {
        var h = _sessie?.Geselecteerd?.Handle ?? IntPtr.Zero;
        foreach (var v in _vensters) v.Selecteer(h);
    }

    /// <summary>Vangnet: is Alt los terwijl de hook het loslaten miste, dan alsnog kiezen.</summary>
    private void BewaakAlt()
    {
        if (_sessie is null || !_doorHook) { _altWacht.Stop(); return; }
        if ((GetAsyncKeyState(VK_MENU) & 0x8000) == 0)
        {
            _hookOpen = false;
            Verwerk((int)AltTabOpdracht.Kies, IntPtr.Zero);
        }
    }

    private void Sluit()
    {
        _altWacht.Stop();
        _sessie = null;
        _doorHook = false;
        foreach (var v in _vensters) v.Dispose();
        _vensters.Clear();
    }

    /// <summary>Activeren met de gebruikelijke truc: koppel kort aan de invoerthread van het huidige voorgrondvenster.</summary>
    private static void Activeer(AltTabItem item)
    {
        var h = item.Handle;
        if (!IsWindow(h)) return;
        if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
        var fg = GetForegroundWindow();
        uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out _);
        uint eigen = GetCurrentThreadId();
        AllowSetForegroundWindow(-1); // ASFW_ANY: ook het doelproces mag daarna zelf naar voren
        bool gekoppeld = fgThread != 0 && fgThread != eigen && AttachThreadInput(eigen, fgThread, true);
        try
        {
            BringWindowToTop(h);
            SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);
            bool ok = SetForegroundWindow(h);
            Log.Schrijf($"Alt+Tab gekozen: \"{item.Titel}\" (voorgrond {(ok ? "gezet" : "geweigerd")})");
        }
        finally
        {
            if (gekoppeld) AttachThreadInput(eigen, fgThread, false);
        }
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        Sluit();
        _altWacht.Dispose();
        _ontvanger.DestroyHandle();
    }

    /// <summary>Verborgen topvenster dat hookopdrachten en het proefbericht ontvangt (vindbaar met FindWindow).</summary>
    private sealed class Ontvanger : NativeWindow
    {
        private readonly AltTabModule _module;

        public Ontvanger(AltTabModule module)
        {
            _module = module;
            CreateHandle(new CreateParams { Caption = OntvangerTitel });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == (int)_module._bericht && _module._bericht != 0)
            {
                m.Result = _module.Verwerk(m.WParam.ToInt32(), m.LParam);
                return;
            }
            base.WndProc(ref m);
        }
    }
}

/// <summary>Traymenu "Alt+Tab-wisselaar": aan/uit en de stand.</summary>
internal static class AltTabMenu
{
    public static ToolStripMenuItem Maak(AltTabInstellingen inst, Action bewaar, Action herlaad)
    {
        var menu = new ToolStripMenuItem("Alt+Tab-wisselaar") { Checked = inst.Aan };
        menu.DropDownItems.Add(new ToolStripMenuItem("Aan", null, (_, _) => { inst.Aan = !inst.Aan; bewaar(); herlaad(); }) { Checked = inst.Aan });
        menu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (stand, tekst) in new[]
        {
            (AltTabStand.DitScherm, "Alleen vensters van dit scherm"),
            (AltTabStand.AlleVensters, "Alle vensters"),
            (AltTabStand.AlleSchermenEigen, "Op elk scherm: eigen vensters"),
            (AltTabStand.AlleSchermenAlles, "Op elk scherm: alle vensters"),
        })
            menu.DropDownItems.Add(new ToolStripMenuItem(tekst, null, (_, _) => { inst.Stand = stand; bewaar(); herlaad(); }) { Checked = inst.Stand == stand });
        menu.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (bron, tekst) in new[] { (AltTabSchermBron.ActiefVenster, "Dit scherm = scherm van actief venster"), (AltTabSchermBron.Muis, "Dit scherm = scherm van de muis") })
            menu.DropDownItems.Add(new ToolStripMenuItem(tekst, null, (_, _) => { inst.SchermVan = bron; bewaar(); }) { Checked = inst.SchermVan == bron });
        return menu;
    }
}
