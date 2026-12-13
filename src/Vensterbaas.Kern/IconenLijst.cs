using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Vensterbaas.Kern;

/// <summary>Uitkomst van terugzetten. Staat automatisch schikken of uitlijnen op raster aan, dan kan Windows iconen verschuiven.</summary>
public sealed record IconenToepasUitslag(int Gezet, int Nieuw, int Ontbrekend, bool AutomatischSchikken, bool UitlijnenOpRaster);

/// <summary>
/// Leest en zet items van een SysListView32 in een ander proces (zoals het bureaublad van Explorer).
/// De berichten met pointers krijgen een buffer in het doelproces (VirtualAllocEx), die na elke aanroep weer vrijkomt.
/// Werkt op elke SysListView32-handle, dus ook op een testlijst.
/// </summary>
public sealed class IconenLijst
{
    private const int LVM_FIRST = 0x1000;
    private const int LVM_GETITEMCOUNT = LVM_FIRST + 4, LVM_SETITEMPOSITION = LVM_FIRST + 15, LVM_GETITEMPOSITION = LVM_FIRST + 16;
    private const int LVM_GETEXTENDEDLISTVIEWSTYLE = LVM_FIRST + 55, LVM_GETITEMTEXTW = LVM_FIRST + 115;
    private const int LVS_AUTOARRANGE = 0x0100, LVS_EX_SNAPTOGRID = 0x00080000, GWL_STYLE = -16;
    private const uint PROCESS_VM_OPERATION = 0x0008, PROCESS_VM_READ = 0x0010, PROCESS_VM_WRITE = 0x0020, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint MEM_COMMIT = 0x1000, MEM_RESERVE = 0x2000, MEM_RELEASE = 0x8000, PAGE_READWRITE = 0x04;
    private const uint SMTO_ABORTIFHUNG = 0x0002, Wachttijd = 3000;
    private const int MaxTekens = 520, BufferGrootte = 4096, TekstOffset = 256, PuntOffset = 2048;

    [StructLayout(LayoutKind.Sequential)]
    private struct LVITEMW
    {
        public uint mask; public int iItem, iSubItem; public uint state, stateMask;
        public IntPtr pszText; public int cchTextMax, iImage; public IntPtr lParam;
        public int iIndent, iGroupId; public uint cColumns; public IntPtr puColumns, piColFmt; public int iGroup;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? klasse, string? titel);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr ouder, IntPtr na, string? klasse, string? titel);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, char[] buf, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref Punt p);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr resultaat);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint toegang, bool erf, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool IsWow64Process(IntPtr proces, out bool wow64);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr VirtualAllocEx(IntPtr proces, IntPtr adres, UIntPtr grootte, uint soort, uint bescherming);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualFreeEx(IntPtr proces, IntPtr adres, UIntPtr grootte, uint soort);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadProcessMemory(IntPtr proces, IntPtr adres, byte[] buf, IntPtr grootte, out IntPtr gelezen);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool WriteProcessMemory(IntPtr proces, IntPtr adres, byte[] buf, IntPtr grootte, out IntPtr geschreven);

    public IntPtr Handle { get; }
    public uint ProcesId { get; }

    public IconenLijst(IntPtr listview)
    {
        if (!IsWindow(listview)) throw new ArgumentException("Geen geldig venster.", nameof(listview));
        var buf = new char[64];
        var klasse = new string(buf, 0, GetClassName(listview, buf, buf.Length));
        // WinForms superclasst de besturing als "WindowsForms10.SysListView32.app...": zelfde listview eronder.
        if (klasse != "SysListView32" && !klasse.Contains(".SysListView32.")) throw new ArgumentException($"Geen SysListView32 maar '{klasse}'.", nameof(listview));
        Handle = listview;
        GetWindowThreadProcessId(listview, out uint pid);
        ProcesId = pid;
    }

    /// <summary>De listview met bureaubladiconen: Progman of een WorkerW → SHELLDLL_DefView → SysListView32. Null als er geen is.</summary>
    public static IconenLijst? Bureaublad()
    {
        IntPtr defView = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        // Met een diashow of na Win+Tab hangt DefView soms onder een WorkerW.
        for (IntPtr w = IntPtr.Zero; defView == IntPtr.Zero;)
        {
            w = FindWindowEx(IntPtr.Zero, w, "WorkerW", null);
            if (w == IntPtr.Zero) break;
            defView = FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
        }
        if (defView == IntPtr.Zero) return null;
        var lv = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        return lv == IntPtr.Zero ? null : new IconenLijst(lv);
    }

    public bool AutomatischSchikken => ((long)GetWindowLongPtr(Handle, GWL_STYLE) & LVS_AUTOARRANGE) != 0;
    public bool UitlijnenOpRaster => ((long)Stuur(LVM_GETEXTENDEDLISTVIEWSTYLE, IntPtr.Zero, IntPtr.Zero) & LVS_EX_SNAPTOGRID) != 0;
    public int Aantal => (int)Stuur(LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Oorsprong van het clientgebied in schermcoördinaten (itemposities zijn clientcoördinaten).</summary>
    public Punt Oorsprong
    {
        get { var p = new Punt(0, 0); ClientToScreen(Handle, ref p); return p; }
    }

    /// <summary>Alle items met naam en positie in schermcoördinaten.</summary>
    public List<IconPositie> Lees()
    {
        var o = Oorsprong;
        return MetBuffer((proces, buf) =>
        {
            int n = Aantal;
            var uit = new List<IconPositie>(n);
            int grootte = Marshal.SizeOf<LVITEMW>();
            var item = new LVITEMW { iSubItem = 0, pszText = buf + TekstOffset, cchTextMax = MaxTekens };
            var itemBytes = new byte[grootte];
            var h = GCHandle.Alloc(itemBytes, GCHandleType.Pinned);
            try { Marshal.StructureToPtr(item, h.AddrOfPinnedObject(), false); }
            finally { h.Free(); }
            for (int i = 0; i < n; i++)
            {
                Schrijf(proces, buf, itemBytes);
                int lengte = (int)Stuur(LVM_GETITEMTEXTW, (IntPtr)i, buf);
                var tekst = Lees(proces, buf + TekstOffset, Math.Clamp(lengte, 0, MaxTekens - 1) * 2);
                if (Stuur(LVM_GETITEMPOSITION, (IntPtr)i, buf + PuntOffset) == IntPtr.Zero)
                    throw new InvalidOperationException($"LVM_GETITEMPOSITION mislukt voor item {i}.");
                var p = Lees(proces, buf + PuntOffset, 8);
                uit.Add(new IconPositie(System.Text.Encoding.Unicode.GetString(tekst),
                    new Punt(BitConverter.ToInt32(p, 0) + o.X, BitConverter.ToInt32(p, 4) + o.Y)));
            }
            return uit;
        });
    }

    /// <summary>Zet item <paramref name="index"/> op een schermpositie. LVM_SETITEMPOSITION heeft geen buffer nodig (x,y in lParam).</summary>
    public bool Zet(int index, Punt scherm)
    {
        var o = Oorsprong;
        int x = scherm.X - o.X, y = scherm.Y - o.Y;
        if (x < short.MinValue || x > short.MaxValue || y < short.MinValue || y > short.MaxValue) return false;
        var l = (IntPtr)((y << 16) | (x & 0xFFFF));
        return Stuur(LVM_SETITEMPOSITION, (IntPtr)index, l) != IntPtr.Zero;
    }

    public IconenProfiel Vastleggen(string naam, IReadOnlyList<Rechthoek> schermen) =>
        new(naam, DateTime.Now, schermen.ToList(), Lees());

    /// <summary>Koppelt op naam, schaalt naar de huidige schermindeling en zet de gevonden iconen terug.</summary>
    public IconenToepasUitslag Toepassen(IconenProfiel profiel, IReadOnlyList<Rechthoek> schermen)
    {
        var levend = Lees();
        var plan = Iconen.Plan(profiel, levend.Select(l => l.Naam).ToList(), schermen);
        int gezet = 0;
        foreach (var (i, p) in plan.Zetten)
            if (levend[i].Positie == p || Zet(i, p)) gezet++;
        return new IconenToepasUitslag(gezet, plan.Nieuw, plan.Ontbrekend, AutomatischSchikken, UitlijnenOpRaster);
    }

    private IntPtr Stuur(int msg, IntPtr w, IntPtr l)
    {
        if (SendMessageTimeout(Handle, msg, w, l, SMTO_ABORTIFHUNG, Wachttijd, out var r) == IntPtr.Zero)
            throw new TimeoutException($"Listview reageert niet op bericht 0x{msg:X}.");
        return r;
    }

    /// <summary>Opent het doelproces, reserveert één buffer daarin en geeft hem altijd weer vrij.</summary>
    private T MetBuffer<T>(Func<IntPtr, IntPtr, T> werk)
    {
        IntPtr proces = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_QUERY_LIMITED_INFORMATION, false, ProcesId);
        if (proces == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Proces van de listview niet te openen");
        try
        {
            // LVITEMW heeft pointers: het doelproces moet even breed zijn als wij.
            bool doel64 = Environment.Is64BitOperatingSystem && IsWow64Process(proces, out bool wow) && !wow;
            if (doel64 != Environment.Is64BitProcess)
                throw new NotSupportedException("Listview zit in een proces met andere bitbreedte; niet ondersteund.");
            IntPtr buf = VirtualAllocEx(proces, IntPtr.Zero, (UIntPtr)BufferGrootte, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
            if (buf == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "VirtualAllocEx mislukt");
            try { return werk(proces, buf); }
            finally { VirtualFreeEx(proces, buf, UIntPtr.Zero, MEM_RELEASE); }
        }
        finally { CloseHandle(proces); }
    }

    private static void Schrijf(IntPtr proces, IntPtr adres, byte[] data)
    {
        if (!WriteProcessMemory(proces, adres, data, (IntPtr)data.Length, out _))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "WriteProcessMemory mislukt");
    }

    private static byte[] Lees(IntPtr proces, IntPtr adres, int aantal)
    {
        var data = new byte[aantal];
        if (aantal > 0 && !ReadProcessMemory(proces, adres, data, (IntPtr)aantal, out _))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "ReadProcessMemory mislukt");
        return data;
    }
}
