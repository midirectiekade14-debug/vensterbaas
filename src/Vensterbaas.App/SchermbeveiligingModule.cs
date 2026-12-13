using System.Diagnostics;
using System.Runtime.InteropServices;
using Vensterbaas.Kern;
using Vensterbaas.Kern.Interop;
using static Vensterbaas.Kern.Interop.NativeMethods;

namespace Vensterbaas.App;

/// <summary>
/// Multi-Monitor Screen Savers: na N minuten zonder invoer een eigen screensaver, gespreid over alle schermen
/// of per scherm een andere bron. Een Windows-screensaver (.scr) draait in preview-modus ("/p &lt;hwnd&gt;")
/// in een eigen randloos topmost venster; de processen zitten in een job en worden bij stoppen beëindigd.
/// Windows' eigen screensaverinstelling blijft onaangeroerd.
/// Stoppen: toets, muisknop of muisbeweging boven de drempel (low-level hooks, alleen zolang hij draait),
/// of het bericht <see cref="WM_STOPPEN"/> aan het venster "Vensterbaas schermbeveiliging".
/// </summary>
internal sealed class SchermbeveiligingModule : IDisposable
{
    public const string FunctieId = "schermbeveiliging-starten";
    public const string BerichtTitel = "Vensterbaas schermbeveiliging";
    public const int WM_STARTEN = 0x8000 + 0x51, WM_STOPPEN = 0x8000 + 0x52; // WM_APP + n

    private const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14, WM_MOUSEMOVE = 0x0200;

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize, dwTime; }

    private delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc proc, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO lii);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int stand);

    private readonly Func<SchermbeveiligingInstellingen> _instellingen;
    private readonly BerichtVenster _bericht;
    private readonly System.Windows.Forms.Timer _klok = new() { Interval = 2000 };
    private readonly SchermbeveiligingIdle _idle = new();
    private readonly List<SchermbeveiligingVenster> _vensters = new();
    private readonly List<Process> _processen = new();
    private readonly ProcesJob _job = new();
    private readonly LowLevelProc _muisProc, _toetsProc; // velden: houden de delegates in leven
    private readonly Stopwatch _tijd = Stopwatch.StartNew();
    private IntPtr _muisHook, _toetsHook;
    private StopDetector? _stop;
    private bool _stopGevraagd;

    public bool Loopt => _vensters.Count > 0;

    public SchermbeveiligingModule(Func<SchermbeveiligingInstellingen> instellingen)
    {
        _instellingen = instellingen;
        _bericht = new BerichtVenster(this);
        _muisProc = MuisHook;
        _toetsProc = ToetsHook;
        var functie = new Functie(FunctieId, "Schermbeveiliging nu starten", "Schermbeveiliging",
            _ => PostMessage(_bericht.Handle, WM_STARTEN, IntPtr.Zero, IntPtr.Zero)); // kan van elke thread komen
        Functies.RegistreerBron(() => new[] { functie }, id => string.Equals(id, FunctieId, StringComparison.OrdinalIgnoreCase) ? functie : null);
        _klok.Tick += (_, _) => MeetIdle();
        _klok.Start(); // goedkoop; leest Aan bij elke meting, dus geen herlaad nodig
    }

    /// <summary>Vanuit het traymenu of een sneltoets: true als dit de screensaverfunctie was.</summary>
    public bool VoerUit(string functieId)
    {
        if (!string.Equals(functieId, FunctieId, StringComparison.OrdinalIgnoreCase)) return false;
        Start("handmatig");
        return true;
    }

    private void MeetIdle()
    {
        var inst = _instellingen();
        if (!inst.Aan) return;
        var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref lii)) return;
        uint ms = unchecked((uint)Environment.TickCount - lii.dwTime);
        if (!_idle.Stap(TimeSpan.FromMilliseconds(ms), inst.Minuten, Loopt)) return;
        int stand = SHQueryUserNotificationState(out int s) == 0 ? s : Schermbeveiliging.QUNS_ACCEPTS_NOTIFICATIONS;
        var lopend = inst.Uitsluiten.Count == 0 ? Array.Empty<string>() : Process.GetProcesses().Select(p => p.ProcessName).ToArray();
        if (!Schermbeveiliging.MagStarten(stand, lopend, inst.Uitsluiten)) return; // volgende meting opnieuw proberen
        Start($"idle {inst.Minuten} min");
    }

    public void Start(string reden)
    {
        if (Beleid.Huidig.Uit(BeleidFunctie.Schermbeveiliging)) return; // ook sneltoets, trigger en bericht
        if (Loopt) return;
        _idle.Gestart();
        var inst = _instellingen();
        var plan = Schermbeveiliging.Plan(inst, Scherm.Alle().Select(s => s.Grenzen).ToList());
        foreach (var vlak in plan)
        {
            var v = new SchermbeveiligingVenster(vlak, Math.Max(1, inst.DiashowSeconden));
            _vensters.Add(v);
            v.Toon();
            if (vlak.Bron.Soort == BronSoort.Scr) StartScr(v, vlak);
            else Log.Schrijf($"Schermbeveiliging scherm {vlak.Scherm} {vlak.Grenzen}: {vlak.Bron.AlsTekst()}");
        }
        _stop = new StopDetector(inst.StopDrempel, TimeSpan.FromMilliseconds(750));
        _stop.Begin(_tijd.Elapsed, GetCursorPos(out var c) ? new Punt(c.X, c.Y) : null);
        _stopGevraagd = false;
        var mod = GetModuleHandle(null);
        _muisHook = SetWindowsHookEx(WH_MOUSE_LL, _muisProc, mod, 0);
        _toetsHook = SetWindowsHookEx(WH_KEYBOARD_LL, _toetsProc, mod, 0);
        if (_muisHook == IntPtr.Zero || _toetsHook == IntPtr.Zero) Log.Schrijf("Schermbeveiliging: invoerhook niet gezet: " + Marshal.GetLastWin32Error());
        Cursor.Hide();
        Log.Schrijf($"Schermbeveiliging gestart ({reden}), {inst.Modus}, {plan.Count} venster(s)");
    }

    private void StartScr(SchermbeveiligingVenster v, SchermbeveiligingVlak vlak)
    {
        var pad = SchermbeveiligingBron.ScrPad(vlak.Bron.Pad, Environment.SystemDirectory);
        if (!File.Exists(pad)) { Log.Schrijf($"Schermbeveiliging scherm {vlak.Scherm}: {pad} bestaat niet, zwart"); return; }
        var args = SchermbeveiligingBron.PreviewArgumenten(v.Handle);
        try
        {
            var p = Process.Start(new ProcessStartInfo(pad, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(pad) })!;
            _job.Voeg(p);
            _processen.Add(p);
            Log.Schrijf($"Schermbeveiliging scherm {vlak.Scherm} {vlak.Grenzen}: {Path.GetFileName(pad)} {args}, pid {p.Id}");
        }
        catch (Exception ex) { Log.Schrijf($"Schermbeveiliging scherm {vlak.Scherm}: {pad} starten mislukt: {ex.Message}"); }
    }

    public void Stop(string reden)
    {
        if (!Loopt) return;
        if (_muisHook != IntPtr.Zero) { UnhookWindowsHookEx(_muisHook); _muisHook = IntPtr.Zero; }
        if (_toetsHook != IntPtr.Zero) { UnhookWindowsHookEx(_toetsHook); _toetsHook = IntPtr.Zero; }
        _stop = null;
        int beeindigd = 0;
        foreach (var p in _processen) // alleen de eigen processen
        {
            try
            {
                if (!p.HasExited) { p.Kill(); beeindigd++; }
                p.WaitForExit(3000);
            }
            catch (Exception ex) { Log.Schrijf("Schermbeveiliging: proces stoppen: " + ex.Message); }
            p.Dispose();
        }
        _processen.Clear();
        foreach (var v in _vensters) v.Dispose();
        _vensters.Clear();
        Cursor.Show();
        Log.Schrijf($"Schermbeveiliging gestopt ({reden}), {beeindigd} scr-proces(sen) beëindigd");
    }

    /// <summary>Hooks geven snel terug; het echte stoppen gaat via de berichtenlus.</summary>
    private void VraagStop()
    {
        if (_stopGevraagd) return;
        _stopGevraagd = true;
        PostMessage(_bericht.Handle, WM_STOPPEN, (IntPtr)1, IntPtr.Zero);
    }

    private IntPtr MuisHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _stop is not null)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            bool stoppen = (int)wParam == WM_MOUSEMOVE ? _stop.Muis(new Punt(info.pt.X, info.pt.Y), _tijd.Elapsed) : _stop.Knop(_tijd.Elapsed);
            if (stoppen) VraagStop();
        }
        return CallNextHookEx(_muisHook, nCode, wParam, lParam);
    }

    private IntPtr ToetsHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _stop is not null && _stop.Knop(_tijd.Elapsed)) VraagStop();
        return CallNextHookEx(_toetsHook, nCode, wParam, lParam);
    }

    /// <summary>Submenu voor het traymenu.</summary>
    public ToolStripMenuItem Menu(Action bewaar)
    {
        var inst = _instellingen();
        var menu = new ToolStripMenuItem("Schermbeveiliging");
        menu.DropDownItems.Add("Nu starten", null, (_, _) => Start("handmatig"));
        menu.DropDownItems.Add(new ToolStripMenuItem($"Aan na {inst.Minuten} min zonder invoer", null, (_, _) => { inst.Aan = !inst.Aan; bewaar(); }) { Checked = inst.Aan });
        var wacht = new ToolStripMenuItem("Wachttijd");
        foreach (int m in new[] { 1, 2, 5, 10, 15, 20, 30, 45, 60 })
            wacht.DropDownItems.Add(new ToolStripMenuItem($"{m} min", null, (_, _) => { inst.Minuten = m; bewaar(); }) { Checked = inst.Minuten == m });
        menu.DropDownItems.Add(wacht);
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(new ToolStripMenuItem("Gespreid over alle schermen", null, (_, _) => { inst.Modus = SchermbeveiligingModus.Gespreid; bewaar(); })
            { Checked = inst.Modus == SchermbeveiligingModus.Gespreid });
        menu.DropDownItems.Add(new ToolStripMenuItem("Per scherm een eigen bron", null, (_, _) => { inst.Modus = SchermbeveiligingModus.PerScherm; bewaar(); })
            { Checked = inst.Modus == SchermbeveiligingModus.PerScherm });
        var scrs = Schermbeveiliging.ScrBestanden(Environment.SystemDirectory);
        menu.DropDownItems.Add(BronMenu("Bron (gespreid en standaard)", inst.Bron, b => { inst.Bron = b; bewaar(); }, scrs));
        foreach (var s in Scherm.Alle())
        {
            var regel = inst.Schermen.LastOrDefault(r => r.Scherm == s.Nummer);
            menu.DropDownItems.Add(BronMenu($"Scherm {s.Nummer} ({s.Grenzen.Breedte}x{s.Grenzen.Hoogte})", regel?.Bron ?? inst.Bron, b =>
            {
                if (regel is null) inst.Schermen.Add(new SchermbeveiligingScherm { Scherm = s.Nummer, Bron = b });
                else regel.Bron = b;
                bewaar();
            }, scrs));
        }
        return menu;
    }

    private static ToolStripMenuItem BronMenu(string titel, string huidig, Action<string> zet, IReadOnlyList<string> scrs)
    {
        var h = SchermbeveiligingBron.Lees(huidig);
        var sub = new ToolStripMenuItem(titel);
        sub.DropDownItems.Add(new ToolStripMenuItem("Zwart", null, (_, _) => zet("zwart")) { Checked = h.Soort == BronSoort.Zwart });
        sub.DropDownItems.Add(new ToolStripMenuItem("Diashow uit map…", null, (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Map met afbeeldingen voor de diashow" };
            if (dlg.ShowDialog() == DialogResult.OK) zet(new SchermbeveiligingBron(BronSoort.Diashow, dlg.SelectedPath).AlsTekst());
        }) { Checked = h.Soort == BronSoort.Diashow, ToolTipText = h.Soort == BronSoort.Diashow ? h.Pad : null });
        if (scrs.Count > 0) sub.DropDownItems.Add(new ToolStripSeparator());
        foreach (var scr in scrs)
            sub.DropDownItems.Add(new ToolStripMenuItem(Path.GetFileNameWithoutExtension(scr), null, (_, _) => zet(scr))
                { Checked = h.Soort == BronSoort.Scr && string.Equals(Path.GetFileName(h.Pad), scr, StringComparison.OrdinalIgnoreCase) });
        return sub;
    }

    public void Dispose()
    {
        Stop("afsluiten");
        _klok.Dispose();
        _bericht.DestroyHandle();
        _job.Dispose();
    }

    /// <summary>Verborgen venster met vaste titel: ontvangt starten/stoppen (proefbericht, functie van een andere thread).</summary>
    private sealed class BerichtVenster : NativeWindow
    {
        private readonly SchermbeveiligingModule _module;

        public BerichtVenster(SchermbeveiligingModule module)
        {
            _module = module;
            CreateHandle(new CreateParams { Caption = BerichtTitel });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_STARTEN) { _module.Start("bericht"); return; }
            if (m.Msg == WM_STOPPEN) { _module.Stop(m.WParam == (IntPtr)1 ? "invoer" : "bericht"); return; }
            base.WndProc(ref m);
        }
    }
}

/// <summary>Randloos topmost venster op de grenzen van één scherm (of alle schermen samen): zwart, diashow, of gastheer van een .scr.</summary>
internal sealed class SchermbeveiligingVenster : Form
{
    private const int WM_DPICHANGED = 0x02E0;
    private const uint SWP_SHOWWINDOW = 0x0040;

    private readonly SchermbeveiligingVlak _vlak;
    private readonly IReadOnlyList<string> _afbeeldingen = Array.Empty<string>();
    private readonly System.Windows.Forms.Timer? _wissel;
    private readonly Random _rnd = new();
    private Image? _beeld;
    private string? _huidig;

    public SchermbeveiligingVenster(SchermbeveiligingVlak vlak, int diashowSeconden)
    {
        _vlak = vlak;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.Black;
        DoubleBuffered = true;
        Text = SchermbeveiligingModule.BerichtTitel + " " + vlak.Scherm;
        if (vlak.Bron.Soort == BronSoort.Diashow)
        {
            _afbeeldingen = Wallpaper.AfbeeldingenIn(Environment.ExpandEnvironmentVariables(vlak.Bron.Pad));
            _wissel = new System.Windows.Forms.Timer { Interval = diashowSeconden * 1000 };
            _wissel.Tick += (_, _) => Volgende();
            Volgende();
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= (int)(WS_EX_TOPMOST | WS_EX_TOOLWINDOW);
            cp.Style |= 0x02000000; // WS_CLIPCHILDREN: het .scr-kindvenster tekent zelf
            return cp;
        }
    }

    public void Toon()
    {
        var g = _vlak.Grenzen;
        // Ook WinForms' eigen grenzen zetten (fysieke pixels: PerMonitorV2, geen autoschaal), anders zet het venster zichzelf terug op 300x300.
        Bounds = new Rectangle(g.Links, g.Boven, g.Breedte, g.Hoogte);
        Show();
        SetWindowPos(Handle, HWND_TOPMOST, g.Links, g.Boven, g.Breedte, g.Hoogte, SWP_NOOWNERZORDER | SWP_SHOWWINDOW);
        _wissel?.Start();
    }

    private void Volgende()
    {
        var pad = Wallpaper.Volgende(_afbeeldingen, _huidig, true, _rnd);
        if (pad is null || pad == _huidig) return;
        try
        {
            var nieuw = Image.FromFile(pad);
            _beeld?.Dispose();
            _beeld = nieuw;
            _huidig = pad;
            Invalidate();
        }
        catch (Exception ex) { Log.Schrijf($"Schermbeveiliging diashow {pad}: {ex.Message}"); }
    }

    /// <summary>Diashow: afbeelding passend en gecentreerd op zwart.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_beeld is null || ClientSize.Width == 0 || ClientSize.Height == 0) return;
        double schaal = Math.Min((double)ClientSize.Width / _beeld.Width, (double)ClientSize.Height / _beeld.Height);
        int w = (int)(_beeld.Width * schaal), h = (int)(_beeld.Height * schaal);
        e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        e.Graphics.DrawImage(_beeld, (ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_DPICHANGED)
        {
            // Niet schalen: het venster blijft precies op de fysieke grenzen.
            var g = _vlak.Grenzen;
            SetWindowPos(Handle, IntPtr.Zero, g.Links, g.Boven, g.Breedte, g.Hoogte, SWP_NOZORDER | SWP_NOACTIVATE);
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _wissel?.Dispose(); _beeld?.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>Job met KILL_ON_JOB_CLOSE: stopt Vensterbaas onverwacht, dan sterven de .scr-processen mee.</summary>
internal sealed class ProcesJob : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BASIC_LIMIT
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EXTENDED_LIMIT
    {
        public BASIC_LIMIT Basic;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; // IO_COUNTERS
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr sa, string? naam);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(IntPtr job, int soort, ref EXTENDED_LIMIT info, int lengte);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proces);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    private IntPtr _job;

    public ProcesJob()
    {
        _job = CreateJobObject(IntPtr.Zero, null);
        var info = new EXTENDED_LIMIT { Basic = new BASIC_LIMIT { LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE } };
        if (_job != IntPtr.Zero && !SetInformationJobObject(_job, JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf<EXTENDED_LIMIT>()))
            Log.Schrijf("Schermbeveiliging: job instellen mislukt: " + Marshal.GetLastWin32Error());
    }

    public void Voeg(Process p)
    {
        if (_job != IntPtr.Zero && !AssignProcessToJobObject(_job, p.Handle))
            Log.Schrijf("Schermbeveiliging: proces niet in job: " + Marshal.GetLastWin32Error());
    }

    public void Dispose()
    {
        if (_job != IntPtr.Zero) CloseHandle(_job);
        _job = IntPtr.Zero;
    }
}
