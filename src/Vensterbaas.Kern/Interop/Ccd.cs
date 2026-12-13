using System.Runtime.InteropServices;

namespace Vensterbaas.Kern.Interop;

// CCD-API (Connecting and Configuring Displays): QueryDisplayConfig, DisplayConfigGetDeviceInfo, SetDisplayConfig.
// Layouts volgen wingdi.h; de maten staan vast in de tests (Marshal.SizeOf tegen de SDK-maten).
// Alle coördinaten en maten zijn fysieke pixels (de CCD-API kent geen DPI-virtualisatie).

[StructLayout(LayoutKind.Sequential)]
public struct LUID
{
    public uint LowPart;
    public int HighPart;
    public readonly long AlsGetal => ((long)HighPart << 32) | LowPart;
    public static LUID Van(long getal) => new() { LowPart = (uint)getal, HighPart = (int)(getal >> 32) };
}

[StructLayout(LayoutKind.Sequential)]
public struct DISPLAYCONFIG_RATIONAL
{
    public uint Numerator, Denominator;
}

[StructLayout(LayoutKind.Sequential)]
public struct POINTL
{
    public int x, y;
}

[StructLayout(LayoutKind.Sequential)]
public struct RECTL
{
    public int left, top, right, bottom;
}

[StructLayout(LayoutKind.Sequential)]
public struct DISPLAYCONFIG_2DREGION
{
    public uint cx, cy;
}

/// <summary>20 bytes. modeInfoIdx is een union (zonder QDC_VIRTUAL_MODE_AWARE gewoon de index in de mode-array).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct DISPLAYCONFIG_PATH_SOURCE_INFO
{
    public LUID adapterId;
    public uint id;
    public uint modeInfoIdx;
    public uint statusFlags;
}

/// <summary>48 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct DISPLAYCONFIG_PATH_TARGET_INFO
{
    public LUID adapterId;
    public uint id;
    public uint modeInfoIdx;
    public uint outputTechnology;
    public uint rotation;
    public uint scaling;
    public DISPLAYCONFIG_RATIONAL refreshRate;
    public uint scanLineOrdering;
    public int targetAvailable; // BOOL
    public uint statusFlags;
}

/// <summary>72 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct DISPLAYCONFIG_PATH_INFO
{
    public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
    public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
    public uint flags;
}

/// <summary>48 bytes. videoStandard is een union met AdditionalSignalInfo (bitvelden).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct DISPLAYCONFIG_VIDEO_SIGNAL_INFO
{
    public ulong pixelRate;
    public DISPLAYCONFIG_RATIONAL hSyncFreq;
    public DISPLAYCONFIG_RATIONAL vSyncFreq;
    public DISPLAYCONFIG_2DREGION activeSize;
    public DISPLAYCONFIG_2DREGION totalSize;
    public uint videoStandard;
    public uint scanLineOrdering;
}

[StructLayout(LayoutKind.Sequential)]
public struct DISPLAYCONFIG_TARGET_MODE
{
    public DISPLAYCONFIG_VIDEO_SIGNAL_INFO targetVideoSignalInfo;
}

/// <summary>20 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct DISPLAYCONFIG_SOURCE_MODE
{
    public uint width, height;
    public uint pixelFormat;
    public POINTL position;
}

/// <summary>40 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct DISPLAYCONFIG_DESKTOP_IMAGE_INFO
{
    public POINTL PathSourceSize;
    public RECTL DesktopImageRegion;
    public RECTL DesktopImageClip;
}

/// <summary>64 bytes: kop van 16 bytes plus union (target-, source- of desktop-image-mode) op offset 16.</summary>
[StructLayout(LayoutKind.Explicit)]
public struct DISPLAYCONFIG_MODE_INFO
{
    [FieldOffset(0)] public uint infoType;
    [FieldOffset(4)] public uint id;
    [FieldOffset(8)] public LUID adapterId;
    [FieldOffset(16)] public DISPLAYCONFIG_TARGET_MODE targetMode;
    [FieldOffset(16)] public DISPLAYCONFIG_SOURCE_MODE sourceMode;
    [FieldOffset(16)] public DISPLAYCONFIG_DESKTOP_IMAGE_INFO desktopImageInfo;
}

/// <summary>20 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct DISPLAYCONFIG_DEVICE_INFO_HEADER
{
    public uint type;
    public uint size;
    public LUID adapterId;
    public uint id;
}

/// <summary>420 bytes.</summary>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct DISPLAYCONFIG_TARGET_DEVICE_NAME
{
    public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
    public uint flags;
    public uint outputTechnology;
    public ushort edidManufactureId;
    public ushort edidProductCodeId;
    public uint connectorInstance;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
}

/// <summary>84 bytes.</summary>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
{
    public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName;
}

/// <summary>Eén momentopname van de schermindeling zoals QueryDisplayConfig die geeft.</summary>
public sealed record CcdIndeling(DISPLAYCONFIG_PATH_INFO[] Paden, DISPLAYCONFIG_MODE_INFO[] Modes);

public static class Ccd
{
    public const uint QDC_ALL_PATHS = 0x1, QDC_ONLY_ACTIVE_PATHS = 0x2;

    public const uint SDC_TOPOLOGY_SUPPLIED = 0x10, SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x20, SDC_VALIDATE = 0x40,
        SDC_APPLY = 0x80, SDC_SAVE_TO_DATABASE = 0x200, SDC_ALLOW_CHANGES = 0x400;

    public const uint DISPLAYCONFIG_PATH_ACTIVE = 0x1;
    public const uint DISPLAYCONFIG_PATH_MODE_IDX_INVALID = 0xFFFFFFFF;
    public const uint MODE_INFO_TYPE_SOURCE = 1, MODE_INFO_TYPE_TARGET = 2, MODE_INFO_TYPE_DESKTOP_IMAGE = 3;
    public const uint DEVICE_INFO_GET_SOURCE_NAME = 1, DEVICE_INFO_GET_TARGET_NAME = 2;
    public const uint ROTATIE_0 = 1, ROTATIE_90 = 2, ROTATIE_180 = 3, ROTATIE_270 = 4;
    public const uint PIXELFORMAT_32BPP = 4;
    public const uint SCANLINE_UNSPECIFIED = 0, SCANLINE_PROGRESSIVE = 1;

    public const int ERROR_SUCCESS = 0, ERROR_INSUFFICIENT_BUFFER = 122;

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
        ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, IntPtr currentTopologyId);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(uint numPathArrayElements, [In] DISPLAYCONFIG_PATH_INFO[]? pathArray,
        uint numModeInfoArrayElements, [In] DISPLAYCONFIG_MODE_INFO[]? modeInfoArray, uint flags);

    /// <summary>Leest de indeling. Herhaalt als er tussen maat-opvraag en uitlezen een scherm bijkwam.</summary>
    public static CcdIndeling Lees(uint flags = QDC_ALL_PATHS)
    {
        for (int poging = 0; poging < 5; poging++)
        {
            int fout = GetDisplayConfigBufferSizes(flags, out uint nPaden, out uint nModes);
            if (fout != ERROR_SUCCESS) throw new InvalidOperationException($"GetDisplayConfigBufferSizes gaf {fout}");
            var paden = new DISPLAYCONFIG_PATH_INFO[nPaden];
            var modes = new DISPLAYCONFIG_MODE_INFO[nModes];
            fout = QueryDisplayConfig(flags, ref nPaden, paden, ref nModes, modes, IntPtr.Zero);
            if (fout == ERROR_INSUFFICIENT_BUFFER) continue;
            if (fout != ERROR_SUCCESS) throw new InvalidOperationException($"QueryDisplayConfig gaf {fout}");
            return new CcdIndeling(paden[..(int)nPaden], modes[..(int)nModes]);
        }
        throw new InvalidOperationException("QueryDisplayConfig bleef ERROR_INSUFFICIENT_BUFFER geven");
    }

    /// <summary>Vriendelijke naam en devicepath (monitor-id) van een target; null als het opvragen mislukt.</summary>
    public static (string Naam, string Id)? TargetNaam(LUID adapter, uint targetId)
    {
        var p = new DISPLAYCONFIG_TARGET_DEVICE_NAME
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DEVICE_INFO_GET_TARGET_NAME, size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                adapterId = adapter, id = targetId,
            },
            monitorFriendlyDeviceName = "", monitorDevicePath = "",
        };
        if (DisplayConfigGetDeviceInfo(ref p) != ERROR_SUCCESS) return null;
        return (p.monitorFriendlyDeviceName ?? "", p.monitorDevicePath ?? "");
    }

    /// <summary>GDI-naam van een bron (\\.\DISPLAY1), of null.</summary>
    public static string? BronNaam(LUID adapter, uint bronId)
    {
        var p = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DEVICE_INFO_GET_SOURCE_NAME, size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                adapterId = adapter, id = bronId,
            },
            viewGdiDeviceName = "",
        };
        return DisplayConfigGetDeviceInfo(ref p) == ERROR_SUCCESS ? p.viewGdiDeviceName : null;
    }

    /// <summary>Alleen toetsen (SDC_VALIDATE): verandert niets aan de schermen. 0 = geldig.</summary>
    public static int Valideer(CcdIndeling indeling, bool aanpassenToestaan = false) =>
        SetDisplayConfig((uint)indeling.Paden.Length, indeling.Paden, (uint)indeling.Modes.Length, indeling.Modes,
            SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_VALIDATE | (aanpassenToestaan ? SDC_ALLOW_CHANGES : 0));

    /// <summary>Toetsen met eigen vlaggen; SDC_APPLY en SDC_SAVE_TO_DATABASE worden altijd weggehaald en SDC_VALIDATE altijd gezet.</summary>
    public static int ValideerMetVlaggen(CcdIndeling? indeling, uint vlaggen) =>
        SetDisplayConfig((uint)(indeling?.Paden.Length ?? 0), indeling?.Paden, (uint)(indeling?.Modes.Length ?? 0), indeling?.Modes,
            (vlaggen & ~(SDC_APPLY | SDC_SAVE_TO_DATABASE)) | SDC_VALIDATE);

    /// <summary>
    /// Zet de indeling echt. Toetst altijd eerst met SDC_VALIDATE en past alleen toe als dat 0 gaf.
    /// Geeft de Win32-foutcode (0 = gelukt).
    /// </summary>
    public static int Toepassen(CcdIndeling indeling, bool bewaarInDatabase, bool aanpassenToestaan = false)
    {
        int fout = Valideer(indeling, aanpassenToestaan);
        if (fout != ERROR_SUCCESS) return fout;
        uint vlaggen = SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_APPLY
                       | (bewaarInDatabase ? SDC_SAVE_TO_DATABASE : 0) | (aanpassenToestaan ? SDC_ALLOW_CHANGES : 0);
        return SetDisplayConfig((uint)indeling.Paden.Length, indeling.Paden, (uint)indeling.Modes.Length, indeling.Modes, vlaggen);
    }
}
