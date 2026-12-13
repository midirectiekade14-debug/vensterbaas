using System.Runtime.InteropServices;
using Vensterbaas.Kern.Interop;

namespace Vensterbaas.Kern;

public enum WallpaperPositie { Midden = 0, Tegels = 1, Uitrekken = 2, Passen = 3, Vullen = 4, Spreiden = 5 }

[ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDesktopWallpaper
{
    void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
    [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorId);
    [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
    uint GetMonitorDevicePathCount();
    RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId);
    void SetBackgroundColor(uint color);
    uint GetBackgroundColor();
    void SetPosition(WallpaperPositie position);
    WallpaperPositie GetPosition();
    // Overige methoden (diashow, Enable) gebruiken we niet; volgorde hierboven is wat telt.
}

[ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
internal class DesktopWallpaperKlasse { }

/// <summary>Achtergrond per monitor via de Windows-API IDesktopWallpaper (Windows 8 en nieuwer).</summary>
public static class Wallpaper
{
    private static IDesktopWallpaper Maak() => (IDesktopWallpaper)new DesktopWallpaperKlasse();

    public static readonly string[] Extensies = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp" };

    /// <summary>Monitor-id's van Windows, gekoppeld aan onze schermnummers (op positie).</summary>
    public static Dictionary<int, string> MonitorIds(IReadOnlyList<Scherm> schermen)
    {
        var dw = Maak();
        var uit = new Dictionary<int, string>();
        uint n = dw.GetMonitorDevicePathCount();
        for (uint i = 0; i < n; i++)
        {
            string id = dw.GetMonitorDevicePathAt(i);
            RECT r;
            try { r = dw.GetMonitorRECT(id); } catch (COMException) { continue; } // niet aangesloten
            var rect = Rechthoek.VanRanden(r.Left, r.Top, r.Right, r.Bottom);
            var scherm = schermen.FirstOrDefault(s => s.Grenzen == rect)
                         ?? schermen.OrderByDescending(s => s.Grenzen.Overlap(rect)).FirstOrDefault();
            if (scherm is not null && !uit.ContainsKey(scherm.Nummer)) uit[scherm.Nummer] = id;
        }
        return uit;
    }

    public static void Zet(string monitorId, string afbeelding) => Maak().SetWallpaper(monitorId, afbeelding);

    public static string Huidig(string monitorId) => Maak().GetWallpaper(monitorId);

    public static void ZetPositie(WallpaperPositie p) => Maak().SetPosition(p);

    public static IReadOnlyList<string> AfbeeldingenIn(string bron)
    {
        if (File.Exists(bron)) return new[] { bron };
        if (!Directory.Exists(bron)) return Array.Empty<string>();
        return Directory.EnumerateFiles(bron, "*", SearchOption.AllDirectories)
            .Where(f => Extensies.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Kiest de volgende afbeelding: willekeurig (niet dezelfde als nu) of op volgorde.</summary>
    public static string? Volgende(IReadOnlyList<string> lijst, string? huidig, bool willekeurig, Random rnd)
    {
        if (lijst.Count == 0) return null;
        if (lijst.Count == 1) return lijst[0];
        int i = huidig is null ? -1 : lijst.ToList().FindIndex(f => string.Equals(f, huidig, StringComparison.OrdinalIgnoreCase));
        if (!willekeurig) return lijst[Geometrie.Rond(i, lijst.Count, 1)];
        int k;
        do { k = rnd.Next(lijst.Count); } while (k == i);
        return lijst[k];
    }
}
