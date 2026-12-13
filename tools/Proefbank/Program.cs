using System.Diagnostics;
using System.Runtime.InteropServices;
using Vensterbaas.Kern;

// Proefbank: draait Vensterbaas plus testvensters op een eigen, onzichtbaar bureaublad.
// Muis, toetsenbord en vensters van de gebruiker blijven onaangeroerd: er wordt geen invoer nagebootst.
// Gebruik: Proefbank <pad-naar-Vensterbaas.exe>

namespace Proefbank;

internal static partial class Program
{
    private const uint DESKTOP_ALL = 0x01FF | 0x000F0000;
    private const int WM_SYSCOMMAND = 0x0112, SC_MOVE = 0xF010;
    private const uint CREATE_NO_WINDOW = 0x08000000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb; public string? lpReserved; public string? lpDesktop; public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr dev, IntPtr mode, uint flags, uint access, IntPtr sa);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string? app, string cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags,
        IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? klasse, string titel);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);

    /// <summary>Alleen met PROEFBANK_BEELDEN=&lt;map&gt;: opname van testvenster plus knopvenster, om het ontwerp te bekijken.</summary>
    private static void BewaarBeeld(string naam, IntPtr venster, IntPtr knoppen)
    {
        var map = Environment.GetEnvironmentVariable("PROEFBANK_BEELDEN");
        if (string.IsNullOrEmpty(map)) return;
        var rv = RectVan(venster); var rk = RectVan(knoppen);
        using var bmp = new Bitmap(rv.Breedte, Math.Max(1, rk.Onder - rv.Boven + 20));
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Gray);
            IntPtr dc = g.GetHdc(); PrintWindow(venster, dc, 2); g.ReleaseHdc(dc);
            using var kb = new Bitmap(rk.Breedte, rk.Hoogte);
            using (var gk = Graphics.FromImage(kb)) { IntPtr d2 = gk.GetHdc(); PrintWindow(knoppen, d2, 0); gk.ReleaseHdc(d2); }
            kb.MakeTransparent(Color.FromArgb(255, 1, 254));
            g.DrawImage(kb, rk.Links - rv.Links, rk.Boven - rv.Boven);
        }
        Directory.CreateDirectory(map);
        bmp.Save(Path.Combine(map, naam + ".png"));
    }

    private static readonly List<(string naam, bool ok, string detail)> Uitslagen = new();

    /// <summary>Eén regel per uitslag: tabs en regeleinden uit naam en detail halen.</summary>
    private static string Plat(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); // zelfde pixels als Vensterbaas
        if (args.Length >= 1 && args[0] == "--online-wallpaper") return OnlineWallpaperProef(args.Length > 1 ? args[1] : null);
        if (args.Length == 2 && args[0] == "--lijst") return ToonLijst(args[1]);
        if (args.Length == 1 && args[0] == "--lees-bureaublad") return LeesBureaublad();
        if (args.Length == 1 && args[0] == "--lees-splitsids") return LeesSplitsIds();
        if (args.Length >= 1 && args[0] == "--lees-tweaks") return LeesTweaks(args.Length > 1 ? args[1] : null);
        if (args.Length >= 1 && args[0] == "--monitorproef") return MonitorProef(args.Length > 1 ? args[1] : null);
        if (args.Length == 3 && args[0] == "--qr-png") return QrPng(args[1], args[2]);
        if (args.Length == 3 && args[0] == "--binnen")
        {
            Map = args[1]; Exe = args[2];
            try { ProefOpAfstand(); Proeven(); ProevenAltTab(); ProevenDimmen(); ProevenIconen(); ProefTaakbalk(); ProevenSchermbeveiliging(); ProefSplitsen(); ProefTalen(); }
            catch (Exception ex) { Uitslagen.Add(("onverwachte fout", false, ex.ToString().Replace('\n', ' '))); }
            File.WriteAllLines(Path.Combine(args[1], "uitslag.txt"),
                Uitslagen.Select(u => $"{(u.ok ? 1 : 0)}\t{Plat(u.naam)}\t{Plat(u.detail)}"));
            return 0;
        }
        if (args.Length < 1 || !File.Exists(args[0])) { Console.Error.WriteLine("Gebruik: Proefbank <Vensterbaas.exe>"); return 2; }
        string exe = Path.GetFullPath(args[0]);
        string naam = "VensterbaasProef-" + Environment.ProcessId;

        // Eigen gegevensmap met snappen aan en zonder sneltoetsen (raakt de echte instellingen niet).
        string map = Path.Combine(Path.GetTempPath(), naam);
        Directory.CreateDirectory(map);
        Environment.SetEnvironmentVariable("VENSTERBAAS_MAP", map);
        var inst = new Instellingen { Taal = "nl", Snappen = new SnapInstellingen { Aan = true, Drempel = 20, NaarVensters = true } };
        inst.Triggers.Add(new Trigger
        {
            Naam = "proef venster gemaakt", Gebeurtenis = TriggerGebeurtenis.VensterGemaakt,
            Titel = new TekstVoorwaarde { Tekst = "Proef T", Hoe = TekstVergelijking.Bevat },
            Acties = { new TriggerActie { Soort = "functie", Functie = "rechts-helft" } },
        });
        // Scripted Functions: script dat het venster op 100,100 640x480 zet, plus een kapot script en een eindeloze lus.
        Directory.CreateDirectory(Path.Combine(map, "scripts"));
        File.WriteAllText(Path.Combine(map, "scripts", "proef-plaats.cs"),
            "Venster.ZetRechthoek(new Rechthoek(100, 100, 640, 480));\nLog(\"geplaatst: \" + Venster.Titel);\n");
        File.WriteAllText(Path.Combine(map, "scripts", "proef-kapot.cs"), "Log(\"start\");\nint x = \"geen getal\";\n");
        inst.Triggers.Add(new Trigger
        {
            Naam = "proef script", Gebeurtenis = TriggerGebeurtenis.VensterGemaakt,
            Titel = new TekstVoorwaarde { Tekst = "Proef S", Hoe = TekstVergelijking.Bevat },
            Acties = { new TriggerActie { Soort = "script", Script = "proef-plaats" } },
        });
        inst.Triggers.Add(new Trigger
        {
            Naam = "proef scriptfouten", Gebeurtenis = TriggerGebeurtenis.VensterGemaakt,
            Titel = new TekstVoorwaarde { Tekst = "Proef K", Hoe = TekstVergelijking.Bevat },
            Acties =
            {
                new TriggerActie { Soort = "script", Script = "proef-kapot" },
                new TriggerActie { Soort = "script", Script = "int n = 0;\nwhile (true) n++;" },
            },
        });
        // Muisbeheer aan: de hook hangt aan het onzichtbare bureaublad en krijgt dus geen invoer van de gebruiker.
        inst.Muis = new MuisInstellingen { Wrap = true, AntiHaken = true };
        inst.Dimmen = new DimInstellingen { Stand = DimStand.AllesBehalveActief, Procent = 50 };
        inst.Titelbalk = new TitelbalkInstellingen { Aan = true }; // standaard drie knoppen
        inst.AltTab = new AltTabInstellingen { Aan = true, Stand = AltTabStand.DitScherm }; // hook hangt aan het onzichtbare bureaublad
        inst.Taakbalk = new TaakbalkInstellingen { Aan = true, Schermen = { 1 } }; // proefbureaublad heeft één scherm
        inst.Remote = new RemoteInstellingen { Aan = true, LanToestaan = false, Poort = VrijePoort() }; // alleen 127.0.0.1
        inst.Bewaar(Path.Combine(map, "instellingen.json"));

        IntPtr bureaublad = CreateDesktop(naam, IntPtr.Zero, IntPtr.Zero, 0, DESKTOP_ALL, IntPtr.Zero);
        if (bureaublad == IntPtr.Zero) { Console.Error.WriteLine("CreateDesktop mislukt: " + Marshal.GetLastWin32Error()); return 1; }

        int appPid = 0;
        try
        {
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = naam };
            if (!CreateProcess(exe, $"\"{exe}\"", IntPtr.Zero, IntPtr.Zero, false, CREATE_NO_WINDOW, IntPtr.Zero,
                    Path.GetDirectoryName(exe), ref si, out var pi))
            {
                Console.Error.WriteLine("Vensterbaas starten mislukt: " + Marshal.GetLastWin32Error());
                return 1;
            }
            appPid = pi.dwProcessId;
            File.WriteAllText(Path.Combine(map, "app.pid"), appPid.ToString());
            CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
            Thread.Sleep(2000);

            // De proeven draaien in een eigen proces dat vanaf de start op het onzichtbare bureaublad leeft.
            string zelf = Environment.ProcessPath!;
            var si2 = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = naam };
            if (!CreateProcess(zelf, $"\"{zelf}\" --binnen \"{map}\" \"{exe}\"", IntPtr.Zero, IntPtr.Zero, false, CREATE_NO_WINDOW,
                    IntPtr.Zero, null, ref si2, out var pi2))
            {
                Console.Error.WriteLine("Proefproces starten mislukt: " + Marshal.GetLastWin32Error());
                return 1;
            }
            CloseHandle(pi2.hThread); CloseHandle(pi2.hProcess);
            using (var binnen = Process.GetProcessById(pi2.dwProcessId))
                if (!binnen.WaitForExit(180_000)) { binnen.Kill(); Uitslagen.Add(("proefproces", false, "tijd op")); }
            // De dimproef herstart Vensterbaas; app.pid wijst altijd naar het lopende exemplaar.
            int huidig = int.TryParse(File.ReadAllText(Path.Combine(map, "app.pid")), out int hp) ? hp : appPid;
            try { using var app = Process.GetProcessById(huidig); Uitslagen.Add(("app draait nog na alle proeven", !app.HasExited, $"pid {huidig}")); }
            catch (ArgumentException) { Uitslagen.Add(("app draait nog na alle proeven", false, "proces weg")); }
            var uitslagBestand = Path.Combine(map, "uitslag.txt");
            if (File.Exists(uitslagBestand))
                foreach (var regel in File.ReadAllLines(uitslagBestand))
                {
                    var d = regel.Split('\t');
                    if (d.Length < 2) continue;
                    Uitslagen.Add((d[1], d[0] == "1", d.Length > 2 ? d[2] : ""));
                }
            else Uitslagen.Add(("proefproces", false, "geen uitslag"));
        }
        finally
        {
            if (appPid != 0) try { Process.GetProcessById(appPid).Kill(); } catch { }
            // Het proefproces kan Vensterbaas met andere instellingen herstart hebben.
            var pidBestand = Path.Combine(map, "app.pid");
            if (File.Exists(pidBestand) && int.TryParse(File.ReadAllText(pidBestand), out int laatste) && laatste != appPid)
                try { Process.GetProcessById(laatste).Kill(); } catch { }
            Thread.Sleep(300);
            CloseDesktop(bureaublad);
        }

        // Muisbeheer: de module moet de WH_MOUSE_LL-hook hebben gezet zonder fouten (bewegen kan hier niet: geen nagebootste invoer).
        var logTekst = File.Exists(Path.Combine(map, "log.txt")) ? File.ReadAllText(Path.Combine(map, "log.txt")) : "";
        Uitslagen.Add(("muisbeheer hook gezet", logTekst.Contains("Muisbeheer aan"),
            logTekst.Split('\n').FirstOrDefault(r => r.Contains("Muisbeheer"))?.Trim() ?? "geen logregel"));
        Uitslagen.Add(("app logt script-run via trigger", logTekst.Contains("Script proef-plaats: geplaatst: Proef S 1"), "trigger-run gelogd door de app"));
        Uitslagen.Add(("muisbeheer zonder fouten", !logTekst.Contains("muishook") && !logTekst.Contains("hook niet gezet"), ""));

        foreach (var (n, ok, d) in Uitslagen) Console.WriteLine($"{(ok ? "OK  " : "FOUT")} {n,-40} {d}");
        var log = Path.Combine(map, "log.txt");
        if (File.Exists(log)) { Console.WriteLine("--- log Vensterbaas ---"); Console.Write(File.ReadAllText(log)); }
        try { Directory.Delete(map, true); } catch { }
        int fout = Uitslagen.Count(u => !u.ok);
        Console.WriteLine($"{Uitslagen.Count - fout} van {Uitslagen.Count} geslaagd");
        return fout == 0 ? 0 : 1;
    }

    private static Form MaakVenster(string titel)
    {
        var f = new Form { Text = titel, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(300, 300, 800, 500) };
        f.Show();
        Pomp(300);
        return f;
    }

    private static void Pomp(int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(10); }
    }

    /// <summary>Gaat de verplaats-lus van Windows in en meteen weer uit, precies zoals een sleepbeweging start en eindigt.</summary>
    private static void SleepAlsGebruiker(Form f)
    {
        var klok = new System.Windows.Forms.Timer { Interval = 150 };
        klok.Tick += (_, _) => { klok.Stop(); ReleaseCapture(); };
        klok.Start();
        SendMessage(f.Handle, WM_SYSCOMMAND, (IntPtr)SC_MOVE, IntPtr.Zero); // keert terug als de lus eindigt
        klok.Dispose();
        Pomp(700); // Vensterbaas reageert op MOVESIZEEND
    }

    private static void Check(string naam, Rechthoek verwacht, Rechthoek kreeg) =>
        Uitslagen.Add((naam, verwacht == kreeg, $"verwacht {verwacht}, kreeg {kreeg}"));

    private static void Proeven()
    {
        var a = MaakVenster("Proef A");
        var va = new Venster(a.Handle);
        var werk = Scherm.VanVenster(a.Handle).Werkgebied;
        Uitslagen.Add(("werkgebied", true, werk.ToString()));

        // 1. Snappen naar schermhoek: 12/15 px van de rand -> tegen de rand.
        va.ZetRechthoek(new Rechthoek(werk.Links + 12, werk.Boven + 15, 800, 500)); Pomp(200);
        SleepAlsGebruiker(a);
        Check("snappen naar schermhoek", new Rechthoek(werk.Links, werk.Boven, 800, 500), va.Rechthoek);

        // 2. Snappen naar rechteronderhoek.
        va.ZetRechthoek(new Rechthoek(werk.Rechts - 800 - 9, werk.Onder - 500 - 18, 800, 500)); Pomp(200);
        SleepAlsGebruiker(a);
        Check("snappen naar rechteronderhoek", new Rechthoek(werk.Rechts - 800, werk.Onder - 500, 800, 500), va.Rechthoek);

        // 3. Buiten de drempel: blijft staan.
        var vrij = new Rechthoek(werk.Links + 300, werk.Boven + 300, 800, 500);
        va.ZetRechthoek(vrij); Pomp(200);
        SleepAlsGebruiker(a);
        Check("buiten drempel blijft staan", vrij, va.Rechthoek);

        // 4. Snappen tegen een buurvenster.
        var b = MaakVenster("Proef B");
        var vb = new Venster(b.Handle);
        vb.ZetRechthoek(new Rechthoek(werk.Links + 200, werk.Boven + 200, 400, 600)); Pomp(200);
        va.ZetRechthoek(new Rechthoek(werk.Links + 610, werk.Boven + 260, 800, 500)); Pomp(200);
        SleepAlsGebruiker(a);
        Check("snappen tegen buurvenster", new Rechthoek(werk.Links + 600, werk.Boven + 260, 800, 500), va.Rechthoek);

        // 5. Functies zonder sneltoets, rechtstreeks op het venster.
        foreach (var (id, ind) in new[] { ("links-helft", Indeling.LinkerHelft), ("rechts-onder", Indeling.RechtsOnder), ("midden-derde", Indeling.MiddenDerde) })
        {
            Functies.Zoek(id)!.Uitvoeren(va); Pomp(200);
            Check($"functie {id}", Geometrie.Indeel(werk, ind, default), va.Rechthoek);
        }

        // 6. Vensterprofiel: vastleggen, door elkaar schuiven, terugzetten.
        va.ZetRechthoek(new Rechthoek(werk.Links + 50, werk.Boven + 60, 700, 450));
        vb.ZetRechthoek(new Rechthoek(werk.Links + 900, werk.Boven + 100, 500, 400)); Pomp(200);
        var profiel = Profielen.Vastleggen("proef", Venster.AlleAppVensters().Where(v => v.Handle == a.Handle || v.Handle == b.Handle));
        Uitslagen.Add(("profiel vastgelegd", profiel.Vensters.Count == 2, $"{profiel.Vensters.Count} vensters"));
        va.ZetRechthoek(new Rechthoek(werk.Links + 400, werk.Boven + 400, 300, 300));
        vb.ZetRechthoek(new Rechthoek(werk.Links + 10, werk.Boven + 10, 300, 300)); Pomp(200);
        Profielen.Toepassen(profiel); Pomp(300);
        Check("profiel zet A terug", new Rechthoek(werk.Links + 50, werk.Boven + 60, 700, 450), va.Rechthoek);
        Check("profiel zet B terug", new Rechthoek(werk.Links + 900, werk.Boven + 100, 500, 400), vb.Rechthoek);

        a.Close(); b.Close();
        Pomp(200);

        ProefTriggers();
        ProefScripts();
        ProefTitelbalk();
    }

    private static bool WachtOp(Func<bool> klaar, int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { if (klaar()) return true; Pomp(100); }
        return klaar();
    }

    private static string LogTekst()
    {
        var pad = Path.Combine(Instellingen.Map, "log.txt");
        try
        {
            using var fs = new FileStream(pad, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return new StreamReader(fs).ReadToEnd();
        }
        catch (IOException) { return ""; }
    }

    /// <summary>Scripted Functions: fout en eindeloze lus via trigger, daarna 'proef-plaats' via trigger en rechtstreeks.</summary>
    private static void ProefScripts()
    {
        var doel = new Rechthoek(100, 100, 640, 480);

        // Kapot script en eindeloze lus (trigger 'Proef K'): de app moet blijven werken.
        var k = MaakVenster("Proef K");
        bool foutGelogd = WachtOp(() => LogTekst().Contains("Script proef-kapot, regel 2: compileerfout"), 15000);
        Uitslagen.Add(("script: compileerfout met regel in log", foutGelogd,
            LogTekst().Split('\n').FirstOrDefault(r => r.Contains("proef-kapot"))?.Trim() ?? "geen logregel"));

        // Via trigger: nieuw venster 'Proef S 1' -> script zet het op 100,100 640x480 (terwijl de lus nog draait).
        var s = MaakVenster("Proef S 1");
        var vs = new Venster(s.Handle);
        WachtOp(() => vs.Rechthoek == doel, 15000);
        Check("script via trigger: 100,100 640x480", doel, vs.Rechthoek);

        // Rechtstreeks: dezelfde functie "script:proef-plaats" uit de bibliotheek, zoals menu en sneltoets hem aanroepen.
        var r = MaakVenster("Proef R");
        var vr = new Venster(r.Handle);
        Scripts.Koppel(ScriptMotor.Standaard);
        var f = Functies.Zoek("script:proef-plaats");
        Uitslagen.Add(("script als functie gevonden", f is not null && f.Groep == "Scripts", f?.Id ?? "niet gevonden"));
        var voor = vr.Rechthoek;
        f?.Uitvoeren(vr);
        WachtOp(() => vr.Rechthoek == doel, 15000);
        Uitslagen.Add(("script rechtstreeks: 100,100 640x480", vr.Rechthoek == doel && voor != doel, $"voor {voor}, na {vr.Rechthoek}"));

        // De eindeloze lus moet na de tijdslimiet (10 s) gestopt zijn.
        bool tijdOp = WachtOp(() => LogTekst().Contains("Script inline, regel 2: tijd op na 10 s, gestopt"), 20000);
        Uitslagen.Add(("script: eindeloze lus gestopt", tijdOp,
            LogTekst().Split('\n').FirstOrDefault(x => x.Contains("tijd op"))?.Trim() ?? "geen logregel"));

        k.Close(); s.Close(); r.Close();
        Pomp(200);
    }

    private static Rechthoek RectVan(IntPtr h)
    {
        Vensterbaas.Kern.Interop.NativeMethods.GetWindowRect(h, out var r);
        return Rechthoek.VanRanden(r.Left, r.Top, r.Right, r.Bottom);
    }

    /// <summary>Titelbalkknoppen: knopvenster van Vensterbaas volgt het bovenste testvenster. Klikken alleen als bericht aan het knopvenster.</summary>
    private static void ProefTitelbalk()
    {
        const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;
        var k = MaakVenster("Titelproef");
        var vk = new Venster(k.Handle);
        var werk = Scherm.VanVenster(k.Handle).Werkgebied;
        vk.ZetRechthoek(new Rechthoek(werk.Links + 100, werk.Boven + 100, 900, 500));
        Pomp(700);

        IntPtr kv = FindWindow(null, "Vensterbaas titelbalkknoppen");
        Uitslagen.Add(("titelbalk: knopvenster bestaat en zichtbaar", kv != IntPtr.Zero && Vensterbaas.Kern.Interop.NativeMethods.IsWindowVisible(kv), $"hwnd {kv}"));
        if (kv == IntPtr.Zero) { k.Close(); return; }

        long ex = Vensterbaas.Kern.Interop.NativeMethods.GetWindowLongPtr(kv, -20).ToInt64();
        bool stijlOk = (ex & 0x80) != 0 && (ex & 0x08000000) != 0 && (ex & 0x8) != 0 && (ex & 0x40000) == 0;
        Uitslagen.Add(("titelbalk: TOOLWINDOW|NOACTIVATE|TOPMOST, geen APPWINDOW", stijlOk, $"exstijl 0x{ex:X8}"));

        // Titelbalk = van bovenrand venster tot bovenrand clientgebied; systeemknoppen volgens DWM (of terugval).
        Rechthoek Sys()
        {
            var ruw = RectVan(k.Handle);
            Rechthoek? dwm = null;
            if (Vensterbaas.Kern.Interop.NativeMethods.DwmGetWindowAttribute(k.Handle, 5, out Vensterbaas.Kern.Interop.RECT kb, Marshal.SizeOf<Vensterbaas.Kern.Interop.RECT>()) == 0 && kb.Right > kb.Left)
                dwm = Rechthoek.VanRanden(ruw.Links + kb.Left, ruw.Boven + kb.Top, ruw.Links + kb.Right, ruw.Boven + kb.Bottom);
            Uitslagen.Add(("titelbalk: systeemknoppen", true, dwm is null ? "DWM gaf niets, terugval" : $"DWM {dwm}"));
            return Titelbalk.Systeemknoppen(vk.Rechthoek, dwm, k.DeviceDpi / 96.0);
        }
        var knop = RectVan(kv);
        var v = vk.Rechthoek;
        int clientBoven = k.PointToScreen(Point.Empty).Y;
        var sys = Sys();
        bool binnen = knop.Links >= v.Links && knop.Boven >= v.Boven && knop.Onder <= clientBoven && knop.Rechts <= sys.Links && knop.Breedte > 0;
        Uitslagen.Add(("titelbalk: binnen titelbalk, links van systeemknoppen", binnen,
            $"knoppen {knop}, venster {v}, client boven {clientBoven}, systeemknoppen {sys}"));

        // Verplaatsen: knopvenster schuift precies mee.
        vk.ZetRechthoek(new Rechthoek(werk.Links + 250, werk.Boven + 180, 900, 500));
        Pomp(500);
        var knop2 = RectVan(kv);
        Check("titelbalk: gaat mee bij verplaatsen", knop.Verschuif(150, 80), knop2);
        BewaarBeeld("titelbalk", k.Handle, kv);

        // Klik op de middelste knop (altijd bovenop) als bericht aan het knopvenster zelf.
        void Klik(int x)
        {
            var lp = (IntPtr)((knop2.Hoogte / 2 << 16) | x);
            SendMessage(kv, WM_LBUTTONDOWN, (IntPtr)1, lp);
            SendMessage(kv, WM_LBUTTONUP, IntPtr.Zero, lp);
            Pomp(400);
        }
        Klik(knop2.Breedte / 2);
        bool bovenop = vk.AltijdBovenop;
        BewaarBeeld("titelbalk-bovenop", k.Handle, kv);
        Klik(knop2.Breedte / 2);
        Uitslagen.Add(("titelbalk: klik 'altijd bovenop' aan en weer uit", bovenop && !vk.AltijdBovenop, $"na 1e klik {bovenop}, na 2e {vk.AltijdBovenop}"));

        // Minimaliseren: knopvenster weg; herstellen: terug.
        k.WindowState = FormWindowState.Minimized;
        Pomp(600);
        Uitslagen.Add(("titelbalk: verborgen bij minimaliseren", !Vensterbaas.Kern.Interop.NativeMethods.IsWindowVisible(kv), ""));
        k.WindowState = FormWindowState.Normal;
        Pomp(600);
        Uitslagen.Add(("titelbalk: terug na herstellen", Vensterbaas.Kern.Interop.NativeMethods.IsWindowVisible(kv), RectVan(kv).ToString()));

        // Geen titelbalk: verborgen.
        k.FormBorderStyle = FormBorderStyle.None;
        Pomp(600);
        Uitslagen.Add(("titelbalk: verborgen zonder titelbalk", !Vensterbaas.Kern.Interop.NativeMethods.IsWindowVisible(kv), ""));

        k.Close();
        Pomp(500);
        Uitslagen.Add(("titelbalk: verborgen na sluiten", !Vensterbaas.Kern.Interop.NativeMethods.IsWindowVisible(kv), ""));
    }

    /// <summary>Trigger "venster gemaakt, titel bevat 'Proef T' -> rechts-helft" uit de instellingen van de proefbank.</summary>
    private static void ProefTriggers()
    {
        // Een venster dat niet matcht blijft staan.
        var n = new Form { Text = "Proef N", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(300, 300, 800, 500) };
        n.Show();
        var vn = new Venster(n.Handle);
        var werk = Scherm.VanVenster(n.Handle).Werkgebied;
        var rechts = Geometrie.Indeel(werk, Indeling.RechterHelft, default);
        var r0 = vn.Rechthoek;
        Pomp(1000);
        Uitslagen.Add(("trigger: niet-matchend venster blijft", vn.Rechthoek == r0 && r0 != rechts, $"voor {r0}, na {vn.Rechthoek}"));

        // Het matchende venster gaat naar de rechterhelft.
        var t = MaakVenster("Proef T 1");
        var vt = new Venster(t.Handle);
        Pomp(700);
        Check("trigger: 'Proef T' naar rechterhelft", rechts, vt.Rechthoek);

        // Eenmalig per venster: na verplaatsen, verbergen en weer tonen blijft het waar het is.
        var elders = new Rechthoek(werk.Links + 40, werk.Boven + 40, 600, 400);
        vt.ZetRechthoek(elders); Pomp(200);
        t.Hide(); Pomp(200); t.Show(); Pomp(700);
        Check("trigger: eenmalig per venster", elders, vt.Rechthoek);

        // Een tweede nieuw venster met dezelfde titel gaat wel weer af.
        var t2 = MaakVenster("Proef T 2");
        Pomp(700);
        Check("trigger: tweede nieuw venster", rechts, new Venster(t2.Handle).Rechthoek);

        n.Close(); t.Close(); t2.Close();
        Pomp(200);
    }
}
